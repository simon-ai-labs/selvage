namespace Selvage.Cli.Pipeline;

/// <summary>A rule whose proof file was generated, with everything a further question to the prover is written from.</summary>
/// <param name="Image">The DLL the proof file was generated from.</param>
/// <param name="Token">The method in <paramref name="Image"/>.</param>
/// <param name="Directory">The directory of the rule. A question lies in it only while it is asked.</param>
internal sealed record PlannedRule(IrRule Bound, CodeRule Source, ProofPlan Plan, AssemblyImage Image, int Token, string Directory)
{
    public required string AssemblyPath { get; init; }
    public required string Beside { get; init; }
    public required IReadOnlyDictionary<string, EnumFact> Enums { get; init; }
}

/// <summary>
/// Questions to the prover besides the proof itself: which part of an open rule is open, and which branches of a proven one are never reached.
/// No answer changes whether the rule is proven.
/// </summary>
internal sealed class OpenQuestions(RunContext run, PlannedRule planned)
{
    /// <summary>How often the prover is asked at most to find the paths on which a rule is open.</summary>
    private const int PathQuestions = 32;

    private readonly IrRule _bound = planned.Bound;
    private readonly string _path = Path.Combine(planned.Directory, JobFile.Part);
    private int _questions = PathQuestions;

    /// <summary>With an overflow among its named exceptions a proof does not say that the method never overflows.</summary>
    public static bool Explains(IrRule bound) => !bound.Throws.Any(t => t.Exception == "System.OverflowException");

    public static List<Hint>? HintsOf(ProgramImage program, IReadOnlyCollection<int> unreached, AssemblyImage image, string assembly, IrRule bound)
        => Hints.Of(program.Methods.First(m => m.Token == program.Entry), unreached, Hints.Places(image, assembly, program.Entry), bound.Requires is not null) is { Count: > 0 } hints ? hints : null;

    /// <summary>Asks the prover which branches of a proven method no admitted input takes. Only a finished proof of that is reported.</summary>
    public async Task<List<int>> UnreachedAsync(IReadOnlyList<IReadOnlyList<string>> admitted, CancellationToken ct)
    {
        var (plan, program, rule) = (planned.Plan, planned.Plan.Program!, _bound.Id);
        var method = program.Methods.First(m => m.Token == program.Entry);
        var places = Hints.Places(planned.Image, planned.AssemblyPath, program.Entry);
        // That something is never reached would need the invariant of the loop as well.
        var blocks = plan.Loops is not null ? [] : Hints.Branches(method).Where(b => places(b) is not null).ToList();
        List<int> unreached = [];
        if (blocks.Count > 0)
        {
            var path = Path.Combine(planned.Directory, JobFile.Hints);
            try
            {
                await File.WriteAllTextAsync(path, Hints.Questions(plan.Hull!, rule, program.Entry, blocks, plan.Fuel, plan.Strategy == ProofPlan.CasesStrategy, Hints.Inputs(program, admitted)), ct).ConfigureAwait(false);
                var shown = await run.Runner.ProvenAsync(run.Options.ProofRoot, path, blocks.Select(b => (Hints.Theorem(rule, b), Hints.Statement(rule, program.Entry, b))).ToList(), run.Inputs.Lock.AllowedAxioms, ct).ConfigureAwait(false);
                unreached = blocks.Where((_, i) => shown[i]).ToList();
            }
            finally
            {
                File.Delete(path);
            }
        }

        return unreached;
    }

    /// <summary>
    /// Asks the prover about the parts of an open rule one by one: whether the method returns at all, and every postcondition; and for
    /// each open part, decision after decision, on which path. The answers only name what is open; the rule stays unproven whatever they are.
    /// </summary>
    public async Task<OpenParts> OpenPartsAsync(CancellationToken ct)
    {
        var source = planned.Source;
        try
        {
            if (!await ShownAsync(Only(IrExpr.Bool(true)), ct).ConfigureAwait(false))
            {
                // Without a return no postcondition could be shown either.
                return new OpenParts(true, [])
                {
                    Exceptions = _bound.Throws.Count > 0,
                    Loops = planned.Plan.Loops is not null,
                    Undescribed = _bound.Throws.Count > 0 && planned.Plan.Program is { Undescribed: { Count: > 0 } calls } ? [.. calls] : null,
                    Path = await PathOfAsync(IrExpr.Bool(true), ct).ConfigureAwait(false),
                };
            }

            var open = new List<OpenClause>();
            foreach (var (condition, place) in source.Postconditions)
            {
                if (source.Postconditions.Count == 1 || !await ShownAsync(Only(condition), ct).ConfigureAwait(false))
                {
                    open.Add(new OpenClause(new SourcePlace(place.File, place.Line, place.Column, place.Text), await PathOfAsync(condition, ct).ConfigureAwait(false)));
                }
            }

            return new OpenParts(false, open);
        }
        finally
        {
            File.Delete(_path);
        }
    }

    private IrRule Only(IrExpr ensures) => new(_bound.Id, _bound.Target, _bound.Requires, ensures, _bound.Observations, _bound.Throws);

    private async Task<bool> ShownAsync(IrRule part, CancellationToken ct)
    {
        var loops = planned.Plan.Loops;
        if (ProofPlan.For(part, planned.Source, planned.Image, planned.Token, planned.Enums, planned.Beside, places: _ => (loops, null)).Hull is not { } hull)
        {
            return false;
        }

        await File.WriteAllTextAsync(_path, hull, ct).ConfigureAwait(false);
        return (await run.Runner.CheckAsync(run.Options.ProofRoot, _path, LeanEmitter.HullTheorem(_bound.Id), ct).ConfigureAwait(false)).Value is { Report.Verified: true };
    }

    /// <summary>Every path named was asked about as it is named, so the message never claims more than the prover refused.</summary>
    private async Task<OpenPath?> PathOfAsync(IrExpr ensures, CancellationToken ct)
    {
        var at = planned.Source.Trace?.Paths(_bound);
        for (var next = at; next is not null;)
        {
            at = next;
            next = null;
            foreach (var branch in at.Branches())
            {
                if (_questions-- <= 0)
                {
                    break;
                }

                if (!await ShownAsync(branch.Restrict(_bound, ensures), ct).ConfigureAwait(false))
                {
                    next = branch;
                    break;
                }
            }
        }

        return at is not { Steps.Count: > 0 } ? null
            : new OpenPath(at.Steps.Select(s => new OpenStep(new SourcePlace(s.Place.File, s.Place.Line, s.Place.Column, s.Place.Text), s.Outcome)).ToList(), at.End?.Line);
    }
}
