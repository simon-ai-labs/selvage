namespace Selvage.Cli.Pipeline;

/// <summary>Replaces a file as a whole: a reader sees the old or the new text, and after a failure the old one is there.</summary>
public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        // A link stays one: what it names is replaced.
        var target = new FileInfo(path) is { LinkTarget: not null } link ? link.ResolveLinkTarget(returnFinalTarget: true)!.FullName : path;
        // In the same directory, because only there a rename is one step.
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        try
        {
            if (File.Exists(target))
            {
                // A rename would replace a file that is set read-only.
                File.OpenHandle(target, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
                if (!OperatingSystem.IsWindows())
                {
                    // From the start, and not only afterwards: the file can hold keys, and its copy must never be open to more users.
                    options.UnixCreateMode = File.GetUnixFileMode(target);
                }
            }

            using (var file = new StreamWriter(temporary, options))
            {
                file.Write(text);
            }

            if (!OperatingSystem.IsWindows() && options.UnixCreateMode is { } mode)
            {
                // The umask may have taken some of the rights away.
                File.SetUnixFileMode(temporary, mode);
            }

            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            Delete(temporary);
        }
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The first failure is the one to report.
        }
    }
}
