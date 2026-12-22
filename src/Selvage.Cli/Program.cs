using Selvage.Backend.Lean;
using Selvage.Cli.Identity;
using Selvage.Cli.Pipeline;
using Selvage.Evidence;
using Selvage.Frontend.Emit;

namespace Selvage.Cli;

public static class Program
{
    private const string Usage = """
        selvage - formal evidence for existing C# projects

          selvage setup     --lock <file> [--archive <lean.zip>]
                              Installs the pinned Lean for this user if it is missing; --archive takes a file fetched beforehand.
          selvage init      --proofs <directory> --name <Assembly> --lock <file> [--library <directory>]
                              Creates the Lean package of a project and builds the Selvage library.
          selvage doctor    --lock <file> [--lake <path>] [--proofs <directory>]
          selvage inspect   <assembly.dll> [--method <signature>]
          selvage bind      --contracts <project.csproj> [--framework <tfm>] [--out <contract.ir.json>]
          selvage emit-lean --contracts <project.csproj> [--framework <tfm>] --rule <ID>
          selvage verify    --project <project.csproj>... --lock <file> --proofs <directory> --out <directory>
                              [--profile <name>] [--format text|msbuild]
                              [--required <selvage.required.json>] [--assembly <Name>=<path.dll>]
                              [--compilation <file>]   compiler inputs that the build target captured; the project is not built again
                              Rules are written as [Verify] with Spec.Requires/Spec.Ensures in the methods; Selvage generates the proof.
          selvage accept    (like verify) release run: two separate fresh runs over all rules (no --rule), both must prove everything
          selvage approve   --project <project.csproj> --lock <file> --proofs <directory> --out <directory> --required <file>
                              Records the required rules and their contracts as the required set.
          selvage verify    --catalog <file> --lock <file> --profile <name> --proofs <directory> --out <directory>
                              --assembly <Name>=<path.dll> [--contracts <project.csproj>] [--delivered <Name>=<path.dll>]
                              [--rule <ID>]... [--timeout <seconds>] [--run <name>] [--no-probe] [--lake <path>]
          selvage catalog   --project <project.csproj>... [--profile <name>] [--out <file>]
                              Writes the required set derived from the source code.
          selvage check     (like verify) only decides on existing evidence; re-verifies nothing and builds nothing

        Exit codes: 0 satisfied, 2 refuted, 3 open or unsupported, 4 technical error.
        If several states are present, 4 takes precedence over 2, and 2 over 3.
        """;

    public static async Task<int> Main(string[] args)
    {
        // Only a request for help and nothing else is answered with success. As the value of an option, or next
        // to other arguments, the word must not turn a verification into a run that checked nothing.
        if (args.Length == 0 || args is ["help" or "-h" or "--help"] or [_, "-h" or "--help"])
        {
            Console.Out.WriteLine(Usage);
            return args.Length == 0 ? ExitCodes.TechnicalError : 0;
        }

        try
        {
            Toolchain.Prepare();
            var rest = args[1..];
            return args[0] switch
            {
                "probe" => Prober.RunChild(rest),
                "doctor" => await DoctorAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "inspect" => Inspect(Arguments.Parse(rest)),
                "bind" => await BindAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "emit-lean" => await EmitLeanAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "verify" => await VerifyPipeline.RunAsync(Options(Arguments.Parse(rest))).ConfigureAwait(false),
                "check" => await VerifyPipeline.DecideAsync(Options(Arguments.Parse(rest))).ConfigureAwait(false),
                "accept" => await VerifyPipeline.AcceptAsync(Options(Arguments.Parse(rest))).ConfigureAwait(false),
                "approve" => await VerifyPipeline.ApproveAsync(Options(Arguments.Parse(rest))).ConfigureAwait(false),
                "catalog" => await CatalogAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "setup" => await SetupAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "init" => await InitAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "--version" => Version(),
                _ => Unknown(args[0]),
            };
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine($"Error: {Codes.InvalidArguments}: {e.Message}");
            return ExitCodes.TechnicalError;
        }
    }

    /// <summary>
    /// Installs the pinned Lean unless it is there. The build calls this before every verification, so
    /// failures are written as build errors. With SELVAGE_LAKE the caller brings Lean; nothing is installed.
    /// </summary>
    private static async Task<int> SetupAsync(Arguments a)
    {
        var lockPath = a.Required("lock");
        var archive = a.Single("archive");
        a.RejectUnused();

        static int Fail(string code, string message)
        {
            Console.Out.WriteLine($"Selvage: error {code}: {message.ReplaceLineEndings(" ")}");
            return ExitCodes.TechnicalError;
        }

        ToolchainLock toolLock;
        try
        {
            toolLock = EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(lockPath).ConfigureAwait(false));
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            return Fail(Codes.ToolchainMismatch, $"The toolchain lock '{lockPath}' is not readable: {e.Message}");
        }

        if (Environment.GetEnvironmentVariable("SELVAGE_LAKE") is { Length: > 0 } || Toolchain.FindLean(toolLock.LeanToolchain) is not null)
        {
            return 0;
        }

        if (Toolchain.LeanDirectory(toolLock.LeanToolchain) is not { } target)
        {
            return Fail(Codes.ToolchainMismatch, $"The toolchain lock names no release of Lean: '{toolLock.LeanToolchain}'.");
        }

        var platform = Toolchain.Platform;
        if (toolLock.LeanArchives?.GetValueOrDefault(platform) is not { } pinned)
        {
            return Fail(Codes.MissingComponent, $"Lean ({toolLock.LeanToolchain}) is not installed, and the toolchain lock names no archive for {platform}. Install it with elan.");
        }

        if (!Uri.TryCreate(pinned.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            return Fail(Codes.ToolchainMismatch, $"The toolchain lock names no https address for Lean: '{pinned.Url}'.");
        }

        var result = await new LeanInstaller().InstallAsync(target, url, pinned.Sha256, archive, Console.Out).ConfigureAwait(false);
        return result.Ready ? 0 : Fail(
            result.Outcome == LeanInstallOutcome.WrongArchive ? Codes.ToolchainMismatch : Codes.MissingComponent,
            result.Diagnostic + (archive is null && result.Outcome == LeanInstallOutcome.Unavailable
                ? $" Without network access, fetch {url} elsewhere and set the property SelvageLeanArchive to the file."
                : ""));
    }

    private static async Task<int> InitAsync(Arguments a)
    {
        var toolLock = EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(a.Required("lock")).ConfigureAwait(false));
        var proofs = Path.GetFullPath(a.Required("proofs"));
        var name = a.Required("name");
        var library = a.Single("library") ?? ProofWorkspace.DefaultLibrary;
        a.RejectUnused();
        Toolchain.UseLean(toolLock.LeanToolchain);
        return await ProofWorkspace.InitAsync(proofs, name, toolLock, library, Console.Out).ConfigureAwait(false);
    }

    private static int Version()
    {
        Console.Out.WriteLine("selvage " + VerifyPipeline.ToolVersion);
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Error: {Codes.InvalidArguments}: Unknown command '{command}'.\n\n{Usage}");
        return ExitCodes.TechnicalError;
    }

    private static VerifyOptions Options(Arguments a)
    {
        var options = new VerifyOptions
        {
            CatalogPath = a.Single("catalog"),
            Projects = a.Many("project").Select(Path.GetFullPath).ToList(),
            Compilations = a.Many("compilation").Select(Path.GetFullPath).ToList(),
            Format = a.Single("format") ?? "text",
            LockPath = a.Required("lock"),
            Profile = a.Single("profile") ?? "net11-release",
            ProofRoot = Path.GetFullPath(a.Required("proofs")),
            OutDir = Path.GetFullPath(a.Required("out")),
            ContractsProject = a.Single("contracts"),
            ContractsFramework = a.Single("framework"),
            Assemblies = a.Pairs("assembly"),
            Delivered = a.Pairs("delivered"),
            RequiredPath = a.Single("required"),
            Probe = !a.Flag("no-probe"),
            OnlyRules = a.Many("rule").Count == 0 ? null : a.Many("rule").ToHashSet(StringComparer.Ordinal),
        };
        if (a.Single("timeout") is { } timeout)
        {
            options = options with { Timeout = TimeSpan.FromSeconds(Seconds(timeout)) };
        }

        if (a.Single("run") is { } run)
        {
            options = options with { RunId = VerifyPipeline.IsSimpleName(run) ? run : throw new ArgumentException($"--run expects a name of letters, digits, '.', '_' and '-': '{run}'.") };
        }

        if (a.Single("lake") is { } lake)
        {
            options = options with { Lake = lake };
        }

        a.RejectUnused();
        return options;
    }

    /// <summary>Largest value of <c>--timeout</c>: one day.</summary>
    public const int MaxTimeoutSeconds = 86_400;

    private static int Seconds(string text)
        => int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= MaxTimeoutSeconds
            ? seconds
            : throw new ArgumentException($"--timeout expects whole seconds from 1 to {MaxTimeoutSeconds}: '{text}'.");

    /// <summary>Writes the required set derived from the source code, for example for a review.</summary>
    private static async Task<int> CatalogAsync(Arguments a)
    {
        var projects = a.Many("project").Select(Path.GetFullPath).ToList();
        if (projects.Count == 0)
        {
            throw new ArgumentException("The option --project is missing.");
        }

        var result = await CodeCatalog.BuildAsync(projects, a.Single("profile") ?? "net11-release").ConfigureAwait(false);
        var output = a.Single("out");
        a.RejectUnused();
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine("Error: " + error);
        }

        if (result.Catalog is null)
        {
            return ExitCodes.TechnicalError;
        }

        var json = EvidenceJson.Write(result.Catalog);
        if (output is null)
        {
            Console.Out.Write(json);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            await File.WriteAllTextAsync(output, json).ConfigureAwait(false);
        }

        return 0;
    }

    private static int Inspect(Arguments a)
    {
        var path = a.Positional(0) ?? throw new ArgumentException("inspect expects the path of an assembly.");
        AssemblyFacts facts;
        try
        {
            facts = AssemblyInspector.Inspect(path);
        }
        catch (Exception e) when (e is IOException or BadImageFormatException)
        {
            Console.Error.WriteLine($"{Codes.TargetNotFound}: {e.Message}");
            return ExitCodes.TechnicalError;
        }

        if (a.Single("method") is { } signature)
        {
            var resolution = AssemblyInspector.Resolve(facts, signature);
            if (resolution.Subject is null)
            {
                Console.Error.WriteLine($"{resolution.Code}: {resolution.Message}");
                return ExitCodes.TechnicalError;
            }

            Console.Out.Write(EvidenceJson.Write(resolution.Subject));
            return 0;
        }

        Console.Out.WriteLine($"Assembly   {facts.Name}");
        Console.Out.WriteLine($"SHA-256    {facts.Sha256}");
        Console.Out.WriteLine($"MVID       {facts.Mvid}");
        Console.Out.WriteLine($"Profile    {facts.TargetFramework}/{facts.Configuration}");
        foreach (var (name, digest) in facts.References)
        {
            Console.Out.WriteLine($"Reference  {name} {digest}");
        }

        foreach (var method in facts.Methods.Where(m => m.IsStatic && m.HasBody))
        {
            Console.Out.WriteLine($"{method.Token}  {method.Signature}");
        }

        return 0;
    }

    private static async Task<int> BindAsync(Arguments a)
    {
        var contracts = await ContractProject.BindAsync(Path.GetFullPath(a.Required("contracts")), a.Single("configuration") ?? "Release", a.Single("framework")).ConfigureAwait(false);
        foreach (var error in contracts.Errors)
        {
            Console.Error.WriteLine(error);
        }

        if (contracts.Errors.Count > 0)
        {
            return ExitCodes.TechnicalError;
        }

        if (a.Single("out") is { } output)
        {
            await File.WriteAllTextAsync(output, contracts.IrJson).ConfigureAwait(false);
        }

        foreach (var (id, digest) in contracts.Digests.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            Console.Out.WriteLine($"{id}  {digest}  {contracts.Rules[id].Target.Signature}");
        }

        return 0;
    }

    private static async Task<int> EmitLeanAsync(Arguments a)
    {
        var contracts = await ContractProject.BindAsync(Path.GetFullPath(a.Required("contracts")), a.Single("configuration") ?? "Release", a.Single("framework")).ConfigureAwait(false);
        var id = a.Required("rule");
        if (contracts.Errors.Count > 0 || !contracts.Rules.TryGetValue(id, out var rule))
        {
            foreach (var error in contracts.Errors)
            {
                Console.Error.WriteLine(error);
            }

            Console.Error.WriteLine($"{Codes.ContractMissing}: The rule {id} is not present in the contract project.");
            return ExitCodes.TechnicalError;
        }

        Console.Out.Write(LeanEmitter.Contract(rule));
        return 0;
    }

    private static async Task<int> DoctorAsync(Arguments a)
    {
        var ok = true;
        void Line(bool good, string text)
        {
            ok &= good;
            Console.Out.WriteLine((good ? "  ok       " : "  MISSING  ") + text);
        }

        ToolchainLock? toolLock = null;
        try
        {
            toolLock = EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(a.Required("lock")).ConfigureAwait(false));
            Line(true, $"Toolchain lock read: {toolLock.LeanToolchain}, .NET SDK {toolLock.VerifierSdk.Version}");
            if (VerifyPipeline.LockProblem(toolLock) is { } problem)
            {
                Line(false, problem);
            }

            Toolchain.UseLean(toolLock.LeanToolchain);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            Line(false, "Toolchain lock is not readable: " + e.Message);
        }

        var proofRoot = a.Single("proofs");
        var package = proofRoot is not null && Directory.Exists(proofRoot);

        // A proof package names its toolchain itself. Without one the pinned toolchain is asked for:
        // the setup installs it without making it the default of elan.
        var pinned = !package && toolLock is not null ? new Dictionary<string, string?> { ["ELAN_TOOLCHAIN"] = toolLock.LeanToolchain } : null;
        var runner = new LeanRunner(a.Single("lake") ?? Environment.GetEnvironmentVariable("SELVAGE_LAKE") ?? "lake", TimeSpan.FromMinutes(1), pinned);
        var lean = await runner.ToolchainAsync(package ? proofRoot! : Directory.GetCurrentDirectory()).ConfigureAwait(false);
        if (lean.Value is null)
        {
            Line(false, lean.Diagnostic);
        }
        else if (toolLock is not null)
        {
            Line(lean.Value == toolLock.LeanToolchain, $"Lean toolchain {lean.Value} (pinned {toolLock.LeanToolchain})");
        }
        else
        {
            Line(true, $"Lean toolchain {lean.Value} found");
        }

        // The SDK that a build started here would use (global.json decides). That the right one is installed
        // somewhere is not enough.
        var sdk = await ProcessRunner.RunAsync("dotnet", ["--version"], null, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        if (toolLock is not null)
        {
            var selected = sdk.ExitCode == 0 ? sdk.StandardOutput.Trim() : null;
            Line(toolLock.VerifierSdk.Accepts(selected), $".NET SDK {toolLock.VerifierSdk.Version} for the verifier, rollForward {toolLock.VerifierSdk.RollForward} (selected here: {selected ?? "none"})");
        }

        if (proofRoot is { } proofs)
        {
            Line(File.Exists(Path.Combine(proofs, "lakefile.toml")), "proofs/lakefile.toml present");
            Line(File.Exists(Path.Combine(proofs, "Selvage", "Cil.lean")) && File.Exists(Path.Combine(proofs, "Selvage", "Cil", "Paths.lean")), "Selvage library with the CIL model present (otherwise: 'selvage init')");
            var violations = ProofPolicy.Check(proofs);
            Line(violations.Count == 0, violations.Count == 0 ? "Source rules of the proof modules observed" : $"{violations[0].File}:{violations[0].Line}: {violations[0].Message}");
        }

        a.RejectUnused();
        Console.Out.WriteLine(ok ? "Environment complete." : "Environment incomplete; verification runs would end with SEL4009 or SEL4010.");
        return ok ? 0 : ExitCodes.TechnicalError;
    }
}

/// <summary>Simple, strict argument parsing: unknown options are an error.</summary>
public sealed class Arguments
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);
    private readonly List<string> _positional = [];
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal) { "no-probe" };

    public static Arguments Parse(string[] args)
    {
        var result = new Arguments();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                result._positional.Add(args[i]);
                continue;
            }

            var name = args[i][2..];
            if (!result._options.TryGetValue(name, out var values))
            {
                result._options[name] = values = [];
            }

            if (Flags.Contains(name))
            {
                values.Add("true");
            }
            else if (i + 1 < args.Length)
            {
                values.Add(args[++i]);
            }
            else
            {
                throw new ArgumentException($"The option --{name} expects a value.");
            }
        }

        return result;
    }

    public string? Positional(int index) => index < _positional.Count ? _positional[index] : null;

    public IReadOnlyList<string> Many(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var values) ? values : [];
    }

    public string? Single(string name)
    {
        var values = Many(name);
        return values.Count switch
        {
            0 => null,
            1 => values[0],
            _ => throw new ArgumentException($"The option --{name} may be given only once."),
        };
    }

    public string Required(string name) => Single(name) ?? throw new ArgumentException($"The option --{name} is missing.");

    public bool Flag(string name) => Many(name).Count > 0;

    public Dictionary<string, string> Pairs(string name)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in Many(name))
        {
            var split = value.IndexOf('=');
            if (split <= 0 || !result.TryAdd(value[..split], Path.GetFullPath(value[(split + 1)..])))
            {
                throw new ArgumentException($"--{name} expects <Name>=<path>, once per name: '{value}'.");
            }
        }

        return result;
    }

    public void RejectUnused()
    {
        var unknown = _options.Keys.Where(k => !_used.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException("Unknown option: --" + string.Join(", --", unknown));
        }
    }
}
