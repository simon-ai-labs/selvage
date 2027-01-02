namespace Selvage.Backend.Lean;

/// <summary>
/// What a <c>static readonly</c> field of the assembly holds (ADR-22, ADR-30). The answer comes from the whole static constructor of its type: only if every
/// instruction in it is known to end without an exception and without running other code is a field of the type more than an unknown value.
/// </summary>
/// <param name="source">The assembly and those next to it.</param>
/// <param name="kinds">Its types.</param>
/// <param name="access">Who may use which member.</param>
/// <param name="loading">What the runtime may not load.</param>
/// <param name="tables">Gets the rows of the fields.</param>
/// <param name="enqueue">Takes a method into the program, which is read later.</param>
internal sealed class StaticFields(ProgramSource source, ProgramKinds kinds, MemberAccess access, TypeLoading loading, ProgramTables tables, Action<int> enqueue)
{
    /// <summary>What a value takes on the evaluation stack (ECMA-335 I.12.3.2.1), as far as an initializer may use it.</summary>
    private enum Held
    {
        Int32,
        Int64,
        Reference,

        /// <summary>The new object inside its own constructor.</summary>
        This,

        /// <summary><c>StringComparer.Ordinal</c>, on its way into a collection.</summary>
        Ordinal,
    }

    /// <summary>A value an initializer has made.</summary>
    /// <param name="Constant">Where the instructions of a constant begin; null for anything else.</param>
    /// <param name="Class">For a new object its class, 0 for one of another assembly; null for anything else.</param>
    /// <param name="Type">What is known of the type of a reference.</param>
    /// <param name="IsBool">Whether the number can be a <c>bool</c>, which is 0 or 1 (A11).</param>
    /// <param name="Dictionary">For a new dictionary its type with the type arguments.</param>
    /// <param name="From">The field or the parameter of a constructor it was read from, as in <see cref="ProgramPut"/>.</param>
    private readonly record struct Made(Held Held, int? Constant = null, int? Class = null, ProgramKind Type = default, EntityHandle Dictionary = default, bool IsNull = false, bool IsBool = false, (int Owner, int At)? From = null);

    private const int MostInstructions = 20_000;

    /// <summary>The constructors already found harmless; one whose check has not ended yet is there with <c>false</c>.</summary>
    private readonly Dictionary<MethodDefinitionHandle, bool> harmless = [];

    private bool? hasStaticAccessor;

    private readonly HashSet<ProgramPut> puts = [];
    private ILookup<int, (List<IlInstruction> Code, int At)>? uses;

    private readonly AssemblyImage image = source.Image;
    private readonly PEReader pe = source.Image.Pe;
    private readonly MetadataReader md = source.Image.Metadata;

    /// <summary>What the initializers put where.</summary>
    public IReadOnlySet<ProgramPut> Puts => puts;

    /// <summary>Whether the field is one of the constants of decimal (ADR-48).</summary>
    private bool Constant(int token, MemberReferenceHandle handle)
    {
        var field = md.GetMemberReference(handle);
        var signature = md.GetBlobReader(field.Signature);
        if (!kinds.IsDecimal(field.Parent) || ProgramDecimal.Field(token, md.GetString(field.Name)) is not { } constant || !ProgramKinds.Bytes(ref signature, 0x06, 0x11) || !kinds.IsDecimal(signature.ReadTypeHandle()) || signature.RemainingBytes > 0)
        {
            return false;
        }

        tables.Set(constant);
        return true;
    }

    /// <summary>
    /// A constant or an object of a <c>static readonly</c> field (ADR-22, ADR-30), and the two static fields for which the C# compiler guarantees a fixed content: the cache of a delegate and
    /// the object a delegate without captured variables is called on. The content is not believed because of the name; every
    /// store to the field in the whole assembly is checked. The type is private to another one, so that no other assembly can store to it.
    /// </summary>
    public void Read(int token, string from)
    {
        if (tables.Externals.ContainsKey(token) || (image.Entity(token) is { Kind: HandleKind.MemberReference } reference && Constant(token, (MemberReferenceHandle)reference)))
        {
            return;
        }

        // First: under another token can stand a method of the program or a call of Array.Empty.
        if (image.Entity(token) is not { Kind: HandleKind.FieldDefinition } handle)
        {
            throw new Refused($"{from} uses a static field of a generic type or of another assembly; that is outside the profile.");
        }

        if (tables.Statics.ContainsKey(token) || tables.Methods.ContainsKey(token))
        {
            return;
        }

        var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
        var owner = field.GetDeclaringType();
        var type = md.GetTypeDefinition(owner);
        var name = $"{kinds.NameOf(owner)}::{md.GetString(field.Name)}";
        loading.Reach(owner);
        // The runtime does not run such a method.
        if (MetadataFlags.IsInstanceField((int)field.Attributes))
        {
            throw new Refused($"{from} uses {name}, a field of an object, as a static field; that is not valid code.");
        }

        Refused.IfUnknown(CilExtractor.UnknownOfPlace(type), kinds.NameOf(owner));
        Refused.IfUnknown(UnknownOfStatic(field), name);
        if (Describe(token, field, type, name) is not { } reason)
        {
            return;
        }

        var refused = new Refused($"{from} uses the static field {name}; outside the profile is every static field but a readonly one with a constant or a new object: {reason}.");
        // What spoils a readonly field spoils one that C# writes as well: its name can stand in an attribute, and the code of another lambda can keep the class from loading.
        if (IsReachedOtherwise(field) || IsOfOneThread(field) || loading.Loads(owner) is not null || MetadataFlags.OfNestedType((int)type.Attributes) != AccessScope.Type || !md.GetString(type.Name).StartsWith("<>", StringComparison.Ordinal)
            || MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false))
        {
            throw refused;
        }

        // An access runs the static constructor of the type. It must do nothing but create the one object.
        var instance = 0;
        if (image.Initializer(type) is { } initializer)
        {
            instance = Instance(initializer, owner) ?? throw refused;
        }

        var stores = Stores(token) ?? throw refused;
        if (token == instance)
        {
            if (stores.Count != 1)
            {
                throw refused;
            }

            tables.Set(new ProgramStatic(token, 0, false, MetadataTokens.GetToken(owner), name) { Type = kinds.TypeOf(owner).Type });
            tables.Class(MetadataTokens.GetToken(owner));
            return;
        }

        // Before every store the same delegate is made: the object or null, ldftn, newobj and mostly dup.
        var contents = stores.Select(s => Cached(s.Code, s.At, instance, owner)).Distinct().ToList();
        if (contents is not [{ } content])
        {
            throw new Refused($"{from} makes a delegate of another type than Action, Func or one of the assembly, or one to a method of another assembly or of another class than its object; that is outside the profile.");
        }

        tables.Set(new ProgramStatic(token, content.Method, content.Bound, 0, name) { Delegate = content.Type, Type = content.Exact });
        enqueue(content.Method);
    }

    /// <summary>The method and the type of the delegate the store at this position caches; <c>null</c> if it can store anything else.</summary>
    private (int Method, bool Bound, int Type, int Exact)? Cached(List<IlInstruction> code, int at, int instance, TypeDefinitionHandle owner)
    {
        // A delegate the method makes but never uses is stored without a copy.
        var create = at > 0 && code[at - 1].Op == ILOpCode.Dup ? at - 2 : at - 1;
        if (create < 2 || code[create].Op != ILOpCode.Newobj || DelegateMade(code[create].Operand) is not { } type
            || code[create - 1].Op != ILOpCode.Ldftn || image.Entity(code[create - 1].Operand).Kind != HandleKind.MethodDefinition)
        {
            return null;
        }

        var (first, last) = (code[create - 2], code[at]);
        var bound = first.Op == ILOpCode.Ldsfld && first.Operand == instance;
        if (bound && md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(code[create - 1].Operand)).GetDeclaringType() != owner)
        {
            return null;
        }

        return (bound || first.Op == ILOpCode.Ldnull) && !code.Exists(i => i.Targets.Any(t => t > first.Offset && t <= last.Offset)) ? (code[create - 1].Operand, bound, type.Delegate, type.Type) : null;
    }

    /// <summary>The delegate type whose member the token names, a mere object for a generic one of the assembly; <c>null</c> if it is no delegate.</summary>
    private ProgramKind? DelegateMade(int token)
    {
        var handle = image.Entity(token);
        return handle.Kind switch
        {
            HandleKind.MethodDefinition when md.GetMethodDefinition((MethodDefinitionHandle)handle).GetDeclaringType() is var type && kinds.IsDelegate(type) => kinds.DelegateTypeOf(type),
            HandleKind.MemberReference when md.GetMemberReference((MemberReferenceHandle)handle).Parent is var parent && kinds.IsCore(parent) && ProgramKinds.IsActionOrFunc(kinds.Parent(parent).Name) => kinds.DelegateTypeOf(parent),
            _ => null,
        };
    }

    /// <summary>The static field of the type in which its static constructor puts a new object of the type, if that is all it does.</summary>
    private int? Instance(MethodDefinitionHandle initializer, TypeDefinitionHandle owner)
    {
        // The runtime runs both only if they are marked as constructors.
        if (Straight(initializer)?.Code is not [{ Op: ILOpCode.Newobj } create, { Op: ILOpCode.Stsfld } store, { Op: ILOpCode.Ret }]
            || image.Entity(create.Operand) is not { Kind: HandleKind.MethodDefinition } constructor
            || md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType() != owner
            || Straight((MethodDefinitionHandle)constructor)?.Code is not [{ Op: ILOpCode.Ldarg_0 }, { Op: ILOpCode.Call } call, { Op: ILOpCode.Ret }]
            || image.Entity(call.Operand) is not { Kind: HandleKind.MemberReference } parent
            || !IsObjectConstructor((MemberReferenceHandle)parent) || (md.GetTypeDefinition(owner).Attributes & TypeAttributes.Abstract) != 0)
        {
            return null;
        }

        return IsOwn(store.Operand, owner) ? store.Operand : null;
    }

    /// <summary>The instructions of a body without <c>nop</c>.</summary>
    private List<IlInstruction> Body(MethodDefinitionHandle handle)
        => IlReader.Read(pe.GetMethodBody(md.GetMethodDefinition(handle).RelativeVirtualAddress).GetILReader()).Where(i => i.Op != ILOpCode.Nop).ToList();

    /// <summary>
    /// Every store to a static field in the assembly; <c>null</c> if anything else than <c>ldsfld</c> or <c>stsfld</c> names the field by its own token. The instructions for the
    /// fields of objects reach a static one too and ignore the object. A method that is not marked as IL does not run, whatever stands in it.
    /// </summary>
    private List<(List<IlInstruction> Code, int At)>? Stores(int field)
    {
        uses ??= md.MethodDefinitions.Where(h => md.GetMethodDefinition(h) is { RelativeVirtualAddress: not 0 } m && (m.ImplAttributes & MethodImplAttributes.CodeTypeMask) == MethodImplAttributes.IL)
            .Select(Body).SelectMany(code => code.Select((_, at) => (Code: code, At: at)))
            .Where(u => u.Code[u.At] is { Literal: null, Op: not ILOpCode.Ldsfld } i && i.Operand >> 24 == (int)HandleKind.FieldDefinition).ToLookup(u => u.Code[u.At].Operand);
        var found = uses[field].ToList();
        return found.Exists(u => u.Code[u.At].Op != ILOpCode.Stsfld) ? null : found;
    }

    /// <summary>
    /// Describes a <c>static readonly</c> field with a constant or a new object, and otherwise says why it cannot. A constant becomes the method that returns what
    /// the initializer stores; of an object the model knows that it is never null and always the same one. Both hold at every access: the runtime runs the
    /// initializer before the first one, it cannot throw, and no code that it runs can read a field of the type.
    /// </summary>
    private string? Describe(int token, FieldDefinition field, TypeDefinition type, string name)
    {
        if (!MetadataFlags.IsStaticReadonly((int)field.Attributes))
        {
            return "it is not readonly";
        }

        if (type.GetGenericParameters().Count > 0)
        {
            return "its type has type parameters";
        }

        if (MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false))
        {
            return "its type has a static constructor in the source, or is not marked beforefieldinit";
        }

        if (IsOfOneThread(field))
        {
            return "every thread has it for itself";
        }

        if (Stores(token) is not [_] || IsReachedOtherwise(field))
        {
            return "not exactly one instruction of the assembly stores to it, or something can take its address";
        }

        if (image.Initializer(type) is not { } initializer)
        {
            return "its type has no initializer";
        }

        if (loading.Loads(field.GetDeclaringType()) is { } missing)
        {
            return "its type needs " + missing;
        }

        var (reason, made, end) = Initialize(initializer, token);
        if (reason is not null)
        {
            return $"the initializers of its type {reason}, so they may throw or run other code";
        }

        // A longer one has nothing but nop in it, which no compiler writes; it stays refused.
        if (made is { Constant: { } from } && end - from < 60)
        {
            Constant(token, field, name, pe.GetMethodBody(md.GetMethodDefinition(initializer).RelativeVirtualAddress).GetILBytes().AsSpan()[from..end]);
            return null;
        }

        if (made is { Class: { } created })
        {
            tables.Set(new ProgramStatic(token, 0, false, created, name) { Type = field.DecodeSignature(kinds, []).Type });
            if (created != 0)
            {
                tables.Class(created);
            }

            return null;
        }

        return "it gets neither a constant nor a new object";
    }

    /// <summary>The flags of a static field the model does not know. One of a constant or of a field with data in the file is among them.</summary>
    private static int UnknownOfStatic(FieldDefinition definition) => MetadataFlags.UnknownOfField((int)(definition.Attributes & ~FieldAttributes.Static));

    /// <summary>
    /// Whether something else than an instruction that names the field by its own token can write it: a method that .NET connects with a private member by its name
    /// (<c>UnsafeAccessor</c>), or a reference to a member that can be the field.
    /// </summary>
    private bool IsReachedOtherwise(FieldDefinition field)
    {
        var owner = kinds.NameOf(field.GetDeclaringType());
        // The assembly a reference names does not rule it out: it can be this one, or another one that forwards the type to this one. The runtime looks for a field only in the type itself.
        bool CanBeOwner(EntityHandle type) => type.Kind switch
        {
            HandleKind.TypeReference => kinds.Parent(type).Name == owner,
            // The type of the field is not generic.
            HandleKind.TypeSpecification => md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)type).Signature).ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance,
            _ => true,
        };
        return md.MemberReferences.Select(md.GetMemberReference).Any(m => m.GetKind() == MemberReferenceKind.Field && md.GetString(m.Name) == md.GetString(field.Name) && CanBeOwner(m.Parent))
            || HasStaticAccessor();
    }

    /// <summary>
    /// Whether an <c>UnsafeAccessor</c> of the assembly reaches a static member: a field, or a static constructor, which would run again. Which one it names is not looked at,
    /// because the runtime finds the member in ways of its own, for example up to the first zero character of the name.
    /// </summary>
    private bool HasStaticAccessor()
        => hasStaticAccessor ??= md.MethodDefinitions.SelectMany(m => md.GetMethodDefinition(m).GetCustomAttributes())
            .Any(a => CilExtractor.IsNamed(md, a, "System.Runtime.CompilerServices", "UnsafeAccessorAttribute") && !ReachesAnObject(md.GetBlobReader(md.GetCustomAttribute(a).Value)));

    /// <summary>The prolog and the kind of the member (ECMA-335 II.23.3): a constructor, a method or a field of an object. Everything else counts as static.</summary>
    private static bool ReachesAnObject(BlobReader value) => value.Length >= 6 && value.ReadUInt16() == 1 && value.ReadInt32() is 0 or 1 or 3;

    private bool IsOfOneThread(FieldDefinition field) => CilExtractor.HasAttribute(md, field.GetCustomAttributes(), "System", "ThreadStaticAttribute");

    private void Constant(int token, FieldDefinition field, string name, ReadOnlySpan<byte> il)
    {
        var (body, read) = DescribedCode.Of(name, [.. il, 0x2A]);
        if (read.Instructions[0] is { Op: ProgramOp.Ldstr } text)
        {
            tables.Literal((int)text.Operand, name);
        }

        tables.Set(new ProgramMethod(token, MetadataTokens.GetToken(field.GetDeclaringType()), true, false, [], field.DecodeSignature(kinds, []), 0, [], body,
            !tables.HasTexts ? read : ProgramStrings.Resolve(read), name));
    }

    /// <summary>The body of a method that runs in a straight line: no jumps, no protected regions, no local variables, and nothing the runtime adds.</summary>
    private (List<IlInstruction> Code, int MaxStack)? Straight(MethodDefinitionHandle handle)
    {
        var method = md.GetMethodDefinition(handle);
        // The runtime runs a constructor only if it is marked as one (ECMA-335 II.10.5).
        const MethodAttributes marked = MethodAttributes.SpecialName | MethodAttributes.RTSpecialName;
        if (method.RelativeVirtualAddress == 0 || (method.Attributes & marked) != marked || MetadataFlags.UnknownOfMethod((int)method.Attributes) != 0 || !CilExtractor.RunsOnlyItsIl(md, method)
            || method.DecodeSignature(kinds, []) is not { Header.CallingConvention: SignatureCallingConvention.Default, GenericParameterCount: 0, ParameterTypes.Length: <= ProgramExtractor.MostParameters } signature || ProgramKinds.Returned(signature) is not null)
        {
            return null;
        }

        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
        var code = Body(handle);
        return code.Count <= MostInstructions && body.ExceptionRegions.IsEmpty && body.LocalSignature.IsNil && !code.Exists(i => i.Targets.Count > 0) ? (code, body.MaxStack) : null;
    }

    /// <summary>
    /// Goes through a static constructor. It is harmless if it makes only constants, objects whose constructors only store, a few collections of .NET and
    /// delegates to lambdas, and puts them into fields of its own type.
    /// </summary>
    /// <returns>What the first instruction outside of that does, or what the field gets and where that ends.</returns>
    private (string? Reason, Made? Field, int End) Initialize(MethodDefinitionHandle handle, int field)
    {
        var owner = md.GetMethodDefinition(handle).GetDeclaringType();
        var signature = md.GetBlobReader(md.GetMethodDefinition(handle).Signature);
        if ((md.GetMethodDefinition(handle).Attributes & MethodAttributes.Static) == 0 || !ProgramKinds.Bytes(ref signature, 0, 0, 0x01) || Straight(handle) is not { } straight)
        {
            return ("use jumps, protected regions, local variables or a special form", null, 0);
        }

        var (code, most) = straight;
        harmless.Clear();
        var stack = new Stack<Made>();
        var stored = new HashSet<int>();
        Made? found = null;
        var end = 0;
        for (var at = 0; at < code.Count; at++)
        {
            var i = code[at];
            if (Loaded(i, stack))
            {
                // A constant.
            }
            else if (i.Op == ILOpCode.Ret && at == code.Count - 1 && stack.Count == 0)
            {
                return (null, found, end);
            }
            else if (i.Op == ILOpCode.Dup && stack.TryPeek(out var top))
            {
                stack.Push(top with { Constant = null });
            }
            else if (i.Op == ILOpCode.Ldsfld && stored.Contains(i.Operand) && HeldIn(FieldKind(i.Operand)) is { } earlier)
            {
                // What the other field got is not followed; the object of this one would lose its class.
                stack.Push(new Made(earlier, Type: FieldKind(i.Operand), IsBool: FieldKind(i.Operand) == ProgramKind.Bool, From: (i.Operand, 0)));
            }
            else if (i.Op == ILOpCode.Ldsfld && IsLambda(code, at, owner))
            {
                stack.Push(new Made(Held.Reference, Type: ProgramKind.Object with { Type = TypeOfLambda(code[at + 1].Operand, code[at + 2].Operand) }));
                at += 2;
            }
            else if (i.Op == ILOpCode.Stsfld && IsOwn(i.Operand, owner) && stack.TryPop(out var value) && Holds(i.Operand, value) && IsSimple(i.Operand, value, owner))
            {
                stored.Add(i.Operand);
                Put(value, FieldKind(i.Operand), i.Operand, 0);
                // The instructions of a constant stand directly before the store; a conversion can be between them.
                value = value.Constant < code[Math.Max(at - 2, 0)].Offset ? value with { Constant = null } : value;
                (found, end) = i.Operand == field ? (value, i.Offset) : (found, end);
            }
            else if (i.Op == ILOpCode.Newobj && image.Entity(i.Operand) is { Kind: HandleKind.MethodDefinition } constructor)
            {
                RequireAccess(i.Operand, i.Offset, owner, kinds.NameOf(owner) + "::.cctor");
                var made = (MethodDefinitionHandle)constructor;
                if (Creates(made, owner) is { } reason)
                {
                    return ($"create an object with {image.MethodName(i.Operand)}, {reason}", null, 0);
                }

                if (!Take(stack, made))
                {
                    return (Uses(i), null, 0);
                }

                var created = MetadataTokens.GetToken(md.GetMethodDefinition(made).GetDeclaringType());
                stack.Push(new Made(Held.Reference, Class: created, Type: ProgramKind.Of(created) with { Type = kinds.Types.Of(created, true) }));
            }
            else if (!Framework(i, stack, owner))
            {
                return (Uses(i), null, 0);
            }

            if (stack.Count > most)
            {
                return ("need more room on the stack than their code says", null, 0);
            }
        }

        return ("have no end", null, 0);
    }

    /// <summary>Whether the instruction loads a constant, or widens the one before it.</summary>
    private bool Loaded(IlInstruction i, Stack<Made> stack)
    {
        switch (i)
        {
            case { Literal: not null }:
                stack.Push(new Made(i.Op == ILOpCode.Ldc_i8 ? Held.Int64 : Held.Int32, i.Offset, IsBool: i.Literal is 0 or 1));
                return true;
            case { Op: ILOpCode.Ldnull or ILOpCode.Ldstr } when i.Op == ILOpCode.Ldnull || image.IsText(i.Operand):
                stack.Push(new Made(Held.Reference, i.Offset, Type: kinds.GetPrimitiveType(PrimitiveTypeCode.String), IsNull: i.Op == ILOpCode.Ldnull));
                return true;
            case { Op: ILOpCode.Conv_i8 or ILOpCode.Conv_u8 } when stack.TryPeek(out var top) && top is { Held: Held.Int32, Constant: not null }:
                stack.Push(stack.Pop() with { Held = Held.Int64 });
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The few calls into .NET that end without an exception and call nothing of the assembly (sources of .NET 11.0.0): constructors without parameters, those of a
    /// dictionary and a set of strings with <c>StringComparer.Ordinal</c>, and the indexer that puts an entry into a new dictionary. A second entry under the same key replaces the first.
    /// </summary>
    private bool Framework(IlInstruction i, Stack<Made> stack, TypeDefinitionHandle owner)
    {
        if (i.Op is not (ILOpCode.Newobj or ILOpCode.Call or ILOpCode.Callvirt) || image.Entity(i.Operand) is not { Kind: HandleKind.MemberReference } handle || source.Referenced.Lacks((MemberReferenceHandle)handle, i.Op == ILOpCode.Newobj ? ProgramOp.Newobj : ProgramOp.Call) is not null)
        {
            return false;
        }

        var member = md.GetMemberReference((MemberReferenceHandle)handle);
        var (type, plain) = kinds.Parent(member.Parent);
        var name = md.GetString(member.Name);
        var signature = md.GetBlobReader(member.Signature);
        if (i.Op == ILOpCode.Call)
        {
            var isOrdinal = type == "System.StringComparer" && name == "get_Ordinal" && kinds.IsCollections(member.Parent)
                && ProgramKinds.Bytes(ref signature, 0, 0, 0x12) && signature.ReadTypeHandle() == member.Parent && signature.RemainingBytes == 0;
            stack.Push(new Made(Held.Ordinal));
            return isOrdinal;
        }

        var isDictionary = type == "System.Collections.Generic.Dictionary`2" && plain.Length == 2;
        var isCollection = (isDictionary || (type is "System.Collections.Generic.HashSet`1" or "System.Collections.Generic.List`1" && plain.Length == 1)) && kinds.IsCollections(member.Parent);
        // Only here a string has a kind of its own.
        var arguments = isCollection ? kinds.WithStrings().Parent(member.Parent).Arguments : [];
        // The runtime loads the type together with its arguments; which value types of other assemblies it takes is not known here.
        if (arguments.Any(a => HeldIn(a) is null) || (isCollection && loading.Simple([md.GetTypeSpecification((TypeSpecificationHandle)member.Parent).DecodeSignature(loading.Mentions, null)], owner) is not null))
        {
            return false;
        }

        if (i.Op == ILOpCode.Callvirt)
        {
            return isDictionary && isCollection && name == "set_Item" && ProgramKinds.Whole(signature, 0x20, 2, 0x01, 0x13, 0, 0x13, 1)
                && stack.TryPop(out var value) && stack.TryPop(out var key) && stack.TryPop(out var dictionary)
                && Fits(value, plain[1]) && dictionary.Dictionary == member.Parent
                && key is { Constant: not null, IsNull: false } && key.Held == HeldIn(arguments[0]) && (key.Held != Held.Reference || arguments[0] == ProgramKind.Of(ProgramStrings.Class));
        }

        if (name != ".ctor")
        {
            return false;
        }

        var isKnown = isCollection || (type == "System.Object" && kinds.IsCore(member.Parent)) || (type == "System.Threading.Lock" && kinds.IsThreading(member.Parent));
        if (!(isKnown && ProgramKinds.Whole(signature, 0x20, 0, 0x01)))
        {
            if (!(isCollection && arguments[0] == ProgramKind.Of(ProgramStrings.Class) && ProgramKinds.Bytes(ref signature, 0x20, 1, 0x01)
                && kinds.GenericClass(ref signature, "System.Collections.Generic.IEqualityComparer`1", 1, 0x13, 0) && signature.RemainingBytes == 0
                && stack.TryPop(out var comparer) && comparer.Held == Held.Ordinal))
            {
                return false;
            }
        }

        stack.Push(new Made(Held.Reference, Class: 0, Type: (type == "System.Collections.Generic.List`1" ? kinds.ListOf(plain[0]) : ProgramKind.Object) with { Type = kinds.TypeOf(member.Parent).Type }, Dictionary: isDictionary ? member.Parent : default));
        return true;
    }

    /// <summary>
    /// The three instructions with which C# makes the delegate for a lambda without captured variables: the one object of the class C# writes for it, the method, the delegate.
    /// Loading that object runs the static constructor of its class, which only creates it.
    /// </summary>
    private bool IsLambda(List<IlInstruction> code, int at, TypeDefinitionHandle owner)
    {
        if (at + 2 >= code.Count || code[at + 1].Op != ILOpCode.Ldftn || code[at + 2].Op != ILOpCode.Newobj || image.Entity(code[at + 2].Operand).IsNil || !MakesDelegate(code[at + 2].Operand, owner)
            || image.Entity(code[at].Operand) is not { Kind: HandleKind.FieldDefinition } field || image.Entity(code[at + 1].Operand) is not { Kind: HandleKind.MethodDefinition } method)
        {
            return false;
        }

        var closure = md.GetFieldDefinition((FieldDefinitionHandle)field).GetDeclaringType();
        var type = md.GetTypeDefinition(closure);
        var body = md.GetMethodDefinition((MethodDefinitionHandle)method);
        var signature = body.DecodeSignature(loading.Mentions, null);
        RequireAccess(code[at].Operand, code[at].Offset, owner, kinds.NameOf(owner) + "::.cctor");
        RequireAccess(code[at + 1].Operand, code[at + 1].Offset, owner, kinds.NameOf(owner) + "::.cctor");
        RequireAccess(code[at + 2].Operand, code[at + 2].Offset, owner, kinds.NameOf(owner) + "::.cctor");
        return CilExtractor.RunsOnlyItsIl(md, body) && MetadataFlags.UnknownOfMethod((int)body.Attributes) == 0 && body.GetGenericParameters().Count == 0 && signature.GenericParameterCount == 0 && signature.Header.IsInstance && (body.Attributes & (MethodAttributes.Static | MethodAttributes.Abstract)) == 0 && loading.Simple([.. signature.ParameterTypes, signature.ReturnType], owner) is null && loading.Loads(closure) is null
            && type.GetDeclaringType() == owner && md.GetMethodDefinition((MethodDefinitionHandle)method).GetDeclaringType() == closure
            && !MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false) && image.Initializer(type) is { } initializer
            && Instance(initializer, closure) == code[at].Operand && Stores(code[at].Operand) is [_];
    }

    /// <summary>The exact type of the delegate for a lambda if its method takes and returns exactly what that says, as C# writes it; otherwise 0.</summary>
    private int TypeOfLambda(int method, int constructor)
    {
        var made = MetadataTokens.EntityHandle(constructor);
        var (type, parameters, returns) = kinds.Invoked(made.Kind == HandleKind.MethodDefinition ? md.GetMethodDefinition((MethodDefinitionHandle)made).GetDeclaringType() : md.GetMemberReference((MemberReferenceHandle)made).Parent);
        const int nothing = -1;
        var signature = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(method)).DecodeSignature(kinds, []);
        var says = parameters.Select(p => p.Type).Append(returns?.Type ?? nothing).ToList();
        return !says.Contains(0) && says.SequenceEqual(signature.ParameterTypes.Select(p => p.Type).Append(ProgramKinds.Returned(signature)?.Type ?? nothing)) ? type.Type : 0;
    }

    /// <summary>
    /// The constructor of <c>Action</c>, <c>Func</c> or a delegate type of the assembly, with the types it has. An <c>Action</c> or a <c>Func</c> with more arguments than .NET has is none.
    /// </summary>
    private bool MakesDelegate(int token, TypeDefinitionHandle owner)
    {
        if (DelegateMade(token) is null)
        {
            return false;
        }

        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.MethodDefinition)
        {
            var definition = md.GetMethodDefinition((MethodDefinitionHandle)handle);
            return md.StringComparer.Equals(definition.Name, ".ctor") && ProgramKinds.IsConstructorOfDelegate(md.GetBlobReader(definition.Signature)) && kinds.UnknownOfDelegate(definition.GetDeclaringType()) == 0
                && loading.Simple([new Mention(false, definition.GetDeclaringType(), null, [])], owner) is null;
        }

        var member = md.GetMemberReference((MemberReferenceHandle)handle);
        var (name, arguments) = kinds.Parent(member.Parent);
        return md.StringComparer.Equals(member.Name, ".ctor") && ProgramKinds.IsConstructorOfDelegate(md.GetBlobReader(member.Signature))
            && typeof(object).Assembly.GetType(name) is { } known && known.GetGenericArguments().Length == arguments.Length
            && (member.Parent.Kind != HandleKind.TypeSpecification || loading.Simple([md.GetTypeSpecification((TypeSpecificationHandle)member.Parent).DecodeSignature(loading.Mentions, null)], owner) is null);
    }

    /// <summary>Why the constructor is not known to do nothing but fill the new object; null if it is.</summary>
    private string? Creates(MethodDefinitionHandle constructor, TypeDefinitionHandle owner)
    {
        var type = md.GetTypeDefinition(md.GetMethodDefinition(constructor).GetDeclaringType());
        if (!md.StringComparer.Equals(md.GetMethodDefinition(constructor).Name, ".ctor") || (type.Attributes & TypeAttributes.Abstract) != 0)
        {
            return "which is no constructor of a class that can have objects";
        }

        if (loading.Simple([new Mention(false, md.GetMethodDefinition(constructor).GetDeclaringType(), null, [])], owner) is { } missing)
        {
            return "which needs " + missing;
        }

        for (var at = md.GetMethodDefinition(constructor).GetDeclaringType(); ;)
        {
            type = md.GetTypeDefinition(at);
            var name = kinds.NameOf(at);
            if (!kinds.IsClass(at) || kinds.IsDelegate(at) || type.GetGenericParameters().Count > 0)
            {
                return $"and {name} is not an ordinary class without type parameters";
            }

            if (MetadataFlags.InitializesFirst((int)type.Attributes, isModule: false) && image.Initializer(type) is not null)
            {
                return $"and {name} has a static constructor, which runs first";
            }

            if (type.GetMethods().Any(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "Finalize")))
            {
                return $"and {name} has a finalizer, which runs at some time";
            }

            if (type.BaseType.Kind != HandleKind.TypeDefinition)
            {
                return kinds.IsSystemObject(type.BaseType) ? Fills(constructor, owner) : $"and {name} derives from a class of another assembly";
            }

            at = (TypeDefinitionHandle)type.BaseType;
        }
    }

    private bool IsObjectConstructor(MemberReferenceHandle handle)
    {
        var member = md.GetMemberReference(handle);
        var signature = md.GetBlobReader(member.Signature);
        return kinds.IsSystemObject(member.Parent) && md.StringComparer.Equals(member.Name, ".ctor") && ProgramKinds.Whole(signature, 0x20, 0, 0x01);
    }

    /// <summary>
    /// Goes through a constructor: it may put its parameters and constants into fields of the new object and call the constructor of the base class, of which the same holds.
    /// </summary>
    private string? Fills(MethodDefinitionHandle handle, TypeDefinitionHandle initialized)
    {
        var name = image.MethodName(MetadataTokens.GetToken(handle));
        var refused = $"and {name} does more than fill the new object";
        if (harmless.TryGetValue(handle, out var known))
        {
            return known ? null : refused;
        }

        harmless[handle] = false;
        var method = md.GetMethodDefinition(handle);
        // The types of parameters and of the fields that are written are loaded with the code, whatever stands in them.
        if (loading.Simple(method.DecodeSignature(loading.Mentions, null).ParameterTypes, initialized) is { } missing)
        {
            return $"and {name} needs {missing}";
        }

        var owner = method.GetDeclaringType();
        var parent = md.GetTypeDefinition(owner).BaseType;
        var parameters = method.DecodeSignature(kinds, []).ParameterTypes;
        if ((method.Attributes & MethodAttributes.Static) != 0 || Straight(handle) is not { } straight)
        {
            return refused;
        }

        var (code, most) = straight;
        var stack = new Stack<Made>();
        foreach (var i in code)
        {
            var argument = i.Op switch
            {
                >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3 => i.Op - ILOpCode.Ldarg_0,
                ILOpCode.Ldarg_s or ILOpCode.Ldarg => i.Operand,
                _ => -1,
            };
            var token = i.Op is ILOpCode.Stfld or ILOpCode.Call ? image.Entity(i.Operand) : default;
            if (argument == 0)
            {
                stack.Push(new Made(Held.This));
            }
            else if (argument > 0 && argument <= parameters.Length && HeldIn(parameters[argument - 1]) is { } held)
            {
                stack.Push(new Made(held, Type: parameters[argument - 1], IsBool: parameters[argument - 1] == ProgramKind.Bool, From: (MetadataTokens.GetToken(handle), argument)));
            }
            else if (Loaded(i, stack))
            {
                // A constant.
            }
            else if (i.Op == ILOpCode.Stfld && token.Kind == HandleKind.FieldDefinition && md.GetFieldDefinition((FieldDefinitionHandle)token) is var field
                && field.GetDeclaringType() == owner && MetadataFlags.UnknownOfField((int)field.Attributes) == 0
                && stack.TryPop(out var value) && Fits(value, FieldKind(i.Operand)) && stack.TryPop(out var target) && target.Held == Held.This)
            {
                if (loading.Simple([field.DecodeSignature(loading.Mentions, null)], initialized) is not null)
                {
                    return refused;
                }

                Put(value, FieldKind(i.Operand), i.Operand, 0);
            }
            else if (i.Op == ILOpCode.Call && token.Kind == HandleKind.MemberReference && IsObjectConstructor((MemberReferenceHandle)token)
                && parent.Kind != HandleKind.TypeDefinition && stack.TryPop(out var self) && self.Held == Held.This)
            {
                // Object::.ctor does nothing.
            }
            else if (i.Op == ILOpCode.Call && token.Kind == HandleKind.MethodDefinition && (MethodDefinitionHandle)token is var inherited
                && md.GetMethodDefinition(inherited).GetDeclaringType() == parent && md.StringComparer.Equals(md.GetMethodDefinition(inherited).Name, ".ctor"))
            {
                RequireAccess(i.Operand, i.Offset, owner, name);
                if (Fills(inherited, initialized) is { } reason)
                {
                    return reason;
                }

                if (!Take(stack, inherited) || !stack.TryPop(out var derived) || derived.Held != Held.This)
                {
                    return refused;
                }
            }
            else
            {
                harmless[handle] = i.Op == ILOpCode.Ret && i == code[^1] && stack.Count == 0;
                return harmless[handle] ? null : refused;
            }

            if (stack.Count > most)
            {
                return refused;
            }
        }

        return refused;
    }

    /// <summary>Takes the arguments of a method of the assembly from the stack; false if they are not of its types.</summary>
    private bool Take(Stack<Made> stack, MethodDefinitionHandle method)
    {
        var parameters = md.GetMethodDefinition(method).DecodeSignature(kinds, []).ParameterTypes;
        for (var at = parameters.Length; at > 0; at--)
        {
            if (!stack.TryPop(out var argument) || !Fits(argument, parameters[at - 1]))
            {
                return false;
            }

            Put(argument, parameters[at - 1], MetadataTokens.GetToken(method), at);
        }

        return true;
    }

    /// <summary>
    /// Keeps the exact types of a value and of the place it goes to. <see cref="Fits"/> compares less: a list of numbers can be one of an enum, and any object can be an <c>IEnumerable</c>.
    /// </summary>
    private void Put(Made value, ProgramKind to, int owner, int at)
    {
        if (value.Held == Held.Reference && !value.IsNull)
        {
            puts.Add(new ProgramPut(owner, at, value.Type.Type, to.Type, value.From));
        }
    }

    /// <summary>
    /// Whether a variable of the kind can take the value. A reference has to be of the class the variable says, because the model believes that of what it reads there.
    /// Of a variable whose class is not known it believes nothing.
    /// </summary>
    private bool Fits(Made value, ProgramKind to) => value.Held == HeldIn(to) && (value.IsBool || to != ProgramKind.Bool) && (value.Held != Held.Reference || value.IsNull || to == ProgramKind.Object || value.Type == to
        || (value.Type.Shape == ProgramShape.Reference && to.Shape == ProgramShape.Reference && value.Type.Class >> 24 == (int)HandleKind.TypeDefinition && to.Class >> 24 == (int)HandleKind.TypeDefinition
            && access.Derives((TypeDefinitionHandle)MetadataTokens.EntityHandle(value.Type.Class), (TypeDefinitionHandle)MetadataTokens.EntityHandle(to.Class))));

    /// <summary>What a variable of the kind holds; null for a struct and for a type this file does not know.</summary>
    private Held? HeldIn(ProgramKind kind) => kind switch
    {
        { Shape: ProgramShape.Reference, Class: var type } when kinds.IsStruct(type) || ProgramOptional.IsClass(type) => null,
        _ when kinds.IsImmutable(kind) => null,
        { Shape: ProgramShape.Reference or ProgramShape.Array or ProgramShape.List } => Held.Reference,
        { Shape: ProgramShape.Bool } => Held.Int32,
        { IsInteger: true } => kind.IsWide ? Held.Int64 : Held.Int32,
        _ => null,
    };

    /// <summary>
    /// Whether a static field can take the value. An enum of .NET is not described, but a constant can stand in it.
    /// </summary>
    private bool Holds(int token, Made value)
    {
        var signature = md.GetBlobReader(md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(token)).Signature);
        var kind = FieldKind(token);
        return HeldIn(kind) is not null ? Fits(value, kind)
            : value.Constant is not null && ProgramKinds.Bytes(ref signature, 0x06, 0x11) && signature.ReadTypeHandle() is { Kind: HandleKind.TypeReference } type && kinds.IsCore(type)
                && typeof(object).Assembly.GetType(kinds.Parent(type).Name) is { IsEnum: true } known
                && value.Held == (Enum.GetUnderlyingType(known) == typeof(long) || Enum.GetUnderlyingType(known) == typeof(ulong) ? Held.Int64 : Held.Int32);
    }

    /// <summary>Whether the type of a static field that gets the value is simple. A constant in an enum needs nothing of the type around it.</summary>
    private bool IsSimple(int token, Made value, TypeDefinitionHandle owner)
    {
        var type = md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(token)).DecodeSignature(loading.Mentions, null);
        // That one with the mark of a ref struct cannot stand in a static field was checked with the type that holds it.
        return (type.IsValue && value.Constant is not null) || loading.Simple([type], owner) is null;
    }

    private ProgramKind FieldKind(int token) => md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(token)).DecodeSignature(kinds, []);

    private bool IsOwn(int token, TypeDefinitionHandle owner)
        => image.Entity(token) is { Kind: HandleKind.FieldDefinition } field && md.GetFieldDefinition((FieldDefinitionHandle)field) is var definition
            && definition.GetDeclaringType() == owner && !MetadataFlags.IsInstanceField((int)definition.Attributes) && UnknownOfStatic(definition) == 0;

    /// <summary>What an instruction that is not known to be harmless does, in words.</summary>
    private string Uses(IlInstruction i)
    {
        var named = i.Op is ILOpCode.Newobj or ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Ldsfld ? image.Entity(i.Operand) : default;
        var what = named.Kind switch
        {
            HandleKind.MethodDefinition => image.MethodName(i.Operand),
            HandleKind.MemberReference when md.GetMemberReference((MemberReferenceHandle)named) is var member => $"{kinds.Parent(member.Parent).Name}::{md.GetString(member.Name)}",
            HandleKind.FieldDefinition when md.GetFieldDefinition((FieldDefinitionHandle)named) is var field => $"{kinds.NameOf(field.GetDeclaringType())}::{md.GetString(field.Name)} before it has its value",
            HandleKind.MethodSpecification => "a generic method",
            _ => i.Op.ToString().ToLowerInvariant().Replace('_', '.'),
        };
        return $"use {what} (IL offset {i.Offset.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>The runtime throws when a method uses a member it has no access to, so such code is refused.</summary>
    private void RequireAccess(int token, int offset, TypeDefinitionHandle from, string name)
    {
        if (access.ToMember(image.Entity(token), from, name, offset) is { } reason)
        {
            throw new Refused(reason);
        }
    }
}
