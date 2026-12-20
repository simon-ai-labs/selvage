using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sizzle.Backend.LeanCil;

public enum ToolOutcome
{
    Ok,
    Failed,
    TimedOut,
    NotFound,
    InvalidReport,
}

/// <summary>Version und Herkunft des Pruefwerkzeugs, wie es sich selbst ausweist.</summary>
public sealed record LeanCilVersion(string Version, string Revision, string LeanToolchain);

/// <summary>Auszug aus identity.json (Schema 3) einer Extraktion.</summary>
public sealed record ExtractionIdentity(string AssemblyIdentity, string Mvid, string AssemblySha256, string Entry, string Profile);

/// <summary>Dekodierter Bericht von <c>verify --format json</c> (Schema 2).</summary>
public sealed record VerifyReport
{
    public required bool Verified { get; init; }
    public string? Stage { get; init; }
    public required string Theorem { get; init; }
    public string? Statement { get; init; }
    public IReadOnlyList<string> Axioms { get; init; } = [];
    public string? Entry { get; init; }
    public string? AssemblySha256 { get; init; }
    public IReadOnlyList<(string Id, string Status)> Binding { get; init; } = [];
    public string? FailureKind { get; init; }
    public string? FailureMessage { get; init; }
    public string? FailureFile { get; init; }
    public int? FailureLine { get; init; }
    public IReadOnlyList<string> Specification { get; init; } = [];
}

public sealed record ToolCall<T>(ToolOutcome Outcome, T? Value, string Diagnostic, ProcessResult? Process);

/// <summary>
/// Kapselt <c>leancil</c>: list, extract, check und verify als getrennte Prozesse (LS-16).
/// Diese Klasse trifft keine fachliche Entscheidung; sie meldet, was das Werkzeug gesagt hat.
/// </summary>
public sealed partial class LeanCilClient(string executable, TimeSpan timeout, IReadOnlyDictionary<string, string?>? environment = null)
{
    public const int SupportedReportSchema = 2;
    public const int SupportedManifestSchema = 3;

    public string Executable { get; } = executable;

    [GeneratedRegex(@"^leancil\s+(\S+)\s*$", RegexOptions.Multiline)]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^LeanCIL revision:\s*(\S+)\s*$", RegexOptions.Multiline)]
    private static partial Regex RevisionLine();

    [GeneratedRegex(@"^Lean toolchain:\s*(\S+)\s*$", RegexOptions.Multiline)]
    private static partial Regex ToolchainLine();

    private Task<ProcessResult> Run(IReadOnlyList<string> arguments, string? workingDirectory, CancellationToken ct, TimeSpan? limit = null)
        => ProcessRunner.RunAsync(Executable, arguments, workingDirectory, limit ?? timeout, environment, ct);

    private static ToolCall<T> Classify<T>(ProcessResult p, string what)
    {
        if (!p.Started)
        {
            return new ToolCall<T>(ToolOutcome.NotFound, default, $"Das Pruefwerkzeug wurde nicht gefunden: {p.StandardError.Trim()}. Bitte 'sizzle doctor' ausfuehren.", p);
        }

        if (p.TimedOut)
        {
            return new ToolCall<T>(ToolOutcome.TimedOut, default, $"Zeitueberschreitung nach {p.Elapsed.TotalSeconds:F0} s bei {what}; der Prozessbaum wurde beendet.", p);
        }

        return new ToolCall<T>(ToolOutcome.Failed, default, $"{what} endete mit Code {p.ExitCode}: {FirstLines(p.StandardError.Length > 0 ? p.StandardError : p.StandardOutput)}", p);
    }

    public async Task<ToolCall<LeanCilVersion>> VersionAsync(CancellationToken ct = default)
    {
        var p = await Run(["--version"], null, ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        if (!p.Started || p.TimedOut || p.ExitCode != 0)
        {
            return Classify<LeanCilVersion>(p, "leancil --version");
        }

        var version = VersionLine().Match(p.StandardOutput);
        var revision = RevisionLine().Match(p.StandardOutput);
        var toolchain = ToolchainLine().Match(p.StandardOutput);
        if (!version.Success || !revision.Success || !toolchain.Success)
        {
            return new ToolCall<LeanCilVersion>(ToolOutcome.InvalidReport, null, "Die Ausgabe von leancil --version hat ein unbekanntes Format.", p);
        }

        return new ToolCall<LeanCilVersion>(ToolOutcome.Ok, new LeanCilVersion(version.Groups[1].Value, revision.Groups[1].Value, toolchain.Groups[1].Value), "", p);
    }

    /// <summary>Kanonische Signaturen aller Methoden der Assembly.</summary>
    public async Task<ToolCall<IReadOnlyList<string>>> ListAsync(string assemblyPath, CancellationToken ct = default)
    {
        var p = await Run(["list", assemblyPath], null, ct).ConfigureAwait(false);
        if (!p.Started || p.TimedOut || p.ExitCode != 0)
        {
            return Classify<IReadOnlyList<string>>(p, "leancil list");
        }

        var lines = p.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Contains("::", StringComparison.Ordinal)).ToList();
        return new ToolCall<IReadOnlyList<string>>(ToolOutcome.Ok, lines, "", p);
    }

    public async Task<ToolCall<ExtractionIdentity>> ExtractAsync(string assemblyPath, string signature, string outputDirectory, CancellationToken ct = default)
    {
        var p = await Run(["extract", assemblyPath, signature, outputDirectory], null, ct).ConfigureAwait(false);
        if (!p.Started || p.TimedOut || p.ExitCode != 0)
        {
            return Classify<ExtractionIdentity>(p, "leancil extract");
        }

        try
        {
            return new ToolCall<ExtractionIdentity>(ToolOutcome.Ok, ReadIdentity(File.ReadAllText(Path.Combine(outputDirectory, "identity.json"))), "", p);
        }
        catch (Exception e) when (e is IOException or JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return new ToolCall<ExtractionIdentity>(ToolOutcome.InvalidReport, null, "identity.json ist nicht lesbar: " + e.Message, p);
        }
    }

    /// <summary>
    /// Stellt die Extraktion einer Methode als Editor-Modul <c>Extracted.KEY</c> im Lean-Paket bereit,
    /// damit die Beweisdatei im Editor mit Zielen angezeigt wird. Liefert den Modulnamen. Das ist
    /// keine Pruefung und ergibt keinen Nachweis.
    /// </summary>
    public async Task<ToolCall<string>> WorkspaceAsync(string assemblyPath, string signature, string proofFile, string proofRoot, string? theorem, CancellationToken ct = default)
    {
        List<string> arguments = ["workspace", assemblyPath, signature, "--profile", "scalar", "--proof", proofFile, "--proof-root", proofRoot];
        if (theorem is not null)
        {
            arguments.AddRange(["--theorem", theorem]);
        }

        var p = await Run(arguments, null, ct).ConfigureAwait(false);
        if (!p.Started || p.TimedOut || p.ExitCode != 0)
        {
            return Classify<string>(p, "leancil workspace");
        }

        var match = EditorImport().Match(p.StandardOutput);
        return match.Success
            ? new ToolCall<string>(ToolOutcome.Ok, match.Groups[1].Value, "", p)
            : new ToolCall<string>(ToolOutcome.InvalidReport, null, "leancil workspace nennt kein Editor-Modul.", p);
    }

    [GeneratedRegex(@"Import:\s*import\s+(Extracted\.[A-Za-z0-9_]+)")]
    private static partial Regex EditorImport();

    public async Task<ToolCall<bool>> CheckAsync(string outputDirectory, CancellationToken ct = default)
    {
        var p = await Run(["check", outputDirectory], null, ct).ConfigureAwait(false);
        return !p.Started || p.TimedOut || p.ExitCode != 0 ? Classify<bool>(p, "leancil check") : new ToolCall<bool>(ToolOutcome.Ok, true, "", p);
    }

    /// <summary>Prueft genau einen benannten Satz. Der Originalbericht steht in <c>Process.StandardOutput</c>.</summary>
    public async Task<ToolCall<VerifyReport>> VerifyAsync(string outputDirectory, string proofFile, string proofRoot, string theorem,
        bool fresh, string? deepChecks, CancellationToken ct = default)
    {
        var arguments = new List<string> { "verify", outputDirectory, "--proof", proofFile, "--proof-root", proofRoot, "--theorem", theorem, "--format", "json" };
        if (fresh)
        {
            arguments.Add("--fresh");
        }

        if (deepChecks is not null)
        {
            arguments.Add("--deep-checks");
            arguments.Add(deepChecks);
        }

        var p = await Run(arguments, null, ct).ConfigureAwait(false);
        if (!p.Started || p.TimedOut)
        {
            return Classify<VerifyReport>(p, "leancil verify");
        }

        try
        {
            return new ToolCall<VerifyReport>(ToolOutcome.Ok, DecodeVerifyReport(p.StandardOutput), "", p);
        }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return new ToolCall<VerifyReport>(ToolOutcome.InvalidReport, null,
                $"Ungueltiges Berichtsformat von leancil verify (Code {p.ExitCode}): {e.Message} {FirstLines(p.StandardError)}", p);
        }
    }

    public static ExtractionIdentity ReadIdentity(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var schema = root.GetProperty("schema").GetInt32();
        if (schema != SupportedManifestSchema)
        {
            throw new FormatException($"identity.json hat Schema {schema}, unterstuetzt ist {SupportedManifestSchema}.");
        }

        return new ExtractionIdentity(
            root.GetProperty("assemblyIdentity").GetString()!,
            root.GetProperty("mvid").GetString()!,
            root.GetProperty("assemblySha256").GetString()!,
            root.GetProperty("entry").GetString()!,
            root.GetProperty("profile").GetProperty("Name").GetString()!);
    }

    /// <summary>
    /// Dekodiert einen Bericht des Schemas 2. Jede andere Schemaversion, fehlende Pflichtfelder
    /// oder ein unbekanntes Ergebnis fuehren zu einer <see cref="FormatException"/>: ein Bericht,
    /// den diese Version nicht versteht, wird nie als Erfolg gelesen.
    /// </summary>
    public static VerifyReport DecodeVerifyReport(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("Der Bericht ist leer.");
        }

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Der Bericht ist kein Objekt.");
        }

        var schemaElement = root.GetProperty("schema");
        var schema = schemaElement.ValueKind == JsonValueKind.Number ? schemaElement.GetInt32() : int.Parse(schemaElement.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        if (schema != SupportedReportSchema)
        {
            throw new FormatException($"Berichtsschema {schema} ist nicht unterstuetzt; erwartet {SupportedReportSchema}.");
        }

        var result = root.GetProperty("result").GetString();
        if (result is not ("verified" or "failed"))
        {
            throw new FormatException($"Unbekanntes Ergebnis '{result}'.");
        }

        var verified = result == "verified";
        var theorem = root.GetProperty("theorem").GetString() ?? throw new FormatException("theorem fehlt.");
        string? entry = null, sha = null;
        if (root.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.Object)
        {
            entry = Text(method, "entry");
            sha = Text(method, "assemblySha256");
        }

        var axioms = new List<string>();
        if (root.TryGetProperty("axioms", out var axiomArray) && axiomArray.ValueKind == JsonValueKind.Array)
        {
            axioms.AddRange(axiomArray.EnumerateArray().Select(a => a.GetString()!));
        }
        else if (verified)
        {
            throw new FormatException("Ein verifizierter Bericht muss seine Axiome nennen.");
        }

        var binding = new List<(string, string)>();
        if (root.TryGetProperty("binding", out var bindingElement))
        {
            CollectBinding(bindingElement, binding);
        }

        if (verified && (sha is null || entry is null || Text(root, "statement") is null))
        {
            throw new FormatException("Ein verifizierter Bericht muss Methode, Digest und Aussage nennen.");
        }

        string? kind = null, message = null, file = null;
        int? line = null;
        if (!verified && root.TryGetProperty("failures", out var failures) && failures.ValueKind == JsonValueKind.Array && failures.GetArrayLength() > 0)
        {
            var first = failures[0];
            kind = Text(first, "kind");
            message = Text(first, "message");
            if (first.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object)
            {
                file = Text(source, "file");
                line = source.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null;
            }
        }

        if (!verified)
        {
            kind ??= Text(root, "kind") ?? StageKind(Text(root, "stage"));
            message ??= Text(root, "message") ?? Text(root, "error");
        }

        var specification = new List<string>();
        if (root.TryGetProperty("specification", out var spec) && spec.ValueKind == JsonValueKind.Array)
        {
            specification.AddRange(spec.EnumerateArray().Select(s => Text(s, "text") ?? ""));
        }

        return new VerifyReport
        {
            Verified = verified,
            Stage = Text(root, "stage"),
            Theorem = theorem,
            Statement = Text(root, "statement"),
            Axioms = axioms,
            Entry = entry,
            AssemblySha256 = sha,
            Binding = binding,
            FailureKind = kind,
            FailureMessage = message,
            FailureFile = file,
            FailureLine = line,
            Specification = specification,
        };
    }

    private static string? StageKind(string? stage) => stage switch
    {
        "metadata and CIL validation" => "unsupported-extraction",
        "extraction integrity" => "stale-input",
        _ => null,
    };

    private static void CollectBinding(JsonElement element, List<(string, string)> into)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectBinding(item, into);
                }

                break;
            case JsonValueKind.Object:
                if (element.TryGetProperty("id", out var id) && element.TryGetProperty("status", out var status)
                    && id.ValueKind == JsonValueKind.String && status.ValueKind == JsonValueKind.String)
                {
                    into.Add((id.GetString()!, status.GetString()!));
                }
                else
                {
                    foreach (var property in element.EnumerateObject())
                    {
                        CollectBinding(property.Value, into);
                    }
                }

                break;
        }
    }

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string FirstLines(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => !l.StartsWith("PROGRESS", StringComparison.Ordinal)).Take(4);
        return string.Join(" | ", lines);
    }
}
