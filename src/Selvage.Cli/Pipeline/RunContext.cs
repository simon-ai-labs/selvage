namespace Selvage.Cli.Pipeline;

/// <summary>What all rules of a run share. Only the two dictionaries change while the rules run.</summary>
/// <param name="Version">What Lean answered about its version, or why it cannot be used.</param>
/// <param name="Tool">Null if Lean or its library cannot be used; then no rule is proven.</param>
/// <param name="ProofTree">The digest of the proof directory.</param>
/// <param name="Times">Where the run notes what takes how long.</param>
internal sealed record RunContext(VerifyOptions Options, Inputs Inputs, LeanRunner Runner, ToolCall<string> Version, ToolIdentity? Tool, string ProofTree, Timings Times)
{
    private readonly ConcurrentDictionary<string, Lazy<AssemblyFacts>> _inspected = new(StringComparer.Ordinal);

    /// <summary>What the run says about each DLL whose image was adapted for the search.</summary>
    public ConcurrentDictionary<string, string> Adapted { get; } = new(StringComparer.Ordinal);

    public AssemblyFacts Inspect(string assembly)
        => _inspected.GetOrAdd(assembly, path => new Lazy<AssemblyFacts>(() => AssemblyInspector.Inspect(path, Inputs.Beside(path)))).Value;
}
