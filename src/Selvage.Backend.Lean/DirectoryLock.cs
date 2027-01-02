namespace Selvage.Backend.Lean;

/// <summary>Lets one process at a time work in a directory below the home of Selvage. Builds that run side by side wait for each other.</summary>
public static class DirectoryLock
{
    /// <param name="path">A file that only one process can hold open; the others wait until it is released.</param>
    /// <param name="waiting">Said once, if there is a wait.</param>
    public static async Task<FileStream> EnterAsync(string path, string waiting, TextWriter output, CancellationToken ct = default)
    {
        for (var said = false; ; said = true)
        {
            if (ExclusiveFile.TryOpen(path) is { } held)
            {
                return held;
            }

            if (!said)
            {
                output.WriteLine(waiting);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
        }
    }
}
