namespace Selvage.Cli.Pipeline;

/// <summary>A DLL a decision is about.</summary>
/// <param name="Beside">The directory of the DLLs it refers to.</param>
/// <param name="Image">Read for this decision alone.</param>
public sealed record DeliveredDll(string Path, string Beside, AssemblyImage Image);

/// <summary>A required rule with what its source code says.</summary>
/// <param name="Loops">Where the loops are, as the evidence says. Nothing rests on it, and the DLL that is delivered need not come with its PDB. Null: they are read from the PDB.</param>
public sealed record SourceRule(CatalogRule Rule, IrRule Bound, CodeRule Source, IReadOnlyList<LoopPlace>? Loops = null);

/// <summary>The proof file each rule must have for the current contract and the delivered bytes, generated anew and independently of the evidence.</summary>
public static class ExpectedProofs
{
    /// <summary>
    /// Generates the files of several rules side by side, on all cores: no Lean runs here, so its memory does not limit them. Rules without a proof file are missing from the result.
    /// </summary>
    /// <param name="delivered">The DLLs by assembly name.</param>
    public static async Task<IReadOnlyDictionary<string, ExpectedProof>> GenerateAsync(IReadOnlyList<SourceRule> rules, IReadOnlyDictionary<string, DeliveredDll> delivered, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(delivered);
        var facts = delivered.ToDictionary(d => d.Key, d => Facts(d.Value), StringComparer.Ordinal);
        var proofs = new ExpectedProof?[rules.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, rules.Count), new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct }, (i, _) =>
        {
            var assembly = rules[i].Rule.Target.Assembly;
            proofs[i] = facts.GetValueOrDefault(assembly) is { } known ? For(rules[i], delivered[assembly], known) : null;
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        // In the order of the rules, whichever was ready first.
        return rules.Zip(proofs).Where(r => r.Second is not null).ToDictionary(r => r.First.Rule.Id, r => r.Second!, StringComparer.Ordinal);
    }

    private static AssemblyFacts? Facts(DeliveredDll dll)
    {
        try
        {
            return AssemblyInspector.Inspect(dll.Image, dll.Path, dll.Beside);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return null; // The evaluator reports the rules: their digest does not match, or no proof is expected.
        }
    }

    private static ExpectedProof? For(SourceRule rule, DeliveredDll dll, AssemblyFacts facts)
    {
        ExpectedProof Expected(string theorem, string file, ProofPlan plan) => new(theorem, Hashing.Sha256Hex(file), LeanEmitter.ProofDigest(file))
        {
            Throws = LeanEmitter.Asks(rule.Bound),
            Calls = plan.Calls.Count > 0,
            Independent = plan.Threads?.Order is not null,
            WithoutMemory = plan.Threads is null,
            References = plan.References.ToDictionary(f => f, f => facts.References[f], StringComparer.Ordinal),
        };
        return AssemblyInspector.Resolve(facts, rule.Rule.Target.Signature, rule.Bound.Target.IsInstance).Subject is { } subject
            && ProofPlan.For(rule.Bound, rule.Source, dll.Image, MethodSignature.Token(subject), facts.Enums, dll.Beside, rule.Rule.Examples, m => rule.Loops is { } loops ? (loops, null) : LoopPlaces.Find(dll.Image, dll.Path, m, rule.Source.Loops, "the method")) is { Hull: { } hull } plan
            ? Expected(LeanEmitter.HullTheorem(rule.Rule.Id), hull, plan) with
            {
                PortableSha256 = plan.Carried is null ? null : LeanEmitter.PortableDigest(hull),
                Carried = plan.Carried is { } carried ? Expected(LeanEmitter.CarriedTheorem(rule.Rule.Id), carried, plan) with { Carries = true } : null,
            }
            : null;
    }
}
