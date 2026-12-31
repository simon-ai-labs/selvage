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
        var after = ProgramRegions.Runs(method.Code);
        var before = after.SelectMany(a => a.Value.Select(t => (From: a.Key, To: t))).ToLookup(e => e.To, e => e.From);
        var returning = Closure(method.Code.Instructions.Where(i => i is { Op: ProgramOp.Core, Core: CilOp.Ret }).Select(i => i.Offset), o => before[o]);
        return after.Where(a => a.Value.Count > 1).SelectMany(a => a.Value).Distinct().Where(returning.Contains).Order().Take(MaxQuestions).ToList();
    }

    /// <summary>Of the blocks that are never reached, those that a reached instruction leads to. The others follow from them.</summary>
    public static IReadOnlyList<int> Outermost(ProgramMethod method, IReadOnlyCollection<int> unreached)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(unreached);
        var after = ProgramRegions.Runs(method.Code);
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
    /// The inputs that the model can run for a hint: those of a method that takes only numbers and truth values, whatever it returns. A reference, also <c>this</c> or a
    /// <c>Nullable</c>, is written as a place among the objects, which <c>sel_never</c> does not read; it would stop at the first such input.
    /// It also starts every run with null in every static field. Only the compiler's cache of a delegate can hold that. With a field that always holds an object, such a run is
    /// none of the program, may take a branch that no input takes, and would hide the hint.
    /// </summary>
    /// <param name="program">The method of the rule with everything it calls.</param>
    /// <param name="admitted">The arguments of the inputs that the precondition admits, as the search writes them.</param>
    public static IReadOnlyList<IReadOnlyList<string>> Inputs(ProgramImage program, IReadOnlyList<IReadOnlyList<string>> admitted)
    {
        ArgumentNullException.ThrowIfNull(program);
        var entry = program.Methods.First(m => m.Token == program.Entry);
        return entry.Parameters.All(k => k.IsInteger || k == ProgramKind.Bool) && program.Statics.All(s => s.Method != 0) ? admitted : [];
    }

    /// <summary>
    /// The proof file of the rule with one question per block in place of the required theorem. A block that the model reaches with one of the
    /// inputs is not asked about (<c>sel_never</c>): the answer is known, and the prover would search for it in vain. The questions keep the limit of Lean, 200000 heartbeats
    /// each, and not the higher one of the proof: a question given up costs a hint and nothing else.
    /// </summary>
    /// <param name="inputs">Admitted inputs that the model can run (<see cref="Inputs"/>).</param>
    public static string Questions(string hull, string rule, int method, IReadOnlyList<int> offsets, int fuel, bool cases, IReadOnlyList<IReadOnlyList<string>> inputs)
    {
        ArgumentNullException.ThrowIfNull(hull);
        ArgumentNullException.ThrowIfNull(offsets);
        ArgumentNullException.ThrowIfNull(inputs);
        var sb = new StringBuilder(Frontend.Emit.LeanEmitter.BeforeTheorem(hull));
        // Taken evenly: the inputs with the constants of the code are the last ones.
        var tried = inputs.Count <= MaxInputs ? inputs : Enumerable.Range(0, MaxInputs).Select(i => inputs[(int)((long)i * inputs.Count / MaxInputs)]);
        sb.Append(CultureInfo.InvariantCulture, $"sel_never {method} {fuel} \"{string.Join(';', tried.Select(i => string.Join(' ', i)))}\"{(cases ? " cases" : "")} [{string.Join(", ", offsets)}]\n");
        sb.Append("end ").Append(Space(rule)).Append("\n\n");
        foreach (var offset in offsets)
        {
            sb.Append(LeanRunner.Asking(Theorem(rule, offset), Statement(rule, method, offset)));
        }

        return sb.ToString();
    }

    private static string Space(string rule) => Frontend.Emit.LeanEmitter.GeneratedNamespace + "." + rule;
    public static string Theorem(string rule, int offset) => string.Create(CultureInfo.InvariantCulture, $"{Space(rule)}.unreached{offset}");

    /// <summary>As Lean prints it where the namespace <c>Selvage</c> is open.</summary>
    public static string Statement(string rule, int method, int offset)
        => string.Create(CultureInfo.InvariantCulture, $"Program.NeverReached {Space(rule)}.contract {Space(rule)}.Extracted.body {method} {offset}");

    /// <summary>The message about a field that is read twice (ADR-47), if the place is known. The field stands without the namespace of its type.</summary>
    public static Hint? Of(SecondRead second, Func<int, Block?> places)
    {
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(places);
        return places(second.Offset) is { } at
            ? new Hint(Codes.ReadTwice, at.Place, $"The method may read {FieldName(second.Field)} here a second time. The rule holds only if no other thread changes the field between the two reads (A14); with one read into a local variable it would not need that.") : null;
    }

    /// <summary>The name in the source text: that of a property for the field behind it.</summary>
    private static string FieldName(string field)
    {
        var name = field[(field.LastIndexOf(':') + 1)..];
        return name.StartsWith('<') && name.IndexOf('>', StringComparison.Ordinal) is > 1 and var end ? name[1..end] : name;
    }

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
