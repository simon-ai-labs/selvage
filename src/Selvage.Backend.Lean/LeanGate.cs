namespace Selvage.Backend.Lean;

/// <summary>
/// Limits how many Lean processes a run has at once, because of their memory. Everything else of a rule needs little of it and does not wait here. The time of the wait is no part
/// of the time limit of a process: the place is taken before it starts.
/// </summary>
/// <param name="places">How many of them this run may have.</param>
/// <param name="machine">The places all runs of the machine share. Null: this run looks only at itself.</param>
public sealed class LeanGate(int places, JobSlots? machine = null)
{
    private readonly SemaphoreSlim _places = new(places, places);

    /// <summary>How many there are.</summary>
    public int Places { get; } = places;

    /// <summary>Waits for a place. Disposing the result gives it back.</summary>
    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        await _places.WaitAsync(ct).ConfigureAwait(false);
        IDisposable? slot = null;
        try
        {
            slot = machine is null ? null : await machine.EnterAsync(ct).ConfigureAwait(false);
            ProcessCount.Waited(watch.ElapsedMilliseconds);
            return new Place(_places, slot);
        }
        catch (OperationCanceledException)
        {
            _places.Release();
            throw;
        }
    }

    private sealed class Place(SemaphoreSlim places, IDisposable? slot) : IDisposable
    {
        public void Dispose()
        {
            slot?.Dispose();
            places.Release();
        }
    }
}
