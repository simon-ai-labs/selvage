using System.Runtime.Loader;

namespace Selvage.Tests;

/// <summary>
/// Small assemblies compiled in the test as subjects for inspection and probe runs.
/// They contain exactly the shapes (signatures, attributes, behaviour) a test needs and
/// have nothing to do with the sample projects.
/// </summary>
internal static class TestAssemblies
{
    internal static readonly MetadataReference[] Runtime =
    [
        .. new[] { typeof(object), typeof(Console), typeof(System.Runtime.GCSettings), typeof(List<>), typeof(System.Collections.Generic.Dictionary<,>), typeof(Stack<>), typeof(Enumerable), typeof(System.Collections.Immutable.ImmutableArray), typeof(System.Numerics.BigInteger) }
            .Select(t => t.Assembly.Location).Distinct(StringComparer.Ordinal).Select(l => MetadataReference.CreateFromFile(l)),
        MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")),
    ];

    /// <param name="references">Libraries; a source can also name them through the alias <c>Lib</c>, which tells their types from its own, and each one through its name.</param>
    public static byte[] Compile(string name, string source, OutputKind kind = OutputKind.DynamicallyLinkedLibrary,
        OptimizationLevel optimization = OptimizationLevel.Release, params byte[][] references)
        => Compile(name, source, Platform.AnyCpu, kind, optimization, references);

    private static string NameOf(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        return md.GetString(md.GetAssemblyDefinition().Name);
    }

    /// <remarks>Deterministic, as the SDK compiles a project: otherwise two small methods with the same code share one body, and a change of one is a change of both.</remarks>
    /// <param name="platform">The architecture for the header, as <c>PlatformTarget</c> gives it.</param>
    public static byte[] Compile(string name, string source, Platform platform, OutputKind kind = OutputKind.DynamicallyLinkedLibrary,
        OptimizationLevel optimization = OptimizationLevel.Release, params byte[][] references)
    {
        var compilation = CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            // A library takes the place of the one of .NET with its name.
            [.. Runtime.Where(r => !references.Any(l => NameOf(l) == Path.GetFileNameWithoutExtension(r.Display))), .. references.Select(r => MetadataReference.CreateFromImage(r).WithAliases(["global", "Lib", NameOf(r)]))],
            new CSharpCompilationOptions(kind, optimizationLevel: optimization, platform: platform, allowUnsafe: true, deterministic: true, nullableContextOptions: NullableContextOptions.Disable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException("The test subject cannot be compiled: "
                + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        return stream.ToArray();
    }

    /// <summary>A directory with these libraries, each under its own name, as it is next to a DLL that uses them. The caller removes it.</summary>
    public static TempDirectory Beside(params byte[][] libraries)
    {
        var directory = new TempDirectory();
        foreach (var library in libraries)
        {
            using var pe = new PEReader(new MemoryStream(library, writable: false));
            var md = pe.GetMetadataReader();
            File.WriteAllBytes($"{directory.Path}{Path.DirectorySeparatorChar}{md.GetString(md.GetAssemblyDefinition().Name)}.dll", library);
        }

        return directory;
    }

    /// <summary>Why the extractor refuses the method, or nothing if it takes it.</summary>
    /// <param name="libraries">What lies next to the DLL.</param>
    public static string? Refusal(byte[] image, byte[][] libraries, string method = "M", string type = "T", Func<string, BigInteger>? texts = null)
    {
        using var directory = Beside(libraries);
        return ProgramExtractor.Extract(image, TestImage.Method(image, method, type), [], texts: texts, beside: directory.Path).Unsupported;
    }

    /// <summary>What .NET does with <c>T.M</c>: the name of the exception, or the result.</summary>
    public static string Run(byte[] image, byte[][] libraries, params object?[] arguments)
        => Run(image, (c, name) => libraries.Where(l => NameOf(l) == name.Name).Select(l => c.LoadFromStream(new MemoryStream(l))).FirstOrDefault(), arguments);

    /// <param name="library">Finds what the DLL uses beside .NET.</param>
    public static string Run(byte[] image, Func<AssemblyLoadContext, AssemblyName, Assembly?> library, params object?[] arguments)
    {
        try
        {
            return TestImage.Load(image, library).GetType("T")!.GetMethod("M")!.Invoke(null, arguments)!.ToString()!;
        }
        catch (TargetInvocationException e)
        {
            return e.InnerException!.GetType().Name;
        }
    }

    /// <summary>The source with another text in the place of every such one. Throws if there is none, because the source would stay as it is without a word.</summary>
    public static string Replaced(string source, string from, string to)
        => source.Contains(from, StringComparison.Ordinal) ? source.Replace(from, to, StringComparison.Ordinal) : throw new ArgumentException($"The source has no '{from}'.", nameof(from));

    /// <summary>A valid PE file without .NET metadata.</summary>
    public static byte[] NativeImage()
    {
        var blob = new BlobBuilder();
        new NativeBuilder().Serialize(blob);
        return blob.ToArray();
    }

    private sealed class NativeBuilder() : PEBuilder(new PEHeaderBuilder(), _ => default)
    {
        protected override System.Collections.Immutable.ImmutableArray<Section> CreateSections()
            => [new Section(".text", SectionCharacteristics.MemRead | SectionCharacteristics.MemExecute | SectionCharacteristics.ContainsCode)];

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            var builder = new BlobBuilder();
            builder.WriteBytes(0xC3, 16);
            return builder;
        }

        protected override PEDirectoriesBuilder GetDirectories() => new();
    }
}

/// <summary>Captures console and environment variables of an invocation and restores both.</summary>
internal sealed class ProcessState : IDisposable
{
    private static readonly string[] Variables =
        ["PATH", "SELVAGE_HOME", "SELVAGE_LAKE", "ELAN_HOME", "DOTNET_HOST_PATH", "DOTNET_ROOT", "LEAN_NUM_THREADS"];

    private readonly Dictionary<string, string?> _saved = Variables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _error = Console.Error;
    private readonly StringWriter _capturedOut = new() { NewLine = "\n" };
    private readonly StringWriter _capturedError = new() { NewLine = "\n" };

    public ProcessState()
    {
        Console.SetOut(_capturedOut);
        Console.SetError(_capturedError);
    }

    public string Out => _capturedOut.ToString();

    public string Error => _capturedError.ToString();

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_error);
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    /// <summary>Invokes the command line in the same process.</summary>
    public static (int Exit, string Out, string Error) Run(params string[] args)
    {
        using var state = new ProcessState();
        var exit = Selvage.Cli.Program.Main(args).GetAwaiter().GetResult();
        return (exit, state.Out, state.Error);
    }
}
