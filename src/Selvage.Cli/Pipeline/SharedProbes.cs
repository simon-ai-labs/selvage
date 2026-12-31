namespace Selvage.Cli.Pipeline;

/// <summary>
/// Child processes that run the methods of several rules one after the other (ADR-53). Only a clean answer of them counts. Everything else is observed again in a process of its own, so what a
/// user sees never comes from a child that ran another rule before.
/// </summary>
public sealed class SharedProbes : IDisposable
{
    /// <summary>The load contexts of a child are never unloaded, so it is replaced after this many jobs.</summary>
    public const int MostJobs = 50;

    private readonly ConcurrentBag<ProbeChildren> _free = [];
    private int _started;

    /// <summary>How many children were started.</summary>
    public int Started => _started;

    /// <summary>Observes with shared children first, and without them if that answer is not clean.</summary>
    /// <param name="observe">One complete observation. It gets null for processes of its own.</param>
    /// <param name="isClean">Whether the observation is complete and found nothing.</param>
    public async Task<T> ObserveAsync<T>(Func<ProbeChildren?, Task<T>> observe, Func<T, bool> isClean)
    {
        ArgumentNullException.ThrowIfNull(observe);
        ArgumentNullException.ThrowIfNull(isClean);
        var children = _free.TryTake(out var free) ? free : new ProbeChildren(() => Interlocked.Increment(ref _started));
        var clean = false;
        try
        {
            var first = await observe(children).ConfigureAwait(false);
            clean = isClean(first);
            if (clean)
            {
                return first;
            }
        }
        finally
        {
            if (clean)
            {
                _free.Add(children);
            }
            else
            {
                children.Dispose();
            }
        }

        return await observe(null).ConfigureAwait(false);
    }

    public void Dispose()
    {
        while (_free.TryTake(out var children))
        {
            children.Dispose();
        }
    }
}

/// <summary>One child for each JIT mode: the mode is fixed when a process starts. Used by one rule at a time.</summary>
/// <param name="started">Called for each child that is started.</param>
public sealed class ProbeChildren(Action started) : IDisposable
{
    internal const string End = "end ";

    /// <summary>One job, as a line for the child.</summary>
    /// <param name="Mark">Stands before every line of the answer. What a method writes to the output itself, also later from a thread it left behind, does not have it.</param>
    /// <param name="Arguments">The arguments of <see cref="Prober.RunChild"/>.</param>
    internal sealed record Job(string Mark, IReadOnlyList<string> Arguments);

    private sealed class Child(Process process) : IDisposable
    {
        public Process Process => process;

        public int Jobs { get; set; }

        public void Dispose()
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It has ended by itself.
            }

            process.Dispose();
        }
    }

    private readonly Dictionary<bool, Child> _children = [];

    /// <summary>Gives the job to the child of this mode.</summary>
    /// <returns>The lines of the answer, or why there is none. After that the children are of no more use.</returns>
    internal async Task<(string[]? Lines, string? Error)> RunAsync(IReadOnlyList<string> arguments, string workDirectory, TimeSpan timeout, bool optimised, IReadOnlyDictionary<string, string?> settings, CancellationToken ct)
    {
        if (_children.TryGetValue(optimised, out var child) && child.Jobs >= SharedProbes.MostJobs)
        {
            _children.Remove(optimised);
            child.Dispose();
            child = null;
        }

        if (child is null)
        {
            if (Prober.StartServer(workDirectory, settings) is not { } process)
            {
                return (null, "The probe process could not be started.");
            }

            started();
            _children[optimised] = child = new Child(process);
        }

        child.Jobs++;
        var mark = Guid.NewGuid().ToString("N");
        var lines = new List<string>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await child.Process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Job(mark, arguments)).AsMemory(), limit.Token).ConfigureAwait(false);
            await child.Process.StandardInput.FlushAsync(limit.Token).ConfigureAwait(false);
            while (await child.Process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line && line.StartsWith(mark, StringComparison.Ordinal))
            {
                var text = line[mark.Length..];
                if (text.StartsWith(End, StringComparison.Ordinal))
                {
                    return text == End + "0" ? ([.. lines], null) : (null, "The probe process failed.");
                }

                lines.Add(text);
            }

            return (null, "The probe process ended, or something else wrote to its output.");
        }
        catch (IOException e)
        {
            return (null, "The probe process ended: " + e.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, "The probe process exceeded its time budget.");
        }
    }

    public void Dispose()
    {
        foreach (var child in _children.Values)
        {
            child.Dispose();
        }

        _children.Clear();
    }
}
