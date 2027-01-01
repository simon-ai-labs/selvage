namespace Selvage.Cli.Live;

/// <summary>An assembly made from the text in an editor, with the rules that were read from the same compilation.</summary>
/// <param name="Bound">The rules, with the path of the assembly.</param>
/// <param name="Changed">Whether a buffer differs from the file on the disk.</param>
public sealed record LiveSnapshot(BoundContracts Bound, bool Changed);

/// <summary>
/// Compiles one project from the buffers of an editor, in memory and with the compiler that is part of this tool. Syntax trees, references and the last compilation are
/// used again as far as their contents are the same. What is written is the assembly and its PDB, into the directory of the generation.
/// </summary>
public sealed class LiveCompiler
{
    private readonly Dictionary<string, (string Sha256, SyntaxTree Tree)> _trees = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Path, MetadataReferenceProperties Properties), (DateTime Written, long Length, MetadataReference Reference)> _references = [];
    private (string Captured, CompilationInputs Inputs, IReadOnlyList<MetadataReference> References, IReadOnlyList<SyntaxTree> Trees, CSharpCompilation Compilation)? _last;

    /// <summary>How many files were parsed since the start. Everything else was taken from an earlier generation.</summary>
    public int Parsed { get; private set; }

    /// <param name="project">What the last build left.</param>
    /// <param name="buffers">The text of the open documents by full path. A file without one is read from the disk.</param>
    /// <param name="directory">The directory of this generation.</param>
    /// <returns>The snapshot, or why there is none.</returns>
    public (LiveSnapshot? Snapshot, string? Problem) Compile(LiveProject project, IReadOnlyDictionary<string, string> buffers, string directory, CancellationToken ct)
    {
        if (project.Outdated() is { } outdated)
        {
            return (null, outdated);
        }

        try
        {
            return CompileCurrent(project, buffers.GroupBy(b => b.Key, LiveProject.Paths).ToDictionary(g => g.Key, g => g.Last().Value, LiveProject.Paths), directory, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file that another program writes, or that is gone since the build. The next edit or build asks again.
            return (null, $"A file of the project cannot be read: {e.Message}");
        }
    }

    private (LiveSnapshot? Snapshot, string? Problem) CompileCurrent(LiveProject project, IReadOnlyDictionary<string, string> buffers, string directory, CancellationToken ct)
    {
        var captured = File.Exists(project.Compilation) ? Hashing.Sha256File(project.Compilation) : "";
        var inputs = _last is { } known && known.Captured == captured ? known.Inputs : null;
        if (inputs is null)
        {
            (inputs, var unusable) = CompilationInputs.Read(project.Compilation);
            if (inputs is null)
            {
                return (null, unusable);
            }
        }

        if (inputs.Missing is { } missing)
        {
            return (null, $"The last build read {missing}.");
        }

        if (Unknown(project, inputs, buffers) is { } added)
        {
            return (null, $"'{added}' is newer than the last build, which did not compile it. Build the project once.");
        }

        var system = SourceFile.SystemCodePage();
        var changed = false;
        List<SyntaxTree> trees = [];
        foreach (var (path, generated) in inputs.Sources.Select(s => (s, false)).Concat(inputs.Generated.Order(StringComparer.Ordinal).Select(g => (g, true))))
        {
            ct.ThrowIfCancellationRequested();
            var bytes = File.ReadAllBytes(path);
            if (!generated && buffers.TryGetValue(path, out var text))
            {
                var source = new SourceFile(path, bytes, false);
                if (source.Text(inputs.Compiler.Encoding, system, inputs.Compiler.ChecksumAlgorithm).ToString() != text)
                {
                    changed = true;
                    bytes = (inputs.Compiler.Encoding ?? Encoding.UTF8).GetBytes(text);
                }
            }

            var digest = Hashing.Sha256Hex(bytes);
            if (_last?.Captured != captured || !_trees.TryGetValue(path, out var cached) || cached.Sha256 != digest)
            {
                Parsed++;
                _trees[path] = cached = (digest, ContractProject.Parse(inputs, new SourceFile(path, bytes, generated), system, ct));
            }

            trees.Add(cached.Tree);
        }

        // Without running it nobody knows what a generator makes of another text.
        if (changed && inputs.Generated.Count > 0)
        {
            return (null, "The project uses source generators, and what they write for the text in the editor is known only after a build. Save and build it.");
        }

        var references = inputs.References.Select(Reference).ToList();
        CSharpCompilation? compilation;
        if (_last is { } last && last.Captured == captured && last.References.SequenceEqual(references) && last.Trees.Count == trees.Count)
        {
            compilation = last.Compilation;
            foreach (var (before, now) in last.Trees.Zip(trees).Where(t => t.First != t.Second))
            {
                compilation = compilation.ReplaceSyntaxTree(before, now);
            }
        }
        else
        {
            compilation = ContractProject.Compile(inputs, trees, references);
        }

        if (compilation is null)
        {
            return (null, $"'{inputs.Compiler.AppConfigPath}' is no readable application configuration.");
        }

        _last = (captured, inputs, references, trees, compilation);
        if (compilation.GetDiagnostics(ct).FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } error)
        {
            return (null, "The code does not compile: " + error);
        }

        var bound = ContractProject.FromCompilation(compilation, ct);
        if (bound.Errors.Concat(bound.Chains).FirstOrDefault() is { } wrong)
        {
            return (null, "A contract cannot be read: " + wrong);
        }

        var target = Path.Combine(directory, inputs.AssemblyName + ".dll");
        return Emit(inputs, compilation, target, ct) is { } failed ? (null, failed) : (new LiveSnapshot(bound with
        {
            TargetPath = target,
            AssemblyName = inputs.AssemblyName,
            SdkVersion = inputs.SdkVersion,
            CompilerPath = inputs.CompilerPath,
            Beside = inputs.Beside,
            IsOptimisedForm = true,
            Compilation = compilation,
            CodePage = inputs.Compiler.Encoding,
            OwnCompilation = true,
        }, changed), null);
    }

    /// <summary>
    /// A source file in the directory of the project that is newer than the last build and was no part of it, open or on the disk; null if there is none. It can change which overload
    /// a call takes, and only MSBuild says whether it belongs to the project.
    /// </summary>
    private static string? Unknown(LiveProject project, CompilationInputs inputs, IReadOnlyDictionary<string, string> buffers)
    {
        var known = inputs.Sources.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var built = File.GetLastWriteTimeUtc(project.Compilation);
        bool Belongs(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && Path.GetRelativePath(project.Directory, path) is var inside
            && !Path.IsPathRooted(inside) && !inside.Split('/', '\\').SkipLast(1).Any(p => p is ".." or "bin" or "obj" || p.StartsWith('.'));
        return buffers.Keys.Concat(Directory.EnumerateFiles(project.Directory, "*.cs", SearchOption.AllDirectories)).Where(p => !known.Contains(p) && Belongs(p))
            .FirstOrDefault(p => !File.Exists(p) || File.GetLastWriteTimeUtc(p) > built);
    }

    /// <summary>A referenced library is opened once for as long as it is not written again.</summary>
    private MetadataReference Reference((string Path, MetadataReferenceProperties Properties) reference)
    {
        var file = new FileInfo(reference.Path);
        if (!_references.TryGetValue(reference, out var known) || known.Written != file.LastWriteTimeUtc || known.Length != file.Length)
        {
            _references[reference] = known = (file.LastWriteTimeUtc, file.Length, MetadataReference.CreateFromImage(File.ReadAllBytes(reference.Path), reference.Properties, filePath: reference.Path));
        }

        return known.Reference;
    }

    /// <summary>Writes the assembly with the options of the captured command line, always optimised and with a portable PDB. Null if it was written, otherwise the first error.</summary>
    private static string? Emit(CompilationInputs inputs, CSharpCompilation compilation, string target, CancellationToken ct)
    {
        var compiler = inputs.Compiler;
        if (compiler.CompilationOptions.OptimizationLevel != OptimizationLevel.Release)
        {
            return $"The last build compiled the configuration '{inputs.Configuration}' without Optimize and without its optimised form. Build the project again.";
        }

        // The rules are read with nullable annotations; they change attributes of the assembly and no instruction.
        var emitted = compilation.Options.NullableContextOptions == compiler.CompilationOptions.NullableContextOptions ? compilation
            : compilation.WithOptions(compilation.Options.WithNullableContextOptions(compiler.CompilationOptions.NullableContextOptions));
        using var image = new MemoryStream();
        using var symbols = new MemoryStream();
        var result = emitted.Emit(image, symbols, manifestResources: compiler.ManifestResources,
            options: compiler.EmitOptions.WithDebugInformationFormat(DebugInformationFormat.PortablePdb).WithPdbFilePath(Path.ChangeExtension(target, ".pdb")).WithEmitMetadataOnly(false), cancellationToken: ct);
        if (!result.Success)
        {
            return "The code does not compile: " + result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
        }

        File.WriteAllBytes(target, image.ToArray());
        File.WriteAllBytes(Path.ChangeExtension(target, ".pdb"), symbols.ToArray());
        return null;
    }
}
