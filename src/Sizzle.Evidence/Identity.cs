using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Sizzle.Evidence;

/// <summary>Technical binding of a job to the checked bytes (subject.json).</summary>
public sealed record SubjectIdentity
{
    [JsonRequired] public string AssemblyName { get; init; } = "";
    [JsonRequired] public string AssemblySha256 { get; init; } = "";

    /// <summary>Module identifier. On its own it is not sufficient as an identity; the digest is authoritative.</summary>
    [JsonRequired] public string Mvid { get; init; } = "";
    [JsonRequired] public string Signature { get; init; } = "";
    [JsonRequired] public string MethodToken { get; init; } = "";
    [JsonRequired] public string TargetFramework { get; init; } = "";
    [JsonRequired] public string Configuration { get; init; } = "";

    /// <summary>File name and SHA-256 of all bound references, sorted by name.</summary>
    [JsonRequired] public SortedDictionary<string, string> References { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>Identity of the tools that produced a piece of evidence.</summary>
public sealed record ToolIdentity
{
    [JsonRequired] public string LeanCilVersion { get; init; } = "";
    [JsonRequired] public string LeanCilRevision { get; init; } = "";
    [JsonRequired] public string LeanToolchain { get; init; } = "";
    [JsonRequired] public string SizzleVersion { get; init; } = "";
}

/// <summary>Pinned toolchain state (eng/toolchain.lock.json).</summary>
public sealed record ToolchainLock
{
    public const string SchemaId = "sizzle.toolchain-lock/1";

    [JsonRequired] public string Schema { get; init; } = "";
    [JsonRequired] public LockedLeanCil LeanCil { get; init; } = new();
    [JsonRequired] public string LeanToolchain { get; init; } = "";
    public string? Lake { get; init; }
    [JsonRequired] public LockedSdk VerifierSdk { get; init; } = new();
    [JsonRequired] public LockedPlatform Platform { get; init; } = new();
    [JsonRequired] public List<string> AllowedAxioms { get; init; } = [];
    [JsonRequired] public int VerifyReportSchema { get; init; }
    [JsonRequired] public List<string> ManifestSchemas { get; init; } = [];
    public string? Notes { get; init; }
}

public sealed record LockedLeanCil
{
    [JsonRequired] public string Repository { get; init; } = "";
    [JsonRequired] public string Revision { get; init; } = "";
    [JsonRequired] public string License { get; init; } = "";
    public string? PackageId { get; init; }

    /// <summary>Version of the locally built package. Development packages carry a timestamp.</summary>
    public string? PackageVersion { get; init; }
    public string? PackageSha256 { get; init; }
}

public sealed record LockedSdk
{
    [JsonRequired] public string Version { get; init; } = "";
    [JsonRequired] public string RollForward { get; init; } = "";
    public string? ResolvedVersion { get; init; }
}

public sealed record LockedPlatform
{
    [JsonRequired] public string Os { get; init; } = "";
    [JsonRequired] public string Architecture { get; init; } = "";
    public string? Image { get; init; }
}

/// <summary>
/// Deterministic key derivation (section 16, identity and cache). Every field is encoded with
/// its name and length, the fields are sorted by name, everything is UTF-8. Two
/// different input sets therefore cannot yield the same stream by concatenation.
/// </summary>
public static class Hashing
{
    public const string KeyVersion = "sizzle.cache-key/1";

    public static string Sha256Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static string Sha256Hex(string text) => Sha256Hex(Encoding.UTF8.GetBytes(text));

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string CacheKey(IEnumerable<KeyValuePair<string, string>> fields)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, KeyVersion);
        string? previous = null;
        foreach (var field in fields.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            if (field.Key == previous)
            {
                throw new ArgumentException("Duplicate key field: " + field.Key, nameof(fields));
            }

            previous = field.Key;
            Append(hash, field.Key);
            Append(hash, field.Value);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> length = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(length, bytes.LongLength);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }

    /// <summary>Digest of a directory tree: sorted relative paths with '/' and file digests.</summary>
    public static string TreeSha256(string root, Func<string, bool> include)
    {
        var entries = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(p => (Relative: Path.GetRelativePath(root, p).Replace('\\', '/'), Full: p))
            .Where(e => include(e.Relative))
            .OrderBy(e => e.Relative, StringComparer.Ordinal)
            .Select(e => new KeyValuePair<string, string>(e.Relative, Sha256File(e.Full)));
        return CacheKey(entries);
    }

    /// <summary>Reads a digest file in sha256sum format: paths relative to the file.</summary>
    public static SortedDictionary<string, string> ParseDigestFile(string text)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Length < 67 || line[64] != ' ' || (line[65] != ' ' && line[65] != '*'))
            {
                throw new FormatException("Not a sha256sum line: " + line);
            }

            var digest = line[..64];
            if (!digest.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
            {
                throw new FormatException("Digest is not a lowercase SHA-256: " + line);
            }

            var name = line[66..].Replace('\\', '/');
            if (!result.TryAdd(name, digest))
            {
                throw new FormatException("Duplicate entry in the digest file: " + name);
            }
        }

        return result;
    }
}
