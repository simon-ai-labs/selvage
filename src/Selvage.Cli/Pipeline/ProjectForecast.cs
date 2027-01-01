namespace Selvage.Cli.Pipeline;

/// <summary>What is said about a method before it has a rule. None of the values says that a rule about it can be proven.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<CandidateVerdict>))]
public enum CandidateVerdict
{
    /// <summary>The signature can carry a rule, and the body and everything it calls are inside the model.</summary>
    Readable,

    /// <summary>Only the outer form of the method prevents it.</summary>
    SmallChange,

    /// <summary>It carries <c>[Verify]</c>.</summary>
    HasRule,

    /// <summary>A type of the signature or something in the body is outside the model.</summary>
    Outside,

    /// <summary>Written by the compiler or a generator, or it only hands on a field.</summary>
    NotUseful,
}

/// <summary>Writes the values of an enum as JSON names them, with a small first letter.</summary>
public sealed class CamelCaseEnumConverter<T>() : JsonStringEnumConverter<T>(JsonNamingPolicy.CamelCase) where T : struct, Enum;

/// <summary>A place in the source text; the lines and columns count from 1.</summary>
public sealed record ForecastPlace(string File, int Line, int Column)
{
    internal static ForecastPlace Of(FileLinePositionSpan span, string directory) => new(Relative(directory, span.Path), span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);

    /// <summary>The file below the directory of the project with slashes. An answer names no directory of the user outside of it.</summary>
    internal static string Relative(string directory, string path) => Path.GetRelativePath(directory, path).Replace('\\', '/');
}

/// <summary>What the source text of a method shows. They are facts and no score.</summary>
public sealed record MethodSignals
{
    /// <summary>Decisions: conditions, cases, loops, <c>&amp;&amp;</c>, <c>||</c>, <c>??</c> and <c>?.</c>.</summary>
    public int Branches { get; init; }

    public int ComparisonsWithConstants { get; init; }

    /// <summary>Operators <c>+ - *</c>, <c>++</c> and <c>--</c> on numbers whose overflow throws.</summary>
    public int CheckedArithmetic { get; init; }

    /// <summary>The same where an overflow wraps round.</summary>
    public int UncheckedArithmetic { get; init; }

    public int Throws { get; init; }

    public int FieldsWritten { get; init; }

    /// <summary>The members of the project that name the method.</summary>
    public int Callers { get; init; }
}

/// <summary>One method of a project.</summary>
public sealed record MethodForecast
{
    [JsonIgnore]
    public IMethodSymbol? Symbol { get; init; }

    /// <summary>What the extraction found, where the body was read.</summary>
    [JsonIgnore]
    public ProgramExtraction? Extraction { get; init; }

    /// <summary>The name with its type and the types of its parameters, as C# writes them.</summary>
    public required string Method { get; init; }

    public required CandidateVerdict Verdict { get; init; }

    public required ForecastPlace Place { get; init; }

    /// <summary>Why the verdict is <see cref="CandidateVerdict.Outside"/> or <see cref="CandidateVerdict.SmallChange"/>, in the words of C#.</summary>
    public string? Reason { get; init; }

    /// <summary>Where the reason is; it can be in a method that this one calls.</summary>
    public ForecastPlace? ReasonPlace { get; init; }

    /// <summary>What would have to change so that the method can carry a rule.</summary>
    public string? Change { get; init; }

    public required MethodSignals Signals { get; init; }
}

/// <summary>
/// Says for every method of a project whether a rule can stand at it, without a rule, without Lean and without running the project. It is a forecast: a method that is
/// <see cref="CandidateVerdict.Readable"/> can still have a rule that stays open.
/// </summary>
public static class ProjectForecast
{
    /// <summary>
    /// The order of the list: the verdicts as <see cref="CandidateVerdict"/> names them, then more branches first, then the file, the line and the column. The names of methods and types play no part.
    /// </summary>
    /// <param name="compilation">The project as its compiler reads it.</param>
    /// <param name="beside">The directory with the DLLs the project refers to, or null.</param>
    /// <param name="directory">The directory to which the files are named relatively.</param>
    /// <returns>The methods with a body, or why they are not known.</returns>
    public static (IReadOnlyList<MethodForecast> Methods, string? Problem) Of(Compilation compilation, string? beside, string directory, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        ct.ThrowIfCancellationRequested();

        // Selvage proves only optimised code. The names of the files are those of this machine, so that they can be found again.
        var optimised = compilation.WithOptions(((CSharpCompilationOptions)compilation.Options).WithOptimizationLevel(OptimizationLevel.Release).WithSourceReferenceResolver(null));
        using var image = new MemoryStream();
        using var pdb = new MemoryStream();
        var emitted = optimised.Emit(image, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb), cancellationToken: ct);
        if (!emitted.Success)
        {
            return ([], emitted.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error).ToString());
        }

        using var dll = new AssemblyImage(image.ToArray());
        Reader reader;
        try
        {
            reader = new Reader(optimised, dll, pdb.ToArray(), beside, directory);
        }
        catch (BadImageFormatException e)
        {
            return ([], e.Message);
        }

        return (reader.Methods(ct), null);
    }

    private sealed class Reader
    {
        private readonly Compilation compilation;
        private readonly AssemblyImage image;
        private readonly string? beside;
        private readonly string directory;
        private readonly MetadataReader places;
        private readonly IReadOnlyDictionary<string, ProgramKind> enums;
        private readonly Dictionary<string, int> tokens = new(StringComparer.Ordinal);
        private readonly Dictionary<ISymbol, int> callers;

        public Reader(Compilation compilation, AssemblyImage image, byte[] pdb, string? beside, string directory)
        {
            (this.compilation, this.image, this.beside, this.directory) = (compilation, image, beside, directory);
            places = MetadataReaderProvider.FromPortablePdbImage([.. pdb]).GetMetadataReader();
            enums = AssemblyInspector.Inspect(image, compilation.AssemblyName + ".dll", beside ?? directory).Enums.Where(e => e.Value.File is not null)
                .ToDictionary(e => e.Key, e => ProgramKind.Integer(e.Value.Underlying)!.Value, StringComparer.Ordinal);

            // The compiler gives every member the same identifier in the source text and in the DLL, and in the DLL it has a token.
            var reference = MetadataReference.CreateFromImage(image.Bytes);
            var built = CSharpCompilation.Create("Forecast", references: compilation.References.Append(reference), options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All));
            foreach (var method in Types(((IAssemblySymbol)built.GetAssemblyOrModuleSymbol(reference)!).GlobalNamespace).SelectMany(t => t.GetMembers()).OfType<IMethodSymbol>())
            {
                tokens.TryAdd(method.GetDocumentationCommentId() ?? "", method.MetadataToken);
            }

            callers = Callers(compilation);
        }

        public IReadOnlyList<MethodForecast> Methods(CancellationToken ct)
        {
            var methods = Types(compilation.SourceModule.GlobalNamespace).SelectMany(t => t.GetMembers()).OfType<IMethodSymbol>().Where(HasBody).ToList();
            var found = new MethodForecast[methods.Count];

            // Each thread keeps for itself what it read of the other assemblies.
            Parallel.For(0, methods.Count, new ParallelOptions { CancellationToken = ct }, () => new ProgramSource(image, beside), (at, _, source) =>
            {
                found[at] = Forecast(methods[at], source);
                return source;
            }, _ => { });
            return [.. found.OrderBy(m => m.Verdict).ThenByDescending(m => m.Signals.Branches).ThenBy(m => m.Place.File, StringComparer.Ordinal).ThenBy(m => m.Place.Line).ThenBy(m => m.Place.Column)
                .ThenBy(m => m.Method, StringComparer.Ordinal)];
        }

        /// <summary>A constructor and a static constructor cannot carry a rule and are not listed.</summary>
        private static bool HasBody(IMethodSymbol method)
            => method.MethodKind is not (MethodKind.Constructor or MethodKind.StaticConstructor) && !method.IsAbstract && !method.IsExtern && (method.PartialDefinitionPart is not null || !method.IsPartialDefinition);

        private MethodForecast Forecast(IMethodSymbol method, ProgramSource source)
        {
            var syntax = method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            var place = At((method.Locations.FirstOrDefault(l => l.IsInSource) ?? method.ContainingType.Locations[0]).GetLineSpan());
            var operation = method.IsImplicitlyDeclared || syntax is null ? null : compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax);
            var result = new MethodForecast
            {
                Symbol = method, Method = Name(method), Verdict = CandidateVerdict.NotUseful, Place = place,
                Signals = operation is null ? new MethodSignals() : MethodSignalsReader.Read(operation, Clauses(syntax!)) with { Callers = callers.GetValueOrDefault(method) },
            };
            var hasRule = AttributeContracts.IsVerified(method);
            if (hasRule)
            {
                result = result with { Verdict = CandidateVerdict.HasRule };
            }

            if (operation is null || !hasRule && (IsGenerated(method) || MethodSignalsReader.HandsOnAField(operation)))
            {
                return result;
            }

            var signature = hasRule ? null : SignatureProfile.Reason(method);
            var change = signature is null ? null : SignatureProfile.Change(method);
            if (signature is not null && change is null)
            {
                return result with { Verdict = CandidateVerdict.Outside, Reason = SignatureProfile.Obstacle(method) ?? signature, ReasonPlace = place };
            }

            if (!tokens.TryGetValue(method.GetDocumentationCommentId() ?? "", out var token))
            {
                return hasRule ? result : result with { Verdict = CandidateVerdict.Outside, Reason = "was not found in the DLL that the compiler makes, so its code cannot be read", ReasonPlace = place };
            }

            var extraction = ProgramExtractor.Extract(source, token, [], enums, loops: true, texts: IrText.Number, floatingPoint: method.Parameters.Select(p => p.Type).Append(method.ReturnType).Any(t => t.SpecialType is SpecialType.System_Single or SpecialType.System_Double));
            result = result with { Extraction = extraction };
            if (hasRule)
            {
                return result;
            }

            if (extraction.Unsupported is { } unsupported)
            {
                var inner = extraction.Place!.Value.Method;
                return result with { Verdict = CandidateVerdict.Outside, Reason = OutsideWords.Of(unsupported, NameOf(inner), inner == token), ReasonPlace = Line(extraction.Place.Value) ?? place };
            }

            return signature is null ? result with { Verdict = CandidateVerdict.Readable } : result with { Verdict = CandidateVerdict.SmallChange, Reason = signature, ReasonPlace = place, Change = change };
        }

        /// <summary>The clauses of the method; they belong to the rule and not to the code.</summary>
        private HashSet<SyntaxNode> Clauses(SyntaxNode syntax) => [.. AttributeContracts.SpecCalls(compilation.GetSemanticModel(syntax.SyntaxTree), syntax)];

        /// <summary>The last place in the source text at or before the instruction.</summary>
        internal ForecastPlace? Line((int Method, int Offset) at)
        {
            var points = places.GetMethodDebugInformation(((MethodDefinitionHandle)MetadataTokens.EntityHandle(at.Method)).ToDebugInformationHandle()).GetSequencePoints().Where(p => !p.IsHidden).ToList();
            return points.Count == 0 ? null : points.LastOrDefault(p => p.Offset <= at.Offset) is { Document.IsNil: false } point ? Of(point) : Of(points[0]);
            ForecastPlace Of(SequencePoint point) => new(File(places.GetString(places.GetDocument(point.Document).Name)), point.StartLine, point.StartColumn);
        }

        private string NameOf(int token)
        {
            var md = image.Metadata;
            var method = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
            var names = new List<string>();
            for (var type = method.GetDeclaringType(); !type.IsNil; type = md.GetTypeDefinition(type).GetDeclaringType())
            {
                var definition = md.GetTypeDefinition(type);
                names.Insert(0, (definition.Namespace.IsNil ? "" : md.GetString(definition.Namespace) + ".") + md.GetString(definition.Name));
            }

            return string.Join('/', names) + "::" + md.GetString(method.Name);
        }

        private ForecastPlace At(FileLinePositionSpan span) => ForecastPlace.Of(span, directory);

        private string File(string path) => ForecastPlace.Relative(directory, path);

        private static string Name(IMethodSymbol method)
            => (method.MethodKind is MethodKind.PropertyGet or MethodKind.PropertySet ? method.AssociatedSymbol!.ToDisplayString() + (method.MethodKind == MethodKind.PropertyGet ? ".get" : ".set") : method.ToDisplayString());

        private static bool IsGenerated(IMethodSymbol method)
        {
            for (ISymbol? symbol = method; symbol is not null and not INamespaceSymbol; symbol = symbol.ContainingSymbol)
            {
                if (symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is "System.CodeDom.Compiler.GeneratedCodeAttribute" or "System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol symbol)
            => symbol.GetMembers().OfType<INamespaceOrTypeSymbol>().SelectMany(m => m is INamedTypeSymbol type ? Types(type).Prepend(type) : Types(m));

        /// <summary>For each member of the project the number of other members that name it.</summary>
        private static Dictionary<ISymbol, int> Callers(Compilation compilation)
        {
            var pairs = new HashSet<(ISymbol Called, SyntaxNode From)>();
            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
                {
                    if (model.GetSymbolInfo(name).Symbol is (IMethodSymbol or IPropertySymbol) and var symbol && SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)
                        && name.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault() is { } member)
                    {
                        pairs.Add((symbol.OriginalDefinition, member));
                    }
                }
            }

            var counts = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
            foreach (var (called, from) in pairs)
            {
                foreach (var target in called is IPropertySymbol property ? new ISymbol?[] { property.GetMethod, property.SetMethod }.OfType<ISymbol>() : [called])
                {
                    if (target.DeclaringSyntaxReferences.All(r => r.GetSyntax() != from && r.GetSyntax().Ancestors().All(a => a != from)))
                    {
                        counts[target] = counts.GetValueOrDefault(target) + 1;
                    }
                }
            }

            return counts;
        }
    }
}
