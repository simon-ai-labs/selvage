namespace Selvage.Backend.Lean;

/// <summary>
/// Counts the processes that <see cref="ProcessRunner"/> starts on behalf of the code between <see cref="Begin"/> and the end of the object, also across
/// <c>await</c>. Work that runs side by side does not count for each other. A process counts for the innermost count and for those around it.
/// </summary>
public sealed class ProcessCount : IDisposable
{
    private static readonly AsyncLocal<ProcessCount?> Current = new();
    private readonly ProcessCount? _around = Current.Value;
    private int _count;

    private ProcessCount()
    {
    }

    public int Count => Volatile.Read(ref _count);

    public static ProcessCount Begin() => Current.Value = new ProcessCount();

    public void Dispose() => Current.Value = _around;

    internal static void Started()
    {
        for (var count = Current.Value; count is not null; count = count._around)
        {
            Interlocked.Increment(ref count._count);
        }
    }
}
