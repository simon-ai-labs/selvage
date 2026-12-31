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
    /// <summary>The bound for the instructions that the proof of a program uses.</summary>
    public int Fuel { get; init; }

    /// <summary>Why no proof can start from the rule of the class.</summary>
    public string? ClassProblem { get; init; }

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
    public static ProofPlan For(IrRule bound, CodeRule? source, byte[] image, int methodToken, IReadOnlyDictionary<string, EnumFact> enums, string? beside, IReadOnlyList<CatalogExample>? examples = null,
        Func<ProgramMethod, (IReadOnlyList<LoopPlace>? Places, string? Problem)>? places = null)
    {
        if (source is null)
        {
            return new ProofPlan(null, "", null, "the contract project does not declare the rule with [Verify] at the method, so there is no source code to generate a proof from");
        }

        var floatingPoint = bound.Target.IsScalar && bound.Target.Parameters.Append(bound.Target.Returns).Any(t => t is IrType.Single or IrType.Double);
        var values = bound.Target.IsScalar ? Witness.Values(bound, examples ?? [], image, methodToken, enums) : null;
        if (bound.Throws.Count == 0 && source.Loops.Count == 0 && bound.Target.IsScalar && source.AutoProof is { } proof && !bound.HasBigInteger && !floatingPoint && Cil(bound.Target) && CilExtractor.Extract(image, methodToken, beside).Extraction is { Decoding.Method: { } method } single
            && CilPaths.Invalid(method, bound.Target.Parameters.Select(RunDecisions.Width).ToList(), RunDecisions.Width(bound.Target.Returns)) is null)
        {
            return new ProofPlan(LeanEmitter.AutoHull(bound, ExtractedText.Section(single, bound.Target.Signature), proof.Proof, proof.Preamble, Witness.Scalar(bound, values)), proof.Strategy, null, null);
        }

        if (source.Class is { } ofClass)
        {
            var methods = AssemblyInspector.Methods(new MemoryStream(image, writable: false)).ToLookup(m => m.Signature, StringComparer.Ordinal);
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
        var named = bound.Observed.Concat(bound.Observed.SelectMany(o => o.Entries)).Concat(source.Loops.SelectMany(l => l.Observations)).SelectMany(o => o.Places).SelectMany(p => p.Fields)
            // What is joined is read by the number and the length of its parts.
            .Concat(bound.Observed.Any(o => o.Text is not null || o.Key is { IsText: true }) ? [IrText.Field, IrText.Length] : Array.Empty<IrField>()).Distinct().ToDictionary(f => f, f => new FieldName(f.DeclaringType, f.Name));
        var written = IrText.In(bound).Distinct(StringComparer.Ordinal).ToList();
        var program = ProgramExtractor.Extract(image, methodToken, named.Values,
            enums.Where(e => e.Value.File is not null).ToDictionary(e => e.Key, e => ProgramKind.Integer(e.Value.Underlying)!.Value, StringComparer.Ordinal), compares || source.Loops.Count > 0, bound.Observed.Any(o => o.AnyOrder), IrText.Number, bound.Throws.Count > 0, beside, floatingPoint: floatingPoint, written: written);
        if (program.Image is not { } read)
        {
            return new ProofPlan(null, "", program.Unsupported, null);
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

        if (compares && (bound.Throws.Count > 0 || source.Loops.Count > 0))
        {
            return new ProofPlan(null, "", null, "Spec.Throws and Spec.Invariant together with a comparison of two arrays or lists are not covered", read);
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
            return new ProofPlan(null, "", null, uncovered, read);
        }

        var classes = slots.Where(s => s.First.IsReference).GroupBy(s => s.First.Element?.Name ?? s.First.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Second.Class, StringComparer.Ordinal);
        var contract = LeanEmitter.ProgramContract(bound, name => ProgramText.Token(classes[name]), field => ProgramText.Token(program.Named[named[field]]), loops);
        return new ProofPlan(LeanEmitter.ProgramHull(bound, ProgramText.Section(program, bound.Target.Signature), contract, small ? SmallRanges.Fuel : program.Fuel, Witness.Program(bound, values, read, image, methodToken), small, loops.Count > 0, !small && !compares && read.HasCatch), small ? CasesStrategy : ProgramStrategy, null, null, read)
        {
            Fuel = small ? SmallRanges.Fuel : program.Fuel,
            Loops = found,
            References = program.ForeignEnums.Select(n => enums[n].File!).Distinct(StringComparer.Ordinal).ToList(),
        };
    }

    private static bool Cil(IrTarget target) => target.Declared.Append(target.Result).All(s => RunDecisions.IsCil(s.Number));

    private static bool Fits(IrSlot slot, ProgramKind kind) => slot.Scalar switch
    {
        IrType.Bool => kind.Shape == ProgramShape.Bool,
        IrType.Single => kind.Shape == ProgramShape.Single,
        IrType.Double => kind.Shape == ProgramShape.Double,
        IrType.BigInteger => kind.Shape == ProgramShape.BigInteger,
        null when slot.IsKeyed => kind == ProgramKind.Object,
        null => RunDecisions.Fits(slot.Element is not null, slot.IsList, kind.Shape, kind.Class) && (slot.Element is not { } element
            || (!slot.IsList && element.Number is { } entry ? RunDecisions.Fits(IrArray.Stored(entry), kind.Entries) : Fits(element, kind.Element))),
        _ => slot.Number is { } number && RunDecisions.Fits(number, kind.Shape),
    };
}
