namespace Selvage.Cli.Pipeline;

/// <summary>The names in <see cref="TimingDocument"/>, each only here.</summary>
public static class PhaseName
{
    // The phases of a run, in their order.
    public const string Load = "load";
    public const string Reuse = "reuse";
    public const string Toolchain = "toolchain";
    public const string Library = "library";
    public const string Policy = "policy";
    public const string Rules = "rules";
    public const string Search = "search";
    public const string Decide = "decide";

    // The phases of a rule. Each occurs only if it ran, and none of the others contains the wait.
    public const string Wait = "wait";
    public const string Extract = "extract";
    public const string Probe = "probe";
    public const string ProbeOptimised = "probe-optimised";
    public const string Lean = "lean";
    public const string Question = "question";
    public const string OpenParts = "open-parts";
    public const string SecondKernel = "second-kernel";
    public const string Hints = "hints";
}

/// <param name="StartMs">Counted from the start of the run.</param>
/// <param name="Processes">How many processes the phase started.</param>
public sealed record PhaseTiming(string Name, long StartMs, long Ms, int Processes);

/// <param name="Proof"><c>fresh</c>, <c>kept</c>, or <c>none</c> for a rule that is not proven.</param>
/// <param name="Phases">Empty for a kept proof about the same DLL: nothing was done for it.</param>
public sealed record RuleTiming(string Rule, string Title, string Proof, long StartMs, long Ms, IReadOnlyList<PhaseTiming> Phases)
{
    /// <summary>Why the proof was run although proofs are kept where they can be (<see cref="Rerun"/>).</summary>
    public string? Why { get; init; }

    /// <summary>One of several rules that were worked on together. Each gets the same part of the time, and the first one the processes, so that a sum over the rules counts both once.</summary>
    public RuleTiming Part(int index, int rules)
        => this with { Ms = Ms / rules, Phases = [.. Phases.Select(p => p with { Ms = p.Ms / rules, Processes = index == 0 ? p.Processes : 0 })] };

    /// <summary>The same rule after more work on it. The time in between belonged to other rules.</summary>
    public RuleTiming Then(RuleTiming later)
    {
        ArgumentNullException.ThrowIfNull(later);
        return this with
        {
            Ms = Ms + later.Ms,
            Phases = [.. Phases.Concat(later.Phases).GroupBy(p => p.Name).Select(g => g.First() with { Ms = g.Sum(p => p.Ms), Processes = g.Sum(p => p.Processes) })],
        };
    }
}

/// <summary>What <c>timings.json</c> holds. Nothing reads it to decide anything, and it names no path, no command line and nothing of the environment.</summary>
public sealed record TimingDocument
{
    public const string SchemaId = "selvage.timings/1";
    public string Schema { get; init; } = SchemaId;
    public required string Run { get; init; }
    public required string Profile { get; init; }
    public required string SelvageVersion { get; init; }

    /// <summary>How many Lean processes the run may have had at the same time. The rest of a rule is not limited by it.</summary>
    public required int Workers { get; init; }
    public required long TotalMs { get; init; }
    public required IReadOnlyList<PhaseTiming> Phases { get; init; }
    public required IReadOnlyList<RuleTiming> Rules { get; init; }
}

/// <summary>Takes the time of a run: of its phases, and of those of every rule. It has no influence on what the run decides.</summary>
public sealed class Timings
{
    public const string FileName = "timings.json";

    /// <summary>How many rules the summary names.</summary>
    private const int Slowest = 10;

    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly List<PhaseTiming> _phases = [];
    private readonly List<RuleTiming> _rules = [];

    /// <summary>A phase of the run, up to the end of the returned object. One follows the other.</summary>
    public IDisposable Phase(string name) => new Running(_watch, _phases, name);

    internal async Task<T> InAsync<T>(string name, Func<Task<T>> work)
    {
        using var phase = Phase(name);
        return await work().ConfigureAwait(false);
    }

    /// <summary>The recorder of one rule. A single task works on a rule, so it needs no lock.</summary>
    public RuleTimings Rule() => new(_watch);

    internal void Add(RuleTiming rule)
    {
        lock (_rules)
        {
            // Of a rule that is already there, this is what followed after the proofs.
            var at = _rules.FindIndex(r => r.Rule == rule.Rule);
            if (at >= 0)
            {
                _rules[at] = _rules[at].Then(rule);
                return;
            }

            _rules.Add(rule);
        }
    }

    /// <summary>Why the proofs of this run were run that succeeded.</summary>
    internal IReadOnlyList<string> Reasons => [.. _rules.Where(r => r.Proof == RuleTimings.Fresh).Select(r => r.Why).OfType<string>()];

    private TimingDocument Document(VerifyOptions o, int workers) => new()
    {
        Run = o.RunId,
        Profile = o.Profile,
        SelvageVersion = VerifyPipeline.ToolVersion,
        Workers = workers,
        TotalMs = _watch.ElapsedMilliseconds,
        Phases = _phases,
        Rules = [.. _rules.OrderBy(r => r.Rule, StringComparer.Ordinal)],
    };

    /// <summary>Writes the file next to the result, and the summary if it was asked for.</summary>
    internal async Task WriteAsync(VerifyOptions o, CancellationToken ct)
    {
        var document = Document(o, Toolchain.Workers());
        var file = Path.Combine(EvidenceStore.ProfileDirectory(o), FileName);
        await File.WriteAllTextAsync(file, EvidenceJson.Write(document), ct).ConfigureAwait(false);
        if (o.Timings)
        {
            foreach (var line in Summary(document, Path.GetRelativePath(Environment.CurrentDirectory, file).Replace('\\', '/')))
            {
                o.Out.WriteLine(o.Format == Formats.MsBuild ? "Selvage: " + line : line);
            }
        }
    }

    /// <summary>The slowest rules first, and the phases of each by their size.</summary>
    /// <param name="file">Where the document lies.</param>
    public static IReadOnlyList<string> Summary(TimingDocument document, string file)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<string> lines =
        [
            $"Time: {Seconds(document.TotalMs)} with {document.Workers} workers, {document.Rules.Count} rules, {document.Rules.Count(r => r.Proof == RuleTimings.Fresh)} proven again, {document.Rules.Count(r => r.Proof == RuleTimings.Kept)} kept",
            "  " + Phases(document.Phases),
        ];
        var slowest = document.Rules.Where(r => r.Phases.Count > 0).OrderByDescending(r => r.Ms).ThenBy(r => r.Rule, StringComparer.Ordinal).Take(Slowest).ToList();
        if (slowest.Count > 0)
        {
            lines.Add("  The slowest rules:");
            var width = slowest.Max(r => r.Title.Length);
            lines.AddRange(slowest.Select(r => $"    {r.Title.PadRight(width)}  {Seconds(r.Ms),8}   {Phases(r.Phases.OrderByDescending(p => p.Ms))}"));
        }

        lines.Add("  Details: " + file);
        return lines;
    }

    private static string Phases(IEnumerable<PhaseTiming> phases) => string.Join(", ", phases.Select(p => $"{p.Name} {Seconds(p.Ms)}"));

    private static string Seconds(long ms) => (ms / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " s";

    /// <summary>A phase that is running. It counts the processes that are started before it ends.</summary>
    internal sealed class Running : IDisposable
    {
        private readonly Stopwatch _watch;
        private readonly List<PhaseTiming> _to;
        private readonly string _name;
        private readonly long _start;
        private readonly ProcessCount _processes = ProcessCount.Begin();

        private readonly Action<long>? _waited;

        /// <param name="waited">Is told how long the phase waited for a place. That is taken off the phase then.</param>
        public Running(Stopwatch watch, List<PhaseTiming> to, string name, Action<long>? waited = null)
        {
            (_watch, _to, _name, _waited) = (watch, to, name, waited);
            _start = watch.ElapsedMilliseconds;
        }

        public void Dispose()
        {
            _processes.Dispose();
            var elapsed = _watch.ElapsedMilliseconds - _start;
            var waited = _waited is null ? 0 : Math.Min(_processes.WaitedMs, elapsed);
            _to.Add(new PhaseTiming(_name, _start, elapsed - waited, _processes.Count));
            _waited?.Invoke(waited);
        }
    }
}

/// <summary>The phases of one rule.</summary>
public sealed class RuleTimings
{
    public const string Fresh = "fresh";
    public const string Kept = "kept";
    public const string None = "none";

    private readonly Stopwatch _watch;
    private readonly List<PhaseTiming> _phases = [];
    private readonly long _start;
    private long _waited;

    internal RuleTimings(Stopwatch watch)
    {
        _watch = watch;
        _start = watch.ElapsedMilliseconds;
    }

    internal async Task<T> InAsync<T>(string name, Func<Task<T>> work)
    {
        using var phase = Phase(name);
        return await work().ConfigureAwait(false);
    }

    public IDisposable Phase(string name) => new Timings.Running(_watch, _phases, name, ms => _waited += ms);

    private long ElapsedMs => _watch.ElapsedMilliseconds - _start;

    /// <summary>The time the rule has taken so far, without that in which it waited for others.</summary>
    public long WorkMs => ElapsedMs - _waited;

    /// <param name="fresh">As in the evidence: true if this run proved the rule, false if an earlier one did.</param>
    public RuleTiming End(string rule, string title, bool? fresh)
        => new(rule, title, fresh switch { true => Fresh, false => Kept, null => None }, _start, ElapsedMs,
            fresh == false && _phases.All(p => p.Name == PhaseName.Extract) ? [] : _waited == 0 ? _phases : [.. _phases, new PhaseTiming(PhaseName.Wait, _start, _waited, 0)]);
}
