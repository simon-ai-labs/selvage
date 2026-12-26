using Microsoft.CodeAnalysis.Text;

namespace Selvage.Cli.Identity;

/// <summary>
/// What the portable PDB says about the origin of a DLL: the checksum of every source file with code, and the options the
/// compiler ran with. It is compared with the sources and options the contract was read with. Without a PDB nothing ties the
/// DLL to the sources, so it is refused where rules are proven. Where only existing evidence is decided on, it stays an assumption (A12).
/// </summary>
public static class PdbOrigin
{
    /// <summary>What stands in a message for a DLL or project without a code page.</summary>
    private const string NoCodePage = "none";

    private const string NoPdb = "there is no portable PDB of it next to it or inside it, so nothing says which sources it was compiled from. Build it with DebugType portable or embedded and keep the PDB with it";
    private const string NoOptions = "its PDB does not record the options of the compiler, so nothing says how it was compiled. Build it with the compiler of the .NET SDK";

    /// <summary>
    /// The PDB records the name of a code page, not its number. These are all names of .NET that two code pages have. The lists of .NET
    /// (<see cref="Encoding.GetEncodings"/>) do not hold every page, so a test compares this table with all numbers.
    /// </summary>
    private static readonly Dictionary<string, int[]> SharedNames = new(StringComparer.Ordinal) { ["euc-jp"] = [20932, 51932], ["iso-2022-jp"] = [50220, 50222] };

    private static readonly Guid CompilationOptions = new("B5FEEC05-8CD0-4A83-96DA-466284BB4BD8");
    private static readonly Guid Sha1 = new("FF1816EC-AA5E-4D10-87F7-6F4963833460");
    private static readonly Guid Sha256 = new("8829D00F-11B8-4213-878B-770E8597AC16");
    private static readonly Guid Sha384 = new("D99CFEB1-8C43-444A-8A6C-B61269D2A0BF");
    private static readonly Guid Sha512 = new("EF2D1AFC-6550-46D6-B14B-D70AFE9A5566");

    /// <summary>The first difference between the PDB of the DLL and what was read, or null.</summary>
    /// <param name="required">Whether it is a difference too if no portable PDB belongs to the DLL, or one without the options of the compiler. If not, only what is there is compared.</param>
    /// <param name="compilerVersion">Version of the compiler of the SDK the project was read with; null if that SDK is not installed here.</param>
    /// <param name="codePage">The code page the project names for its source files; null if it names none.</param>
    /// <param name="ownCompilation">Whether the DLL is known to come from the command line that was read. The number of the code page is then known as well.</param>
    public static string? Difference(string dll, Compilation compilation, string? compilerVersion, Encoding? codePage = null, bool ownCompilation = false, bool required = false)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(File.ReadAllBytes(dll), writable: false));
            if (!pe.TryOpenAssociatedPortablePdb(dll, p => File.Exists(p) ? new MemoryStream(File.ReadAllBytes(p), writable: false) : null, out var provider, out _))
            {
                return required ? NoPdb : null;
            }

            using (provider)
            {
                var pdb = provider!.GetMetadataReader();
                var read = compilation.SyntaxTrees.Where(t => File.Exists(t.FilePath)).Select(t => new SourceFile(t.FilePath, File.ReadAllBytes(t.FilePath), Generated: false)).ToList();
                var options = Options(pdb);
                if (required && options.Count == 0)
                {
                    return NoOptions;
                }

                return Option(options, compilation, compilerVersion, codePage?.WebName, read) ?? Source(pdb, compilation, read)
                    ?? (ownCompilation || options.Count == 0 ? null : SharedName(codePage, read));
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

            var parts = Encoding.UTF8.GetString(pdb.GetBlobBytes(information.Value)).Split('\0');
            for (var i = 0; i + 1 < parts.Length; i += 2)
            {
                options[parts[i]] = parts[i + 1];
            }
        }

        return options;
    }

    /// <summary>The PDB can come from a build on another system, so both separators count.</summary>
    private static string FileName(string path) => path.Replace('\\', '/').Split('/')[^1];

    private static string? Option(Dictionary<string, string> built, Compilation compilation, string? compilerVersion, string? codePage, IReadOnlyList<SourceFile> files)
    {
        if (built.Count == 0)
        {
            return null; // Another compiler than Roslyn, or one older than this part of the format.
        }

        static string Defines(IEnumerable<string> names) => string.Join(", ", names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        var parse = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
        var compiledIn = built.GetValueOrDefault("default-encoding", NoCodePage);
        var readIn = codePage ?? NoCodePage;

        // Without a code page the compiler tries UTF-8 first, so naming UTF-8 changes nothing for a file that is UTF-8.
        if ((compiledIn, readIn) is (NoCodePage, "utf-8") or ("utf-8", NoCodePage) && files.All(f => SourceFile.IsUnicode(f.Bytes)))
        {
            readIn = compiledIn;
        }

        (string Name, string Built, string? Read)[] options =
        [
            ("compiler version", built.GetValueOrDefault("compiler-version", ""), compilerVersion),
            ("C# version", built.GetValueOrDefault("language-version", ""), parse.LanguageVersion.MapSpecifiedToEffectiveVersion().ToDisplayString()),
            ("arithmetic", built.GetValueOrDefault("checked") == "True" ? "checked" : "unchecked", compilation.Options is CSharpCompilationOptions { CheckOverflow: true } ? "checked" : "unchecked"),
            ("preprocessor symbols", Defines(built.GetValueOrDefault("define", "").Split(',')), Defines(parse.PreprocessorSymbolNames)),
            ("code page", compiledIn, readIn),
        ];
        return options.Where(o => o.Read is not null && o.Built != o.Read)
            .Select(o => $"it was compiled with the {o.Name} '{o.Built}', the project was read with '{o.Read}'").FirstOrDefault();
    }

    /// <summary>The same name is no agreement if it stands for two code pages and one of the files has other characters in the other page.</summary>
    private static string? SharedName(Encoding? codePage, IReadOnlyList<SourceFile> files)
    {
        if (codePage is null || !SharedNames.TryGetValue(codePage.WebName, out var pages))
        {
            return null;
        }

        static string Text(SourceFile file, Encoding page) => file.Text(page, page, SourceHashAlgorithm.Sha256).ToString();
        return files.FirstOrDefault(f => pages.Any(p => Text(f, Encoding.GetEncoding(p)) != Text(f, codePage))) is { } file
            ? $"its PDB names the code page '{codePage.WebName}', which can be {string.Join(" or ", pages)}, and '{FileName(file.Path)}' has other characters in one than in the other"
            : null;
    }

    /// <summary>
    /// Every C# file the compiler wrote into the PDB has to be one that was read, byte for byte. The path does not count: a build can
    /// map it. A file without a checksum is one that <c>#line</c> names; the compiler never read it. A file of assembly attributes alone is
    /// left out as well. A checksum of an algorithm that is not known here compares nothing, so it is a difference.
    /// </summary>
    private static string? Source(MetadataReader pdb, Compilation compilation, IReadOnlyList<SourceFile> read)
    {
        var known = new Dictionary<Guid, HashSet<string>>
        {
            [Sha256] = read.Select(f => Convert.ToHexString(SHA256.HashData(f.Bytes))).ToHashSet(StringComparer.Ordinal),
            [Sha384] = read.Select(f => Convert.ToHexString(SHA384.HashData(f.Bytes))).ToHashSet(StringComparer.Ordinal),
            [Sha512] = read.Select(f => Convert.ToHexString(SHA512.HashData(f.Bytes))).ToHashSet(StringComparer.Ordinal),
#pragma warning disable CA5350 // The oldest of the checksums the compiler can write; it is compared here, not chosen.
            [Sha1] = read.Select(f => Convert.ToHexString(SHA1.HashData(f.Bytes))).ToHashSet(StringComparer.Ordinal),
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

            if (!known.TryGetValue(pdb.GetGuid(document.HashAlgorithm), out var checksums))
            {
                return $"its PDB records the checksum of '{FileName(name)}' with an algorithm that this version of Selvage does not know";
            }

            if (!checksums.Contains(Convert.ToHexString(pdb.GetBlobBytes(document.Hash))))
            {
                return $"it was compiled from another state of '{FileName(name)}' than the one the rules were read from";
            }
        }

        return null;
    }
}
