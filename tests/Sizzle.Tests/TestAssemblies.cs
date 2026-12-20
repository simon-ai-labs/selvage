using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sizzle.Tests;

/// <summary>
/// Kleine, im Test uebersetzte Assemblies als Pruefgegenstand fuer Inspektion und Probelauf.
/// Sie enthalten genau die Formen (Signaturen, Attribute, Verhalten), die ein Test braucht, und
/// haben nichts mit den Beispielprojekten zu tun.
/// </summary>
internal static class TestAssemblies
{
    private static readonly MetadataReference[] Runtime =
    [
        .. new[] { typeof(object), typeof(Console), typeof(System.Runtime.GCSettings), typeof(List<>), typeof(System.Collections.Generic.Dictionary<,>) }
            .Select(t => t.Assembly.Location).Distinct(StringComparer.Ordinal).Select(l => MetadataReference.CreateFromFile(l)),
        MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")),
    ];

    public static byte[] Compile(string name, string source, OutputKind kind = OutputKind.DynamicallyLinkedLibrary,
        OptimizationLevel optimization = OptimizationLevel.Release, params byte[][] references)
    {
        var compilation = CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            [.. Runtime, .. references.Select(r => MetadataReference.CreateFromImage(r))],
            new CSharpCompilationOptions(kind, optimizationLevel: optimization, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Disable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException("Der Pruefgegenstand laesst sich nicht uebersetzen: "
                + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        return stream.ToArray();
    }

    /// <summary>Eine gueltige PE-Datei ohne .NET-Metadaten.</summary>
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

/// <summary>Faengt Konsole und Umgebungsvariablen eines Aufrufs ein und stellt beides wieder her.</summary>
internal sealed class ProcessState : IDisposable
{
    private static readonly string[] Variables =
        ["PATH", "SIZZLE_HOME", "SIZZLE_LEANCIL", "DOTNET_HOST_PATH", "DOTNET_ROOT", "LEANCIL_CACHE_DIR", "LEAN_NUM_THREADS"];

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

    /// <summary>Ruft die Kommandozeile im selben Prozess auf.</summary>
    public static (int Exit, string Out, string Error) Run(params string[] args)
    {
        using var state = new ProcessState();
        var exit = Sizzle.Cli.Program.Main(args).GetAwaiter().GetResult();
        return (exit, state.Out, state.Error);
    }
}
