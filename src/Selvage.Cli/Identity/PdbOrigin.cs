using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Selvage.Cli.Constants;

namespace Selvage.Cli.Identity;

/// <summary>
/// What the portable PDB says about the origin of a DLL: the checksum of every source file with code, and the options the
/// compiler ran with. It is compared with the sources and options the contract was read with. A DLL without a PDB
/// stays an assumption (A12); the theorem about its bytes does not depend on either.
/// </summary>
public static class PdbOrigin
{
    private static readonly Guid CompilationOptions = new("B5FEEC05-8CD0-4A83-96DA-466284BB4BD8");
    private static readonly Guid Sha1 = new("FF1816EC-AA5E-4D10-87F7-6F4963833460");
    private static readonly Guid Sha256 = new("8829D00F-11B8-4213-878B-770E8597AC16");

    /// <summary>The first difference between the PDB of the DLL and what was read, or null. Null also without a PDB that belongs to the DLL.</summary>
    /// <param name="compilerVersion">Version of the compiler of the SDK the project was read with; null if that SDK is not installed here.</param>
    public static string? Difference(string dll, Compilation compilation, string? compilerVersion)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(File.ReadAllBytes(dll), writable: false));
            if (!pe.TryOpenAssociatedPortablePdb(dll, p => File.Exists(p) ? new MemoryStream(File.ReadAllBytes(p), writable: false) : null, out var provider, out _))
            {
                return null;
            }

            using (provider)
            {
                var pdb = provider!.GetMetadataReader();
                return Option(Options(pdb), compilation, compilerVersion) ?? Source(pdb, compilation);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return $"its PDB cannot be read: {e.Message}";
        }
    }

    /// <summary>The version of the C# compiler in an SDK, as that compiler writes it into a PDB. Null if the SDK is not where the host looks for it.</summary>
    public static string? CompilerOf(string? sdkVersion)
        => Environment.GetEnvironmentVariable(EnvironmentVariables.DotnetRoot) is { Length: > 0 } root && sdkVersion is { Length: > 0 }
            && Path.Combine(root, "sdk", sdkVersion, "Roslyn", "bincore", "csc.dll") is var compiler && File.Exists(compiler)
                ? FileVersionInfo.GetVersionInfo(compiler).ProductVersion : null;

    /// <summary>The key and value pairs of the compiler. A value it leaves out is the default.</summary>
    private static Dictionary<string, string> Options(MetadataReader pdb)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var handle in pdb.GetCustomDebugInformation(EntityHandle.ModuleDefinition))
        {
            var information = pdb.GetCustomDebugInformation(handle);
            if (pdb.GetGuid(information.Kind) != CompilationOptions)
            {
                continue;
            }

            var parts = System.Text.Encoding.UTF8.GetString(pdb.GetBlobBytes(information.Value)).Split('\0');
            for (var i = 0; i + 1 < parts.Length; i += 2)
            {
                options[parts[i]] = parts[i + 1];
            }
        }

        return options;
    }

    /// <summary>The PDB can come from a build on another system, so both separators count.</summary>
    private static string FileName(string path) => path.Replace('\\', '/').Split('/')[^1];

    private static string? Option(Dictionary<string, string> built, Compilation compilation, string? compilerVersion)
    {
        if (built.Count == 0)
        {
            return null; // Another compiler than Roslyn, or one older than this part of the format.
        }

        static string Defines(IEnumerable<string> names) => string.Join(", ", names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        var parse = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
        (string Name, string Built, string? Read)[] options =
        [
            ("compiler version", built.GetValueOrDefault("compiler-version", ""), compilerVersion),
            ("C# version", built.GetValueOrDefault("language-version", ""), parse.LanguageVersion.MapSpecifiedToEffectiveVersion().ToDisplayString()),
            ("arithmetic", built.GetValueOrDefault("checked") == "True" ? "checked" : "unchecked", compilation.Options is CSharpCompilationOptions { CheckOverflow: true } ? "checked" : "unchecked"),
            ("preprocessor symbols", Defines(built.GetValueOrDefault("define", "").Split(',')), Defines(parse.PreprocessorSymbolNames)),
        ];
        return options.Where(o => o.Read is not null && o.Built != o.Read)
            .Select(o => $"it was compiled with the {o.Name} '{o.Built}', the project was read with '{o.Read}'").FirstOrDefault();
    }

    /// <summary>
    /// Every C# file the compiler wrote into the PDB has to be one that was read, byte for byte. The path does not count: a build can
    /// map it. A file without a checksum is one that <c>#line</c> names; the compiler never read it. A file of assembly attributes alone is
    /// left out as well.
    /// </summary>
    private static string? Source(MetadataReader pdb, Compilation compilation)
    {
        var read = compilation.SyntaxTrees.Where(t => File.Exists(t.FilePath)).Select(t => File.ReadAllBytes(t.FilePath)).ToList();
        var known = new Dictionary<Guid, HashSet<string>>
        {
            [Sha256] = read.Select(b => Convert.ToHexString(SHA256.HashData(b))).ToHashSet(StringComparer.Ordinal),
#pragma warning disable CA5350 // The older of the two checksums the compiler can write; it is compared here, not chosen.
            [Sha1] = read.Select(b => Convert.ToHexString(SHA1.HashData(b))).ToHashSet(StringComparer.Ordinal),
#pragma warning restore CA5350
        };
        // The SDK writes version and source revision into a file of assembly attributes. They change without any code.
        var attributes = compilation.SyntaxTrees.Where(t => t.GetRoot() is CompilationUnitSyntax { Members.Count: 0 } unit && unit.Usings.All(u => !u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)))
            .Select(t => FileName(t.FilePath)).ToHashSet(StringComparer.Ordinal);
        foreach (var handle in pdb.Documents)
        {
            var document = pdb.GetDocument(handle);
            var name = pdb.GetString(document.Name);
            if (document.Hash.IsNil || attributes.Contains(FileName(name)) || !name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!known.TryGetValue(pdb.GetGuid(document.HashAlgorithm), out var checksums) || !checksums.Contains(Convert.ToHexString(pdb.GetBlobBytes(document.Hash))))
            {
                return $"it was compiled from another state of '{FileName(name)}' than the one the rules were read from";
            }
        }

        return null;
    }
}
