namespace Selvage.Backend.Lean;

/// <summary>
/// The rows for a query of <c>Where</c> or <c>Select</c> (ADR-75), which the program makes as an object of a class that no assembly has: its classes, what they answer to the two questions of an end, and the
/// loop of the end. They are written once for each type of entries.
/// </summary>
/// <param name="kinds">The types of the assembly.</param>
/// <param name="tables">Where the rows go.</param>
/// <param name="calls">What a virtual call runs.</param>
internal sealed class QueryRows(ProgramKinds kinds, ProgramTables tables, VirtualCalls calls)
{
    private const int Members = 32;

    /// <summary>Where the tokens of a type of entries, or of a pair of them for <c>Select</c>, start in <see cref="SyntheticTokens.Queries"/>.</summary>
    private readonly Dictionary<(int From, int To), int> starts = [];

    /// <summary>What is left to do for each <c>ToArray</c>, by its token.</summary>
    private readonly Dictionary<int, Action> arrays = [];

    /// <summary>The classes and methods for a query with entries of one type: the base class with the entry it has found last, and the query that goes through an array or a list.</summary>
    public sealed record Query(int Own, ProgramKind Entry, ProgramKind Sequence, ProgramKind Self)
    {
        public int Where => Own + 2;

        public int Current => Own + 3;

        public int Length => Own + 7;

        public int Take => Own + 8;

        public int OfSource => Own + 13;

        public int OfWhere => Own + 14;
    }

    /// <summary>ldarg.0, isinst, dup, brtrue.s over (pop, ldarg.0, newobj): the query, or one that goes through the array or the list.</summary>
    public static byte[] Wrap(Query query) => [0x02, 0x75, .. BitConverter.GetBytes(query.Own), 0x25, 0x2D, 7, 0x26, 0x02, 0x73, .. BitConverter.GetBytes(query.OfSource)];

    public ProgramKind Function(ProgramKind from, ProgramKind to)
        => ProgramKind.Object with { Delegate = kinds.Function([from], to), Type = kinds.Types.Of(ProgramTypes.Function + "2", from.Type, to.Type) };

    private int Tokens(int from, int to)
    {
        if (!starts.TryGetValue((from, to), out var own))
        {
            starts[(from, to)] = own = SyntheticTokens.Queries + starts.Count * Members;
        }

        return own;
    }

    public Query Of(ProgramKind entry)
    {
        var own = Tokens(entry.Type, 0);
        var sequence = ProgramKind.Object with { Type = kinds.Types.Of(ProgramTypes.Sequence, entry.Type) };
        var query = new Query(own, entry, sequence, ProgramKind.Of(own));
        if (tables.Classes.ContainsKey(own))
        {
            return query;
        }

        const string name = "a query of System.Linq.Enumerable";
        kinds.Types.Query(kinds.Types.Of(own, true), sequence.Type);
        tables.Set(new ProgramClass(own, [own], false, name));
        tables.Set(new ProgramField(query.Current, own, entry, name + "::the entry"));
        foreach (var (slot, more, returns) in new (int, IReadOnlyList<ProgramKind>, ProgramKind)[] { (query.Length, [], ProgramKind.Int32), (query.Take, [ProgramKind.Int32], ProgramKind.Bool) })
        {
            // Only a virtual call names it; what runs is an override.
            tables.Set(new ProgramMethod(slot, own, false, true, [query.Self, .. more], returns, 0, [], [], new ProgramCode(0, []), name + (slot == query.Length ? "::the positions" : "::the entry at a position")));
        }

        // The query over an array or a list: each position has an entry.
        var (type, source, length, item) = (own + 1, own + 4, own + 15, own + 16);
        tables.Set(new ProgramExternal(length, ExternalKind.SequenceLength, [sequence], ProgramKind.Int32, "System.Linq.Enumerable::the length of the sequence"));
        tables.Set(new ProgramExternal(item, ExternalKind.SequenceItem, [sequence, ProgramKind.Int32], entry, "System.Linq.Enumerable::an entry of the sequence"));
        byte[] read = [0x02, 0x7B, .. BitConverter.GetBytes(source)];
        Derived(query, type, name + " over an array or a list", query.OfSource, [(source, sequence)], own + 9, [.. read, 0x6F, .. BitConverter.GetBytes(length), 0x2A],
            // ldarg.0, the source, ldarg.1, callvirt, stfld, ldc.i4.1, ret
            [0x02, .. read, 0x03, 0x6F, .. BitConverter.GetBytes(item), 0x7D, .. BitConverter.GetBytes(query.Current), 0x17, 0x2A]);

        // Where: an entry of the query in front that meets the condition.
        var (inner, condition, invoke) = (own + 5, own + 6, own + 17);
        var function = Function(entry, ProgramKind.Bool with { Type = kinds.Types.Of("System.Boolean", false) });
        tables.Set(new ProgramExternal(invoke, ExternalKind.DelegateInvoke, [entry], ProgramKind.Bool, "delegate Invoke") { Delegate = function.Delegate, Type = function.Type });
        byte[] before = [0x02, 0x7B, .. BitConverter.GetBytes(inner)];
        byte[] found = [.. before, 0x7B, .. BitConverter.GetBytes(query.Current)];
        // brtrue.s over (ldc.i4.0, ret)
        byte[] orNothing = [0x2D, 2, 0x16, 0x2A];
        Derived(query, query.Where, name + "::Where", query.OfWhere, [(inner, query.Self), (condition, function)], own + 11, [.. before, 0x6F, .. BitConverter.GetBytes(query.Length), 0x2A],
        [
            .. before, 0x03, 0x6F, .. BitConverter.GetBytes(query.Take), .. orNothing,
            0x02, 0x7B, .. BitConverter.GetBytes(condition), .. found, 0x6F, .. BitConverter.GetBytes(invoke), .. orNothing,
            0x02, .. found, 0x7D, .. BitConverter.GetBytes(query.Current), 0x17, 0x2A,
        ]);
        return query;
    }

    /// <summary>The query of <c>Select</c>: where the one in front has an entry, what the function makes of it. Its constructor is the result.</summary>
    public int Selecting(Query from, Query to)
    {
        var own = Tokens(from.Entry.Type, to.Entry.Type);
        var (inner, function, constructor, invoke) = (own + 1, own + 2, own + 5, own + 6);
        if (tables.Classes.ContainsKey(own))
        {
            return constructor;
        }

        var projection = Function(from.Entry, to.Entry);
        tables.Set(new ProgramExternal(invoke, ExternalKind.DelegateInvoke, [from.Entry], to.Entry, "delegate Invoke") { Delegate = projection.Delegate, Type = projection.Type });
        byte[] before = [0x02, 0x7B, .. BitConverter.GetBytes(inner)];
        Derived(to, own, "a query of System.Linq.Enumerable::Select", constructor, [(inner, from.Self), (function, projection)], own + 3, [.. before, 0x6F, .. BitConverter.GetBytes(from.Length), 0x2A],
        [
            .. before, 0x03, 0x6F, .. BitConverter.GetBytes(from.Take), 0x2D, 2, 0x16, 0x2A,
            0x02, 0x02, 0x7B, .. BitConverter.GetBytes(function), .. before, 0x7B, .. BitConverter.GetBytes(from.Current), 0x6F, .. BitConverter.GetBytes(invoke), 0x7D, .. BitConverter.GetBytes(to.Current), 0x17, 0x2A,
        ]);
        return constructor;
    }

    /// <summary>A class of queries with its fields, which only the constructor sets, and its two methods, the first of them under the token <paramref name="length"/>.</summary>
    private void Derived(Query query, int type, string name, int constructor, IReadOnlyList<(int Token, ProgramKind Kind)> parts, int length, byte[] positions, byte[] take)
    {
        var self = ProgramKind.Of(type);
        kinds.Types.Derives(kinds.Types.Of(type, true), [kinds.Types.Of(query.Own, true)], true);
        tables.Set(new ProgramClass(type, [type, query.Own], true, name));
        foreach (var (token, kind) in parts)
        {
            tables.Set(new ProgramField(token, type, kind, name + "::a part"));
        }

        // For each part ldarg.0, ldarg, stfld. Then ret.
        Add(constructor, type, false, [self, .. parts.Select(p => p.Kind)], null, name + "::.ctor", [.. parts.SelectMany((p, at) => (byte[])[0x02, (byte)(0x03 + at), 0x7D, .. BitConverter.GetBytes(p.Token)]), 0x2A]);
        Add(length, type, false, [self], ProgramKind.Int32, name + "::the positions", positions);
        Add(length + 1, type, false, [self, ProgramKind.Int32], ProgramKind.Bool, name + "::the entry at a position", take);
        calls.Runs(type, query.Length, length);
        calls.Runs(type, query.Take, length + 1);
    }

    /// <summary>The loop behind both ends. The model knows an array or a list with the entries so far, which nobody else has before it is complete.</summary>
    public int Gathering(Query query, ProgramKind result)
    {
        var own = query.Own + (result.Shape == ProgramShape.List ? 23 : 19);
        var (make, add, gather, locals) = (own, own + 1, own + 2, own + 3);
        tables.Set(new ProgramExternal(make, ExternalKind.SequenceNew, [], result, "System.Linq.Enumerable::the new result"));
        tables.Set(new ProgramExternal(add, ExternalKind.SequenceAdd, [result, query.Entry], null, "System.Linq.Enumerable::an entry more in the result"));
        // Lean asks for a parameter of any type (gatherOf): the theorem is about what the object answers.
        Add(gather, 0, true, [ProgramKind.Object with { Type = kinds.Types.Of(query.Own, true) }], result, "System.Linq.Enumerable::the entries of a query",
        [
            // Local variable 0 is the number of positions, 1 the position, 2 the result.
            0x02, 0x6F, .. BitConverter.GetBytes(query.Length), 0x0A, 0x28, .. BitConverter.GetBytes(make), 0x0C, 0x16, 0x0B,
            // ldloc.1, ldloc.0, bge.s behind the loop, ldarg.0, ldloc.1, callvirt, brfalse.s over (ldloc.2, the entry, call)
            0x07, 0x06, 0x2F, 27, 0x02, 0x07, 0x6F, .. BitConverter.GetBytes(query.Take), 0x2C, 12, 0x08, 0x02, 0x7B, .. BitConverter.GetBytes(query.Current), 0x28, .. BitConverter.GetBytes(add),
            // ldloc.1, ldc.i4.1, add, stloc.1, br.s to the head; behind the loop ldloc.2, ret
            0x07, 0x17, 0x58, 0x0B, 0x2B, 0xE1, 0x08, 0x2A,
        ], locals, [ProgramKind.Int32, ProgramKind.Int32, result]);
        return gather;
    }

    /// <summary>
    /// <c>ToArray</c>. An empty result is the one empty array of <c>Array.Empty</c>, which the program can have under a token of its own: dup, ldlen, conv.i4, brtrue.s over (pop, ldsfld).
    /// Which one it is, is known when the program is read (<see cref="Finish"/>).
    /// </summary>
    /// <param name="before">What the method does up to the entries.</param>
    public void EndWithArray(int token, Query query, ProgramKind array, string title, byte[] before)
    {
        void Write(int empty) => Add(token, 0, true, [query.Sequence], array, title, [.. before, 0x25, 0x8E, 0x69, 0x2D, 6, 0x26, 0x7E, .. BitConverter.GetBytes(empty), 0x2A]);
        var own = query.Own + 18;
        Write(own);
        arrays[token] = () =>
        {
            if (tables.Statics.Values.FirstOrDefault(s => s.Empty is not null && s.Type == array.Type) is { } known)
            {
                Write(known.Token);
                return;
            }

            tables.Set(new ProgramStatic(own, 0, false, 0, "System.Array::Empty") { Empty = array.Element, Type = array.Type });
        };
    }

    /// <summary>The whole program is read.</summary>
    public void Finish()
    {
        foreach (var array in arrays.Values)
        {
            array();
        }
    }

    public void Add(int token, int owner, bool isStatic, IReadOnlyList<ProgramKind> parameters, ProgramKind? returns, string title, byte[] il, int localsToken = 0, params IReadOnlyList<ProgramKind> locals)
    {
        var (body, code) = DescribedCode.Of(title, il, localsToken);
        tables.Set(new ProgramMethod(token, owner, isStatic, false, parameters, returns, localsToken, locals, body, code, title) { IsSearch = localsToken != 0, TakesQuery = true });
    }
}
