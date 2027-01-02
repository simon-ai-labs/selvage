namespace Selvage.Cli.Pipeline;

/// <summary>
/// Reads the toolchain lock for every command. Either <paramref name="Lock"/> is set or
/// <paramref name="Failure"/> says why the file is not readable.
/// </summary>
public sealed record ToolchainLockFile(string Path, ToolchainLock? Lock, string Failure)
{
    public string Digest { get; init; } = "";

    /// <summary>The message without its code <see cref="Codes.ToolchainMismatch"/>.</summary>
    public string Message
    {
        [Verify]
        get
        {
            Spec.Ensures((string r) => r == "The toolchain lock '" + Path + "' is not readable: " + Failure);

            return $"The toolchain lock '{Path}' is not readable: {Failure}";
        }
    }

    /// <summary>
    /// The lock a command uses: the one of <c>--lock</c>, otherwise the one the packages put next to the tool.
    /// Where neither exists, as in a build of this repository, the option is missing.
    /// </summary>
    public static string Choose(Arguments a, string toolDirectory)
    {
        var bundled = System.IO.Path.Combine(toolDirectory, "toolchain.lock.json");
        return a.SinglePath(OptionNames.Lock) ?? (File.Exists(bundled) ? bundled : a.Required(OptionNames.Lock));
    }

    /// <summary>The digest of the text of a lock. Git may write other line endings; they change nothing.</summary>
    internal static string DigestOf(string text) => Hashing.Sha256Hex(text.ReplaceLineEndings("\n"));

    public static async Task<ToolchainLockFile> ReadAsync(string path, CancellationToken ct = default)
    {
        try
        {
            var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            return new(path, EvidenceJson.Read<ToolchainLock>(text), "") { Digest = DigestOf(text) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(path, null, e.Message);
        }
    }
}
