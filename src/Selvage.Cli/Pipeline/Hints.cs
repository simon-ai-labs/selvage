namespace Selvage.Cli.Pipeline;

/// <summary>
/// What a finished proof says about the code besides the rule: branches no admitted input takes, and checked operations that never
/// overflow. Information only; status, exit code and release do not depend on it, and that nothing is said means nothing.
/// </summary>
public static class Hints
{
    /// <summary>More places than this are not asked about.</summary>
    private const int MaxQuestions = 32;

    /// <param name="Offset">Where the block starts in the IL of the method.</param>
    /// <param name="Whole">Whether a statement starts there; otherwise the place is that of the statement the block belongs to.</param>
    public sealed record Block(int Offset, SourcePlace Place, bool Whole);

    /// <summary>
    /// The starts of the branches of the method that lead to a return. That a branch which ends in a throw is not reached is part of every proof
    /// already: the method returns for every admitted input.
    /// </summary>
    public static IReadOnlyList<int> Branches(ProgramMethod method)
    {
        ArgumentNullException.ThrowIfNull(method);
        var after = method.Code.Instructions.ToDictionary(i => i.Offset, Successors);
        var before = after.SelectMany(a => a.Value.Select(t => (From: a.Key, To: t))).ToLookup(e => e.To, e => e.From);
        var returning = Closure(method.Code.Instructions.Where(i => i is { Op: ProgramOp.Core, Core: CilOp.Ret }).Select(i => i.Offset), o => before[o]);
        return after.Where(a => a.Value.Count > 1).SelectMany(a => a.Value).Distinct().Where(returning.Contains).Order().Take(MaxQuestions).ToList();
    }

    /// <summary>Of the blocks that are never reached, those that a reached instruction leads to. The others follow from them.</summary>
    public static IReadOnlyList<int> Outermost(ProgramMethod method, IReadOnlyCollection<int> unreached)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(unreached);
        var after = method.Code.Instructions.ToDictionary(i => i.Offset, Successors);
        var reached = Closure([0], o => after[o].Where(t => !unreached.Contains(t)));
        return unreached.Where(u => reached.Any(r => after[r].Contains(u))).Order().ToList();
    }

    private static HashSet<int> Closure(IEnumerable<int> start, Func<int, IEnumerable<int>> next)
    {
        var seen = new HashSet<int>();
        var work = new Stack<int>(start);
        while (work.TryPop(out var at))
        {
            if (seen.Add(at))
            {
                foreach (var n in next(at))
                {
                    work.Push(n);
                }
            }
        }

        return seen;
    }

    internal static List<int> Successors(ProgramInstruction i) => i switch
    {
        { Op: ProgramOp.Throw } or { Op: ProgramOp.Core, Core: CilOp.Ret } => [],
        { Op: ProgramOp.Core, Core: CilOp.Br } => [(int)i.Operand],
        { Op: ProgramOp.Switch } => i.Targets.Append(i.Next).Distinct().ToList(),
        { Op: ProgramOp.Core, Core: CilOp.Brfalse or CilOp.Brtrue or CilOp.Beq or CilOp.Bne or CilOp.Bge or CilOp.Bgt or CilOp.Ble or CilOp.Blt }
            or { Op: ProgramOp.BgeUn or ProgramOp.BgtUn or ProgramOp.BleUn or ProgramOp.BltUn } => new[] { (int)i.Operand, i.Next }.Distinct().ToList(),
        _ => [i.Next],
    };

    /// <summary>The operations of the method that throw on overflow.</summary>
    public static IReadOnlyList<int> Checked(ProgramMethod method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return method.Code.Instructions.Where(i => i is { Op: ProgramOp.ConvOvf or ProgramOp.NumOvf } or { Op: ProgramOp.Core, Core: CilOp.AddOvf or CilOp.SubOvf or CilOp.MulOvf }).Select(i => i.Offset).ToList();
    }

    /// <summary>The statements of the method as the PDB of the DLL records them, or none without a PDB that belongs to it.</summary>
    public static Func<int, Block?> Places(string dll, int token)
    {
        var points = new List<SequencePoint>();
        var files = new Dictionary<DocumentHandle, string>();
        // Whether the PDB belongs to the sources is judged elsewhere (SEL4027). Without places there is nothing to say here.
        if (!Symbols(dll, pdb =>
            {
                points.AddRange(pdb.GetMethodDebugInformation((MethodDefinitionHandle)MetadataTokens.EntityHandle(token)).GetSequencePoints());
                foreach (var document in points.Select(p => p.Document).Distinct())
                {
                    files[document] = pdb.GetString(pdb.GetDocument(document).Name);
                }
            }))
        {
            points.Clear();
        }

        return offset => points.LastOrDefault(p => p.Offset <= offset) is { IsHidden: false, Document.IsNil: false } at
            ? new Block(offset, new SourcePlace(files[at.Document], at.StartLine, at.StartColumn, ""), at.Offset == offset) : null;
    }

    /// <summary>Reads the PDB of the DLL. False if there is none that belongs to it or it cannot be read.</summary>
    internal static bool Symbols(string dll, Action<MetadataReader> read)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(File.ReadAllBytes(dll), writable: false));
            if (!pe.TryOpenAssociatedPortablePdb(dll, p => File.Exists(p) ? new MemoryStream(File.ReadAllBytes(p), writable: false) : null, out var provider, out _))
            {
                return false;
            }

            using (provider)
            {
                read(provider!.GetMetadataReader());
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>More inputs than this are not run in the model.</summary>
    private const int MaxInputs = 256;

    /// <summary>
    /// The proof file of the rule with one question per block in place of the required theorem. A block that the model reaches with one of the
    /// inputs is not asked about (<c>sel_never</c>): the answer is known, and the prover would search for it in vain.
    /// </summary>
    /// <param name="inputs">Admitted inputs of a rule about values; none for a rule about objects.</param>
    public static string Questions(string hull, string rule, int method, IReadOnlyList<int> offsets, int fuel, bool cases, IReadOnlyList<IReadOnlyList<string>> inputs)
    {
        ArgumentNullException.ThrowIfNull(hull);
        ArgumentNullException.ThrowIfNull(offsets);
        ArgumentNullException.ThrowIfNull(inputs);
        var sb = new StringBuilder(hull[..hull.IndexOf("theorem required ", StringComparison.Ordinal)]);
        // Taken evenly: the inputs with the constants of the code are the last ones.
        var tried = inputs.Count <= MaxInputs ? inputs : Enumerable.Range(0, MaxInputs).Select(i => inputs[(int)((long)i * inputs.Count / MaxInputs)]);
        sb.Append(CultureInfo.InvariantCulture, $"sel_never {method} {fuel} \"{string.Join(';', tried.Select(i => string.Join(' ', i)))}\"{(cases ? " cases" : "")} [{string.Join(", ", offsets)}]\n");
        sb.Append("end ").Append(Space(rule)).Append("\n\n");
        foreach (var offset in offsets)
        {
            sb.Append(CultureInfo.InvariantCulture, $"#check ({Theorem(rule, offset)} : {Statement(rule, method, offset)})\n#print axioms {Theorem(rule, offset)}\n");
        }

        return sb.ToString();
    }

    private static string Space(string rule) => Frontend.Emit.LeanEmitter.GeneratedNamespace + "." + rule;
    public static string Theorem(string rule, int offset) => string.Create(CultureInfo.InvariantCulture, $"{Space(rule)}.unreached{offset}");

    /// <summary>As Lean prints it where the namespace <c>Selvage</c> is open.</summary>
    public static string Statement(string rule, int method, int offset)
        => string.Create(CultureInfo.InvariantCulture, $"Program.NeverReached {Space(rule)}.contract {Space(rule)}.Extracted.body {method} {offset}");

    /// <summary>The messages, one per place, and one for all checked operations of the method.</summary>
    public static List<Hint> Of(ProgramMethod method, IReadOnlyCollection<int> unreached, Func<int, Block?> places, bool restricted)
    {
        var under = restricted ? "under Spec.Requires" : "for any input";
        var hints = Outermost(method, unreached).Select(places).OfType<Block>().DistinctBy(b => (b.Place.File, b.Place.Line, b.Place.Column))
            .Select(b => new Hint(Codes.NeverReached, b.Place, (b.Whole ? "This statement is never reached " : "One branch of this statement is never taken ") + under + ".")).ToList();
        var operations = Checked(method).Select(places).OfType<Block>().Select(b => b.Place).DistinctBy(p => (p.File, p.Line)).ToList();
        if (operations.Count > 0)
        {
            var lines = operations.Count == 1 ? "" : " Lines: " + string.Join(", ", operations.Select(p => p.Line.ToString(CultureInfo.InvariantCulture))) + ".";
            hints.Add(new Hint(Codes.NeverOverflows, operations[0], $"The checked arithmetic of the method never overflows {under}; the proof includes that." + lines));
        }

        return hints;
    }
}
