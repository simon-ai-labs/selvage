namespace Selvage.Cli.Pipeline;

/// <summary>
/// The proof file a rule gets for the bytes of an assembly, or why it gets none. It is a pure function of the contract, the
/// assembly and the source text; the run that proves and the decision that checks use the same one.
/// </summary>
/// <param name="Hull">The proof file.</param>
/// <param name="Strategy">The strategy that generated it.</param>
/// <param name="Unsupported">What lies outside the model.</param>
/// <param name="Uncovered">What the automation does not cover.</param>
/// <param name="Program">For a rule about objects: the method with everything it reaches, also without a proof file.</param>
public sealed record ProofPlan(string? Hull, string Strategy, string? Unsupported, string? Uncovered, ProgramImage? Program = null)
{
    /// <summary>
    /// The proof file without the detour over the program without tokens, if <see cref="Hull"/> has it (ADR-68). It states the same, and every question about the rule starts from it.
    /// </summary>
    public string? Direct { get; init; }

    /// <summary>What a question about the rule starts from.</summary>
    public string? Asked => Direct ?? Hull;

    /// <summary>The proof file that carries a kept proof about the program without tokens over to the bytes of the DLL. Null if <see cref="Hull"/> has no such part.</summary>
    public string? Carried { get; init; }

    /// <summary>The bound for the instructions that the proof of a program uses.</summary>
    public int Fuel { get; init; }

    /// <summary>
    /// Why the assembly cannot be read, null if nothing was found. Some damage in the metadata shows only to the checks of the whole DLL. That is an error and no method outside the model, which
    /// <c>selvage.config</c> can turn into a warning.
    /// </summary>
    public string? Unreadable { get; init; }

    /// <summary>Why no proof can start from the rule of the class.</summary>
    public string? ClassProblem { get; init; }

    /// <summary>The number the proof file of a program has for the method (<see cref="TokenLabels"/>).</summary>
    public int Entry { get; init; }

    /// <summary>Whether the program proof executes all admitted inputs, including finite transition and Boolean domains.</summary>
    public bool EnumeratesInputs { get; init; }

    /// <summary>Preconditions of the methods a run can enter, in token order (ADR-46).</summary>
    public IReadOnlyList<(int Token, IrRule Rule)> Calls { get; init; } = [];

    /// <summary>For a rule about a program whether it holds although other threads write (ADR-47). Null in the model of a single method, which has no memory.</summary>
    public ThreadReads? Threads { get; init; }

    /// <summary>Where the loops with clauses are.</summary>
    public IReadOnlyList<LoopPlace>? Loops { get; init; }

    /// <summary>The files next to the DLL whose enums the proof relies on.</summary>
    public IReadOnlyList<string> References { get; init; } = [];

    /// <summary>The proof about a method and everything it can reach (ADR-05).</summary>
    public const string ProgramStrategy = "program";

    /// <summary>The proof that runs the program for every input the types and the precondition leave.</summary>
    public const string CasesStrategy = "small-range";

    /// <summary>
    /// A static method whose inputs are few enough to go through one by one, and whose body needs no other method, is proven in the
    /// model of a single method (ADR-04). Everything else is a program.
    /// </summary>
    /// <param name="beside">The directory of the DLL. The libraries in it must have the types and members the method names.</param>
    public static ProofPlan For(IrRule bound, CodeRule? source, AssemblyImage image, int methodToken, IReadOnlyDictionary<string, EnumFact> enums, string? beside, IReadOnlyList<CatalogExample>? examples = null,
        Func<ProgramMethod, (IReadOnlyList<LoopPlace>? Places, string? Problem)>? places = null)
    {
        ProofPlan plan;
        try
        {
            plan = Make(bound, source, image, methodToken, enums, beside, examples, places);
        }
        catch (BadImageFormatException) when (CilExtractor.Extract(image, methodToken).Reason is not null)
        {
            plan = new ProofPlan(null, "", null, null);
        }

        // Without a proof file something else may have been said before the damage was found. A proof file exists only after these checks.
        return plan.Hull is null ? plan with { Unreadable = CilExtractor.Extract(image, methodToken).Reason } : plan;
    }

    private static ProofPlan Make(IrRule bound, CodeRule? source, AssemblyImage image, int methodToken, IReadOnlyDictionary<string, EnumFact> enums, string? beside, IReadOnlyList<CatalogExample>? examples,
        Func<ProgramMethod, (IReadOnlyList<LoopPlace>? Places, string? Problem)>? places)
    {
        if (source is null)
        {
            return new ProofPlan(null, "", null, "the contract project does not declare the rule with [Verify] at the method, so there is no source code to generate a proof from");
        }

        var floatingPoint = bound.Target.IsScalar && bound.Target.Parameters.Append(bound.Target.Returns).Any(t => t is IrType.Single or IrType.Double);
        var values = bound.Target.IsScalar ? Witness.Values(bound, examples ?? [], image, methodToken, enums) : null;
        if (bound.Throws.Count == 0 && source.Loops.Count == 0 && bound.Target.IsScalar && source.AutoProof is { } proof && !bound.HasExact && !floatingPoint && Cil(bound.Target) && CilExtractor.Extract(image, methodToken, beside).Extraction is { Decoding.Method: { } method } single
            && CilPaths.Invalid(method, bound.Target.Parameters.Select(RunDecisions.Width).ToList(), RunDecisions.Width(bound.Target.Returns)) is null)
        {
            return new ProofPlan(LeanEmitter.AutoHull(bound, ExtractedText.Section(single, bound.Target.Signature), proof.Proof, proof.Preamble, Witness.Scalar(bound, values)), proof.Strategy, null, null);
        }

        if (source.Class is { } ofClass)
        {
            var methods = AssemblyInspector.Methods(image).ToLookup(m => m.Signature, StringComparer.Ordinal);
            if (ofClass.Keepers.FirstOrDefault(k => methods[k.Signature].Take(2).Count() != 1) is { } absent)
            {
                return new ProofPlan(null, "", null, null) { ClassProblem = $"the DLL has no single method '{absent.Signature}', which has to keep it." };
            }

            if (ClassWrites.Problem(image, ofClass.Fields, ofClass.Keepers.ToDictionary(k => Convert.ToInt32(methods[k.Signature].Single().Token, 16), k => k.Throws)) is { } foreign)
            {
                return new ProofPlan(null, "", null, null) { ClassProblem = foreign };
            }
        }

        if (AssemblyInspector.StorageMismatch(image, bound.Storage) is { } mismatch)
        {
            return new ProofPlan(null, "", mismatch, null);
        }

        var compares = bound.Observed.Any(o => o.Kind == IrObservationKind.Items);
        var named = bound.Observed.Concat(source.Loops.SelectMany(l => l.Observations)).SelectMany(o => o.Entries.Append(o)).SelectMany(o => o.Fields)
            // What is joined is read by the number and the length of its parts.
            .Concat(bound.Observed.Any(o => o.Text is not null || o.Key is { IsText: true }) ? [IrText.Field, IrText.Length] : Array.Empty<IrField>()).Distinct().ToDictionary(f => f, f => new FieldName(f.DeclaringType, f.Name));
        var written = IrText.In(bound).Distinct(StringComparer.Ordinal).ToList();
        ProgramExtraction Extract() => ProgramExtractor.Extract(image, methodToken, named.Values,
            enums.Where(e => e.Value.File is not null).ToDictionary(e => e.Key, e => ProgramKind.Integer(e.Value.Underlying)!.Value, StringComparer.Ordinal), compares || source.Loops.Count > 0, bound.Observed.Any(o => o.AnyOrder), IrText.Number, bound.Throws.Count > 0, beside, floatingPoint: floatingPoint, written: written);
        var program = Extract();
        if (program.Image is not { } read)
        {
            return new ProofPlan(null, "", program.Unsupported, null);
        }

        var calls = Callees(image, read, source);
        var originalFields = named.Count;
        foreach (var (_, rule) in calls)
        {
            if (AssemblyInspector.StorageMismatch(image, rule.Storage) is { } problem)
            {
                return new ProofPlan(null, "", problem, null);
            }

            var observed = rule.Observed;
            foreach (var field in observed.Concat(observed.SelectMany(o => o.Entries)).SelectMany(o => o.Fields)
                .Concat(observed.Any(o => o.Text is not null || o.Key is { IsText: true }) ? [IrText.Field, IrText.Length] : Array.Empty<IrField>()))
            {
                named.TryAdd(field, new FieldName(field.DeclaringType, field.Name));
            }
        }

        var ownTexts = written.Count;
        written = written.Concat(calls.SelectMany(c => IrText.In(c.Rule))).Distinct(StringComparer.Ordinal).ToList();
        if (named.Count != originalFields || written.Count != ownTexts)
        {
            program = Extract();
            if (program.Image is not { } expanded)
            {
                return new ProofPlan(null, "", program.Unsupported, null);
            }

            read = expanded;
        }

        if (IrText.Collide(written.Concat(read.Texts.Values), IrText.Number))
        {
            return new ProofPlan(null, "", "two strings of the rule and the code have the same number in the model; it cannot tell them apart", null);
        }

        read = read with { RuleTexts = written.ToDictionary(IrText.Number) };
        program = program with { Image = read };

        // The contract holds the numbers the compiler saw. The DLL that declares the enum must give its names the same ones.
        if (program.ForeignEnums.FirstOrDefault(n => source.Trace?.EnumMembers(n) is not { } seen || !seen.OrderBy(m => m.Key, StringComparer.Ordinal)
            .SequenceEqual(enums[n].Names.Zip(enums[n].Values, KeyValuePair.Create).OrderBy(m => m.Key, StringComparer.Ordinal))) is { } changed)
        {
            return new ProofPlan(null, "", $"the enum {changed} in {enums[changed].File} has other members or values than the one the contract was compiled with", null);
        }

        // The rule names classes, the program their tokens. Which is which follows from the signature of the method itself.
        var entry = read.Methods[0];
        var slots = bound.Target.Arguments.Zip(entry.Parameters).ToList();
        if (entry.Returns is { } returns)
        {
            slots.Add((bound.Target.Result, returns));
        }

        if (entry.Parameters.Count != bound.Target.Arguments.Count || bound.Target.Result.IsVoid != (entry.Returns is null) || slots.Exists(s => !Fits(s.First, s.Second)))
        {
            return new ProofPlan(null, "", "the DLL declares other parameter or return types than the contract", null);
        }

        if (source.Loops.Count > 0 && bound.Observed.Any(o => o.Kind == IrObservationKind.Items && (o.AnyOrder || !o.Place.Equals(o.Other))))
        {
            return new ProofPlan(null, "", null, "Spec.Invariant together with a comparison of two arrays or lists is not covered", read);
        }

        if (compares && source.Loops.Count == 0 && bound.Throws.Count > 0)
        {
            return new ProofPlan(null, "", null, "Spec.Throws together with a condition for the entries of an array or a list, or a comparison of two, is not covered without Spec.Invariant", read);
        }

        var loops = new List<(IrLoop, int, IReadOnlyList<int>)>();
        IReadOnlyList<LoopPlace>? found = null;
        if (source.Loops.Count > 0 && program.Uncovered is null)
        {
            (found, var problem) = places?.Invoke(entry) ?? (null, "it is not known where the loops of the method are in the DLL");
            if (found is null || found.Count != source.Loops.Count || found.Zip(source.Loops).Any(l => l.First.Slots.Count != l.Second.Locals.Count))
            {
                return new ProofPlan(null, "", null, problem ?? "the loops recorded are not those of the source text", read);
            }

            loops.AddRange(found.Zip(source.Loops, (at, loop) => (loop, at.Head, (IReadOnlyList<int>)at.Slots)));
        }

        var small = bound.Throws.Count == 0 && source.Loops.Count == 0 && SmallRanges.Apply(bound, read, program.Uncovered is null);
        if (!small && program.Uncovered is { } uncovered)
        {
            return new ProofPlan(null, "", null, uncovered, read) { Calls = calls };
        }

        var classes = slots.Where(s => s.First.IsReference).GroupBy(s => s.First.Element?.Name ?? s.First.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Second.Class, StringComparer.Ordinal);
        var labels = new TokenLabels(read);

        // The contract and those of the methods it calls, with the numbers of one of the two programs in the file.
        string Contracts(Func<int, string> number)
        {
            var text = new StringBuilder(LeanEmitter.ProgramContract(bound, name => number(classes[name]), field => number(program.Named[named[field]]), loops));
            var entries = new List<string>();
            foreach (var (token, rule) in calls)
            {
                var name = "Entry" + entries.Count.ToString(CultureInfo.InvariantCulture);
                var target = read.Methods.Single(m => m.Token == token);
                var types = rule.Target.Arguments.Zip(target.Parameters)
                    .Append((rule.Target.Result, target.Returns.GetValueOrDefault()))
                    .Where(s => s.Item1.IsReference).GroupBy(s => s.Item1.Element?.Name ?? s.Item1.Name, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().Item2.Class, StringComparer.Ordinal);
                text.Append("\nnamespace ").Append(name).Append('\n')
                    .Append(LeanEmitter.ProgramContract(rule, type => number(types[type]), field => number(program.Named[named[field]]), inputs: false))
                    .Append("end ").Append(name).Append('\n');
                entries.Add($"({number(token)}, {name}.contract)");
            }

            return (entries.Count == 0 ? text : text.Append("\ndef calls : Selvage.Program.Calls := [").Append(string.Join(", ", entries)).Append("]\n")).ToString();
        }

        // The program evaluator follows nested calls. It still enumerates every Boolean assignment
        // or state/action pair when the signature supplies that finite domain.
        var strategy = small ? CasesStrategy : ProgramStrategy;
        if (small && calls.Count > 0 && source.AutoProof is { } finite)
        {
            strategy = finite.Strategy;
        }

        var threads = ThreadReads.Of(read);
        var portable = PortableProgram.Of(read) is { } moved ? new PortablePart(ProgramText.Section(moved), Contracts(moved.Text), moved.Exchanges(labels)) : null;
        var (section, contract, satisfiable) = (ProgramText.Section(program, bound.Target.Signature, labels), Contracts(labels.Text), Witness.Program(bound, values, read, image, methodToken, labels));
        string Hull(PortablePart? without, bool carried = false) => LeanEmitter.ProgramHull(bound, section, contract, small ? SmallRanges.Fuel : program.Fuel, satisfiable, small, loops.Count > 0,
            !small && !compares && read.HasCatch, calls.Count > 0, threads.Order?.Select(labels.Of).ToList(), without, carried);
        return new ProofPlan(Hull(portable), strategy, null, null, read)
        {
            Direct = portable is null ? null : Hull(null),
            Carried = portable is null ? null : Hull(portable, carried: true),
            EnumeratesInputs = small,
            Fuel = small ? SmallRanges.Fuel : program.Fuel,
            Entry = labels.Of(read.Entry),
            Calls = calls,
            Threads = threads,
            Loops = found,
            References = program.ForeignEnums.Select(n => enums[n].File!).Distinct(StringComparer.Ordinal).ToList(),
        };
    }

    private static List<(int Token, IrRule Rule)> Callees(AssemblyImage image, ProgramImage program, CodeRule source)
    {
        if (source.Preconditions.Count == 0)
        {
            return [];
        }

        // Include recursive entry only if a call, dispatch or delegate can enter it again.
        var tokens = program.Methods.Select(m => m.Token).ToHashSet();
        if (!program.Methods.SelectMany(m => m.Code.Instructions).Any(i =>
                i.Op is ProgramOp.Call or ProgramOp.Callvirt or ProgramOp.Newobj or ProgramOp.Ldftn && i.Operand == program.Entry)
            && !program.Overrides.Any(o => o.Target == program.Entry) && !program.Statics.Any(s => s.Method == program.Entry))
        {
            tokens.Remove(program.Entry);
        }

        if (tokens.Count == 0)
        {
            return [];
        }

        var preconditions = source.Preconditions.Where(r => r.Target.Assembly == source.Assembly)
            .ToLookup(r => (r.Target.Signature, r.Target.IsInstance));
        var result = new List<(int Token, IrRule Rule)>();
        foreach (var method in AssemblyInspector.Methods(image))
        {
            var token = int.Parse(method.Token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (tokens.Contains(token))
            {
                foreach (var rule in preconditions[(method.Signature, !method.IsStatic)].OrderBy(r => r.Id, StringComparer.Ordinal))
                {
                    result.Add((token, rule.Entry()));
                }
            }
        }

        return result.OrderBy(c => c.Token).ToList();
    }

    private static bool Cil(IrTarget target) => target.Declared.Append(target.Result).All(s => RunDecisions.IsCil(s.Number));

    private static bool Fits(IrSlot slot, ProgramKind kind) => slot.Scalar switch
    {
        IrType.Bool => kind.Shape == ProgramShape.Bool,
        IrType.Single => kind.Shape == ProgramShape.Single,
        IrType.Double => kind.Shape == ProgramShape.Double,
        IrType.BigInteger => kind.Shape == ProgramShape.BigInteger,
        null when slot.IsKeyed => kind == ProgramKind.Object,
        IrType.Decimal => kind.Shape == ProgramShape.Decimal,
        null => RunDecisions.Fits(slot.Element is not null, slot.IsList, kind.Shape, kind.Class) && (slot.Element is not { } element
            || (!slot.IsList && element.Number is { } entry ? RunDecisions.Fits(IrArray.Stored(entry), kind.Entries) : Fits(element, kind.Element))),
        _ => slot.Number is { } number && RunDecisions.Fits(number, kind.Shape),
    };
}
