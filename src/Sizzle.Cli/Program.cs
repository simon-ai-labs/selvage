using Sizzle.Backend.LeanCil;
using Sizzle.Cli.Identity;
using Sizzle.Cli.Pipeline;
using Sizzle.Evidence;
using Sizzle.Frontend.Emit;

namespace Sizzle.Cli;

public static class Program
{
    private const string Usage = """
        sizzle - formale Nachweise fuer bestehende C#-Projekte

          sizzle init      --proofs <verzeichnis> --name <Assembly> --lock <datei> [--library <verzeichnis>]
                              Legt das Lean-Paket eines Projekts an und baut die Bibliothek Sizzle.
          sizzle doctor    --lock <datei> [--leancil <pfad>] [--proofs <verzeichnis>]
          sizzle inspect   <assembly.dll> [--method <signatur>]
          sizzle bind      --contracts <projekt.csproj> [--framework <tfm>] [--out <contract.ir.json>]
          sizzle emit-lean --contracts <projekt.csproj> [--framework <tfm>] --rule <ID>
          sizzle verify    --project <projekt.csproj>... --lock <datei> --proofs <verzeichnis> --out <verzeichnis>
                              [--profile <name>] [--format text|msbuild]
                              [--required <sizzle.required.json>]
                              Regeln stehen als [Verify] mit Spec.Requires/Spec.Ensures in den Methoden; den Beweis erzeugt Sizzle.
          sizzle accept    (wie verify) Freigabelauf: zwei getrennte frische Laeufe, beide muessen alles beweisen
          sizzle approve   --project <projekt.csproj> --required <datei>  haelt die Pflichtregeln als Sollmenge fest
          sizzle verify    --catalog <datei> --lock <datei> --profile <name> --proofs <verzeichnis> --out <verzeichnis>
                              --assembly <Name>=<pfad.dll> [--contracts <projekt.csproj>] [--delivered <Name>=<pfad.dll>]
                              [--rule <ID>]... [--timeout <sekunden>] [--fresh] [--no-probe] [--leancil <pfad>]
          sizzle catalog   --project <projekt.csproj>... [--profile <name>] [--out <datei>]
                              Schreibt die aus dem Quelltext abgeleitete Sollmenge.
          sizzle check     (wie verify) entscheidet nur ueber vorhandene Nachweise und prueft nichts neu

        Rueckgabecodes: 0 erfuellt, 2 widerlegt, 3 offen oder nicht unterstuetzt, 4 technischer Fehler.
        Sind mehrere Zustaende vorhanden, gilt 4 vor 2 vor 3.
        """;

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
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
                "init" => await InitAsync(Arguments.Parse(rest)).ConfigureAwait(false),
                "--version" => Version(),
                _ => Unknown(args[0]),
            };
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine("Fehler: " + e.Message);
            return ExitCodes.TechnicalError;
        }
    }

    private static async Task<int> InitAsync(Arguments a)
    {
        var toolLock = EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(a.Required("lock")).ConfigureAwait(false));
        var proofs = Path.GetFullPath(a.Required("proofs"));
        var name = a.Required("name");
        var library = a.Single("library") ?? ProofWorkspace.DefaultLibrary;
        a.RejectUnused();
        return await ProofWorkspace.InitAsync(proofs, name, toolLock, library, Console.Out).ConfigureAwait(false);
    }

    private static int Version()
    {
        Console.Out.WriteLine("sizzle " + VerifyPipeline.ToolVersion);
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Unbekannter Befehl '{command}'.\n\n{Usage}");
        return ExitCodes.TechnicalError;
    }

    private static VerifyOptions Options(Arguments a)
    {
        var options = new VerifyOptions
        {
            CatalogPath = a.Single("catalog"),
            Projects = a.Many("project").Select(Path.GetFullPath).ToList(),
            Format = a.Single("format") ?? "text",
            LockPath = a.Required("lock"),
            Profile = a.Single("profile") ?? "net11-release",
            ProofRoot = Path.GetFullPath(a.Required("proofs")),
            OutDir = Path.GetFullPath(a.Required("out")),
            ContractsProject = a.Single("contracts"),
            ContractsFramework = a.Single("framework"),
            Assemblies = a.Pairs("assembly"),
            Delivered = a.Pairs("delivered"),
            Fresh = a.Flag("fresh"),
            RequiredPath = a.Single("required"),
            Probe = !a.Flag("no-probe"),
            OnlyRules = a.Many("rule").Count == 0 ? null : a.Many("rule").ToHashSet(StringComparer.Ordinal),
        };
        if (a.Single("timeout") is { } timeout)
        {
            options = options with { Timeout = TimeSpan.FromSeconds(int.Parse(timeout, System.Globalization.CultureInfo.InvariantCulture)) };
        }

        if (a.Single("leancil") is { } leancil)
        {
            options = options with { LeanCil = leancil };
        }

        a.RejectUnused();
        return options;
    }

    /// <summary>Schreibt die aus dem Quelltext abgeleitete Sollmenge, zum Beispiel fuer ein Review.</summary>
    private static async Task<int> CatalogAsync(Arguments a)
    {
        var projects = a.Many("project").Select(Path.GetFullPath).ToList();
        if (projects.Count == 0)
        {
            throw new ArgumentException("Die Option --project fehlt.");
        }

        var result = await CodeCatalog.BuildAsync(projects, a.Single("profile") ?? "net11-release").ConfigureAwait(false);
        var output = a.Single("out");
        a.RejectUnused();
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine("Fehler: " + error);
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
        var path = a.Positional(0) ?? throw new ArgumentException("inspect erwartet den Pfad einer Assembly.");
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
        Console.Out.WriteLine($"Profil     {facts.TargetFramework}/{facts.Configuration}");
        foreach (var (name, digest) in facts.References)
        {
            Console.Out.WriteLine($"Referenz   {name} {digest}");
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

            Console.Error.WriteLine($"{Codes.ContractMissing}: Die Regel {id} ist im Vertragsprojekt nicht vorhanden.");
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
            Console.Out.WriteLine((good ? "  ok     " : "  FEHLT  ") + text);
        }

        ToolchainLock? toolLock = null;
        try
        {
            toolLock = EvidenceJson.Read<ToolchainLock>(await File.ReadAllTextAsync(a.Required("lock")).ConfigureAwait(false));
            Line(true, $"Werkzeugfestlegung gelesen: LeanCIL {toolLock.LeanCil.Revision[..12]}, {toolLock.LeanToolchain}");
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
        {
            Line(false, "Werkzeugfestlegung nicht lesbar: " + e.Message);
        }

        var client = new LeanCilClient(a.Single("leancil") ?? Environment.GetEnvironmentVariable("SIZZLE_LEANCIL") ?? "leancil", TimeSpan.FromMinutes(1));
        var version = await client.VersionAsync().ConfigureAwait(false);
        if (version.Value is null)
        {
            Line(false, "leancil: " + version.Diagnostic);
        }
        else
        {
            Line(true, $"leancil {version.Value.Version} gefunden");
            if (toolLock is not null)
            {
                Line(version.Value.Revision == toolLock.LeanCil.Revision, $"LeanCIL-Revision {version.Value.Revision} (festgelegt {toolLock.LeanCil.Revision})");
                Line(version.Value.LeanToolchain == toolLock.LeanToolchain, $"Lean-Toolchain {version.Value.LeanToolchain} (festgelegt {toolLock.LeanToolchain})");
                Line(toolLock.LeanCil.PackageVersion is null || toolLock.LeanCil.PackageVersion == version.Value.Version,
                    $"Paketversion {version.Value.Version} (festgelegt {toolLock.LeanCil.PackageVersion ?? "nicht festgelegt"})");
            }
        }

        var sdk = await ProcessRunner.RunAsync("dotnet", ["--list-sdks"], null, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        var sdks = sdk.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')[0]).ToList();
        if (toolLock is not null)
        {
            var wanted = toolLock.VerifierSdk.Version;
            var band = wanted[..wanted.LastIndexOf('.')];
            Line(sdks.Any(s => s.StartsWith(band, StringComparison.Ordinal)), $".NET SDK {wanted} fuer den Pruefer (vorhanden: {string.Join(", ", sdks)})");
        }

        if (a.Single("proofs") is { } proofs)
        {
            Line(File.Exists(Path.Combine(proofs, "lake-manifest.json")), "proofs/lake-manifest.json vorhanden");
            Line(Directory.Exists(Path.Combine(proofs, ".lake", "packages", "leancil")), "LeanCIL-Abhaengigkeit des Beweispakets aufgeloest (sonst: 'lake update' in proofs/)");
            var violations = ProofPolicy.Check(proofs);
            Line(violations.Count == 0, violations.Count == 0 ? "Quelltextregeln der Beweismodule eingehalten" : $"{violations[0].File}:{violations[0].Line}: {violations[0].Message}");
        }

        a.RejectUnused();
        Console.Out.WriteLine(ok ? "Umgebung vollstaendig." : "Umgebung unvollstaendig; Pruefungen wuerden mit SIZ4009 oder SIZ4010 enden.");
        return ok ? 0 : ExitCodes.TechnicalError;
    }
}

/// <summary>Einfache, strenge Argumentanalyse: unbekannte Optionen sind ein Fehler.</summary>
public sealed class Arguments
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);
    private readonly List<string> _positional = [];
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal) { "fresh", "no-probe" };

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
                throw new ArgumentException($"Die Option --{name} erwartet einen Wert.");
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
            _ => throw new ArgumentException($"Die Option --{name} darf nur einmal angegeben werden."),
        };
    }

    public string Required(string name) => Single(name) ?? throw new ArgumentException($"Die Option --{name} fehlt.");

    public bool Flag(string name) => Many(name).Count > 0;

    public Dictionary<string, string> Pairs(string name)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in Many(name))
        {
            var split = value.IndexOf('=');
            if (split <= 0 || !result.TryAdd(value[..split], Path.GetFullPath(value[(split + 1)..])))
            {
                throw new ArgumentException($"--{name} erwartet <Name>=<Pfad>, je Name einmal: '{value}'.");
            }
        }

        return result;
    }

    public void RejectUnused()
    {
        var unknown = _options.Keys.Where(k => !_used.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException("Unbekannte Option: --" + string.Join(", --", unknown));
        }
    }
}
