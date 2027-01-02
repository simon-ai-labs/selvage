namespace Selvage.Cli.Pipeline;

public sealed record BoundContracts(IReadOnlyDictionary<string, IrRule> Rules, IReadOnlyDictionary<string, string> Digests, IReadOnlyList<string> Errors, string IrJson)
{
    /// <summary>Rules that are declared by attribute on methods of the project.</summary>
    public IReadOnlyList<CodeRule> CodeRules { get; init; } = [];

    /// <summary>SEL1017 for every <c>Verify.For</c>: right in a contract project, an error in a project whose marked methods are the required set.</summary>
    public IReadOnlyList<string> Chains { get; init; } = [];

    /// <summary>The assembly built by the project, if MSBuild names it.</summary>
    public string? TargetPath { get; init; }

    public string? AssemblyName { get; init; }

    /// <summary>The .NET SDK that supplied the compiler inputs.</summary>
    public string? SdkVersion { get; init; }

    /// <summary>The compiler of this SDK (csc.dll).</summary>
    public string? CompilerPath { get; init; }

    /// <summary>Where the DLLs lie that the one at <see cref="TargetPath"/> refers to (<see cref="CompilationInputs.Beside"/>).</summary>
    public string? Beside { get; init; }

    /// <summary><see cref="CompilationInputs.IsOptimisedForm"/>.</summary>
    public bool IsOptimisedForm { get; init; }

    /// <summary>What was bound; compared with the methods of the DLL.</summary>
    public Compilation? Compilation { get; init; }

    /// <summary>The code page the project names for its source files, or null.</summary>
    public Encoding? CodePage { get; init; }

    /// <summary>Whether the DLL is known to come from the compilation that was read, or nothing is proven about it (a check).</summary>
    public bool OwnCompilation { get; init; }
}

/// <summary>The rule of a class (ADR-66).</summary>
/// <param name="Fields">The fields it names.</param>
/// <param name="Keepers">The rules of the constructors and methods that keep it, by their IDs.</param>
public sealed record KeptClass(IReadOnlyList<string> Fields, IReadOnlyList<Keeper> Keepers);

/// <param name="Throws">Whether the rule of the method names an exception.</param>
public sealed record Keeper(string Rule, string Signature, bool Throws);

/// <summary>A rule from the source code together with its location for build messages.</summary>
public sealed record CodeRule
{
    /// <summary>Same-compilation entry conditions. The planner selects the methods reached in the DLL.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IrRule> Preconditions { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<SourcePlace> Invocations { get; init; } = [];

    public required string Id { get; init; }
    public required bool IsContract { get; init; }
    public required string Assembly { get; init; }
    public required string Signature { get; init; }
    public string? Title { get; init; }
    public string? Owner { get; init; }
    public string? Proof { get; init; }
    public string? Statement { get; init; }
    public string? Level { get; init; }
    public int Version { get; init; } = 1;
    public List<CatalogExample> Examples { get; init; } = [];
    /// <summary>The clauses as written, with uniform white space, for an approval and its diff.</summary>
    public List<string> Clauses { get; init; } = [];

    /// <summary>The proof that goes through all inputs, if they are few enough. Every other method is proven as a program.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Selvage.Frontend.Emit.AutoProof.Result? AutoProof { get; init; }

    /// <summary>Explains counterexamples at the source code (return, violated postcondition, event sequence).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Selvage.Frontend.Emit.SourceTrace? Trace { get; init; }

    /// <summary>Every postcondition with its place in the source text.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<(IrExpr Condition, Selvage.Frontend.Emit.SourceTrace.Place Place)> Postconditions { get; init; } = [];

    /// <summary>Where the conditions of every <c>Spec.Throws</c> are written.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Selvage.Frontend.Emit.SourceTrace.Place> Throws { get; init; } = [];

    /// <summary>What the source text says about the loops of the method.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IrLoop> Loops { get; init; } = [];

    /// <summary>The names of the parameters, also of a constructor without a text of its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> ParameterNames { get; init; } = [];

    /// <summary>The rule of the class that the proof starts from or has to keep; null if the method has nothing to do with one.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public KeptClass? Class { get; init; }

    public string File { get; init; } = "";
    public int Line { get; init; }
    public int Column { get; init; }
}

/// <summary>
/// How projects may be read. <paramref name="Supplied"/> are the DLLs (assembly name to path) that the
/// caller handed over: a project that would write one of them is not built. <paramref name="Compilations"/>
/// are files with captured compiler inputs.
/// </summary>
public sealed record ProjectAccess(bool MayBuild, IReadOnlyDictionary<string, string> Supplied, IReadOnlyList<string> Compilations)
{
    public static ProjectAccess Build { get; } = new(true, new Dictionary<string, string>(), []);

    /// <summary>
    /// The one project as an editor has it now (ADR-49), bound already and compiled by this process from the same sources. Nothing is asked of MSBuild and nothing compared then:
    /// the DLL at its <see cref="BoundContracts.TargetPath"/> was written from exactly this compilation.
    /// </summary>
    public BoundContracts? Snapshot { get; init; }
}

/// <summary>
/// What the compiler received: its command line, read by the parser of the compiler itself, and the files its source generators
/// added. Taken from the build (<see cref="Read"/>) or asked of MSBuild; both hand over the same lines.
/// </summary>
public sealed record CompilationInputs
{
    private static readonly string[] Single = ["project", "configuration", "assemblyName", "targetPath", "sdk", "compilerPath", "output", "generatedDirectory", "form", "beside"];
    private static readonly string[] Several = ["argument", "responseFile", "generated", "ambiguous"];

    public required string Project { get; init; }

    /// <summary>The configuration in which the project was built or read.</summary>
    public required string Configuration { get; init; }

    /// <summary>
    /// The name the compiler gives the assembly: that of the file it writes, so of TargetName and not of the property AssemblyName. Rules and DLLs are found under it.
    /// Only for a module, which is no assembly, it is that of the property.
    /// </summary>
    public required string AssemblyName { get; init; }

    public required string TargetPath { get; init; }

    /// <summary>Version of the .NET SDK whose compiler received these inputs.</summary>
    public required string SdkVersion { get; init; }

    /// <summary>
    /// The compiler of this SDK (csc.dll). MSBuild names it, because this process need not run on the installation of .NET that the project is built with. It is the one
    /// the toolchain lock admits, and not always the one that ran: a project can take another one from a package, and its PDB then shows that.
    /// </summary>
    public required string CompilerPath { get; init; }

    /// <summary>
    /// The directory with the DLLs that this one refers to: that of the output of the build. The optimised form of a build is compiled to another place
    /// (<see cref="OptimisedForm"/>), and nothing lies next to it.
    /// </summary>
    public required string Beside { get; init; }

    /// <summary>Whether <see cref="Output"/> is the optimised form of the build and not its own DLL.</summary>
    public required bool IsOptimisedForm { get; init; }

    /// <summary>The command line of <see cref="Output"/>: that of the build, or the one of its optimised form.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>The options as the compiler understands them, with those of response files.</summary>
    public required CSharpCommandLineArguments Compiler { get; init; }

    /// <summary>The source files of the command line, each once: the compiler leaves out a path it has read, without regard to case.</summary>
    public required IReadOnlyList<string> Sources { get; init; }

    /// <summary>The files the source generators of this compilation added.</summary>
    public required IReadOnlyList<string> Generated { get; init; }

    /// <summary>The references with their aliases, and whether each is an assembly or a module.</summary>
    public required IReadOnlyList<(string Path, MetadataReferenceProperties Properties)> References { get; init; }

    /// <summary>The file with the key of a signed assembly. Nothing is signed here, but the key decides which internal members of other assemblies are visible.</summary>
    public required string? KeyFile { get; init; }

    /// <summary>The file the compiler wrote, from which the build makes the DLL of the project.</summary>
    public string Output => Path.GetFullPath(Path.Combine(Compiler.OutputDirectory, Compiler.OutputFileName!));

    /// <summary>Every file that has to exist for the contract to be read.</summary>
    public IEnumerable<string> Files => [.. Sources, .. Generated, .. References.Select(r => r.Path), .. new[] { Compiler.AppConfigPath, KeyFile }.OfType<string>()];

    /// <summary>The first of them that does not exist, with what to know about it; null if all are there.</summary>
    public string? Missing => Files.FirstOrDefault(p => !File.Exists(p)) is not { } file ? null
        : $"'{file}', which does not exist. " + (file == KeyFile
            ? "The project is signed with this key. Selvage signs nothing, but the key decides which internal members of other assemblies a clause can name"
            : "Build the project first");

    /// <summary>Reads the file that the build target writes after the compilation.</summary>
    public static (CompilationInputs? Inputs, string? Problem) Read(string file)
    {
        if (!File.Exists(file))
        {
            return (null, $"The compiler inputs '{file}' were not found.");
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, $"The compiler inputs '{file}' cannot be read: {e.Message}");
        }

        var (inputs, problem) = From(lines.Where(l => l.Length > 0), $"The compiler inputs '{file}'");
        return inputs?.Missing is { } missing
            ? (null, $"The compiler inputs '{file}' name {missing}.")
            : (inputs, problem);
    }

    /// <summary>
    /// Reads the lines <c>key=value</c> of the target <c>_SelvageCollectInputs</c>. Whatever is missing, unknown or not as the compiler
    /// had it is an error: the contract would be bound against something else than the build compiled.
    /// </summary>
    /// <param name="lines">The lines as the target made them.</param>
    /// <param name="origin">What the lines are, as the subject of a message.</param>
    public static (CompilationInputs? Inputs, string? Problem) From(IEnumerable<string> lines, string origin)
    {
        var pairs = lines.Select(l => l.Split('=', 2)).ToList();
        if (pairs.FirstOrDefault(p => p.Length != 2 || !Single.Concat(Several).Contains(p[0], StringComparer.Ordinal)) is { } unknown)
        {
            return (null, $"{origin} have the unknown entry '{unknown[0]}'. They come from another version of Selvage; build the project anew.");
        }

        // No path and no argument has one, and the runtime takes no such path.
        if (pairs.FirstOrDefault(p => p[1].Contains('\0')) is { } cut)
        {
            return (null, $"{origin} have a null character in '{cut[0]}'.");
        }

        var values = pairs.ToLookup(p => p[0], p => p[1], StringComparer.Ordinal);
        if (Single.FirstOrDefault(k => values[k].Count() != 1) is { } key)
        {
            return (null, $"{origin} name '{key}' {values[key].Count()} times instead of once. Build the project anew with this version of Selvage.");
        }

        string One(string name) => values[name].Single();
        if (Single.FirstOrDefault(k => k != "targetPath" && One(k).Length == 0) is { } empty)
        {
            return (null, $"{origin} are incomplete: '{empty}' is empty.");
        }

        if (values["ambiguous"].FirstOrDefault() is { } ambiguous)
        {
            return (null, $"{origin} name '{ambiguous}'. MSBuild reads the percent sign and the two digits after it as another character when it hands over the command line. Rename it.");
        }

        IReadOnlyList<string> arguments = values["argument"].ToList();
        if (arguments.Count == 0)
        {
            return (null, $"{origin} have no command line of the compiler: it did not run in this build.");
        }

        if (!IsOneCommandLine(arguments, values["responseFile"].Count()))
        {
            return (null, $"{origin} do not have exactly one command line of the compiler. A target of the project may call the compiler a second time.");
        }

        var (isOptimisedForm, symbol, unknownForm) = OptimisedForm.Read(One("form"));
        if (unknownForm is not null)
        {
            return (null, $"{origin} {unknownForm}.");
        }

        if (isOptimisedForm)
        {
            arguments = OptimisedForm.Arguments(arguments, One("output"), One("generatedDirectory"), symbol);
        }

        var project = Path.GetFullPath(One("project"));
        var directory = Path.GetDirectoryName(project)!;

        // Without the directories of the variable LIB, which the compiler searches last: what is only there is missing, and never another file.
        var compiler = CSharpCommandLineParser.Default.Parse(arguments, directory, sdkDirectory: null);
        if (compiler.Errors.FirstOrDefault(e => e.Severity == DiagnosticSeverity.Error) is { } error)
        {
            return (null, $"{origin} cannot be read as the compiler reads them: {error}. This version of Selvage reads up to C# {LanguageVersion.Latest.MapSpecifiedToEffectiveVersion().ToDisplayString()}.");
        }

        if (isOptimisedForm && OptimisedForm.Problem(compiler) is { } other)
        {
            return (null, $"{origin} have a response file that {other}. The rules are proven for the optimised form of this build, and a response file overrides what makes it one. Remove the option from the file in CompilerResponseFile, or set it in the project.");
        }

        if (OptimisedForm.HidesFailedGenerators(compiler.CompilationOptions))
        {
            return (null, $"{origin} have an option that hides that a source generator fails (CS8784, CS8785). Its files would be missing, and with them the rules it writes. "
                + "A response file (CompilerResponseFile) or a target of the project sets it: /nowarn for one of the two, /warnaserror- or /warn:0. Remove it there.");
        }

        if (!SamePath(Path.Combine(compiler.OutputDirectory, compiler.OutputFileName!), One("output")))
        {
            return (null, $"{origin} are not those of '{One("output")}': the compiler writes '{compiler.OutputFileName}' to '{compiler.OutputDirectory}'.");
        }

        if (compiler.GeneratedFilesOutputDirectory is not { } generated || !SamePath(generated, One("generatedDirectory")))
        {
            return (null, $"{origin} send the files of source generators to '{compiler.GeneratedFilesOutputDirectory}' instead of '{One("generatedDirectory")}', so they are not known. Remove /generatedfilesout from the options of the compiler.");
        }

        return (new CompilationInputs
        {
            Project = project,
            Configuration = One("configuration"),
            AssemblyName = compiler.CompilationName ?? One("assemblyName"),
            TargetPath = One("targetPath"),
            SdkVersion = One("sdk"),
            CompilerPath = One("compilerPath"),
            Beside = Path.GetFullPath(One("beside")),
            IsOptimisedForm = isOptimisedForm,
            Arguments = arguments,
            Compiler = compiler,
            Sources = compiler.SourceFiles.Select(f => Path.GetFullPath(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Except(values["generated"], StringComparer.Ordinal).ToList(),
            Generated = values["generated"].ToList(),
            KeyFile = compiler.CompilationOptions.CryptoKeyFile is { } keyFile ? Locate(keyFile, directory, compiler.KeyFileSearchPaths) : null,
            References = compiler.MetadataReferences.Select(r => (Locate(r.Reference, directory, compiler.ReferencePaths), r.Properties)).ToList(),
        }, null);
    }

    /// <summary>
    /// Whether the arguments are those of one call of the Csc task. It names the output once and keeps an order: options, sources, warnings
    /// that are errors, and as many response files as the project gave it. The parser would take two calls in one list for a single one
    /// with the options of both.
    /// </summary>
    private static bool IsOneCommandLine(IReadOnlyList<string> arguments, int responseFiles)
        => arguments.Count(a => a.StartsWith("/out:", StringComparison.Ordinal)) == 1 && arguments.Count(a => a.StartsWith('@')) == responseFiles
            && !arguments.SkipWhile(a => !IsSource(a) && !a.StartsWith('@')).SkipWhile(IsSource)
                .SkipWhile(a => a.StartsWith("/warnaserror", StringComparison.Ordinal)).SkipWhile(a => a.StartsWith('@')).Any();

    /// <summary>A path may start with a slash like an option, but then it has a second one before any colon. The task takes care of that.</summary>
    internal static bool IsSource(string argument) => !argument.StartsWith('@') && (!argument.StartsWith('/') || argument.IndexOfAny(['/', ':'], 1) is > 0 and var next && argument[next] == '/');

    /// <summary>
    /// Where the compiler looks for a file: in the directory of the project, then in further ones, those of <c>/lib</c> for a reference and that of
    /// the output for the key. The first place if it is nowhere.
    /// </summary>
    private static string Locate(string name, string directory, IEnumerable<string> further)
    {
        var places = further.Prepend(directory).Select(d => Path.GetFullPath(Path.Combine(d, name))).ToList();
        return places.Find(File.Exists) ?? places[0];
    }

    private static bool SamePath(string left, string right) => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.Ordinal);
}

/// <summary>
/// Binds a contract project (LS-14): MSBuild supplies the command line of the compiler for the
/// built project, Roslyn resolves all symbols, the binder translates only recognised
/// operations. Contract lambdas are never executed in the process.
/// </summary>
public static class ContractProject
{
    public static Task<BoundContracts> BindAsync(string projectPath, string configuration, CancellationToken ct = default)
        => BindAsync(projectPath, configuration, null, ct);

    public static Task<BoundContracts> BindAsync(string projectPath, string configuration, string? targetFramework, CancellationToken ct = default)
        => BindAsync(projectPath, configuration, targetFramework, null, ProjectAccess.Build, ct);

    public static async Task<BoundContracts> BindAsync(string projectPath, string configuration, string? targetFramework,
        CompilationInputs? captured, ProjectAccess access, CancellationToken ct = default)
    {
        var errors = new List<string>();
        if (!File.Exists(projectPath))
        {
            return Failed($"The contract project '{projectPath}' was not found.");
        }

        var inputs = captured;
        var build = access.MayBuild;
        if (inputs is null)
        {
            // A project whose DLL was supplied is only read: building it would replace that DLL.
            string? problem;
            if (build && access.Supplied.Count > 0)
            {
                (inputs, problem) = await AskAsync(projectPath, configuration, targetFramework, build: false, ct).ConfigureAwait(false);
                if (inputs is null)
                {
                    return Failed(problem!);
                }

                build = !access.Supplied.ContainsKey(inputs.AssemblyName)
                    && !access.Supplied.Values.Any(p => string.Equals(p, inputs.TargetPath, StringComparison.OrdinalIgnoreCase));
            }

            if (inputs is null || build)
            {
                (inputs, problem) = await AskAsync(projectPath, configuration, targetFramework, build, ct).ConfigureAwait(false);
                if (inputs is null)
                {
                    return Failed(problem!);
                }
            }
        }

        // The receipt says for which configuration the rules are proven, and an #if can give each its own.
        if (!string.Equals(inputs.Configuration, configuration, StringComparison.OrdinalIgnoreCase))
        {
            return Failed($"{Codes.CatalogInvalid}: The compiler inputs of '{projectPath}' are those of the configuration '{inputs.Configuration}', and this run reads '{configuration}'. Name it with --configuration.");
        }

        // Without a build a referenced project may never have been built.
        if (inputs.Missing is { } absent)
        {
            return Failed($"{Codes.CatalogInvalid}: The project '{projectPath}' needs {absent}.");
        }

        // In the order of the compiler, which is that of the attributes in the DLL: first its command line, then what the generators added. In which order they did is not known.
        var sources = inputs.Sources.Select(s => (Path: s, Generated: false)).Concat(inputs.Generated.Order(StringComparer.Ordinal).Select(g => (Path: g, Generated: true)))
            .Select(s => new SourceFile(s.Path, File.ReadAllBytes(s.Path), s.Generated)).ToList();

        // A check proves nothing. It accepts only evidence for the contract it reads, and another text of a clause is another contract.
        var ownCompilation = !access.MayBuild || (captured is null ? build : IsOutput(inputs, access));
        if (sources.Select(s => s.Unknown(inputs.Compiler.Encoding, ownCompilation)).FirstOrDefault(p => p is not null) is { } unknown)
        {
            return Failed($"{Codes.CatalogInvalid}: {unknown}");
        }

        var system = SourceFile.SystemCodePage();
        if (Compile(inputs, sources.Select(s => Parse(inputs, s, system, ct)), inputs.References.Select(r => MetadataReference.CreateFromFile(r.Path, r.Properties))) is not { } compilation)
        {
            return Failed($"{Codes.CatalogInvalid}: The project '{projectPath}' hands the compiler '{inputs.Compiler.AppConfigPath}', which is no readable application configuration.");
        }

        foreach (var diagnostic in compilation.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error))
        {
            errors.Add(diagnostic.ToString());
        }

        if (errors.Count > 0)
        {
            return new BoundContracts(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), errors, "");
        }

        return FromCompilation(compilation, ct) with { TargetPath = inputs.TargetPath.Length == 0 ? null : inputs.TargetPath, AssemblyName = inputs.AssemblyName, SdkVersion = inputs.SdkVersion, CompilerPath = inputs.CompilerPath, Beside = inputs.Beside, IsOptimisedForm = inputs.IsOptimisedForm, Compilation = compilation, CodePage = inputs.Compiler.Encoding, OwnCompilation = ownCompilation };
    }

    /// <summary>
    /// Whether the DLL to verify is the very one that the build wrote whose compiler inputs were captured. That build ran on this system.
    /// Another DLL can be handed over together with the inputs, and where that one was compiled nobody knows.
    /// </summary>
    private static bool IsOutput(CompilationInputs inputs, ProjectAccess access)
        => (access.Supplied.GetValueOrDefault(inputs.AssemblyName) ?? inputs.TargetPath) is var dll
            && File.Exists(dll) && File.Exists(inputs.Output) && Hashing.Sha256File(dll) == Hashing.Sha256File(inputs.Output);

    /// <summary>The compilation of the build, made from the same command line as by the compiler (CSharpCompiler.CreateCompilation). Null if its application configuration is not readable.</summary>
    internal static CSharpCompilation? Compile(CompilationInputs inputs, IEnumerable<SyntaxTree> trees, IEnumerable<MetadataReference> references)
    {
        var compiler = inputs.Compiler;
        var comparer = DesktopAssemblyIdentityComparer.Default;
        if (compiler.AppConfigPath is { } configuration)
        {
            try
            {
                using var stream = File.OpenRead(configuration);
                comparer = DesktopAssemblyIdentityComparer.LoadFromXml(stream);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Xml.XmlException)
            {
                return null;
            }
        }

        // What the build made of a warning says nothing about the contract, but an error it switched off (for example [Experimental]) is none here either.
        var options = compiler.CompilationOptions
            .WithGeneralDiagnosticOption(ReportDiagnostic.Default)
            .WithSpecificDiagnosticOptions(compiler.CompilationOptions.SpecificDiagnosticOptions.Where(o => o.Value == ReportDiagnostic.Suppress))
            .WithNullableContextOptions(NullableContextOptions.Enable)
            .WithAssemblyIdentityComparer(comparer)
            .WithSourceReferenceResolver(new SourceFileResolver([], compiler.BaseDirectory, compiler.PathMap))
            .WithStrongNameProvider(new DesktopStrongNameProvider(compiler.KeyFileSearchPaths));
        return CSharpCompilation.Create(compiler.CompilationName, trees, references, options);
    }

    internal static SyntaxTree Parse(CompilationInputs inputs, SourceFile source, Encoding system, CancellationToken ct)
        => CSharpSyntaxTree.ParseText(source.Text(inputs.Compiler.Encoding, system, inputs.Compiler.ChecksumAlgorithm), inputs.Compiler.ParseOptions, source.Path, ct);

    /// <summary>
    /// The error if the DLL contains a static method that the bound sources do not declare: then a rule on
    /// it would be missing from the required set without a word. That is so when a source generator ran
    /// and its output was not recorded. Null if every method is known, or if <paramref name="dll"/> is no assembly,
    /// which the check of the rules reports. Names with '&lt;' belong to the compiler alone.
    /// </summary>
    public static string? UndeclaredMethod(Compilation compilation, string assemblyPath, byte[] dll, CancellationToken ct = default)
    {
        IReadOnlyList<MethodFact> built;
        try
        {
            built = AssemblyInspector.Methods(new MemoryStream(dll, writable: false));
        }
        catch (BadImageFormatException)
        {
            return null;
        }

        using var image = new MemoryStream();
        var emitted = compilation.Emit(image, options: new EmitOptions(metadataOnly: true), cancellationToken: ct);
        if (!emitted.Success)
        {
            return $"{Codes.CatalogInvalid}: The sources of '{assemblyPath}' cannot be compared with it: {emitted.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error)}";
        }

        image.Position = 0;
        var known = AssemblyInspector.Methods(image).Select(m => m.Signature).ToHashSet(StringComparer.Ordinal);
        return built.FirstOrDefault(m => m is { HasBody: true } && !m.Signature.Contains("::.", StringComparison.Ordinal) && !QualifiedName(m.Signature).Contains('<') && !known.Contains(m.Signature)) is { } unknown
            ? $"{Codes.CatalogInvalid}: '{assemblyPath}' contains the method '{unknown.Signature}', which no known source file declares; a source generator may have added it. "
                + "Its rules would be missed. Build the project anew, or hand over the compiler inputs of the build with --compilation."
            : null;

        static string QualifiedName(string signature)
        {
            var separator = signature.IndexOf("::", StringComparison.Ordinal);
            return signature[(signature.LastIndexOf(' ', separator) + 1)..signature.IndexOf('(', separator)];
        }
    }

    public static BoundContracts FromCompilation(Compilation compilation, CancellationToken ct = default)
    {
        var errors = new List<string>();
        var result = ContractBinder.Bind(compilation, floatingPoint: true, ct);
        foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
        {
            errors.Add(diagnostic.ToString());
        }

        var rules = new Dictionary<string, IrRule>(StringComparer.Ordinal);
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var known in result.Rules)
        {
            if (!rules.TryAdd(known.Rule.Id, known.Rule))
            {
                errors.Add($"The rule ID {known.Rule.Id} is assigned more than once in the contract project.");
                continue;
            }

            digests[known.Rule.Id] = Hashing.Sha256Hex(IrJsonWriter.WriteRule(known.Rule));
        }

        var code = new List<CodeRule>();
        var preconditions = rules.Values.Where(r => r.Requires is not null).ToList();
        foreach (var declared in result.Declared)
        {
            string? problem = null;
            var target = ContractBinder.TargetOf(declared.Method, p => problem = p);
            if (target is null)
            {
                errors.Add($"{declared.Id}: {problem ?? "target method outside the profile"}");
                continue;
            }

            if (declared.IsContract && !rules.ContainsKey(declared.Id))
            {
                // The contract could not be bound; the diagnostic for it is already in errors.
                continue;
            }

            var position = declared.Location.GetLineSpan();
            var bound = result.Rules.FirstOrDefault(r => r.Rule.Id == declared.Id);
            var auto = bound is { Rule.Target.IsScalar: true } ? Selvage.Frontend.Emit.AutoProof.For(declared.Method) : null;
            code.Add(new CodeRule
            {
                Preconditions = preconditions,
                Invocations = declared.Method.DeclaringSyntaxReferences.SelectMany(r => r.GetSyntax().DescendantNodes().OfType<InvocationExpressionSyntax>())
                    .Select(call =>
                    {
                        var span = call.GetLocation().GetLineSpan();
                        return new SourcePlace(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, call.Expression.ToString());
                    }).ToList(),
                Trace = declared.IsContract ? Selvage.Frontend.Emit.SourceTrace.For(declared.Method, compilation) : null,
                Postconditions = bound is null ? [] : bound.Postconditions.Select(p => (p.Condition, Selvage.Frontend.Emit.SourceTrace.At(p.Location))).ToList(),
                Throws = bound is null ? [] : bound.Throws.Select(Selvage.Frontend.Emit.SourceTrace.At).ToList(),
                Loops = declared.Loops,
                AutoProof = auto,
                ParameterNames = declared.Method.Parameters.Select(p => p.Name).ToList(),
                Class = declared.Class is not { } standing ? null : new KeptClass(standing.Fields.Select(f => f.MetadataName).ToList(), standing.Keepers.Select(AttributeContracts.VerifyId)
                    .Select(id => rules.TryGetValue(id, out var kept) ? new Keeper(id, kept.Target.Signature, kept.Throws.Count > 0) : new Keeper(id, "", false)).ToList()),
                Clauses = declared.IsContract ? [.. (declared.Class?.Clauses ?? []).Select(c => c.Syntax.NormalizeWhitespace(indentation: "", eol: " ").ToString()), .. Clauses(declared.Method, compilation)] : [],
                Id = declared.Id,
                IsContract = declared.IsContract,
                Assembly = target.Assembly,
                Signature = target.Signature,
                Title = declared.Title,
                Owner = declared.Owner,
                Proof = declared.Proof,
                Statement = declared.Statement,
                Level = declared.Level,
                Version = declared.Version,
                Examples = declared.Examples.Select(e => new CatalogExample { Args = e.Arguments.ToList(), Expect = e.Returns, Note = e.Note }).ToList(),
                File = position.Path,
                Line = position.StartLinePosition.Line + 1,
                Column = position.StartLinePosition.Character + 1,
            });
        }

        return new BoundContracts(rules, digests, errors, IrJsonWriter.Write(result.Rules.Select(r => r.Rule).ToList())) { CodeRules = code, Chains = result.Chains.Select(d => d.ToString()).ToList() };
    }

    /// <summary>
    /// A property for the command line of MSBuild. MSBuild ends a value at a semicolon or a comma and takes the rest for further properties, and some of them run a command. So every value goes through here, whoever it comes from.
    /// </summary>
    public static string Property(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return $"-p:{name}={value.Replace("%", "%25", StringComparison.Ordinal).Replace(";", "%3B", StringComparison.Ordinal).Replace(",", "%2C", StringComparison.Ordinal)}";
    }

    /// <summary>
    /// The worker processes of MSBuild end with the build. Otherwise they wait 15 minutes for the next one, and below <c>dotnet test</c>, which sets
    /// MSBUILDENSURESTDOUTFORTASKPROCESSES, they keep the output of the build open, so that the tool waits as long.
    /// </summary>
    internal static readonly Dictionary<string, string?> WithoutWorkers = new(StringComparer.Ordinal) { ["MSBUILDDISABLENODEREUSE"] = "1" };

    /// <summary>
    /// Asks MSBuild for the compiler inputs of the project. With <paramref name="build"/> the project is
    /// built; without it all steps up to the compiler run, the compiler itself and every step that writes
    /// to the output directory do not. Referenced projects are then used as they were built.
    /// </summary>
    private static async Task<(CompilationInputs? Inputs, string? Problem)> AskAsync(string projectPath, string configuration, string? targetFramework, bool build, CancellationToken ct)
    {
        var arguments = new List<string>
        {
            "msbuild", Path.GetFullPath(projectPath), "-restore", "-nologo", "-v:q", Property("Configuration", configuration),
            "-getItem:_SelvageInput",
            Property("CustomAfterMicrosoftCSharpTargets", Path.Combine(AppContext.BaseDirectory, "Selvage.Capture.targets")),
            Property("_SelvageCaptureProject", Path.GetFullPath(projectPath)),
            // For the second compilation of a build without Optimize. MSBuild takes no property with a quote in its value from a command line.
            Property("_SelvageCaptureHost", Prober.Host), Property("_SelvageCaptureTool", Prober.Self),
        };

        // The steps of Build without Build itself: the verification hangs on Build and is what is running here.
        arguments.AddRange(build
            ? ["-t:BeforeBuild;CoreBuild;AfterBuild;_SelvageCollectInputs"]
            : ["-t:Compile;_SelvageCollectInputs", Property("SkipCompilerExecution", "true"), Property("BuildProjectReferences", "false")]);
        var workingDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
        if (targetFramework is not null)
        {
            // With a property of its own the restore gets none of the others. As a global property the target framework would also reach the restore of the
            // referenced projects, and one for netstandard2.0 would be restored for the wrong framework.
            arguments.Add("-restoreProperty:_SelvageRestore=true");
            arguments.Add(Property("TargetFramework", targetFramework));
        }

        Task<ProcessResult> Dotnet(List<string> command) => ProcessRunner.RunAsync(Tools.Dotnet, command, workingDirectory, TimeSpan.FromMinutes(10), WithoutWorkers, ct);
        var run = await Dotnet(arguments).ConfigureAwait(false);
        if (!run.Started || run.TimedOut || run.ExitCode != 0)
        {
            // One process did both. Which of them failed is only asked now.
            var restore = targetFramework is null || !run.Started || run.TimedOut ? null : await Dotnet(["restore", Path.GetFullPath(projectPath), "-nologo", "-v:q"]).ConfigureAwait(false);
            return (null, restore is { ExitCode: not 0 }
                ? "The project cannot be restored: " + Tail(restore.StandardOutput + restore.StandardError)
                : (targetFramework is not null && !run.Started ? "The project cannot be restored: " : "The contract project cannot be built: ")
                    + Tail(run.StandardOutput + run.StandardError));
        }

        List<string> lines;
        try
        {
            // Without a brace the text is no JSON either.
            using var document = JsonDocument.Parse(run.StandardOutput[Math.Max(run.StandardOutput.IndexOf('{'), 0)..]);
            lines = document.RootElement.GetProperty("Items").GetProperty("_SelvageInput").EnumerateArray().Select(i => i.GetProperty("Identity").GetString()!).ToList();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, "The MSBuild output of the contract project is not readable: " + e.Message);
        }

        // Outside of the try: what fails here is not the output of MSBuild.
        var (inputs, problem) = CompilationInputs.From(lines, $"The compiler inputs of '{projectPath}'");
        return (inputs, inputs is null ? $"{Codes.CatalogInvalid}: {problem}" : null);
    }

    /// <summary>The clauses of a method as text, for [Transition] with the bounds that belong to the contract.</summary>
    private static List<string> Clauses(IMethodSymbol method, Compilation compilation)
    {
        // A constructor without a text of its own is declared by the class.
        if (method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } syntax || syntax is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax)
        {
            return [];
        }

        var bounds = method.GetAttributes().Where(a => a.AttributeClass?.Name == "TransitionAttribute").Select(a => a.ApplicationSyntaxReference?.GetSyntax()).OfType<SyntaxNode>();
        return bounds.Concat(AttributeContracts.ContractCalls(compilation.GetSemanticModel(syntax.SyntaxTree), syntax))
            .Select(n => n.NormalizeWhitespace(indentation: "", eol: " ").ToString()).ToList();
    }

    private static BoundContracts Failed(string message)
        => new(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), [message], "");

    private static string Tail(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" | ", lines.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(lines.LastOrDefault() ?? "no output").Take(5));
    }
}
