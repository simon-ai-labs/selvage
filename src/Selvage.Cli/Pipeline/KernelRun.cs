namespace Selvage.Cli.Pipeline;

/// <summary>A proof that Lean accepted in this run, and what the decision will expect of it.</summary>
public sealed record KernelQuestion(KernelProof Proof, ExpectedProof Expected);

/// <summary>
/// Has the second kernel check the proofs of a run together, because it checks the whole library each time it is asked (ADR-11). The shared answer counts only if it is clean for every rule.
/// Otherwise nothing is concluded from it and each proof is checked alone, so that a refusal, a failure and a used-up time limit belong to the rule that caused them.
/// </summary>
/// <param name="directory">Holds a directory for each rule, with the compiled proof file in it.</param>
/// <param name="library">The Lean package to compare the definitions with. Null: they are not compared.</param>
/// <param name="say">Is told that the proofs are checked once more, one by one.</param>
public sealed class KernelRun(SecondKernel kernel, string proofRoot, string directory, IReadOnlyList<string> axioms, string? library, Action<string>? say = null)
{
    /// <summary>No call gets more proofs. The names of these stand on the command line of the exporter, which has 32,767 characters on Windows; a proof needs up to 220 (ADR-11).</summary>
    public const int Together = 100;

    /// <summary>Checks all proofs. The compiled proof files do not exist afterwards.</summary>
    /// <param name="timed">Runs a call about these proofs and notes what it took.</param>
    /// <returns>For each question the answer that belongs to it. Proofs that were checked together have the same one.</returns>
    public async Task<IReadOnlyList<ToolCall<KernelReport>>> CheckAsync(IReadOnlyList<KernelQuestion> questions, Func<IReadOnlyList<KernelQuestion>, Func<Task<ToolCall<KernelReport>>>, Task<ToolCall<KernelReport>>> timed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentNullException.ThrowIfNull(timed);
        Task<ToolCall<KernelReport>> Ask(params KernelQuestion[] which) => timed(which, () => kernel.CheckAsync(proofRoot, directory, [.. which.Select(q => q.Proof)], axioms, library, ct));
        try
        {
            var answers = new List<ToolCall<KernelReport>>();
            foreach (var asked in questions.Chunk(Together))
            {
                var shared = await Ask(asked).ConfigureAwait(false);
                if (asked.Length == 1 || (shared.Value is { } report && IsClean(report, asked)))
                {
                    answers.AddRange(Enumerable.Repeat(shared, asked.Length));
                    continue;
                }

                say?.Invoke("Selvage: the second kernel did not accept all of them at once; checking each on its own.");
                var alone = new ToolCall<KernelReport>[asked.Length];
                await Parallel.ForAsync(0, asked.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct }, async (i, _) => alone[i] = await Ask(asked[i]).ConfigureAwait(false)).ConfigureAwait(false);
                answers.AddRange(alone);
            }

            return answers;
        }
        finally
        {
            foreach (var question in questions)
            {
                RunFiles.Delete(Path.Combine(directory, question.Proof.Rule, SecondKernel.ProofModule));
            }
        }
    }

    /// <summary>What the decision will say about each of these rules with this answer, without anything the evidence adds: that both programs accepted it.</summary>
    private bool IsClean(KernelReport report, IReadOnlyList<KernelQuestion> asked)
    {
        var kernel = new SecondKernelCheck { ExitCode = report.ExitCode };
        var definitions = report.Definitions is { } compared ? new DefinitionsCheck { ExitCode = compared.ExitCode } : null;
        string[] theorems = [.. asked.Select(q => q.Expected.Theorem)];
        return (library is null || definitions is not null) && asked.All(q => q.Expected is var e
            && kernel.Problem(report.Output, e.Theorem, e.ProofSha256, axioms, e.Throws, e.Calls, e.Independent, theorems) is null
            && definitions?.Problem(report.Definitions!.Output, e.Theorem, e.Independent) is null);
    }
}
