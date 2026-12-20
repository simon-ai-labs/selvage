using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Sizzle.Evidence;

/// <summary>Technische Bindung eines Auftrags an die geprueften Bytes (subject.json).</summary>
public sealed record SubjectIdentity
{
    [JsonRequired] public string AssemblyName { get; init; } = "";
    [JsonRequired] public string AssemblySha256 { get; init; } = "";

    /// <summary>Modulkennung. Sie allein genuegt nicht als Identitaet; massgeblich ist der Digest.</summary>
    [JsonRequired] public string Mvid { get; init; } = "";
    [JsonRequired] public string Signature { get; init; } = "";
    [JsonRequired] public string MethodToken { get; init; } = "";
    [JsonRequired] public string TargetFramework { get; init; } = "";
    [JsonRequired] public string Configuration { get; init; } = "";

    /// <summary>Dateiname und SHA-256 aller gebundenen Referenzen, nach Namen sortiert.</summary>
    [JsonRequired] public SortedDictionary<string, string> References { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>Identitaet der Werkzeuge, mit denen ein Nachweis entstand.</summary>
public sealed record ToolIdentity
{
    [JsonRequired] public string LeanCilVersion { get; init; } = "";
    [JsonRequired] public string LeanCilRevision { get; init; } = "";
    [JsonRequired] public string LeanToolchain { get; init; } = "";
    [JsonRequired] public string SizzleVersion { get; init; } = "";
}

/// <summary>Festgelegter Werkzeugstand (eng/toolchain.lock.json).</summary>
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

    /// <summary>Version des lokal gebauten Pakets. Entwicklungspakete tragen einen Zeitstempel.</summary>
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
/// Deterministische Schluesselbildung (Abschnitt 16, Identitaet und Cache). Jedes Feld wird mit
/// Namen und Laenge kodiert, die Felder sind nach Namen sortiert, alles ist UTF-8. Zwei
/// verschiedene Eingabemengen koennen so nicht durch Verkettung denselben Strom ergeben.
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
                throw new ArgumentException("Doppeltes Schluesselfeld: " + field.Key, nameof(fields));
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

    /// <summary>Digest eines Verzeichnisbaums: sortierte relative Pfade mit '/' und Dateidigests.</summary>
    public static string TreeSha256(string root, Func<string, bool> include)
    {
        var entries = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(p => (Relative: Path.GetRelativePath(root, p).Replace('\\', '/'), Full: p))
            .Where(e => include(e.Relative))
            .OrderBy(e => e.Relative, StringComparer.Ordinal)
            .Select(e => new KeyValuePair<string, string>(e.Relative, Sha256File(e.Full)));
        return CacheKey(entries);
    }

    /// <summary>Liest eine Digestdatei im Format von sha256sum: Pfade relativ zur Datei.</summary>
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
                throw new FormatException("Keine sha256sum-Zeile: " + line);
            }

            var digest = line[..64];
            if (!digest.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
            {
                throw new FormatException("Digest ist kein SHA-256 in Kleinbuchstaben: " + line);
            }

            var name = line[66..].Replace('\\', '/');
            if (!result.TryAdd(name, digest))
            {
                throw new FormatException("Doppelter Eintrag in der Digestdatei: " + name);
            }
        }

        return result;
    }
}
