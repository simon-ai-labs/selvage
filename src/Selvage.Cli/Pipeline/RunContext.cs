namespace Selvage.Cli.Pipeline;

/// <summary>Lean for the rules of one run.</summary>
/// <param name="Version">What Lean answered about its version, or why it cannot be used.</param>
/// <param name="Tool">Null if Lean or its library cannot be used; then no rule is proven.</param>
/// <param name="ProofTree">The digest of the proof directory.</param>
internal sealed record LeanOfRun(LeanRunner Runner, ToolCall<string> Version, ToolIdentity? Tool, string ProofTree);

/// <summary>What all rules of a run share. Only the two dictionaries change while the rules run.</summary>
/// <param name="Identity">The tools as the lock and this version name them. A kept proof rests on them; what Lean itself answers is in <see cref="Lean"/>.</param>
/// <param name="Times">Where the run notes what takes how long.</param>
internal sealed record RunContext(VerifyOptions Options, Inputs Inputs, ToolIdentity Identity, Timings Times) : IDisposable
{
    /// <summary>Null as long as no rule needs Lean.</summary>
    public LeanOfRun? Lean { get; set; }

    /// <summary>The compiled library of this version, compared by this run. Null if the tool brings none, or if the run neither uses it nor compares with it.</summary>
    public string? Library { get; set; }

    /// <summary>Only for a rule that is asked about, so after Lean was prepared.</summary>
    public LeanRunner Runner => Lean!.Runner;

    /// <summary>The proofs of this user, or null if none of them may be used. Opened after the library was compared, because an entry names it.</summary>
    public ProofStore? Store { get; set; }

    /// <summary>Why entries of <see cref="Store"/> were not used.</summary>
    public ConcurrentBag<string> Refused { get; } = [];

    /// <summary>
    /// Not null if the snapshot of an editor is judged: Lean does not wait for the search then. It holds what the search saw for the proof files that selvage.proofs.json names, by their digest,
    /// and is kept for the next edit.
    /// </summary>
    public ConcurrentDictionary<string, Observations>? Seen { get; init; }

    private readonly ConcurrentDictionary<string, Lazy<AssemblyImage>> _images = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<AssemblyFacts>> _inspected = new(StringComparer.Ordinal);

    /// <summary>The children that search for counterexamples in several rules. Null where each rule has processes of its own, as in a release run.</summary>
    public SharedProbes? Probes { get; } = Options.SharesProbes ? new SharedProbes() : null;

    /// <summary>What the run says about each DLL whose image was adapted for the search.</summary>
    public ConcurrentDictionary<string, string> Adapted { get; } = new(StringComparer.Ordinal);

    /// <summary>The rules that Lean is asked about in this moment.</summary>
    public RulesAtWork Proving { get; } = new();

    /// <summary>A line of the run, at once. The rules run side by side.</summary>
    public void Say(string line)
    {
        lock (Proving)
        {
            Options.Out.WriteLine(line);
        }
    }

    /// <summary>Names a rule that is at work now.</summary>
    /// <param name="why">Why its proof is run although proofs are kept (<see cref="Rerun"/>).</param>
    public void Announce(CatalogRule rule, string? why = null)
    {
        if (Options.Format != Formats.MsBuild)
        {
            Say($"[{rule.Id}] {rule.Title}" + (why is null ? "" : $" ({Rerun.Text(why)})"));
        }
    }

    public AssemblyFacts Inspect(string assembly)
        => _inspected.GetOrAdd(assembly, path => new Lazy<AssemblyFacts>(() => AssemblyInspector.Inspect(Image(path), path, Inputs.Beside(path)))).Value;

    /// <summary>The DLL as it was when the first rule asked for it. The decision reads the file again.</summary>
    public AssemblyImage Image(string assembly) => _images.GetOrAdd(assembly, path => new Lazy<AssemblyImage>(() => AssemblyImage.Read(path))).Value;

    public void Dispose()
    {
        Probes?.Dispose();
        foreach (var image in _images.Values.Where(i => i.IsValueCreated))
        {
            image.Value.Dispose();
        }
    }
}
