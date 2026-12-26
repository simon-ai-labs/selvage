namespace Selvage.Cli.Pipeline;

/// <summary>
/// The directories that builds make for themselves alone. Several builds of one project can run side by side, for example if two projects refer to it with different properties, so none of
/// them writes to a directory of another one. The last ones stay, because a build that is still running may read them; older ones are deleted.
/// </summary>
public static class BuildDirectories
{
    /// <summary>How many stay beside the one of this build.</summary>
    public const int Kept = 8;

    /// <summary>Deletes the older neighbours of a directory whose name is an identifier that a build made up, those with such a name as well. Beside any other directory nothing is deleted.</summary>
    public static void Clean(string own)
    {
        static bool MadeUp(string name) => name.Length == 32 && name.All(char.IsAsciiHexDigitLower);
        var directory = new DirectoryInfo(own);
        if (!MadeUp(directory.Name))
        {
            return;
        }

        foreach (var old in directory.Parent!.EnumerateDirectories().Where(d => d.Name != directory.Name && MadeUp(d.Name))
            .OrderByDescending(d => d.CreationTimeUtc).ThenBy(d => d.Name, StringComparer.Ordinal).Skip(Kept).ToList())
        {
            try
            {
                old.Delete(recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another build reads or deletes it. Nothing is taken from it any more, and the next build tries again.
            }
        }
    }
}
