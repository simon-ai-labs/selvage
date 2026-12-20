using System.Text.Json;
using Sizzle.Backend.LeanCil;
using Sizzle.Evidence;
using Sizzle.Frontend.Binding;
using Sizzle.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sizzle.Cli.Pipeline;

public sealed record BoundContracts(IReadOnlyDictionary<string, IrRule> Rules, IReadOnlyDictionary<string, string> Digests, IReadOnlyList<string> Errors, string IrJson)
{
    /// <summary>Regeln, die per Attribut an Methoden des Projekts erklaert sind.</summary>
    public IReadOnlyList<CodeRule> CodeRules { get; init; } = [];

    /// <summary>Die vom Projekt gebaute Assembly, wenn MSBuild sie nennt.</summary>
    public string? TargetPath { get; init; }

    public string? AssemblyName { get; init; }
}

/// <summary>Eine Regel aus dem Quelltext samt Fundstelle fuer Build-Meldungen.</summary>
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
    /// <summary>Der automatisch erzeugte Beweis, wenn die Automatik die Methode abdeckt.</summary>
    public string? AutoProof { get; init; }

    /// <summary>Warum die Automatik die Methode nicht abdeckt.</summary>
    public string? AutoProofReason { get; init; }

    /// <summary>Hilfssaetze des automatischen Beweises.</summary>
    public string AutoProofPreamble { get; init; } = "";

    /// <summary>Name des gewaehlten Beweisverfahrens.</summary>
    public string AutoProofStrategy { get; init; } = "";

    /// <summary>Erklaert Gegenfaelle am Quelltext (Rueckgabe, verletzte Nachbedingung, Ereignisfolge).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Sizzle.Frontend.Emit.SourceTrace? Trace { get; init; }

    public string File { get; init; } = "";
    public int Line { get; init; }
    public int Column { get; init; }
}

/// <summary>
/// Bindet ein Vertragsprojekt (LS-14): MSBuild liefert Quellen, Referenzen und Optionen des
/// gebauten Projekts, Roslyn loest alle Symbole auf, der Binder uebertraegt nur erkannte
/// Operationen. Vertragslambdas werden dabei nie ausgefuehrt.
/// </summary>
public static class ContractProject
{
    public static Task<BoundContracts> BindAsync(string projectPath, string configuration, CancellationToken ct = default)
        => BindAsync(projectPath, configuration, null, ct);

    public static async Task<BoundContracts> BindAsync(string projectPath, string configuration, string? targetFramework, CancellationToken ct = default)
    {
        var errors = new List<string>();
        if (!File.Exists(projectPath))
        {
            return Failed($"Das Vertragsprojekt '{projectPath}' wurde nicht gefunden.");
        }

        var arguments = new List<string>
        {
            "msbuild", Path.GetFullPath(projectPath), "-restore", "-nologo", "-v:q", "-t:Build", "-p:Configuration=" + configuration,
            "-getItem:Compile", "-getItem:ReferencePath",
            "-getProperty:AssemblyName", "-getProperty:DefineConstants", "-getProperty:LangVersion",
            "-getProperty:CheckForOverflowUnderflow", "-getProperty:Nullable", "-getProperty:TargetPath",
        };
        var inner = new Dictionary<string, string?> { ["SIZZLE_INNER"] = "1" };
        var workingDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
        if (targetFramework is not null)
        {
            // Erst ohne Zielframework wiederherstellen: als globale Eigenschaft wuerde es auch an
            // referenzierte Projekte (netstandard2.0) weitergereicht und deren Restore verfaelschen.
            var restore = await ProcessRunner.RunAsync("dotnet", ["restore", Path.GetFullPath(projectPath), "-nologo", "-v:q"], workingDirectory,
                TimeSpan.FromMinutes(10), inner, ct).ConfigureAwait(false);
            if (!restore.Started || restore.TimedOut || restore.ExitCode != 0)
            {
                return Failed("Das Projekt laesst sich nicht wiederherstellen: " + Tail(restore.StandardOutput + restore.StandardError));
            }

            arguments.Remove("-restore");
            arguments.Add("-p:TargetFramework=" + targetFramework);
        }

        var run = await ProcessRunner.RunAsync("dotnet", arguments, workingDirectory, TimeSpan.FromMinutes(10), inner, ct).ConfigureAwait(false);
        if (!run.Started || run.TimedOut || run.ExitCode != 0)
        {
            return Failed("Das Vertragsprojekt laesst sich nicht bauen: " + Tail(run.StandardOutput + run.StandardError));
        }

        List<string> sources, references;
        string assemblyName, defines, langVersion, checkedArithmetic, targetPath;
        try
        {
            var start = run.StandardOutput.IndexOf('{');
            using var document = JsonDocument.Parse(run.StandardOutput[start..]);
            var items = document.RootElement.GetProperty("Items");
            var properties = document.RootElement.GetProperty("Properties");
            sources = items.GetProperty("Compile").EnumerateArray().Select(i => i.GetProperty("FullPath").GetString()!).ToList();
            references = items.GetProperty("ReferencePath").EnumerateArray().Select(i => i.GetProperty("FullPath").GetString()!).ToList();
            assemblyName = properties.GetProperty("AssemblyName").GetString()!;
            defines = properties.GetProperty("DefineConstants").GetString() ?? "";
            langVersion = properties.GetProperty("LangVersion").GetString() ?? "";
            checkedArithmetic = properties.GetProperty("CheckForOverflowUnderflow").GetString() ?? "";
            targetPath = properties.GetProperty("TargetPath").GetString() ?? "";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            return Failed("Die MSBuild-Ausgabe des Vertragsprojekts ist nicht lesbar: " + e.Message);
        }

        if (!LanguageVersionFacts.TryParse(langVersion, out var language))
        {
            language = LanguageVersion.Latest;
        }

        var parse = new CSharpParseOptions(language, preprocessorSymbols: defines.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var trees = sources.Order(StringComparer.Ordinal).Select(s => CSharpSyntaxTree.ParseText(File.ReadAllText(s), parse, s, cancellationToken: ct)).ToList();
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            checkOverflow: string.Equals(checkedArithmetic, "true", StringComparison.OrdinalIgnoreCase),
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

        return FromCompilation(compilation, ct) with { TargetPath = targetPath.Length == 0 ? null : targetPath, AssemblyName = assemblyName };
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
        foreach (var bound in result.Rules)
        {
            if (!rules.TryAdd(bound.Rule.Id, bound.Rule))
            {
                errors.Add($"Die Regel-ID {bound.Rule.Id} ist im Vertragsprojekt mehrfach vergeben.");
                continue;
            }

            digests[bound.Rule.Id] = Hashing.Sha256Hex(IrJsonWriter.WriteRule(bound.Rule));
        }

        var code = new List<CodeRule>();
        foreach (var declared in result.Declared)
        {
            string? problem = null;
            var target = ContractBinder.TargetOf(declared.Method, p => problem = p);
            if (target is null)
            {
                errors.Add($"{declared.Id}: {problem ?? "Zielmethode ausserhalb des Profils"}");
                continue;
            }

            if (declared.IsContract && !rules.ContainsKey(declared.Id))
            {
                // Der Vertrag liess sich nicht binden; die Diagnose dazu steht bereits in errors.
                continue;
            }

            var position = declared.Location.GetLineSpan();
            var auto = declared.IsContract ? Sizzle.Frontend.Emit.AutoProof.For(declared.Method, compilation) : null;
            code.Add(new CodeRule
            {
                Trace = declared.IsContract ? Sizzle.Frontend.Emit.SourceTrace.For(declared.Method, compilation) : null,
                AutoProof = auto?.Proof,
                AutoProofReason = auto?.Reason,
                AutoProofPreamble = auto?.Preamble ?? "",
                AutoProofStrategy = auto?.Strategy ?? "",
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

    private static BoundContracts Failed(string message)
        => new(new Dictionary<string, IrRule>(), new Dictionary<string, string>(), [message], "");

    private static string Tail(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" | ", lines.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(lines.LastOrDefault() ?? "keine Ausgabe").Take(5));
    }
}
