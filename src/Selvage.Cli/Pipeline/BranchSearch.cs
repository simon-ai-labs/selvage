namespace Selvage.Cli.Pipeline;

/// <summary>The question which branches of one proven method no admitted input takes.</summary>
/// <param name="Blocks">Where these branches start.</param>
/// <param name="Text">A whole file for Lean (<see cref="Hints.Questions"/>).</param>
/// <param name="Theorems">One for each block.</param>
public sealed record BranchQuestion(IReadOnlyList<int> Blocks, string Text, IReadOnlyList<(string Theorem, string Statement)> Theorems);

/// <summary>Asks Lean about the branches of several rules in one process, which reads the library once for all of them. No rule is decided by it, so a report may belong to more than one (ADR-15).</summary>
/// <param name="budget">The time for the whole search. A process gets at most half of what is left, so that a slow one does not cost the others theirs.</param>
public sealed class BranchSearch(LeanRunner lean, string proofRoot, IReadOnlyCollection<string> allowedAxioms, LeanBudget budget)
{
    /// <summary>As many groups as there are places for Lean, so that none stays empty, and no more. Neighbours, which often are alike, go to different ones.</summary>
    public static IReadOnlyList<IReadOnlyList<T>> Groups<T>(IReadOnlyList<T> rules, int places)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return [.. rules.Select((rule, i) => (Rule: rule, Group: i % places)).GroupBy(r => r.Group, r => r.Rule).Select(g => (IReadOnlyList<T>)[.. g])];
    }

    /// <summary>
    /// Asks all of them together. If the process ended before the answer to some, each of these is asked once more on its own, and the one it ended at last, because it may be the reason.
    /// </summary>
    /// <param name="file">The file for the questions. It does not exist afterwards.</param>
    /// <returns>For each question the blocks that are never reached. Null: there was no time for an answer.</returns>
    public async Task<IReadOnlyList<IReadOnlyList<int>?>> AskAsync(IReadOnlyList<BranchQuestion> questions, string file, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(questions);
        var unreached = questions.Select(q => q.Blocks.Count == 0 ? q.Blocks : null).ToArray();
        List<int> Open() => [.. Enumerable.Range(0, questions.Count).Where(i => unreached[i] is null)];
        async Task Ask(IReadOnlyList<int> which)
        {
            var own = new LeanBudget(budget.Left / 2, budget);
            await RunFiles.WriteAsync(file, Hints.Together([.. which.Select(i => questions[i].Text)]), ct).ConfigureAwait(false);
            var answers = new Queue<bool?>(await lean.AnswersAsync(proofRoot, file, [.. which.SelectMany(i => questions[i].Theorems)], allowedAxioms, ct, own).ConfigureAwait(false));
            foreach (var i in which)
            {
                var shown = questions[i].Blocks.Select(b => (Block: b, Never: answers.Dequeue())).ToList();
                // Lean that ends alone and in time will not do better in the next build: then nothing is said about the method.
                if (shown.TrueForAll(s => s.Never is not null) || (which.Count == 1 && own.Left > 0))
                {
                    unreached[i] = [.. shown.Where(s => s.Never == true).Select(s => s.Block)];
                }
            }
        }

        try
        {
            var asked = Open();
            if (asked.Count > 0)
            {
                await Ask(asked).ConfigureAwait(false);
            }

            var again = asked.Count > 1 ? Open() : [];
            foreach (var i in again.Skip(1).Concat(again.Take(1)))
            {
                await Ask([i]).ConfigureAwait(false);
            }

            return unreached;
        }
        finally
        {
            RunFiles.Delete(file);
        }
    }
}
