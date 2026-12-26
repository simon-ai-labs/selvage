using Microsoft.CodeAnalysis.Text;

namespace Selvage.Cli.Identity;

/// <summary>
/// What the portable PDB says about the origin of a DLL: how many source files the compiler read, the checksum of each, and the options it
/// ran with. It is compared with the sources and options the contract was read with. Without a PDB nothing ties the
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

    /// <summary>The checksums the compiler can write, by the identifier the PDB has for them.</summary>
    private static readonly Dictionary<Guid, Func<byte[], byte[]>> Checksums = new()
    {
        [new("8829D00F-11B8-4213-878B-770E8597AC16")] = SHA256.HashData,
        [new("D99CFEB1-8C43-444A-8A6C-B61269D2A0BF")] = SHA384.HashData,
        [new("EF2D1AFC-6550-46D6-B14B-D70AFE9A5566")] = SHA512.HashData,
#pragma warning disable CA5350 // The oldest of them; it is compared here, not chosen.
        [new("FF1816EC-AA5E-4D10-87F7-6F4963833460")] = SHA1.HashData,
#pragma warning restore CA5350
    };

    /// <summary>The first difference between the PDB of the DLL and what was read, or null.</summary>
    /// <param name="required">Whether it is a difference too if no portable PDB belongs to the DLL, or one without the options of the compiler. If not, only what is there is compared.</param>
    /// <param name="compilerVersion">Version of the compiler of the SDK the project was read with; null if that SDK is not installed here.</param>
    /// <param name="codePage">The code page the project names for its source files; null if it names none.</param>
    /// <param name="ownCompilation">Whether the DLL is known to come from the command line that was read. The number of the code page is then known as well.</param>
    /// <param name="bytes">The DLL as the caller read it, so that the answer is about these bytes; null to read the file here.</param>
    public static string? Difference(string dll, Compilation compilation, string? compilerVersion, Encoding? codePage = null, bool ownCompilation = false, bool required = false, byte[]? bytes = null)
    {
        try
        {
            var image = bytes ?? File.ReadAllBytes(dll);
            using var pe = new PEReader(new MemoryStream(image, writable: false));
            if (!pe.TryOpenAssociatedPortablePdb(dll, p => File.Exists(p) ? new MemoryStream(File.ReadAllBytes(p), writable: false) : null, out var provider, out _))
            {
                return required ? NoPdb : null;
            }

            using (provider)
            {
                var pdb = provider!.GetMetadataReader();
                var options = Options(pdb);
                int? count = int.TryParse(options.GetValueOrDefault("source-file-count"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
                if (required && count is null)
                {
                    return NoOptions;
                }

                var read = new List<SourceFile>();
                foreach (var tree in compilation.SyntaxTrees)
                {
                    if (AsParsed(tree) is not { } file)
                    {
                        return $"'{FileName(tree.FilePath)}' was changed after the rules had been read from it";
                    }

                    read.Add(file);
                }

                return Option(options, compilation, compilerVersion, codePage?.WebName, read) ?? Source(pdb, image, compilation, read, count)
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

    /// <summary>The file of a tree, or null if it is no longer the one that was parsed. What is compared with the PDB has to be what the rules were read from.</summary>
    private static SourceFile? AsParsed(SyntaxTree tree)
    {
        if (!File.Exists(tree.FilePath))
        {
            return null;
        }

        var file = new SourceFile(tree.FilePath, File.ReadAllBytes(tree.FilePath), Generated: false);
        var text = tree.GetText();
        return file.Text(null, Encoding.UTF8, text.ChecksumAlgorithm).GetChecksum().SequenceEqual(text.GetChecksum()) ? file : null;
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
    /// The files the compiler read have to be those the rules were read from, byte for byte and each once. The compiler writes them as the first
    /// documents of the PDB and says how many they are (MetadataWriter.BuildMetadataAndIL and source-file-count in Roslyn). What follows is no source
    /// file: a template that <c>#line</c> or <c>#pragma checksum</c> names, or another file that was embedded. The path does not count: a build can map it.
    /// A file of assembly attributes may have other values, see <see cref="WithValuesOf"/>. A tool that writes the PDB again can leave documents out;
    /// then nothing says what was compiled from these files. A checksum of an algorithm that is not known here compares nothing, so it is a difference.
    /// </summary>
    private static string? Source(MetadataReader pdb, byte[] image, Compilation compilation, List<SourceFile> read, int? count)
    {
        var trees = compilation.SyntaxTrees.ToList();
        var known = Checksums.ToDictionary(c => c.Key, c => read.Select(f => Convert.ToHexString(c.Value(f.Bytes))).ToList());
        var left = Enumerable.Range(0, read.Count).ToList();
        foreach (var document in pdb.Documents.Take(count ?? int.MaxValue).Select(pdb.GetDocument).Where(d => !d.Hash.IsNil))
        {
            var name = FileName(pdb.GetString(document.Name));
            var algorithm = pdb.GetGuid(document.HashAlgorithm);
            if (!known.TryGetValue(algorithm, out var checksums))
            {
                return $"its PDB records the checksum of '{name}' with an algorithm that this version of Selvage does not know";
            }

            var compiled = Convert.ToHexString(pdb.GetBlobBytes(document.Hash));
            var same = left.FindIndex(i => checksums[i] == compiled);
            if (same < 0)
            {
                same = left.FindIndex(i => IsAttributesAlone(trees[i]) && WithValuesOf(image, compilation, trees[i], read[i].Bytes).Any(f => Convert.ToHexString(Checksums[algorithm](f)) == compiled));
            }

            if (same < 0)
            {
                return $"it was compiled from another state of '{name}' than the one the rules were read from";
            }

            left.RemoveAt(same);
        }

        var unlisted = left.Count > 0 ? FileName(read[left[0]].Path) : null;
        if (count is { } number && number != read.Count)
        {
            return $"it was compiled from {number} source file{(number == 1 ? "" : "s")}, the rules were read from {read.Count}" + (unlisted is null ? "" : $", for example '{unlisted}', which its PDB does not list");
        }

        return unlisted is null ? null
            : $"its PDB does not list '{unlisted}', so what was compiled from this file is not known. A tool that rewrites the DLL after the compiler can leave files out";
    }

    /// <summary>Whether a file holds nothing but attributes of the assembly.</summary>
    private static bool IsAttributesAlone(SyntaxTree tree)
        => tree.GetRoot() is CompilationUnitSyntax { Members.Count: 0 } unit && unit.Usings.All(u => !u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword));

    /// <summary>
    /// What the file would hold if the DLL had been compiled from it with other values only. The SDK writes version and source revision into the attributes
    /// of the assembly, so for a DLL of another commit the file is another one, and no rule depends on it. The strings in the attributes that describe the
    /// assembly get the values the DLL has. If a result has the checksum in the PDB, nothing else in the file was different. A key is left alone:
    /// it decides which internal members of other assemblies a clause can name. There are several results, because the DLL has the values and not how they were written.
    /// </summary>
    private static IEnumerable<byte[]> WithValuesOf(byte[] image, Compilation compilation, SyntaxTree tree, byte[] bytes)
    {
        // Under another name, or the two assemblies would be one for the compiler.
        var reference = MetadataReference.CreateFromImage(image);
        if (compilation.RemoveAllSyntaxTrees().WithAssemblyName("Origin").AddReferences(reference).GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol built)
        {
            return []; // A module has no attributes of an assembly.
        }

        // The compiler writes the version of the assembly not as an attribute but into its identity, and always with four parts. The project can name fewer. Null leaves it as it is.
        var versions = new List<string?> { null, built.Identity.Version.ToString() };
        while (versions[^1]!.EndsWith(".0", StringComparison.Ordinal))
        {
            versions.Add(versions[^1]![..^2]);
        }

        var text = tree.GetText();
        var newLine = text.ToString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        Func<string, string>[] styles = [value => SymbolDisplay.FormatLiteral(value, quote: true), value => AsTheSdkWrites(value, newLine)];
        return from version in versions
               from style in styles
               select With(Values(built, version), style);

        byte[] With(ILookup<string, IEnumerable<string?>> values, Func<string, string> write)
        {
            var changes = new List<TextChange>();
            foreach (var kind in compilation.Assembly.GetAttributes().Where(Describes).GroupBy(a => a.AttributeClass!.Name, StringComparer.Ordinal))
            {
                // Equal attributes are one in the DLL, where the first of them stands (SourceAssemblySymbol.GetUniqueSourceAssemblyAttributes in Roslyn).
                // If the DLL has as many as the files, none of them were equal when it was compiled.
                var single = values[kind.Key].Count() == kind.Count();
                foreach (var (attribute, strings) in kind.GroupBy(a => single ? a : (object)a.ToString()!).Zip(values[kind.Key]).SelectMany(p => p.First, (p, a) => (a, p.Second))
                    .Where(p => p.a.ApplicationSyntaxReference?.SyntaxTree == tree))
                {
                    var arguments = ((AttributeSyntax)attribute.ApplicationSyntaxReference!.GetSyntax()).ArgumentList?.Arguments ?? [];
                    changes.AddRange(arguments.Zip(Strings(attribute), strings).Where(p => p.Second is not null && p.Third is not null && p.Second != p.Third)
                        .Select(p => new TextChange(p.First.Expression.Span, write(p.Third!))));
                }
            }

            var encoding = text.Encoding!;
            return [.. bytes.AsSpan().StartsWith(encoding.Preamble) ? encoding.Preamble : [], .. encoding.GetBytes(text.WithChanges(changes).ToString())];
        }
    }

    private static bool Describes(AttributeData attribute)
        => attribute.AttributeClass is { } type && type.ContainingNamespace.ToDisplayString() == "System.Reflection" && !type.Name.Contains("Key", StringComparison.Ordinal);

    /// <summary>The arguments of an attribute; null for one that is no string.</summary>
    private static IEnumerable<string?> Strings(AttributeData attribute) => attribute.ConstructorArguments.Select(v => v.Kind == TypedConstantKind.Primitive ? v.Value as string : null);

    /// <summary>The strings in the attributes that describe an assembly, by the name of the attribute, and its version if there is one to compare.</summary>
    private static ILookup<string, IEnumerable<string?>> Values(IAssemblySymbol built, string? version)
        => built.GetAttributes().Where(Describes).Select(a => (a.AttributeClass!.Name, Strings: Strings(a)))
            .Concat(version is null ? [] : [(nameof(AssemblyVersionAttribute), [version])]).ToLookup(a => a.Name, a => a.Strings, StringComparer.Ordinal);

    /// <summary>
    /// A string as the task WriteCodeFragment of the SDK writes it into a file of attributes
    /// (<see href="https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/runtime/src/libraries/System.CodeDom/src/Microsoft/CSharp/CSharpCodeGenerator.cs#L91-L200">CSharpCodeGenerator</see>):
    /// with an escaped apostrophe, in a new line after every 80 characters, and from 256 to 1500 characters as a verbatim string.
    /// </summary>
    private static string AsTheSdkWrites(string value, string newLine)
    {
        const int line = 80;
        if (value.Length is >= 256 and <= 1500 && !value.Contains('\0', StringComparison.Ordinal))
        {
            return "@\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        var text = new StringBuilder("\"");
        var lines = 1;
        for (var i = 0; i < value.Length; i++)
        {
            text.Append(value[i] switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                '\0' => "\\0",
                '"' or '\'' or '\\' => $"\\{value[i]}",
                '\u2028' or '\u2029' or '\u0085' => $"\\u{(int)value[i]:X4}",
                _ => value[i].ToString(),
            });
            if (i == 0 || i % line != 0)
            {
                continue;
            }

            if (char.IsSurrogatePair(value, i))
            {
                text.Append(value[++i]);
            }

            if (i < value.Length - 1)
            {
                text.Append("\" +").Append(newLine).Append("    \"");
                lines++;
            }
        }

        text.Append('"');
        return lines > 1 ? $"({text})" : text.ToString();
    }
}
