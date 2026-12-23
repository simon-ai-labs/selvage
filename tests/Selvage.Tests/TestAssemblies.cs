using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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
            throw new InvalidOperationException("The test subject cannot be compiled: "
                + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        return stream.ToArray();
    }

    /// <summary>
    /// The image with another CLI header (ECMA-335 II.25.3.3): its flags, and the size of the managed native header,
    /// the directory in which a ReadyToRun image names its native code.
    /// </summary>
    public static byte[] WithCliHeader(byte[] image, CorFlags flags, int nativeHeaderSize)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var header = pe.PEHeaders.CorHeaderStartOffset;
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((int)flags).CopyTo(changed, header + 16);
        BitConverter.GetBytes(nativeHeaderSize).CopyTo(changed, header + 68);
        return changed;
    }

    /// <summary>The image with other flags at one method (ECMA-335 II.22.26), also such as no compiler writes.</summary>
    public static byte[] WithMethodFlags(byte[] image, int methodToken, MethodImplAttributes implementation, MethodAttributes added = 0)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MethodDef) + ((methodToken & 0xFFFFFF) - 1) * md.GetTableRowSize(TableIndex.MethodDef);
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes((ushort)implementation).CopyTo(changed, row + 4);
        BitConverter.GetBytes((ushort)(BitConverter.ToUInt16(image, row + 6) | (ushort)added)).CopyTo(changed, row + 6);
        return changed;
    }

    /// <summary>The image with a further flag at one type (ECMA-335 II.22.37).</summary>
    public static byte[] WithTypeFlag(byte[] image, string type, TypeAttributes added)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var number = MetadataTokens.GetRowNumber(md.TypeDefinitions.Single(t => md.StringComparer.Equals(md.GetTypeDefinition(t).Name, type)));
        var row = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.TypeDef) + (number - 1) * md.GetTableRowSize(TableIndex.TypeDef);
        var changed = (byte[])image.Clone();
        BitConverter.GetBytes(BitConverter.ToUInt32(image, row) | (uint)added).CopyTo(changed, row);
        return changed;
    }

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
