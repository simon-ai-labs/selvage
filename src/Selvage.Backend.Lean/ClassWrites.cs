namespace Selvage.Backend.Lean;

/// <summary>
/// Whether the DLL writes the fields of a rule of a class only where the rule is proven (ADR-54). The proofs of the methods that write them say
/// what holds when a method returns. This reads the rest from the IL: that nobody else writes them, that no method throws after a write, and that
/// no constructor gives its object away before it throws. What it does not understand it refuses.
/// </summary>
public static class ClassWrites
{
    /// <summary>
    /// What a value on the evaluation stack can be. Where paths meet it can be all that it is on one of them, so anything else than <c>this</c> has a
    /// flag of its own as well.
    /// </summary>
    [Flags]
    private enum Held
    {
        Other = 1,
        This = 2,

        /// <summary>The address of one of the fields, in whichever object.</summary>
        Address = 4,

        /// <summary>The address of one in <c>this</c>. It is an <see cref="Address"/> as well.</summary>
        Own = 8,
    }

    private sealed record Step(int Offset, OpCode Code, int Operand, int[] Targets, int Next);

    private static readonly Dictionary<int, OpCode> Known = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => (int)(ushort)c.Value);

    /// <summary>Types of .NET whose methods do not change the value they are called on.</summary>
    private static readonly HashSet<string> Unchanging = new(StringComparer.Ordinal)
    {
        "Boolean", "Char", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Single", "Double",
    };

    /// <param name="fields">The names of the fields, which the class of the keepers declares.</param>
    /// <param name="keepers">The tokens of the constructors and methods whose rule keeps it, each with whether the rule names an exception.</param>
    public static string? Problem(byte[] image, IReadOnlyCollection<string> fields, IReadOnlyDictionary<int, bool> keepers)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var owner = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(keepers.Keys.First())).GetDeclaringType();
        var watched = md.GetTypeDefinition(owner).GetFields().Where(f => fields.Contains(md.GetString(md.GetFieldDefinition(f).Name))).Select(f => MetadataTokens.GetToken(f)).ToHashSet();
        if (watched.Count != fields.Count)
        {
            return "the class in the DLL has not all fields that it names.";
        }

        // The runtime lets only the class and the types in it at a private field.
        var types = new Queue<TypeDefinitionHandle>([owner]);
        var throwing = keepers.Any(k => k.Value && IsConstructor(md, k.Key));
        while (types.TryDequeue(out var at))
        {
            var type = md.GetTypeDefinition(at);
            foreach (var nested in type.GetNestedTypes())
            {
                types.Enqueue(nested);
            }

            foreach (var handle in type.GetMethods())
            {
                var definition = md.GetMethodDefinition(handle);
                if (definition.RelativeVirtualAddress == 0)
                {
                    continue;
                }

                var token = MetadataTokens.GetToken(handle);
                var reason = new Reader(md, pe.GetMethodBody(definition.RelativeVirtualAddress), watched, owner, (definition.Attributes & System.Reflection.MethodAttributes.Static) == 0 && at == owner,
                    keepers.TryGetValue(token, out var throws), throws && !IsConstructor(md, token), throwing && at == owner && IsConstructor(md, token)).Refusal();
                if (reason is not null)
                {
                    return $"{(IsConstructor(md, token) ? "a constructor" : $"'{md.GetString(definition.Name)}'")} of {md.GetString(type.Name)} {reason}.";
                }
            }
        }

        return null;
    }

    private static bool IsConstructor(MetadataReader md, int token)
        => md.StringComparer.Equals(md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(token)).Name, ".ctor");

    /// <param name="hasThis">Whether argument 0 is the object of the class.</param>
    /// <param name="keeps">Whether the rule of the class is proven for this method.</param>
    /// <param name="returnsAfterWrite">Whether nothing may throw once a field is written, because the proof says nothing about the object then.</param>
    /// <param name="staysHidden">Whether nobody else may get the object, because a constructor can throw and leave it unfinished.</param>
    private sealed class Reader(MetadataReader md, MethodBodyBlock body, HashSet<int> watched, TypeDefinitionHandle owner, bool hasThis, bool keeps, bool returnsAfterWrite, bool staysHidden)
    {
        private const string Unread = "has code that this check does not read";

        private readonly Dictionary<int, Step> _steps = [];
        private readonly Dictionary<int, Held[]> _before = [];
        private readonly Queue<int> _open = new();
        private readonly HashSet<int> _writes = [];

        public string? Refusal()
        {
            if (!Decode())
            {
                return Unread;
            }

            if (!staysHidden && !_steps.Values.Any(s => Touches(s) || s.Code == OpCodes.Ldtoken && watched.Contains(s.Operand)))
            {
                return null;
            }

            Reach(0, []);
            foreach (var region in body.ExceptionRegions)
            {
                Reach(region.HandlerOffset, region.Kind is ExceptionRegionKind.Catch or ExceptionRegionKind.Filter ? [Held.Other] : []);
                if (region.Kind == ExceptionRegionKind.Filter)
                {
                    Reach(region.FilterOffset, [Held.Other]);
                }
            }

            while (_open.TryDequeue(out var at))
            {
                if (!_steps.TryGetValue(at, out var step))
                {
                    return Unread;
                }

                var stack = new Stack<Held>(_before[at]);
                if (Run(step, stack) is { } reason)
                {
                    return reason;
                }

                var after = stack.Reverse().ToArray();
                foreach (var next in Following(step))
                {
                    if (!Reach(next, step.Code == OpCodes.Leave || step.Code == OpCodes.Leave_S ? [] : after))
                    {
                        return Unread;
                    }
                }
            }

            return returnsAfterWrite ? ThrowsAfterWrite() : null;
        }

        private bool Touches(Step step) => step.Code.OperandType == OperandType.InlineField && watched.Contains(step.Operand) && step.Code != OpCodes.Ldfld;

        private bool Decode()
        {
            var il = body.GetILReader();
            while (il.RemainingBytes > 0)
            {
                var start = il.Offset;
                int value = il.ReadByte();
                if (value == 0xFE)
                {
                    value = 0xFE00 | il.ReadByte();
                }

                if (!Known.TryGetValue(value, out var code))
                {
                    return false;
                }

                var operand = 0;
                int[] targets = [];
                switch (code.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget:
                        operand = il.ReadSByte();
                        targets = [il.Offset + operand];
                        break;
                    case OperandType.InlineBrTarget:
                        operand = il.ReadInt32();
                        targets = [il.Offset + operand];
                        break;
                    case OperandType.ShortInlineI or OperandType.ShortInlineVar:
                        operand = il.ReadByte();
                        break;
                    case OperandType.InlineVar:
                        operand = il.ReadUInt16();
                        break;
                    case OperandType.InlineI8 or OperandType.InlineR:
                        il.ReadInt64();
                        break;
                    case OperandType.InlineSwitch:
                        var jumps = Enumerable.Range(0, il.ReadInt32()).Select(_ => il.ReadInt32()).ToArray();
                        targets = [.. jumps.Select(j => il.Offset + j)];
                        break;
                    default:
                        operand = il.ReadInt32();
                        break;
                }

                // The compiler names a field of the same class by its own token; another name for it would not be seen.
                if (code.OperandType is OperandType.InlineField or OperandType.InlineTok && MetadataTokens.EntityHandle(operand) is { Kind: HandleKind.MemberReference } other && IsWatched(md.GetMemberReference((MemberReferenceHandle)other)))
                {
                    return false;
                }

                _steps[start] = new Step(start, code, operand, targets, il.Offset);
            }

            return true;
        }

        private bool IsWatched(MemberReference member) => member.GetKind() == MemberReferenceKind.Field && member.Parent.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference
            && watched.Any(w => md.GetString(member.Name) == md.GetString(md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.Handle(w)).Name))
            && (member.Parent == owner || member.Parent.Kind == HandleKind.TypeReference && md.GetString(md.GetTypeReference((TypeReferenceHandle)member.Parent).Name) == md.GetString(md.GetTypeDefinition(owner).Name));

        private static IEnumerable<int> Following(Step step)
            => step.Code.FlowControl is FlowControl.Return or FlowControl.Throw ? [] : step.Code.FlowControl == FlowControl.Branch ? step.Targets : step.Targets.Append(step.Next);

        /// <summary>Adds what the stack can hold at a place. False if it has another height there.</summary>
        private bool Reach(int at, Held[] stack)
        {
            if (!_before.TryGetValue(at, out var known))
            {
                _before[at] = stack;
                _open.Enqueue(at);
                return true;
            }

            if (known.Length != stack.Length)
            {
                return false;
            }

            var both = known.Zip(stack, (a, b) => a | b).ToArray();
            if (!both.SequenceEqual(known))
            {
                _before[at] = both;
                _open.Enqueue(at);
            }

            return true;
        }

        private string? Run(Step step, Stack<Held> stack)
        {
            var code = step.Code;
            if (code == OpCodes.Ldarg_0 || (code == OpCodes.Ldarg_S || code == OpCodes.Ldarg) && step.Operand == 0)
            {
                stack.Push(hasThis ? Held.This : Held.Other);
                return null;
            }

            if (hasThis && step.Operand == 0 && (code == OpCodes.Starg_S || code == OpCodes.Starg || code == OpCodes.Ldarga_S || code == OpCodes.Ldarga))
            {
                return Unread;
            }

            if (code == OpCodes.Dup)
            {
                stack.Push(stack.Peek());
                return null;
            }

            if (code.OperandType == OperandType.InlineField && watched.Contains(step.Operand))
            {
                return Field(step, stack);
            }

            if (code.OperandType == OperandType.InlineMethod && code != OpCodes.Ldftn && code != OpCodes.Ldvirtftn)
            {
                return Call(step, stack);
            }

            if (code == OpCodes.Calli || code == OpCodes.Ldtoken && watched.Contains(step.Operand))
            {
                return Unread;
            }

            if (code == OpCodes.Ret)
            {
                return stack.Any(h => h.HasFlag(Held.Address)) ? ByReference : staysHidden && stack.Any(h => h.HasFlag(Held.This)) ? GivenAway : null;
            }

            var taken = Enumerable.Range(0, Taken(code.StackBehaviourPop)).Select(_ => stack.Pop()).ToList();
            if (code == OpCodes.Initobj && taken[0].HasFlag(Held.Address))
            {
                // So C# writes null to a field that is a Nullable.
                _writes.Add(step.Offset);
                return taken[0] != (Held.Address | Held.Own) ? Elsewhere : keeps ? null : Unproven;
            }

            var reads = code.Name!.StartsWith("ldind", StringComparison.Ordinal) || code == OpCodes.Ldobj || code == OpCodes.Pop;
            if (!reads && taken.Exists(h => h.HasFlag(Held.Address)))
            {
                return ByReference;
            }

            // The receiver of a field lies below the value.
            var looks = reads || code.FlowControl == FlowControl.Cond_Branch || code == OpCodes.Ceq || code == OpCodes.Cgt_Un || code == OpCodes.Ldfld || code == OpCodes.Ldflda;
            if (staysHidden && !looks && (code == OpCodes.Stfld ? taken[0] : taken.Aggregate(default(Held), (all, h) => all | h)).HasFlag(Held.This))
            {
                return GivenAway;
            }

            for (var i = Given(code.StackBehaviourPush); i > 0; i--)
            {
                stack.Push(Held.Other);
            }

            return null;
        }

        private const string Elsewhere = "writes a field of the rule for an object that need not be 'this'";
        private const string Unproven = "writes a field of the rule, and no rule is proven for it";
        private const string ByReference = "gives the address of a field of the rule to other code";
        private const string GivenAway = "gives 'this' to other code, and a constructor of the class can throw; the unfinished object could stay in use";

        private string? Field(Step step, Stack<Held> stack)
        {
            if (step.Code == OpCodes.Stfld)
            {
                var value = stack.Pop();
                if (stack.Pop() != Held.This)
                {
                    return Elsewhere;
                }

                if (!keeps)
                {
                    return Unproven;
                }

                _writes.Add(step.Offset);
                return value.HasFlag(Held.Address) ? ByReference : staysHidden && value.HasFlag(Held.This) ? GivenAway : null;
            }

            if (step.Code != OpCodes.Ldfld && step.Code != OpCodes.Ldflda)
            {
                return Unread;
            }

            var receiver = stack.Pop();
            stack.Push(step.Code != OpCodes.Ldflda ? Held.Other : receiver == Held.This ? Held.Address | Held.Own : Held.Address);
            return null;
        }

        private string? Call(Step step, Stack<Held> stack)
        {
            var handle = MetadataTokens.EntityHandle(step.Operand);
            if (handle.Kind == HandleKind.MethodSpecification)
            {
                handle = md.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
            }

            var (name, signature, parent) = handle.Kind == HandleKind.MethodDefinition && md.GetMethodDefinition((MethodDefinitionHandle)handle) is var own
                ? (own.Name, own.Signature, (EntityHandle)own.GetDeclaringType())
                : md.GetMemberReference((MemberReferenceHandle)handle) is var other ? (other.Name, other.Signature, other.Parent) : default;
            var blob = md.GetBlobReader(signature);
            var header = blob.ReadSignatureHeader();
            if (header.IsGeneric)
            {
                blob.ReadCompressedInteger();
            }

            var count = blob.ReadCompressedInteger();
            var taken = Enumerable.Range(0, count).Select(_ => stack.Pop()).ToList();
            var receiver = header.IsInstance && step.Code != OpCodes.Newobj ? stack.Pop() : Held.Other;
            if (taken.Exists(h => h.HasFlag(Held.Address)) || receiver.HasFlag(Held.Address) && (md.StringComparer.Equals(name, ".ctor") || !IsUnchanging(step, parent)))
            {
                return ByReference;
            }

            // Another constructor of the class is looked at like this one, and the one of object does nothing.
            var starts = md.StringComparer.Equals(name, ".ctor") && (parent == owner || IsObject(parent));
            if (staysHidden && (taken.Exists(h => h.HasFlag(Held.This)) || receiver.HasFlag(Held.This) && !starts))
            {
                return GivenAway;
            }

            var returned = blob.ReadCompressedInteger();
            while (returned is 0x1F or 0x20)
            {
                blob.ReadCompressedInteger();
                returned = blob.ReadCompressedInteger();
            }

            if (returned != 0x01 || step.Code == OpCodes.Newobj)
            {
                stack.Push(Held.Other);
            }

            return null;
        }

        private bool IsObject(EntityHandle type) => IsOfSystem(type, n => n == "Object");

        /// <summary>A call on the address of a number, a bool, an enum or a <c>Nullable</c> only reads it.</summary>
        private bool IsUnchanging(Step step, EntityHandle parent)
        {
            if (_steps.Values.Any(s => s.Next == step.Offset && s.Code == OpCodes.Constrained))
            {
                // Object::ToString and its like on an enum: the runtime boxes a copy.
                return IsObject(parent);
            }

            return IsOptional(parent) || IsOfSystem(parent, Unchanging.Contains);
        }

        /// <summary>Whether the type is a <c>Nullable</c>: GENERICINST VALUETYPE and its name.</summary>
        private bool IsOptional(EntityHandle type)
        {
            if (type.Kind != HandleKind.TypeSpecification)
            {
                return false;
            }

            var blob = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)type).Signature);
            return blob.ReadByte() == 0x15 && blob.ReadByte() == 0x11 && IsOfSystem(blob.ReadTypeHandle(), n => n == "Nullable`1");
        }

        private bool IsOfSystem(EntityHandle type, Func<string, bool> named) => type.Kind == HandleKind.TypeReference && md.GetTypeReference((TypeReferenceHandle)type) is var known
            && md.StringComparer.Equals(known.Namespace, "System") && named(md.GetString(known.Name));

        /// <summary>What can come after a write has to be code that does not throw.</summary>
        private string? ThrowsAfterWrite()
        {
            var seen = new HashSet<int>();
            var open = new Queue<int>(_writes.SelectMany(w => Following(_steps[w])));
            while (open.TryDequeue(out var at))
            {
                if (!seen.Add(at))
                {
                    continue;
                }

                var step = _steps[at];
                if (!IsQuiet(step))
                {
                    return "can throw after it has written a field of the rule, and its rule names an exception; the proof says nothing about the object then. Write the fields last";
                }

                foreach (var next in Following(step).Concat(Finally(step)))
                {
                    open.Enqueue(next);
                }
            }

            return null;
        }

        /// <summary>The <c>finally</c> blocks that run before a <c>leave</c> arrives.</summary>
        private IEnumerable<int> Finally(Step step) => step.Code != OpCodes.Leave && step.Code != OpCodes.Leave_S ? []
            : body.ExceptionRegions.Where(r => r.Kind == ExceptionRegionKind.Finally && step.Offset >= r.TryOffset && step.Offset < r.TryOffset + r.TryLength).Select(r => r.HandlerOffset);

        private bool IsQuiet(Step step)
        {
            var code = step.Code;
            if (code == OpCodes.Ldfld || code == OpCodes.Ldflda || code == OpCodes.Stfld)
            {
                var stack = _before[step.Offset];
                return stack[^(code == OpCodes.Stfld ? 2 : 1)] == Held.This;
            }

            if (code == OpCodes.Initobj)
            {
                return _before[step.Offset][^1].HasFlag(Held.Own);
            }

            if (code == OpCodes.Newobj)
            {
                // A number as a Nullable.
                return MetadataTokens.EntityHandle(step.Operand) is { Kind: HandleKind.MemberReference } made && IsOptional(md.GetMemberReference((MemberReferenceHandle)made).Parent);
            }

            var name = code.Name!;
            return code.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch or FlowControl.Return
                || code.OperandType is OperandType.InlineNone or OperandType.InlineVar or OperandType.ShortInlineVar or OperandType.InlineI or OperandType.ShortInlineI or OperandType.InlineI8 or OperandType.InlineR or OperandType.ShortInlineR
                    && Array.Exists(Quiet, q => name.StartsWith(q, StringComparison.Ordinal)) && !name.Contains(".ovf", StringComparison.Ordinal);
        }

        private static readonly string[] Quiet = ["nop", "ldarg", "starg", "ldloc", "stloc", "ldc.", "ldnull", "dup", "pop", "add", "sub", "mul", "neg", "not", "and", "or", "xor", "shl", "shr", "conv.", "ceq", "cgt", "clt"];

        private static int Taken(StackBehaviour behaviour) => behaviour switch
        {
            StackBehaviour.Pop0 => 0,
            StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
            StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8 or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8 or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
            _ => 3,
        };

        private static int Given(StackBehaviour behaviour) => behaviour switch
        {
            StackBehaviour.Push0 => 0,
            StackBehaviour.Push1_push1 => 2,
            _ => 1,
        };
    }
}
