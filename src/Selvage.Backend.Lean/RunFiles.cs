namespace Selvage.Backend.Lean;

/// <summary>A file or directory that a command needs cannot be used. The command line turns it into a message. It is no <see cref="IOException"/>, so that no step takes it for one and goes on without the file.</summary>
public sealed class RunFileException(string path, Exception cause) : Exception($"'{path}' cannot be used: {cause.Message}", cause);

/// <summary>The files and directories of a run. A step that the file system refuses ends the command with the path and the reason.</summary>
public static class RunFiles
{
    public static async Task<T> UseAsync<T>(string path, Func<string, Task<T>> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        try
        {
            return await step(path).ConfigureAwait(false);
        }
        catch (Exception e) when (e.IsFileFailure)
        {
            throw new RunFileException(path, e);
        }
    }

    public static Task UseAsync(string path, Func<string, Task> step) => UseAsync(path, async file =>
    {
        await step(file).ConfigureAwait(false);
        return true;
    });

    public static T Use<T>(string path, Func<string, T> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        try
        {
            return step(path);
        }
        catch (Exception e) when (e.IsFileFailure)
        {
            throw new RunFileException(path, e);
        }
    }

    public static void Use(string path, Action<string> step) => Use(path, file =>
    {
        step(file);
        return true;
    });

    public static Task WriteAsync(string path, string text, CancellationToken ct) => UseAsync(path, file => File.WriteAllTextAsync(file, text, ct));

    public static Task WriteLinesAsync(string path, IEnumerable<string> lines, CancellationToken ct) => UseAsync(path, file => File.WriteAllLinesAsync(file, lines, ct));

    public static Task<string> ReadAsync(string path, CancellationToken ct) => UseAsync(path, file => File.ReadAllTextAsync(file, ct));

    public static void Delete(string path) => Use(path, File.Delete);

    /// <returns>The full path.</returns>
    public static string CreateDirectory(string path) => Use(path, directory => Directory.CreateDirectory(directory).FullName);
}
