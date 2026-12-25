namespace Selvage.Cli.Pipeline;

public sealed record BoundContracts(IReadOnlyDictionary<string, IrRule> Rules, IReadOnlyDictionary<string, string> Digests, IReadOnlyList<string> Errors, string IrJson)
{
    /// <summary>Rules that are declared by attribute on methods of the project.</summary>
    public IReadOnlyList<CodeRule> CodeRules { get; init; } = [];

    /// <summary>The assembly built by the project, if MSBuild names it.</summary>
    public string? TargetPath { get; init; }

    public string? AssemblyName { get; init; }

    /// <summary>The .NET SDK that supplied the compiler inputs.</summary>
    public string? SdkVersion { get; init; }

    /// <summary>What was bound; compared with the methods of the DLL.</summary>
    public Compilation? Compilation { get; init; }
}

/// <summary>A rule from the source code together with its location for build messages.</summary>
public sealed record CodeRule
{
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
}

/// <summary>
/// What the compiler received: sources, references and the options that decide what the text means. Taken
/// from the build itself (<see cref="Read"/>) or asked of MSBuild.
/// </summary>
public sealed record CompilationInputs
{
    public required string Project { get; init; }
    public required string AssemblyName { get; init; }
    public required string TargetPath { get; init; }
    public required string LangVersion { get; init; }
    public required string CheckedArithmetic { get; init; }

    /// <summary>Version of the .NET SDK whose compiler received these inputs.</summary>
    public required string SdkVersion { get; init; }

    /// <summary>Namespaces in which the project allows interceptors, separated by semicolons.</summary>
    public string Interceptors { get; init; } = "";
    public required IReadOnlyList<string> Defines { get; init; }
    public required IReadOnlyList<string> Sources { get; init; }
    public required IReadOnlyList<string> References { get; init; }

    /// <summary>
    /// The symbols the compiler gets for a value of <c>DefineConstants</c>, taken apart as the Csc task of MSBuild does it: split at comma,
    /// semicolon and space, without what is no identifier. Nothing is trimmed: a name with a line break or tab at it is not defined.
    /// </summary>
    public static IEnumerable<string> Symbols(string constants) => constants.Split([',', ';', ' ']).Where(SyntaxFacts.IsValidIdentifier);

    /// <summary>
    /// Whether MSBuild hands the value of a property to a switch of the Csc task as <c>true</c>. It knows six spellings, and the task fails
    /// for a value that is no truth value at all, so there is no DLL of such a build.
    /// </summary>
    public static bool IsTrue(string value) => new[] { "true", "on", "yes", "!false", "!off", "!no" }.Contains(value, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the file that the build target writes after the compilation, one <c>key=value</c> per line.
    /// A missing key or a listed file that does not exist is an error: the contract would be bound
    /// against something else than the build compiled.
    /// </summary>
    public static (CompilationInputs? Inputs, string? Problem) Read(string file)
    {
        if (!File.Exists(file))
        {
            return (null, $"The compiler inputs '{file}' were not found.");
        }

        var values = File.ReadAllLines(file).Where(l => l.Length > 0).Select(l => l.Split('=', 2)).ToLookup(p => p[0], p => p.Length == 2 ? p[1] : "", StringComparer.Ordinal);
        string[] single = ["project", "assemblyName", "targetPath", "langVersion", "checked", "sdk"];
        if (single.FirstOrDefault(k => values[k].Count() != 1) is { } key)
        {
            return (null, $"The compiler inputs '{file}' name '{key}' {values[key].Count()} times instead of once.");
        }

        string One(string name) => values[name].Single();
        if (One("project").Length == 0 || One("assemblyName").Length == 0 || One("sdk").Length == 0 || !values["compile"].Any() || !values["reference"].Any())
        {
            return (null, $"The compiler inputs '{file}' are incomplete.");
        }

        return values["compile"].Concat(values["reference"]).FirstOrDefault(p => !File.Exists(p)) is { } missing
            ? (null, $"The compiler inputs '{file}' name '{missing}', which does not exist.")
            : (new CompilationInputs
            {
                Project = Path.GetFullPath(One("project")),
                AssemblyName = One("assemblyName"),
                TargetPath = One("targetPath"),
                LangVersion = One("langVersion"),
                CheckedArithmetic = One("checked"),
                SdkVersion = One("sdk"),
                Interceptors = string.Join(';', values["interceptors"]),
                Defines = values["define"].SelectMany(Symbols).ToList(),
                Sources = values["compile"].ToList(),
                References = values["reference"].ToList(),
            }, null);
    }
}

/// <summary>
/// Binds a contract project (LS-14): MSBuild supplies sources, references and options of the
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
        if (inputs is null)
        {
            // A project whose DLL was supplied is only read: building it would replace that DLL.
            string? problem;
            var build = access.MayBuild;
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

        // Without a build a referenced project may never have been built.
        if (inputs.Sources.Concat(inputs.References).FirstOrDefault(p => !File.Exists(p)) is { } absent)
        {
            return Failed($"{Codes.CatalogInvalid}: The project '{projectPath}' needs '{absent}', which does not exist. Build it first.");
        }

        var (sources, references, assemblyName, langVersion, checkedArithmetic, targetPath) =
            (inputs.Sources, inputs.References, inputs.AssemblyName, inputs.LangVersion, inputs.CheckedArithmetic, inputs.TargetPath);
        if (!LanguageVersionFacts.TryParse(langVersion, out var language))
        {
            // No guess: another version could read the contract differently than the compiler did.
            return Failed($"The project uses C# {langVersion}, which this version of Selvage cannot read; it supports up to C# {LanguageVersion.Latest.MapSpecifiedToEffectiveVersion().ToDisplayString()}.");
        }

        var parse = new CSharpParseOptions(language, preprocessorSymbols: inputs.Defines)
            .WithFeatures([new("InterceptorsNamespaces", inputs.Interceptors)]);
        var trees = sources.Order(StringComparer.Ordinal).Select(s => CSharpSyntaxTree.ParseText(File.ReadAllText(s), parse, s, cancellationToken: ct)).ToList();

        // The kind of output has no influence on a contract, but only an executable may have top-level statements.
        var program = trees.Any(t => t.GetCompilationUnitRoot(ct).Members.Any(m => m is Microsoft.CodeAnalysis.CSharp.Syntax.GlobalStatementSyntax));
        var options = new CSharpCompilationOptions(program ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
            checkOverflow: CompilationInputs.IsTrue(checkedArithmetic),
            allowUnsafe: true, // The compiler of the build decided about it; generated code may need it.
            nullableContextOptions: NullableContextOptions.Enable);
        var compilation = CSharpCompilation.Create(assemblyName, trees, references.Select(r => MetadataReference.CreateFromFile(r)), options);
        foreach (var diagnostic in compilation.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error))
        {
            errors.Add(diagnostic.ToString());
        }

        if (errors.Count > 0)
        {
            return new BoundContracts(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), errors, "");
        }

        return FromCompilation(compilation, ct) with { TargetPath = targetPath.Length == 0 ? null : targetPath, AssemblyName = assemblyName, SdkVersion = inputs.SdkVersion, Compilation = compilation };
    }

    /// <summary>
    /// The error if the DLL contains a static method that the bound sources do not declare: then a rule on
    /// it would be missing from the required set without a word. That is so when a source generator ran
    /// and its output was not recorded. Null if every method is known, or if the DLL cannot be read,
    /// which the check of the rules reports. Names with '&lt;' belong to the compiler alone.
    /// </summary>
    public static string? UndeclaredMethod(Compilation compilation, string assemblyPath, CancellationToken ct = default)
    {
        IReadOnlyList<MethodFact> built;
        try
        {
            using var file = File.OpenRead(assemblyPath);
            built = AssemblyInspector.Methods(file);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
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
        var result = ContractBinder.Bind(compilation, ct);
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
                Trace = declared.IsContract ? Selvage.Frontend.Emit.SourceTrace.For(declared.Method, compilation) : null,
                Postconditions = bound is null ? [] : (bound.Postconditions.Count > 0 ? bound.Postconditions : Conjuncts(bound.Rule.Ensures, declared.Postconditions))
                    .Select(p => (p.Condition, Selvage.Frontend.Emit.SourceTrace.At(p.Location))).ToList(),
                Throws = bound is null ? [] : bound.Throws.Select(Selvage.Frontend.Emit.SourceTrace.At).ToList(),
                Loops = declared.Loops,
                AutoProof = auto,
                Clauses = declared.IsContract ? Clauses(declared.Method, compilation) : [],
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

        return new BoundContracts(rules, digests, errors, IrJsonWriter.Write(result.Rules.Select(r => r.Rule).ToList())) { CodeRules = code };
    }

    /// <summary>
    /// Asks MSBuild for the compiler inputs of the project. With <paramref name="build"/> the project is
    /// built; without it all steps up to the compiler run, the compiler itself and every step that writes
    /// to the output directory do not. Referenced projects are then used as they were built.
    /// </summary>
    private static async Task<(CompilationInputs? Inputs, string? Problem)> AskAsync(string projectPath, string configuration, string? targetFramework, bool build, CancellationToken ct)
    {
        var arguments = new List<string>
        {
            "msbuild", Path.GetFullPath(projectPath), "-restore", "-nologo", "-v:q", "-p:Configuration=" + configuration,
            "-getItem:Compile", "-getItem:ReferencePath",
            "-getProperty:AssemblyName", "-getProperty:_SelvageDefineConstants", "-getProperty:LangVersion",
            "-getProperty:_SelvageCheckedArithmetic", "-getProperty:Nullable", "-getProperty:TargetPath",
            "-getItem:_SelvageGenerated", "-getProperty:NETCoreSdkVersion", "-getProperty:InterceptorsNamespaces", "-getProperty:InterceptorsPreviewNamespaces",
            "-p:CustomAfterMicrosoftCSharpTargets=" + Path.Combine(AppContext.BaseDirectory, "Selvage.Capture.targets"),
            "-p:_SelvageCaptureProject=" + Path.GetFullPath(projectPath),
        };

        // The steps of Build without Build itself: the verification hangs on Build and is what is running here.
        // _SelvageCompilerOptions is named although it follows the compiler anyway: without it MSBuild fails instead of returning empty values.
        arguments.AddRange(build
            ? ["-t:BeforeBuild;CoreBuild;AfterBuild;_SelvageCollectGenerated;_SelvageCompilerOptions"]
            : ["-t:Compile;_SelvageCollectGenerated;_SelvageCompilerOptions", "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-p:BuildProjectReferences=false"]);
        var workingDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
        if (targetFramework is not null)
        {
            // Restore without a target framework first: as a global property it would also be passed
            // on to referenced projects (netstandard2.0) and corrupt their restore.
            var restore = await ProcessRunner.RunAsync(Tools.Dotnet, ["restore", Path.GetFullPath(projectPath), "-nologo", "-v:q"], workingDirectory,
                TimeSpan.FromMinutes(10), null, ct).ConfigureAwait(false);
            if (!restore.Started || restore.TimedOut || restore.ExitCode != 0)
            {
                return (null, "The project cannot be restored: " + Tail(restore.StandardOutput + restore.StandardError));
            }

            arguments.Remove("-restore");
            arguments.Add("-p:TargetFramework=" + targetFramework);
        }

        var run = await ProcessRunner.RunAsync(Tools.Dotnet, arguments, workingDirectory, TimeSpan.FromMinutes(10), null, ct).ConfigureAwait(false);
        if (!run.Started || run.TimedOut || run.ExitCode != 0)
        {
            return (null, "The contract project cannot be built: " + Tail(run.StandardOutput + run.StandardError));
        }

        try
        {
            var start = run.StandardOutput.IndexOf('{');
            using var document = JsonDocument.Parse(run.StandardOutput[start..]);
            var items = document.RootElement.GetProperty("Items");
            var properties = document.RootElement.GetProperty("Properties");
            List<string> Paths(string item) => items.GetProperty(item).EnumerateArray().Select(i => i.GetProperty("FullPath").GetString()!).ToList();
            return (new CompilationInputs
            {
                Project = Path.GetFullPath(projectPath),
                Sources = [.. Paths("Compile"), .. Paths("_SelvageGenerated")],
                SdkVersion = properties.GetProperty("NETCoreSdkVersion").GetString() ?? "",
                Interceptors = properties.GetProperty("InterceptorsNamespaces").GetString() + ";" + properties.GetProperty("InterceptorsPreviewNamespaces").GetString(),
                References = Paths("ReferencePath"),
                AssemblyName = properties.GetProperty("AssemblyName").GetString()!,
                Defines = CompilationInputs.Symbols(properties.GetProperty("_SelvageDefineConstants").GetString() ?? "").ToList(),
                LangVersion = properties.GetProperty("LangVersion").GetString() ?? "",
                CheckedArithmetic = properties.GetProperty("_SelvageCheckedArithmetic").GetString() ?? "",
                TargetPath = properties.GetProperty("TargetPath").GetString() ?? "",
            }, null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            return (null, "The MSBuild output of the contract project is not readable: " + e.Message);
        }
    }

    /// <summary>The postconditions of a rule on values. They were joined with &amp;&amp; in the order of their places.</summary>
    private static List<(IrExpr Condition, Location Location)> Conjuncts(IrExpr whole, IReadOnlyList<Location> places)
    {
        var parts = new List<(IrExpr, Location)>();
        foreach (var place in places.Skip(1).Reverse())
        {
            parts.Add((whole.Children[1], place));
            whole = whole.Children[0];
        }

        parts.AddRange(places.Take(1).Select(p => (whole, p)));
        parts.Reverse();
        return parts;
    }

    /// <summary>The clauses of a method as text, for [Transition] with the bounds that belong to the contract.</summary>
    private static List<string> Clauses(IMethodSymbol method, Compilation compilation)
    {
        if (method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } syntax)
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
