namespace Selvage.Backend.Lean;

/// <summary>
/// The places for Lean processes that all runs on a machine share (ADR-15). Each is an empty file, and whoever holds it open has the place. The system closes it when the process ends,
/// however it ends, so nothing has to be cleared away after a crash. Nobody reads these files.
/// </summary>
/// <param name="directory">Below the home of Selvage.</param>
/// <param name="count">Only the first so many places are used.</param>
public sealed class JobSlots(string directory, int count, TextWriter output)
{
    /// <summary>A proof often takes less than a second, so a free place is looked for more often than a lock.</summary>
    private static readonly TimeSpan Again = TimeSpan.FromMilliseconds(50);

    private readonly Lock _lock = new();
    private int _running;
    private bool _unusable;

    /// <summary>A free place, or null if there is none now. If the directory cannot be used, that is said once, and every place is free.</summary>
    public IDisposable? TryEnter()
    {
        lock (_lock)
        {
            return Free();
        }
    }

    /// <summary>
    /// Waits for a place. A run without a Lean process of its own never waits: otherwise a build that hangs, or was suspended in another terminal, would stop this one.
    /// </summary>
    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            lock (_lock)
            {
                if ((Free() ?? (_running == 0 ? Enter(null) : null)) is { } slot)
                {
                    return slot;
                }
            }

            await Task.Delay(Again, ct).ConfigureAwait(false);
        }
    }

    private Slot? Free()
    {
        try
        {
            if (!_unusable)
            {
                Directory.CreateDirectory(directory);
            }

            for (var i = 0; i < count && !_unusable; i++)
            {
                if (Open(Path.Combine(directory, i.ToString(CultureInfo.InvariantCulture))) is { } file)
                {
                    return Enter(file);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _unusable = true;
            output.WriteLine($"Selvage: '{directory}' cannot be used, so this run does not see how many proofs others are checking: {e.Message}");
        }

        return _unusable ? Enter(null) : null;
    }

    /// <summary>Null if somebody holds it.</summary>
    private static FileStream? Open(string file)
    {
        try
        {
            return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) when (File.Exists(file))
        {
            return null;
        }
    }

    private Slot Enter(FileStream? file)
    {
        _running++;
        return new Slot(this, file);
    }

    private sealed class Slot(JobSlots slots, FileStream? file) : IDisposable
    {
        public void Dispose()
        {
            file?.Dispose();
            lock (slots._lock)
            {
                slots._running--;
            }
        }
    }
}
