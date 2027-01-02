[assembly: DoNotParallelize]

namespace Selvage.E2E.Tests;

/// <summary>Exit code and captured console output of one in-process run of the command-line tool.</summary>
internal sealed record CliResult(int ExitCode, string Out, string Error)
{
    public string All => Out + Error;

    public override string ToString() => $"exit {ExitCode}\n--- stdout ---\n{Out}\n--- stderr ---\n{Error}";
}

/// <summary>
/// Runs <see cref="Program.Main"/> in this process, so that coverage is recorded, and restores the
/// process-wide state the tool changes: console writers and the environment variables of the toolchain.
/// </summary>
internal static class Cli
{
    private static readonly string[] Tracked = ["PATH", "DOTNET_ROOT", "LEAN_NUM_THREADS", "SELVAGE_HOME", "SELVAGE_LAKE"];

    public static Task<CliResult> RunAsync(params string[] args) => RunAsync(null, null, args);

    public static Task<CliResult> RunAsync(IReadOnlyDictionary<string, string?> environment, params string[] args) => RunAsync(environment, null, args);

    /// <summary>Runs a direct call into the pipeline with the toolchain on the search path, as the tool arranges it.</summary>
    public static async Task<T> InToolEnvironmentAsync<T>(Func<Task<T>> action)
    {
        var saved = Tracked.ToDictionary(name => name, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
        try
        {
            Toolchain.Prepare();
            return await action();
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    public static async Task<CliResult> RunAsync(IReadOnlyDictionary<string, string?>? environment, TextWriter? output, string[] args)
    {
        var saved = Tracked.Concat(environment?.Keys ?? []).Distinct(StringComparer.Ordinal)
            .ToDictionary(name => name, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
        var (previousOut, previousError) = (Console.Out, Console.Error);
        var stdout = output ?? new StringWriter();
        var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            var code = await Program.Main(args);
            return new CliResult(code, stdout.ToString()!, stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}

/// <summary>A writer that runs an action the first time a written line contains a marker.</summary>
internal sealed class TriggerWriter(string marker, Action action) : StringWriter
{
    private bool _fired;

    public override void WriteLine(string? value)
    {
        base.WriteLine(value);
        if (!_fired && value is not null && value.Contains(marker, StringComparison.Ordinal))
        {
            _fired = true;
            action();
        }
    }
}

/// <summary>
/// The environment of the end-to-end tests: repository, toolchain lock, a working directory outside
/// the repository and a Lean proof package for the prover. The prerequisites are checked once with
/// the tool's own <c>doctor</c>; if the prover is not available, every test fails with its findings.
/// </summary>
[TestClass]
public static class E2E
{
    public const string Profile = "net11-release";

    public static string RepoRoot { get; } = FindRepoRoot();

    public static string LockPath => Path.Combine(RepoRoot, "eng", "toolchain.lock.json");

    public static string WorkRoot { get; private set; } = "";

    /// <summary>
    /// A place for a DLL that a test runs in its own process. It is never unloaded: when that happens, the collector of the coverage (Microsoft.CodeCoverage, 17.13.0 and still 18.10.2) closes the standard input of
    /// the process on Linux, or the file that has its number by then. The runtime then cannot start in any child process (0x8007FF07), and every later verification ends in <c>SEL4010</c>.
    /// </summary>
    public static AssemblyLoadContext NewLoadContext(string name) => new(name, isCollectible: false);

    /// <summary>Proof package shared by the tests: the reviewed library with its package files.</summary>
    public static string ProofRoot { get; private set; } = "";

    public static string ContractsDll => Path.Combine(AppContext.BaseDirectory, "Selvage.Contracts.dll");

    private static string RepoProofs => Path.Combine(RepoRoot, "proofs");

    /// <summary>
    /// A proof package whose library is compiled already, or null. <c>eng/coverage/run.sh</c> prepares it with <c>selvage init</c> once per machine and names it in this variable, because
    /// several test processes would otherwise compile the same library at the same moment. Without it, as with a plain <c>dotnet test</c>, each process compiles the library itself.
    /// </summary>
    public const string LibraryVariable = "SELVAGE_E2E_LIBRARY";

    public static string? CompiledLibrary { get; private set; }

    /// <summary>Whether the packages have the compiler with native code for this machine (pack/Precompiled).</summary>
    public static bool IsPrecompiledHere => (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
        && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64;

    private static int _counter;

    [AssemblyInitialize]
    public static async Task InitializeAsync(TestContext context)
    {
        WorkRoot = Directory.CreateTempSubdirectory("selvage-e2e-").FullName;
        CompiledLibrary = CheckedLibrary(Environment.GetEnvironmentVariable(LibraryVariable));
        ProofRoot = NewProofRoot("proofs", CompiledLibrary);
        var doctor = await Cli.RunAsync("doctor", "--lock", LockPath, "--proofs", ProofRoot);
        if (doctor.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "End-to-end tests need the real prover (Lean and the .NET SDK of the toolchain lock), and 'selvage doctor' reports an incomplete environment. " +
                "Run the tests with the verifier SDK first on PATH. Findings:\n" + doctor);
        }
    }

    [AssemblyCleanup]
    public static void Cleanup()
    {
        if (WorkRoot.Length > 0 && Directory.Exists(WorkRoot))
        {
            DeleteTree(WorkRoot);
        }
    }

    /// <summary>A fresh directory below the working directory.</summary>
    public static string NewDirectory(string name)
    {
        var path = Path.Combine(WorkRoot, $"{name}-{Interlocked.Increment(ref _counter)}");
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>The prepared proof package. One without a compiled library ends the run: compiling it after all would hide that the preparation failed.</summary>
    public static string? CheckedLibrary(string? directory)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return null;
        }

        return File.Exists(Path.Combine(directory, ".lake", "build", "lib", "lean", "Selvage.olean")) ? directory
            : throw new InvalidOperationException($"{LibraryVariable} names '{directory}', which holds no compiled Lean library. Prepare it as eng/coverage/run.sh does, or remove the variable.");
    }

    /// <summary>A copy of the proof package of the repository with what is compiled already, so that nothing that a test does to the library reaches another one.</summary>
    public static string NewProofRoot(string name) => NewProofRoot(name, CompiledLibrary);

    /// <summary>
    /// Copies the proof package of the repository without its build output: the library and the package files. The build output comes from <paramref name="compiled"/>, or the first
    /// verification builds the library in the copy. Lake compares the sources with those that were compiled in either case.
    /// </summary>
    public static string NewProofRoot(string name, string? compiled)
    {
        var root = NewDirectory(name);
        foreach (var file in new[] { "Selvage.lean", "lakefile.toml", "lean-toolchain", "lake-manifest.json" })
        {
            File.Copy(Path.Combine(RepoProofs, file), Path.Combine(root, file));
        }

        CopyTree(Path.Combine(RepoProofs, "Selvage"), Path.Combine(root, "Selvage"), _ => true);
        if (compiled is not null)
        {
            CopyTree(Path.Combine(compiled, ".lake"), Path.Combine(root, ".lake"), _ => true);
        }

        return root;
    }

    /// <summary>The directory with only the reviewed Lean library, as the SDK package ships it.</summary>
    public static string NewLibrary()
    {
        var library = NewDirectory("library");
        File.Copy(Path.Combine(RepoProofs, "Selvage.lean"), Path.Combine(library, "Selvage.lean"));
        File.Copy(Path.Combine(RepoProofs, "lean-toolchain"), Path.Combine(library, "lean-toolchain"));
        CopyTree(Path.Combine(RepoProofs, "Selvage"), Path.Combine(library, "Selvage"), _ => true);
        return library;
    }

    public static void CopyTree(string from, string to, Func<string, bool> includeTopLevel)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in Directory.EnumerateFileSystemEntries(from))
        {
            var name = Path.GetFileName(entry);
            if (!includeTopLevel(name))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                CopyTree(entry, Path.Combine(to, name), _ => true);
            }
            else
            {
                File.Copy(entry, Path.Combine(to, name), overwrite: true);
            }
        }
    }

    public static void DeleteTree(string path)
    {
        // Git marks pack files read-only; clear the attribute so that the copy can be removed.
        foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    public static string ProfileDirectory(string outDir) => Path.Combine(outDir, Profile);

    public static ResultDocument ReadResult(string outDir)
        => EvidenceJson.Read<ResultDocument>(File.ReadAllText(Path.Combine(ProfileDirectory(outDir), "result.json")));

    public static JsonObject ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    /// <summary>Copies the toolchain lock and applies a change to it.</summary>
    public static string LockWith(Action<JsonObject> change)
    {
        var json = ReadJson(LockPath);
        change(json);
        var path = Path.Combine(NewDirectory("lock"), "toolchain.lock.json");
        File.WriteAllText(path, json.ToJsonString());
        return path;
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Selvage.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}

/// <summary>A small C# project the tests create outside the repository and have the tool build and verify.</summary>
internal sealed class Fixture
{
    private Fixture(string name, string directory)
    {
        Name = name;
        Directory = directory;
    }

    public string Name { get; }

    public string Directory { get; }

    public string ProjectPath => Path.Combine(Directory, Name + ".csproj");

    public string SourcePath => Path.Combine(Directory, "Code.cs");

    /// <summary>The assembly the build of the verification profile produces.</summary>
    public string AssemblyPath => Path.Combine(Directory, "bin", "Release", "net11.0", Name + ".dll");

    public static Fixture Create(string name, string source)
    {
        var fixture = new Fixture(name, E2E.NewDirectory(name));
        File.WriteAllText(fixture.ProjectPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <AssemblyName>{name}</AssemblyName>
                <RootNamespace>{name}</RootNamespace>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Selvage.Contracts">
                  <HintPath>{E2E.ContractsDll}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        fixture.WriteSource(source);
        return fixture;
    }

    public void WriteSource(string source) => File.WriteAllText(SourcePath, source);

    /// <summary>
    /// A copy of the built assembly whose CLI header (ECMA-335 II.25.3.3) says what the one of a ReadyToRun image says:
    /// not pure IL, and a managed native header. The IL stays as it was proven.
    /// </summary>
    public string PrecompiledCopy()
    {
        var image = File.ReadAllBytes(AssemblyPath);
        using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image, writable: false)))
        {
            var header = pe.PEHeaders.CorHeaderStartOffset;
            BitConverter.GetBytes((int)System.Reflection.PortableExecutable.CorFlags.ILLibrary).CopyTo(image, header + 16);
            BitConverter.GetBytes(pe.PEHeaders.CorHeader!.MetadataDirectory.RelativeVirtualAddress).CopyTo(image, header + 64);
            BitConverter.GetBytes(148).CopyTo(image, header + 68);
        }

        return WithImage(image);
    }

    /// <summary>
    /// Writes these bytes as the DLL of the project to a place of its own, with the PDB of the build. A change of the code leaves the identifier of the
    /// PDB in the DLL, so the two still belong together and the DLL is not refused for its origin.
    /// </summary>
    public string WithImage(byte[] image)
    {
        var copy = Path.Combine(E2E.NewDirectory("changed"), Name + ".dll");
        File.WriteAllBytes(copy, image);
        File.Copy(Path.ChangeExtension(AssemblyPath, ".pdb"), Path.ChangeExtension(copy, ".pdb"));
        return copy;
    }

    public string NewOut(string name = "out") => E2E.NewDirectory(Name + "-" + name);

    /// <summary>Arguments of verify, check, accept and approve for this project.</summary>
    public string[] Args(string command, string outDir, params string[] extra)
        => [command, "--project", ProjectPath, "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot, "--out", outDir, .. extra];

    public async Task<CliResult> RunAsync(string command, string outDir, params string[] extra)
    {
        var result = await Cli.RunAsync(Args(command, outDir, extra));
        // issue 199: in every proof file of every test, with its tables, its contract and its input.
        foreach (var file in System.IO.Directory.Exists(outDir) ? System.IO.Directory.GetFiles(outDir, JobFile.Hull, SearchOption.AllDirectories) : [])
        {
            Assert.IsEmpty(Selvage.Fixtures.RawTokens.Forgotten(await File.ReadAllTextAsync(file)), file);
        }

        return result;
    }
}

/// <summary>Sources of the fixture projects.</summary>
internal static class Sources
{
    public const string LedgerCorrect = "return total > paid ? checked(total - paid) : 0L;";

    /// <summary>The same result by another comparison: another assembly, the same contract.</summary>
    public const string LedgerCorrectOtherBody = "return total >= paid ? checked(total - paid) : 0L;";

    /// <summary>The clamp to zero is missing: (0, 1) returns -1.</summary>
    public const string LedgerBroken = "return checked(total - paid);";

    /// <summary>One method with a contract; the return statement is line 14, the first postcondition line 11.</summary>
    public static string Ledger(string body = LedgerCorrect, string method = "Outstanding", string ns = "Ledger") => $$"""
        using Selvage;

        namespace {{ns}};

        public static class Amounts
        {
            [Verify]
            public static long {{method}}(long total, long paid)
            {
                Spec.Requires(total >= 0L && paid >= 0L);
                Spec.Ensures((long result) => result >= 0L);
                Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

                {{body}}
            }
        }
        """;

    /// <summary>Two proven methods of different shape: long arithmetic with a branch and a bool parameter.</summary>
    public const string Sample = """
        using Selvage;

        namespace Sample;

        public static class Amounts
        {
            [Verify]
            public static long Outstanding(long total, long paid)
            {
                Spec.Requires(total >= 0L && paid >= 0L);
                Spec.Ensures((long result) => result >= 0L);
                Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

                return total > paid ? checked(total - paid) : 0L;
            }

            [Verify]
            public static long Pick(bool first, long a, long b)
            {
                Spec.Ensures((long r) => first ? r == a : r == b);

                return first ? a : b;
            }
        }
        """;

    /// <summary>A loop lies outside the automation: the rule stays open.</summary>
    public const string Open = """
        using Selvage;

        namespace Open;

        public static class Sums
        {
            [Verify]
            public static long SumTo(long n)
            {
                Spec.Requires(n >= 0L && n <= 1000L);
                Spec.Ensures((long r) => r >= 0L);

                long s = 0;
                for (long i = 0; i <= n; i++)
                {
                    s += i;
                }

                return s;
            }
        }
        """;

    /// <summary>
    /// A body outside the automation; its last statement is on line 13. <paramref name="members"/> are further
    /// members of the class.
    /// </summary>
    public static string Uncovered(string body, string requires = "true", string ensures = "r > a", string members = "") => $$"""
        using Selvage;

        namespace Uncovered;

        public static class Gate
        {
            [Verify]
            public static int M(int a)
            {
                Spec.Requires({{requires}});
                Spec.Ensures((int r) => {{ensures}});

                {{body}}
            }

            {{members}}
        }
        """;

    /// <summary>
    /// The automation covers the body (only truth values), but the compiled method calls another
    /// method, whose code the CIL model does not know. <paramref name="body"/> decides whether it is right.
    /// </summary>
    public static string OutsideTheModel(string body) => $$"""
        using Selvage;

        namespace Outside;

        public static class Gate
        {
            [Verify]
            public static bool Both(bool a, bool b)
            {
                Spec.Ensures((bool r) => r == (a && b));

                return {{body}};
            }

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            private static bool Same(bool x) => x.Equals(true);
        }
        """;

    /// <summary>The precondition admits only the second path.</summary>
    public const string TwoPaths = """
        using Selvage;

        namespace Damaged;

        public static class Choice
        {
            [Verify]
            public static int Pick(int a)
            {
                Spec.Requires(a == 0);
                Spec.Ensures((int r) => r == 5);

                if (a != 0)
                    return 7;
                return 5;
            }
        }
        """;

    /// <summary>The body is right, but the static constructor can throw before it runs.</summary>
    public const string StaticConstructor = """
        using Selvage;

        namespace Early;

        public static class Gate
        {
            static Gate()
            {
                if (System.Environment.GetEnvironmentVariable("SELVAGE_TEST_NEVER_SET") is not null)
                {
                    throw new System.InvalidOperationException();
                }
            }

            [Verify]
            public static int Same(int a)
            {
                Spec.Ensures((int r) => r == a);

                return a;
            }
        }
        """;

    /// <summary>
    /// Syntax of C# 14 (<c>field</c>, <c>extension</c>) and C# 15 (<c>closed</c>) next to verified methods,
    /// and the same method name in two types and as an overload.
    /// </summary>
    public const string Modern = """
        using Selvage;

        namespace Modern;

        public sealed class Name
        {
            public string Text { get => field; set => field = value.Trim(); } = "";
        }

        public static class Extensions
        {
            extension(string text)
            {
                public bool IsShort => text.Length < 3;
            }
        }

        public closed class Shape;
        public sealed class Circle : Shape;

        public static class Ring
        {
            [Verify]
            public static int Next(int a, int last)
            {
                Spec.Requires(a >= 0 && a <= last);
                Spec.Ensures((int r) => r >= 0 && r <= last);

                return a == last ? 0 : checked(a + 1);
            }

            [Verify]
            public static int Next(int a)
            {
                Spec.Ensures((int r) => r == a);

                return a;
            }
        }

        public static class Light
        {
            [Verify]
            public static int Next(int a)
            {
                Spec.Ensures((int r) => r >= a);

                return a;
            }
        }
        """;

    /// <summary>A rule about an enum; <paramref name="last"/> is returned for everything that is not red.</summary>
    public static string Signal(string last) => $$"""
        using Selvage;

        namespace Signal;

        public enum Light { Red, Green, Yellow }

        public static class Lights
        {
            [Verify]
            public static Light Next(Light current)
            {
                Spec.Ensures((Light r) => r == Light.Red || r == Light.Green);
                Spec.Ensures((Light r) => (r == Light.Green) == (current == Light.Red));

                if (current == Light.Red)
                    return Light.Green;
                return {{last}};
            }
        }
        """;

    /// <summary>One refuted and one open method in the same project.</summary>
    public const string Mixed = """
        using Selvage;

        namespace Mixed;

        public static class Amounts
        {
            [Verify]
            public static long Outstanding(long total, long paid)
            {
                Spec.Requires(total >= 0L && paid >= 0L);
                Spec.Ensures((long result) => result >= 0L);

                return checked(total - paid);
            }

            [Verify]
            public static long SumTo(long n)
            {
                Spec.Requires(n >= 0L && n <= 1000L);
                Spec.Ensures((long r) => r >= 0L);

                long s = 0;
                for (long i = 0; i <= n; i++)
                {
                    s += i;
                }

                return s;
            }
        }
        """;

    public const string DoorCorrect = "return action == 0 ? 1 - state : state;";

    /// <summary>The toggle is ignored: from state 0, action 0 stays in 0 instead of 1.</summary>
    public const string DoorBroken = "return state;";

    /// <summary>A finite process: a door with two states (0 closed, 1 open) and two actions (0 toggle, 1 keep).</summary>
    public static string Door(string body = DoorCorrect) => $$"""
        using Selvage;

        namespace Door;

        public static class Machine
        {
            [Verify]
            [Transition(InitialState = 0, StateCount = 2, ActionCount = 2)]
            public static int Step(int state, int action)
            {
                Spec.Step(action == 0 ? 1 - state : state);
                Spec.Ensures((int r) => r == 0 || r == 1);

                if (state < 0 || state > 1 || action < 0 || action > 1)
                {
                    return -1;
                }

                {{body}}
            }
        }
        """;

    /// <summary>One method per way to prove a static method on values, all correct and all with the same option.</summary>
    public static string WithOption(string option) => $$"""
        using System.Runtime.CompilerServices;
        using Selvage;

        namespace Options;

        public static class Amounts
        {
            [Verify, MethodImpl(MethodImplOptions.{{option}})]
            public static int Larger(int a, int b)
            {
                Spec.Ensures((int r) => r >= a && r >= b);

                return a > b ? a : b;
            }

            [Verify, MethodImpl(MethodImplOptions.{{option}})]
            public static bool Not(bool a)
            {
                Spec.Ensures((bool r) => r == !a);

                return !a;
            }

            [Verify, Transition(InitialState = 0, StateCount = 2, ActionCount = 1), MethodImpl(MethodImplOptions.{{option}})]
            public static int Toggle(int state, int action)
            {
                Spec.Step(1 - state);
                Spec.Ensures((int r) => r == 0 || r == 1);

                if (state < 0 || state > 1 || action != 0)
                {
                    return -1;
                }

                return 1 - state;
            }
        }
        """;

    /// <summary>No method carries [Verify].</summary>
    public const string Unmarked = """
        namespace Unmarked;

        public static class Amounts
        {
            public static long Twice(long a) => checked(a * 2L);
        }
        """;

    /// <summary>Rules that cannot be bound: a parameter type outside the profile, a call in a contract, a missing postcondition.</summary>
    public const string Faulty = """
        using Selvage;

        namespace Faulty;

        public static class Things
        {
            [Verify]
            public static long Len(System.Half s)
            {
                Spec.Ensures((long r) => r >= 0L);
                return (long)s;
            }

            [Verify]
            public static long Calls(long a)
            {
                Spec.Ensures((long r) => r == System.Math.Abs(a));
                return a;
            }

            [Verify]
            public static long NoPost(long a)
            {
                return a;
            }
        }
        """;

    /// <summary>Does not compile.</summary>
    public const string Uncompilable = """
        namespace Uncompilable;

        public static class Amounts
        {
            public static long Twice(long a) => missing;
        }
        """;

    /// <summary>
    /// Subject of the catalog mode: rules in a contract chain (second notation) and methods that
    /// a catalog can name although they lie outside the profile.
    /// </summary>
    public const string Legacy = """
        using Selvage.Contracts;

        namespace Legacy;

        public class Calc
        {
            public static long Twice(long a) => checked(a * 2L);

            public static long Other(long a) => a;

            public long Instance(long a) => a + 1;

            public static string Greet(string name) => name.Trim();

            public static double Half(double x) => x / 2.0;
        }

        public static class Rules
        {
            public static readonly IRule L01 = Verify.For<long, long>(Calc.Twice)
                .Rule("L01")
                .Requires(a => a >= 0L && a <= 1000L)
                .Ensures((a, result) => result == checked(a + a));
        }
        """;
}
