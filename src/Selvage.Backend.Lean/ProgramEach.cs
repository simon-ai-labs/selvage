namespace Selvage.Backend.Lean;

/// <summary>
/// <c>foreach</c> over a <c>List</c> or a list behind an interface (ADR-80). The model has no enumerator: the variable for it holds the list, and two others hold the number of entries gone through and the length at the start.
/// What the calls do with them is IL here (sources of the runtime v11.0.0: List.cs and Array.Enumerators.cs).
/// </summary>
public static class ProgramEach
{
    /// <summary>The enumerator of <c>List</c>, a struct.</summary>
    public const string OfList = ProgramTypes.List + "/Enumerator";

    /// <summary>The enumerator behind an interface.</summary>
    public const string OfInterface = "System.Collections.Generic.IEnumerator`1";

    /// <summary>The length of a list of any type.</summary>
    public static ProgramExternal Count { get; } = new(SyntheticTokens.Each, ExternalKind.ListCount, [ProgramKind.Object], ProgramKind.Int32, "foreach::Count");

    /// <summary>What a list cannot be changed with in another way than to make it longer. A kind that is not here counts as one that does.</summary>
    private static readonly FrozenSet<ExternalKind> Keeping = new[]
    {
        ExternalKind.ObjectInit, ExternalKind.DelegateNew, ExternalKind.DelegateInvoke, ExternalKind.ListCount, ExternalKind.ListItem, ExternalKind.ComparerNew, ExternalKind.SequenceEqual, ExternalKind.ReverseInts,
        ExternalKind.IteratorEqual, ExternalKind.Exception, ExternalKind.Opaque, ExternalKind.MonitorEnter, ExternalKind.MonitorExit, ExternalKind.BigInteger, ExternalKind.Join, ExternalKind.JoinAll,
        ExternalKind.Character, ExternalKind.Builder, ExternalKind.Decimal, ExternalKind.ReadOnlyItem, ExternalKind.Ask, ExternalKind.TryGet, ExternalKind.IntText, ExternalKind.Invariant, ExternalKind.NameOf, ExternalKind.TextNumber,
        ExternalKind.SequenceLength, ExternalKind.SequenceItem, ExternalKind.SequenceNew,
        ExternalKind.EachStart, ExternalKind.EachNext, ExternalKind.EachEntry, ExternalKind.EachEnd,
    }.ToFrozenSet();

    /// <summary>
    /// Why the program is outside the model although each of its members is described, or null. .NET counts the changes of a list, and <c>foreach</c> ends in an <c>InvalidOperationException</c> after one. The model
    /// notices only that a list got longer, and the change can be in any method and under any name of the list. Lean refuses such a program as well (<c>Image.keepsLists</c>).
    /// </summary>
    public static string? Changed(ProgramImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return image.Externals.Any(e => e.Kind == ExternalKind.EachStart) && image.Externals.FirstOrDefault(e => !Keeping.Contains(e.Kind)) is { } changing
            ? $"The program goes through a list with foreach and can change one with {changing.Name}. .NET throws an InvalidOperationException if it is the same list; that is outside the profile." : null;
    }

    /// <summary><c>GetEnumerator</c>: the number of entries of the list, which is not null.</summary>
    public static ProgramMethod Start(int token, ProgramKind list, string name) => Described(token, false, [list], ProgramKind.Int32, name, [0x02, 0x6F, .. BitConverter.GetBytes(Count.Token), 0x2A]);

    /// <summary>
    /// <c>MoveNext</c>: the number of entries gone through with the next one, or 0 if there is none. .NET throws first if the list was changed, also at its end. Here that is a list with more entries than at the start, because
    /// <see cref="Changed"/> refuses every other change. Behind an interface an empty list gives an enumerator that knows nothing of the list.
    /// </summary>
    public static ProgramMethod Next(int token, ProgramKind list, bool isInterface, string name)
        => Described(token, true, [list, ProgramKind.Int32, ProgramKind.Int32], ProgramKind.Int32, name,
        [
            // ldarg.0, callvirt Count, ldarg.2, beq.s over what follows: behind an interface ldarg.2, brtrue.s over (ldc.i4.0, ret); newobj, throw
            0x02, 0x6F, .. BitConverter.GetBytes(Count.Token), 0x04, 0x2E, (byte)(isInterface ? 11 : 6),
            .. isInterface ? new byte[] { 0x04, 0x2D, 0x02, 0x16, 0x2A } : [],
            0x73, .. BitConverter.GetBytes(DescribedExceptions.NoValue.Token), 0x7A,
            // ldarg.1, ldarg.2, blt.s over (ldc.i4.0, ret), ldarg.1, ldc.i4.1, add, ret
            0x03, 0x04, 0x32, 0x02, 0x16, 0x2A, 0x03, 0x17, 0x58, 0x2A,
        ]);

    /// <summary>The indexer that <see cref="Entry"/> calls.</summary>
    public static ProgramExternal Item(ProgramKind entry)
    {
        if (entry.Type is < 0 or >= 0xFFFFFF)
        {
            throw new Refused("The program has too many types for foreach.");
        }

        return new(Count.Token + 1 + entry.Type, ExternalKind.ReadOnlyItem, [ProgramKind.Object, ProgramKind.Int32], entry, "foreach::Item");
    }

    /// <summary><c>get_Current</c>: the last one of the entries gone through.</summary>
    public static ProgramMethod Entry(int token, ProgramKind list, ProgramKind entry, string name)
        // ldarg.0, ldarg.1, ldc.i4.1, sub, callvirt, ret
        => Described(token, true, [list, ProgramKind.Int32], entry, name, [0x02, 0x03, 0x17, 0x59, 0x6F, .. BitConverter.GetBytes(Item(entry).Token), 0x2A]);

    private static ProgramMethod Described(int token, bool isStatic, IReadOnlyList<ProgramKind> parameters, ProgramKind returns, string name, params byte[] il)
    {
        var (body, code) = DescribedCode.Of(name, il);
        return new(token, 0, isStatic, false, parameters, returns, 0, [], body, code, name);
    }

    /// <summary>The local variables that an enumerator is stored to directly behind <c>GetEnumerator</c>.</summary>
    public static IReadOnlyList<int> Variables(ProgramCode code, IReadOnlyDictionary<int, ProgramExternal> externals)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(externals);
        return [.. code.Instructions.Zip(code.Instructions.Skip(1)).Where(p => Is(p.First, ProgramOp.Callvirt, ExternalKind.EachStart, externals) && p.Second.Op == ProgramOp.Stloc).Select(p => (int)p.Second.Operand).Distinct().Order()];
    }

    /// <summary>
    /// The code with the list and the two numbers in place of the enumerator, as <c>markEach</c> in <c>proofs/Selvage/Program/Decode.lean</c> has it. Lean does the same again. Only the code that C# makes for <c>foreach</c>
    /// has a meaning: nothing jumps between the instructions, the loop is left where <c>MoveNext</c> says no, and the entry is asked only where it has said yes.
    /// </summary>
    /// <param name="variables">The variables of <see cref="Variables"/> with that for the number of entries gone through and that for the length at the start, and whether the enumerator is a struct.</param>
    /// <returns>The code, or an instruction that uses an enumerator in another way.</returns>
    public static (ProgramCode Code, ProgramInstruction? Left) Resolve(ProgramCode code, IReadOnlyDictionary<int, (int Number, int Length, bool IsStruct)> variables, IReadOnlyDictionary<int, ProgramExternal> externals)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(externals);
        var old = code.Instructions;
        var jumped = ProgramAddresses.Jumped(code);
        jumped.UnionWith(code.Regions.SelectMany(r => new long[] { r.Handler, r.Filter ?? r.Handler, r.Filter is null ? r.Handler : r.Body }));
        var (result, between) = (new List<ProgramInstruction>(), new HashSet<int>());
        bool Joined(int at, int count) => at + count <= old.Count && old.Skip(at + 1).Take(count - 1).All(i => !jumped.Contains(i.Offset));
        // The struct is asked on its address, and an interface on the reference.
        bool Holds(ProgramInstruction i) => i.Op is ProgramOp.Ldloc or ProgramOp.Ldloca && variables.TryGetValue((int)i.Operand, out var variable) && variable.IsStruct == (i.Op == ProgramOp.Ldloca);
        bool Asks(ProgramInstruction i, ExternalKind kind, ProgramInstruction holder) => variables[(int)holder.Operand].IsStruct is var isStruct
            && Is(i, isStruct ? ProgramOp.Call : ProgramOp.Callvirt, kind, externals) && externals[(int)i.Operand].Index == (isStruct ? 1 : 0);
        void Add(ProgramInstruction at, int offset, ProgramOp op, CilOp core, long operand, int next)
        {
            result.Add(at with { Offset = offset, Op = op, Core = core, Operand = operand, Next = next });
            if (offset != at.Offset)
            {
                between.Add(offset);
            }
        }

        // Nothing but to take the value away that the instruction would have taken.
        void Drop(ProgramInstruction i) => result.Add(i with { Op = ProgramOp.Core, Core = CilOp.Pop, Operand = 0 });
        for (var at = 0; at < old.Count;)
        {
            var i = old[at];
            if (Joined(at, 2) && Is(i, ProgramOp.Callvirt, ExternalKind.EachStart, externals) && old[at + 1] is { Op: ProgramOp.Stloc } store)
            {
                Add(i, i.Offset, ProgramOp.Core, CilOp.Dup, 0, i.Offset + 1);
                Add(i, i.Offset + 1, i.Op, default, i.Operand, i.Offset + 2);
                Add(i, i.Offset + 2, ProgramOp.Stloc, default, variables[(int)store.Operand].Length, i.Offset + 3);
                Add(i, i.Offset + 3, ProgramOp.Core, CilOp.LdcI4, 0, i.Offset + 4);
                Add(i, i.Offset + 4, ProgramOp.Stloc, default, variables[(int)store.Operand].Number, store.Offset);
                result.Add(store);
                at += 2;
                continue;
            }

            if (Holds(i) && Joined(at, 2) && old[at + 1] is var call)
            {
                var (enumerator, number) = (i.Operand, variables[(int)i.Operand].Number);
                var moves = Asks(call, ExternalKind.EachNext, i) && Joined(at, 3) && at + 3 < old.Count && old[at + 2] is { Op: ProgramOp.Core, Core: CilOp.Brtrue } && old[at + 3] is { Op: ProgramOp.Leave } leave
                    && LeavesAtEnd(code, jumped, externals, i.Offset, enumerator, leave.Operand);
                if (moves || (Asks(call, ExternalKind.EachEntry, i) && OnlyFound(code, jumped, externals, i)))
                {
                    Add(i, i.Offset, ProgramOp.Ldloc, default, enumerator, call.Offset);
                    Add(call, call.Offset, ProgramOp.Ldloc, default, number, call.Offset + 1);
                    if (moves)
                    {
                        Add(call, call.Offset + 1, ProgramOp.Ldloc, default, variables[(int)enumerator].Length, call.Offset + 2);
                        Add(call, call.Offset + 2, ProgramOp.Call, default, call.Operand, call.Offset + 3);
                        Add(call, call.Offset + 3, ProgramOp.Core, CilOp.Dup, 0, call.Offset + 4);
                        Add(call, call.Offset + 4, ProgramOp.Stloc, default, number, call.Next);
                    }
                    else
                    {
                        Add(call, call.Offset + 1, ProgramOp.Call, default, call.Operand, call.Next);
                    }

                    at += 2;
                    continue;
                }

                if (i.Op == ProgramOp.Ldloca && call.Op == ProgramOp.Constrained && Joined(at, 3) && Is(old[at + 2], ProgramOp.Callvirt, ExternalKind.EachEnd, externals))
                {
                    result.AddRange([i with { Op = ProgramOp.Ldloc }, call with { Op = ProgramOp.Core, Core = CilOp.Nop, Operand = 0 }]);
                    Drop(old[at + 2]);
                    at += 3;
                    continue;
                }

                if (i.Op == ProgramOp.Ldloc && call is { Op: ProgramOp.Core, Core: CilOp.Brfalse } && Joined(at, 4) && old[at + 2] is { Op: ProgramOp.Ldloc } again && again.Operand == enumerator
                    && old[at + 3] is var end && Is(end, ProgramOp.Callvirt, ExternalKind.EachEnd, externals)
                    && (call.Operand == end.Next || (at + 4 < old.Count && old[at + 4] is { Op: ProgramOp.Core, Core: CilOp.Nop } nop && nop.Next == call.Operand)))
                {
                    result.Add(i);
                    Drop(call);
                    result.Add(again);
                    Drop(end);
                    at += 4;
                    continue;
                }
            }

            if (Uses(i, variables, externals))
            {
                return (code, i);
            }

            result.Add(i);
            at++;
        }

        return (code with { Instructions = result, Between = between }, null);
    }

    private static bool Is(ProgramInstruction i, ProgramOp op, ExternalKind kind, IReadOnlyDictionary<int, ProgramExternal> externals)
        => i.Op == op && externals.TryGetValue((int)i.Operand, out var external) && external.Kind == kind;

    private static bool Uses(ProgramInstruction i, IReadOnlyDictionary<int, (int Number, int Length, bool IsStruct)> variables, IReadOnlyDictionary<int, ProgramExternal> externals)
        => i.Op switch
        {
            ProgramOp.Ldloc or ProgramOp.Stloc or ProgramOp.Ldloca => variables.ContainsKey((int)i.Operand) || (variables.Count > 0 && i.Operand >= variables.Values.Min(v => v.Number)),
            ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj or ProgramOp.Ldftn => externals.TryGetValue((int)i.Operand, out var external) && external.Kind is ExternalKind.EachStart or ExternalKind.EachNext or ExternalKind.EachEntry,
            _ => false,
        };

    /// <summary>
    /// Whether the offset lies in a <c>try</c> that is entered only directly behind a new enumerator in the variable, and <paramref name="out"/> leads out of every region that starts there. No other enumerator is stored to
    /// the variable in them. So whoever leaves comes back with another one only: an enumerator that has come to its end stays there, and the number 0 would begin again.
    /// </summary>
    private static bool LeavesAtEnd(ProgramCode code, HashSet<long> jumped, IReadOnlyDictionary<int, ProgramExternal> externals, int offset, long enumerator, long @out)
        => code.Instructions.Zip(code.Instructions.Skip(1)).Any(p => Is(p.First, ProgramOp.Callvirt, ExternalKind.EachStart, externals) && p.Second.Op == ProgramOp.Stloc && p.Second.Operand == enumerator
            && !jumped.Contains(p.Second.Next) && code.Regions.Where(r => r.Start == p.Second.Next).ToList() is var own && own.Exists(r => r.Catches is null && r.Guards(offset))
            && own.TrueForAll(r => !r.Guards((int)@out) && !r.Handles((int)@out) && !code.Instructions.Any(i => i.Op == ProgramOp.Stloc && i.Operand == enumerator && r.Guards(i.Offset))));

    /// <summary>Whether the only way to the instruction is the jump directly behind <c>MoveNext</c> on the same variable.</summary>
    private static bool OnlyFound(ProgramCode code, HashSet<long> jumped, IReadOnlyDictionary<int, ProgramExternal> externals, ProgramInstruction entry)
    {
        var instructions = code.Instructions;
        var asked = Enumerable.Range(0, Math.Max(0, instructions.Count - 2)).Where(at => instructions[at].Op == entry.Op && instructions[at].Operand == entry.Operand
            && Is(instructions[at + 1], entry.Op == ProgramOp.Ldloca ? ProgramOp.Call : ProgramOp.Callvirt, ExternalKind.EachNext, externals)
            && !jumped.Contains(instructions[at + 1].Offset) && !jumped.Contains(instructions[at + 2].Offset)).Select(at => instructions[at + 2].Offset).ToHashSet();
        return entry.Offset != 0 && code.Regions.All(r => r.Handler != entry.Offset && r.Filter != entry.Offset)
            && instructions.All(i => (!ProgramRegions.Jumps(i).Contains(entry.Offset) || (i is { Op: ProgramOp.Core, Core: CilOp.Brtrue } && asked.Contains(i.Offset)))
                && (i.Next != entry.Offset || i is { Op: ProgramOp.Core, Core: CilOp.Br } or { Op: ProgramOp.Throw or ProgramOp.Leave or ProgramOp.Endfinally or ProgramOp.Rethrow or ProgramOp.Endfilter }));
    }
}

public static partial class ProgramExtractor
{
    private sealed partial class Reader
    {
        /// <summary>A member that <c>foreach</c> calls on a list or its enumerator. Name, type and assembly have to be right; that it is there with this signature <see cref="RequireDeclared"/> has seen.</summary>
        private bool Each(CallSite c)
        {
            var (token, type) = (c.Token, c.Type);
            var kind = (type, c.Name, c.Call.Op) switch
            {
                (ProgramTypes.List or ProgramTypes.Sequence, "GetEnumerator", ProgramOp.Callvirt) => ExternalKind.EachStart,
                (ProgramEach.OfList, "MoveNext", ProgramOp.Call) or ("System.Collections.IEnumerator", "MoveNext", ProgramOp.Callvirt) => ExternalKind.EachNext,
                (ProgramEach.OfList, "get_Current", ProgramOp.Call) or (ProgramEach.OfInterface, "get_Current", ProgramOp.Callvirt) => ExternalKind.EachEntry,
                _ => (ExternalKind?)null,
            };
            var ofList = type is ProgramTypes.List or ProgramEach.OfList;
            if (kind is not { } part || !(type == ProgramEach.OfList ? kinds.IsInCollections(c.Member.Parent) : kinds.IsCollections(c.Member.Parent)) || (!ofList && kinds.GivesOwnEntries))
            {
                return false;
            }

            // MoveNext of the interface is one member for the entries of all types.
            var list = ProgramKind.Object;
            if (c.Arguments is [var entry])
            {
                var isText = !tables.HasTexts && entry == kinds.GetPrimitiveType(PrimitiveTypeCode.String);
                list = kinds.ListOf(entry) with { Type = Types.Of(ofList ? ProgramTypes.List : ProgramTypes.ReadOnlyIndexed, entry.Type) };
                var openClass = entry is { Shape: ProgramShape.Reference, Class: not 0 and not ProgramStrings.Class } && !kinds.IsStruct(entry.Class) && !kinds.IsSealed(entry);
                if ((list.Shape != ProgramShape.List || openClass) && !isText)
                {
                    return ofList ? throw new Refused($"{c.From} goes through a list with foreach (IL offset {c.Call.Offset}) whose entries are outside the profile. Described are lists of int, long, an enum over them, strings, sealed classes of the assembly and tuples.") : false;
                }

                // The code is read again with the strings described.
                if (isText)
                {
                    tables.AskForTexts();
                }

                if (part == ExternalKind.EachEntry)
                {
                    var item = ProgramEach.Item(entry);
                    tables.Set(item);
                    tables.Set(ProgramEach.Entry(token, list, entry, c.FullName));
                }
            }

            if (part == ExternalKind.EachStart)
            {
                tables.Set(ProgramEach.Start(token, list, c.FullName));
            }
            else if (part == ExternalKind.EachNext)
            {
                tables.Set(ProgramEach.Count);
                tables.Set(DescribedExceptions.NoValue);
                tables.Set(ProgramEach.Next(token, list, !ofList, c.FullName));
            }

            tables.Set(new ProgramExternal(token, part, [], null, c.FullName) { Index = ofList ? 1 : 0 });
            return true;
        }

        /// <summary>The code without the enumerators of <c>foreach</c>, and the method with the variables that stand for them.</summary>
        private ProgramCode Each(ProgramMethod method, ProgramCode code, out ProgramMethod changed)
        {
            changed = method;
            if (!code.Instructions.Any(i => i.Op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Constrained && tables.Externals.TryGetValue((int)i.Operand, out var e) && e.Kind is ExternalKind.EachStart or ExternalKind.EachNext or ExternalKind.EachEntry))
            {
                return code;
            }

            foreach (var end in code.Instructions.Where(i => i.Op == ProgramOp.Callvirt && calls.IsDispose((int)i.Operand)).Select(i => (int)i.Operand))
            {
                tables.Set(new ProgramExternal(end, ExternalKind.EachEnd, [], null, "System.IDisposable::Dispose"));
            }

            var found = ProgramEach.Variables(code, tables.Externals);
            var lists = found.Select(v => v < method.Locals.Count && kinds.Enumerators.TryGetValue(method.Locals[v].Type, out var of) ? of : default).ToList();
            var (resolved, left) = ProgramEach.Resolve(code, found.Select((v, at) => (v, at)).ToDictionary(v => v.v, v => (method.Locals.Count + v.at, method.Locals.Count + found.Count + v.at, lists[v.at].IsStruct)), tables.Externals);
            if (left is not null || lists.Any(l => l.List.Type == 0))
            {
                throw new Refused($"{method.Name} uses the enumerator of a list in another way than foreach does (IL offset {(left ?? code.Instructions[0]).Offset}); that is outside the profile.");
            }

            changed = method with { Locals = [.. method.Locals.Select((k, at) => found.Contains(at) ? lists[found.ToList().IndexOf(at)].List : k), .. Enumerable.Repeat(ProgramKind.Int32, 2 * found.Count)] };
            return resolved;
        }
    }
}
