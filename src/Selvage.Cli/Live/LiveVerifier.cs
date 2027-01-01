namespace Selvage.Cli.Live;

/// <summary>
/// Verifies the snapshots of the projects of one user. It knows what is worth keeping between two edits: the compiler of a project and the checked tools. Every rule is
/// still planned from the bytes of the new assembly, so nothing here can make an old result look new.
/// </summary>
/// <param name="home">The home of Selvage, with the proof store.</param>
/// <param name="work">A directory of this process alone.</param>
/// <param name="library">The Lean library that came with the tool; null for the one beside it.</param>
public sealed class LiveVerifier(string home, string work, string? library = null)
{
    /// <summary>How many projects keep their compiler. The one that was not used for the longest time goes first.</summary>
    public const int KeptProjects = 4;

    private sealed record State(LiveCompiler Compiler, LinkedListNode<string> Age);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, State> _projects = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _ages = [];
    private readonly SemaphoreSlim _preparing = new(1, 1);
    private readonly Dictionary<string, LiveTools> _tools = new(StringComparer.Ordinal);

    /// <summary>The Lean processes of all projects of the service and those of the builds share the places of the machine (ADR-15).</summary>
    private readonly LeanGate _gate = new(Toolchain.Workers(), new JobSlots(Path.Combine(home, "slots"), Toolchain.Workers(), TextWriter.Null));
    private long _generation;
    private long _fresh;
    private long _kept;
    private long _stored;
    private long _parsed;

    public long FreshProofs => Interlocked.Read(ref _fresh);
    public long KeptProofs => Interlocked.Read(ref _kept);
    public long StoredProofs => Interlocked.Read(ref _stored);
    public long ParsedFiles => Interlocked.Read(ref _parsed);

    public int Projects
    {
        get
        {
            lock (_lock)
            {
                return _projects.Count;
            }
        }
    }

    /// <summary>What the settings of the project say now, or how the request ends. Without trust no file of it is read, also not its settings: a link or a pipe can stand there.</summary>
    public static LiveEnd? Admit(string project, bool trusted)
    {
        if (!trusted)
        {
            return new LiveEnd(LiveOutcome.Untrusted, "The verification runs the code of the project. Trust this workspace first.");
        }

        try
        {
            return BuildPolicy.Read(Path.GetDirectoryName(project)!).Live ? null : new LiveEnd(LiveOutcome.Off, $"'{BuildPolicy.LiveSetting}' is false in selvage.config.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new LiveEnd(LiveOutcome.Unavailable, $"{Codes.BuildConfiguration}: Cannot read selvage.config. {e.Message.ReplaceLineEndings(" ")}");
        }
    }

    public async Task<LiveEnd> RunAsync(LiveJob job, Action<LiveEvent> publish, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        List<LivePhase> phases = [];
        void Phase(string name)
        {
            phases.Add(new LivePhase(name, watch.ElapsedMilliseconds));
            publish(new LiveEvent { Type = LiveEvent.Progress, Phase = name });
        }

        // Before anything of the project is read as code. The setting is asked again before a result is told, because it can change meanwhile.
        if (Admit(job.Project, job.Trusted) is { } refused)
        {
            return refused;
        }

        var (project, unbuilt) = LiveProject.Read(job.Project);
        if (project is null)
        {
            return new LiveEnd(LiveOutcome.Incomplete, unbuilt);
        }

        var directory = Directory.CreateDirectory(Path.Combine(work, Interlocked.Increment(ref _generation).ToString(CultureInfo.InvariantCulture))).FullName;
        try
        {
            Phase("compile");
            var compiler = CompilerOf(job.Project);
            var parsed = compiler.Parsed;
            var (snapshot, problem) = compiler.Compile(project, job.Buffers, directory, ct);
            Interlocked.Add(ref _parsed, compiler.Parsed - parsed);
            if (snapshot is null)
            {
                return new LiveEnd(LiveOutcome.Incomplete, problem);
            }

            Phase("tools");
            var options = PipelineOptions.WithLibrary(new VerifyOptions
            {
                LockPath = project.Lock, Profile = project.Profile, ProofRoot = project.Proofs ?? "", OutDir = directory, Projects = [project.Path], ProofFile = project.Known, Out = TextWriter.Null, Timeout = TimeSpan.FromMinutes(2),
                Library = library ?? ProofWorkspace.DefaultLibrary,
            });
            var (tools, missing) = await ToolsAsync(options, ct).ConfigureAwait(false);
            if (tools is null)
            {
                return new LiveEnd(LiveOutcome.Unavailable, missing);
            }

            var verdict = await VerifyPipeline.LiveAsync(options, tools, snapshot.Bound, Phase, ct).ConfigureAwait(false);
            if (verdict.Problems.Count > 0)
            {
                return new LiveEnd(LiveOutcome.Unavailable, verdict.Problems[0]);
            }

            Interlocked.Add(ref _fresh, verdict.Rules.Count(r => !r.Kept));
            Interlocked.Add(ref _kept, verdict.Rules.Count(r => r.Kept));
            if (Admit(job.Project, job.Trusted) is { } changed)
            {
                return changed;
            }

            Phase("verdict");
            publish(new LiveEvent { Type = LiveEvent.Verdict, Rules = verdict.Rules, Phases = phases });
            var fresh = verdict.Rules.Count(r => !r.Kept && r.Status == ResultStatus.Proven);
            var prepared = await verdict.PrepareAsync(ct).ConfigureAwait(false);
            if (fresh > 0)
            {
                Interlocked.Add(ref _stored, fresh);
                ProofStore.Trim(home, ProofStore.Kept * 1024L * 1024);
            }

            return new LiveEnd(LiveOutcome.Judged, null, prepared);
        }
        finally
        {
            Remove(directory);
        }
    }

    private LiveCompiler CompilerOf(string project)
    {
        lock (_lock)
        {
            if (_projects.TryGetValue(project, out var known))
            {
                _ages.Remove(known.Age);
                _ages.AddLast(known.Age);
                return known.Compiler;
            }

            if (_projects.Count == KeptProjects)
            {
                _projects.Remove(_ages.First!.Value);
                _ages.RemoveFirst();
            }

            return (_projects[project] = new State(new LiveCompiler(), _ages.AddLast(project))).Compiler;
        }
    }

    /// <summary>The tools for this lock and proof directory. Two projects that begin together wait for the same preparation.</summary>
    private async Task<(LiveTools? Tools, string? Problem)> ToolsAsync(VerifyOptions options, CancellationToken ct)
    {
        await _preparing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var name = options.LockPath + "\n" + options.ProofRoot;
            if (_tools.TryGetValue(name, out var known) && VerifyPipeline.StillFit(known, options))
            {
                return (known, null);
            }

            _tools.Remove(name);
            var (tools, problem) = await VerifyPipeline.PrepareAsync(options, Path.Combine(work, "lean-" + Interlocked.Increment(ref _generation).ToString(CultureInfo.InvariantCulture)), _gate, ct).ConfigureAwait(false);
            if (tools is not null)
            {
                _tools[name] = tools;
            }

            return (tools, problem);
        }
        finally
        {
            _preparing.Release();
        }
    }

    /// <param name="attempts">How often it is tried. Windows closes the files of a process that was ended only after its streams, and until then they cannot be deleted.</param>
    internal static void Remove(string directory, int attempts = 1)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A virus scanner or a dying child still holds a file. The service empties its directory when it starts the next time.
                if (attempt < attempts)
                {
                    Thread.Sleep(100);
                }
            }
        }
    }
}
