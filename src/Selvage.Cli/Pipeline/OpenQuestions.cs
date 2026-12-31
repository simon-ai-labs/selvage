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

    /// <param name="second">The first second read of a field (ADR-47).</param>
    public static List<Hint>? HintsOf(ProgramImage program, SecondRead? second, IReadOnlyCollection<int> unreached, AssemblyImage image, string assembly, IrRule bound)
    {
        var hints = Explains(bound) ? Hints.Of(program.Methods.First(m => m.Token == program.Entry), unreached, Hints.Places(image, assembly, program.Entry), bound.Requires is not null) : [];
        if (second is not null && Hints.Of(second, Hints.Places(image, assembly, second.Method)) is { } read)
        {
            hints.Add(read);
        }

        return hints.Count > 0 ? hints : null;
    }

    /// <summary>The branches of the method to ask about: those with a line in the source.</summary>
    public List<int> Branches()
    {
        var program = planned.Plan.Program!;
        // That something is never reached would need the invariant of the loop as well.
        if (planned.Plan.Loops is not null)
        {
            return [];
        }

        var places = Hints.Places(planned.Image, planned.AssemblyPath, program.Entry);
        return [.. Hints.Branches(program.Methods.First(m => m.Token == program.Entry)).Where(b => places(b) is not null)];
    }

    /// <summary>Asks the prover which branches of a proven method no admitted input takes. Only a finished proof of that is reported.</summary>
    /// <param name="budget">The time for it. A process that reaches it shows nothing.</param>
    public async Task<List<int>> UnreachedAsync(IrRule bound, IReadOnlyList<ObjectProber.Input> admitted, LeanBudget budget, CancellationToken ct)
    {
        var (plan, program, rule) = (planned.Plan, planned.Plan.Program!, _bound.Id);
        var blocks = Branches();
        List<int> unreached = [];
        if (blocks.Count > 0)
        {
            var path = Path.Combine(planned.Directory, JobFile.Hints);
            try
            {
                await File.WriteAllTextAsync(path, Hints.Questions(plan.Asked!, rule, plan.Entry, blocks, plan.Fuel, plan.EnumeratesInputs,
                    Hints.Inputs(program, admitted.Select(i => i.Arguments).ToList()), Hints.Starts(bound, program, admitted)), ct).ConfigureAwait(false);
                var shown = await run.Runner.ProvenAsync(run.Options.ProofRoot, path, blocks.Select(b => (Hints.Theorem(rule, b), Hints.Statement(rule, plan.Entry, b))).ToList(), run.Inputs.Lock.AllowedAxioms, ct, budget).ConfigureAwait(false);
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
    /// Asks the prover about the parts of an open rule: whether the method returns at all, and every postcondition; and for each open part, decision after decision, on which path.
    /// The questions of a step share one file. The answers only name what is open; the rule stays unproven whatever they are.
    /// </summary>
    /// <param name="budget">The time for all of them. When it is used up, what was not asked counts as not shown, and a path ends at the last decision that was.</param>
    public async Task<OpenParts> OpenPartsAsync(LeanBudget budget, CancellationToken ct)
    {
        var clauses = planned.Source.Postconditions;
        // The only postcondition of a method that returns is what is open.
        var asked = clauses.Count == 1 ? [] : clauses.Select(c => c.Condition).ToList();
        try
        {
            // For a method with loops their conditions answer whether it returns.
            var loops = await OpenLoopsAsync(budget, ct).ConfigureAwait(false);
            if (loops is { Count: > 0 })
            {
                return NoReturn() with { OpenLoops = loops };
            }

            var shown = await ShownAsync([.. (loops is null ? asked.Prepend(IrExpr.Bool(true)) : asked).Select(Only)], budget, ct).ConfigureAwait(false);
            if (loops is null && !shown[0])
            {
                // Without a return no postcondition could be shown either.
                return NoReturn() with
                {
                    Path = (await PathsOfAsync([IrExpr.Bool(true)], budget, ct).ConfigureAwait(false))[0],
                };
            }

            var open = clauses.Where((_, i) => asked.Count == 0 || !shown[i + (loops is null ? 1 : 0)]).ToList();
            var paths = await PathsOfAsync(open.ConvertAll(c => c.Condition), budget, ct).ConfigureAwait(false);
            return new OpenParts(false, [.. open.Zip(paths, (c, path) => Clause(c.Place, path))]) { Loops = planned.Plan.Loops is not null };
        }
        finally
        {
            File.Delete(_path);
        }
    }

    /// <summary>
    /// The same after a proof that found no end, without the paths. One part of it may be the reason, so each is asked on its own and gets an equal share of the time that is left.
    /// </summary>
    public async Task<OpenParts> UndecidedAsync(LeanBudget budget, CancellationToken ct)
    {
        var clauses = planned.Source.Postconditions;
        try
        {
            if (!(await ShownAsync([Only(IrExpr.Bool(true))], budget.Share(clauses.Count + 1), ct).ConfigureAwait(false))[0])
            {
                return NoReturn();
            }

            var open = new List<OpenClause>();
            for (var i = 0; i < clauses.Count; i++)
            {
                if (clauses.Count == 1 || !(await ShownAsync([Only(clauses[i].Condition)], budget.Share(clauses.Count - i), ct).ConfigureAwait(false))[0])
                {
                    open.Add(Clause(clauses[i].Place, null));
                }
            }

            return new OpenParts(false, open) { Loops = planned.Plan.Loops is not null };
        }
        finally
        {
            File.Delete(_path);
        }
    }

    /// <summary>
    /// Asks the prover about the conditions of every loop, all in one file, and returns the first open one of each loop. Null without loops, and if it answered none with yes: then the
    /// time was used up or something else than a condition is in the way, and to name one would be a guess.
    /// </summary>
    private async Task<List<OpenLoop>?> OpenLoopsAsync(LeanBudget budget, CancellationToken ct)
    {
        if (planned.Plan.Loops is null)
        {
            return null;
        }

        var (loops, fuel, asks) = (planned.Source.Loops, planned.Plan.Fuel, LeanEmitter.Asks(_bound));
        var questions = LoopQuestions.Of(loops.Count);
        var path = Path.Combine(planned.Directory, JobFile.Loops);
        try
        {
            await File.WriteAllTextAsync(path, LoopQuestions.Text(planned.Plan.Asked!, _bound.Id, asks, fuel, questions), ct).ConfigureAwait(false);
            var shown = await run.Runner.ProvenAsync(run.Options.ProofRoot, path, questions.Select(q => (LoopQuestions.Theorem(_bound.Id, q), LoopQuestions.Statement(_bound.Id, asks, fuel, q))).ToList(), run.Inputs.Lock.AllowedAxioms, ct, budget).ConfigureAwait(false);
            return shown.Contains(true) ? LoopQuestions.Open(loops, questions, shown) : null;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private OpenParts NoReturn() => new(true, [])
    {
        Exceptions = _bound.Throws.Count > 0,
        Loops = planned.Plan.Loops is not null,
        Undescribed = _bound.Throws.Count > 0 && planned.Plan.Program is { Undescribed: { Count: > 0 } calls } ? [.. calls] : null,
    };

    private static OpenClause Clause(SourceTrace.Place at, OpenPath? path) => new(new SourcePlace(at.File, at.Line, at.Column, at.Text), path);

    private IrRule Only(IrExpr ensures) => new(_bound.Id, _bound.Target, _bound.Requires, ensures, _bound.Observations, _bound.Throws);

    /// <summary>Which of these parts the prover shows, asked in one process. A part without a proof file is not shown.</summary>
    private async Task<List<bool>> ShownAsync(IReadOnlyList<IrRule> parts, LeanBudget budget, CancellationToken ct)
    {
        var loops = planned.Plan.Loops;
        var hulls = parts.Select(p => ProofPlan.For(p, planned.Source, planned.Image, planned.Token, planned.Enums, planned.Beside, places: _ => (loops, null)).Asked).ToList();
        var asked = hulls.OfType<string>().ToList();
        if (asked.Count == 0)
        {
            return hulls.ConvertAll(_ => false);
        }

        var answers = await run.Runner.EachProvenAsync(run.Options.ProofRoot, _path, asked.Count, which => Questions([.. which.Select(i => asked[i])]), run.Inputs.Lock.AllowedAxioms, ct, budget).ConfigureAwait(false);
        var next = 0;
        return hulls.ConvertAll(h => h is not null && answers[next++]);
    }

    private (string Text, IReadOnlyList<(string Theorem, string Statement)> Theorems) Questions(List<string> hulls)
    {
        var theorems = new List<(string, string)>();
        var text = LeanEmitter.Parts(_bound.Id, hulls, (theorem, statement) =>
        {
            theorems.Add((theorem, statement));
            return LeanRunner.Asking(theorem, statement);
        });
        return (text, theorems);
    }

    /// <summary>
    /// The path on which each of these postconditions is open. All of them are followed one decision further in every process. Of the ways a decision can go, the first that is not shown is
    /// followed. Every path named was asked about as it is named, so the message never claims more than the prover refused.
    /// </summary>
    private async Task<List<OpenPath?>> PathsOfAsync(IReadOnlyList<IrExpr> open, LeanBudget budget, CancellationToken ct)
    {
        var at = open.Select(_ => planned.Source.Trace?.Paths(_bound)).ToArray();
        var going = Enumerable.Range(0, open.Count).Where(i => at[i] is not null).ToList();
        while (going.Count > 0 && budget.Left > 0)
        {
            var branches = going.SelectMany(i => at[i]!.Branches().Select(b => (Of: i, Branch: b))).Take(_questions).ToList();
            _questions -= branches.Count;
            var shown = branches.Count == 0 ? [] : await ShownAsync([.. branches.Select(b => b.Branch.Restrict(_bound, open[b.Of]))], budget, ct).ConfigureAwait(false);
            going.Clear();
            foreach (var (of, branch) in branches.Where((_, i) => !shown[i]).DistinctBy(b => b.Of))
            {
                at[of] = branch;
                going.Add(of);
            }
        }

        return [.. at.Select(p => p is not { Steps.Count: > 0 } ? null
            : new OpenPath(p.Steps.Select(s => new OpenStep(new SourcePlace(s.Place.File, s.Place.Line, s.Place.Column, s.Place.Text), s.Outcome)).ToList(), p.End?.Line))];
    }
}
