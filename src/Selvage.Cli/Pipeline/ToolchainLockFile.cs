using System.Text.Json;
using Selvage.Evidence;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// Reads the toolchain lock for every command. Either <paramref name="Lock"/> is set or
/// <paramref name="Failure"/> says why the file is not readable.
/// </summary>
public sealed record ToolchainLockFile(string Path, ToolchainLock? Lock, string Failure)
{
    /// <summary>The message without its code <see cref="Codes.ToolchainMismatch"/>.</summary>
    public string Message => $"The toolchain lock '{Path}' is not readable: {Failure}";

    public static async Task<ToolchainLockFile> ReadAsync(string path, CancellationToken ct = default)
    {
        try
        {
            return new(path, EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false)), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(path, null, e.Message);
        }
    }
}
