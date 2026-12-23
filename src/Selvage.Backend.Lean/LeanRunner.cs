using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Selvage.Backend.Lean;

public enum ToolOutcome
{
    Ok,
    Failed,
    TimedOut,
    NotFound,
    InvalidReport,
}

public sealed record ToolCall<T>(ToolOutcome Outcome, T? Value, string Diagnostic, ProcessResult? Process);

/// <summary>The decoded result of one check: what Lean said about the hull theorem.</summary>
public sealed record VerifyReport
{
    public required bool Verified { get; init; }
    public string? Stage { get; init; }
    public required string Theorem { get; init; }
    public string? Statement { get; init; }
    public IReadOnlyList<string> Axioms { get; init; } = [];
    public string? AssemblySha256 { get; init; }

    /// <summary>The file also proves that the precondition can be met.</summary>
    public bool Satisfiable { get; init; }
    public string? FailureKind { get; init; }
    public string? FailureMessage { get; init; }
    public string? FailureFile { get; init; }
    public int? FailureLine { get; init; }
}

/// <summary>A check run: the original report as stored with the evidence, and its decoding.</summary>
public sealed record LeanCheck(string Raw, VerifyReport Report);

/// <summary>
/// Runs Lean on a generated proof file and reads the result from Lean's own messages (ADR-04).
/// <c>lean --json</c> prints one JSON object per message. The file ends with three commands whose
/// output is the report: <c>#check</c> on the hull theorem with its required type,
/// <c>#print</c> of the digest of the extracted assembly and <c>#print axioms</c>. This class makes
/// no business decision; it reports what Lean said.
/// </summary>
public sealed partial class LeanRunner(string lake, TimeSpan timeout, IReadOnlyDictionary<string, string?>? environment = null)
{
    public const string ReportSchema = "selvage.lean-run/1";

    public string Lake { get; } = lake;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^Lean \(version (\d+\.\d+\.\d+[^,]*),", RegexOptions.Multiline)]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^'(.+)' (?:depends on axioms: \[(.*)\]|does not depend on any axioms)$", RegexOptions.Singleline)]
    private static partial Regex AxiomsMessage();

    [GeneratedRegex(@"^def (.+)\.assemblySha256 : String :=\s*""([0-9a-f]{64})""$")]
    private static partial Regex DigestMessage();

    private Task<ProcessResult> Run(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken ct, TimeSpan? limit = null)
        => ProcessRunner.RunAsync(Lake, arguments, workingDirectory, limit ?? timeout, environment, ct);

    private static ToolCall<T> Classify<T>(ProcessResult p, string what)
    {
        if (!p.Started)
        {
            return new ToolCall<T>(ToolOutcome.NotFound, default, $"Lean was not found: {p.StandardError.Trim()}. Please run 'selvage doctor'.", p);
        }

        if (p.TimedOut)
        {
            return new ToolCall<T>(ToolOutcome.TimedOut, default, $"Timeout after {p.Elapsed.TotalSeconds:F0} s in {what}; the process tree was terminated.", p);
        }

        return new ToolCall<T>(ToolOutcome.Failed, default, $"{what} exited with code {p.ExitCode}: {FirstLines(p.StandardError.Length > 0 ? p.StandardError : p.StandardOutput)}", p);
    }

    /// <summary>The Lean toolchain the proof package resolves to, in the notation of the toolchain lock.</summary>
    public async Task<ToolCall<string>> ToolchainAsync(string proofRoot, CancellationToken ct = default)
    {
        var p = await Run(["env", "lean", "--version"], proofRoot, ct, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        if (!p.Started || p.TimedOut || p.ExitCode != 0)
        {
            return Classify<string>(p, "lake env lean --version");
        }

        var version = VersionLine().Match(p.StandardOutput);
        return version.Success
            ? new ToolCall<string>(ToolOutcome.Ok, "leanprover/lean4:v" + version.Groups[1].Value, "", p)
            : new ToolCall<string>(ToolOutcome.InvalidReport, null, "The output of lean --version has an unknown format.", p);
    }

    /// <summary>Builds the reviewed library of the proof package (a no-op when it is built).</summary>
    public async Task<ToolCall<bool>> BuildLibraryAsync(string proofRoot, CancellationToken ct = default)
    {
        var p = await Run(["build", "Selvage"], proofRoot, ct).ConfigureAwait(false);
        return !p.Started || p.TimedOut || p.ExitCode != 0 ? Classify<bool>(p, "lake build Selvage") : new ToolCall<bool>(ToolOutcome.Ok, true, "", p);
    }

    /// <summary>Megabytes Lean may use for one proof file. One method must not take down the machine that builds it.</summary>
    public const int MemoryLimit = 4096;

    /// <summary>
    /// Checks the proof file <paramref name="hullPath"/> in the proof package. The original report
    /// (<see cref="LeanCheck.Raw"/>) carries Lean's output unchanged together with the exit code.
    /// </summary>
    /// <param name="module">Where Lean stores the compiled proof file, for the second kernel. Null: nowhere.</param>
    public async Task<ToolCall<LeanCheck>> CheckAsync(string proofRoot, string hullPath, string theorem, CancellationToken ct = default, string? module = null)
    {
        var lines = await File.ReadAllLinesAsync(hullPath, ct).ConfigureAwait(false);
        var checkLine = Array.FindIndex(lines, l => l.StartsWith("#check (", StringComparison.Ordinal)) + 1;
        if (checkLine == 0)
        {
            throw new ArgumentException("The proof file has no #check command for its report.", nameof(hullPath));
        }

        var file = Path.GetRelativePath(proofRoot, hullPath).Replace('\\', '/');
        // A compiled file needs a module name: its path below the root.
        string[] compiled = module is null ? [] : ["--root=" + Path.GetDirectoryName(Path.GetFullPath(hullPath)), "-o", Path.GetFullPath(module)];
        var p = await Run(["env", "lean", "--json", "--memory=" + MemoryLimit.ToString(CultureInfo.InvariantCulture), .. compiled, module is null ? file : Path.GetFullPath(hullPath)], proofRoot, ct).ConfigureAwait(false);
        if (!p.Started || p.TimedOut)
        {
            return Classify<LeanCheck>(p, "lean");
        }

        var raw = new JsonObject
        {
            ["schema"] = ReportSchema,
            ["theorem"] = theorem,
            ["file"] = file,
            ["checkLine"] = checkLine,
            ["exitCode"] = p.ExitCode,
            ["output"] = p.StandardOutput,
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        try
        {
            return new ToolCall<LeanCheck>(ToolOutcome.Ok, new LeanCheck(raw, Decode(raw)), "", p);
        }
        catch (FormatException e)
        {
            return new ToolCall<LeanCheck>(ToolOutcome.InvalidReport, null,
                $"Lean's output cannot be read (code {p.ExitCode}): {e.Message} {FirstLines(p.StandardError)}", p);
        }
    }

    /// <summary>
    /// Which of these theorems Lean accepts with exactly this statement and allowed axioms only. For questions whose answer decides no
    /// rule: every other outcome is a no. An error in one theorem says nothing about the others; a failed one rests on <c>sorryAx</c>.
    /// </summary>
    public async Task<IReadOnlyList<bool>> ProvenAsync(string proofRoot, string file, IReadOnlyList<(string Theorem, string Statement)> theorems, IReadOnlyCollection<string> allowedAxioms, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(theorems);
        var p = await Run(["env", "lean", "--json", "--memory=" + MemoryLimit.ToString(CultureInfo.InvariantCulture), Path.GetFullPath(file)], proofRoot, ct).ConfigureAwait(false);
        return theorems.Select(t => p is { Started: true, TimedOut: false } && Proves(p.StandardOutput, t.Theorem, t.Statement, allowedAxioms)).ToList();
    }

    /// <summary>The same question about the output of Lean.</summary>
    public static bool Proves(string output, string theorem, string statement, IReadOnlyCollection<string> allowedAxioms)
    {
        List<JsonObject> messages;
        try
        {
            messages = Messages(output);
        }
        catch (FormatException)
        {
            return false;
        }

        var said = messages.Where(m => Text(m, "severity") == "information").Select(m => Text(m, "data") ?? "").ToList();
        return said.Exists(d => Whitespace().Replace(d, " ") == $"{theorem} : {statement}")
            && said.Select(d => AxiomsMessage().Match(d)).FirstOrDefault(m => m.Success && m.Groups[1].Value == theorem) is { } axioms
            && axioms.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(allowedAxioms.Contains);
    }

    /// <summary>
    /// The assignment that the SAT solver of Lean names for the question in the file, by position of the input. Empty for every other outcome: no answer is not
    /// an answer.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, ulong>> AskAsync(string proofRoot, string file, CancellationToken ct = default)
    {
        var p = await Run(["env", "lean", "--json", "--memory=" + MemoryLimit.ToString(CultureInfo.InvariantCulture), Path.GetFullPath(file)], proofRoot, ct).ConfigureAwait(false);
        return p is { Started: true, TimedOut: false } ? Assignment(p.StandardOutput) : new Dictionary<int, ulong>();
    }

    [GeneratedRegex(@"^input(\d{1,3}) = (\d{1,20})#64$", RegexOptions.Multiline)]
    private static partial Regex AssignedInput();

    /// <summary>The assignment in the output of Lean.</summary>
    public static IReadOnlyDictionary<int, ulong> Assignment(string output)
    {
        try
        {
            var found = Messages(output).Select(m => Text(m, "data") ?? "").FirstOrDefault(d => d.StartsWith("The prover found a counterexample", StringComparison.Ordinal)) ?? "";
            return AssignedInput().Matches(found).ToDictionary(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m => ulong.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            return new Dictionary<int, ulong>();
        }
    }

    private static List<JsonObject> Messages(string output)
    {
        var messages = new List<JsonObject>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                messages.Add(JsonNode.Parse(line) as JsonObject ?? throw new FormatException("A message of Lean is not an object."));
            }
            catch (JsonException e)
            {
                throw new FormatException("A message of Lean is no JSON: " + e.Message, e);
            }
        }

        return messages;
    }

    /// <summary>
    /// The required statement for a hull theorem, as Lean prints it with line breaks folded: the
    /// obligation of the contract about the extracted body, both from the namespace of the theorem.
    /// </summary>
    /// <param name="throws">Whether the rule names exceptions.</param>
    public static string RequiredStatement(string theorem, bool throws = false)
        => $"{theorem} : {Space(theorem)}.contract.{(throws ? $"Throwing {Space(theorem)}.asked" : "Obligation")} {Space(theorem)}.Extracted.body";

    private static string Space(string theorem) => theorem[..Math.Max(theorem.LastIndexOf('.'), 0)];

    /// <summary>
    /// Decodes an original report. A report of another schema, a message that is no JSON, or a run
    /// without errors that lacks one of the three report messages or states something else leads to a
    /// <see cref="FormatException"/>: a report this version does not understand is never read as a success.
    /// </summary>
    public static VerifyReport Decode(string raw)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(raw, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject
                ?? throw new FormatException("The report is not an object.");
        }
        catch (JsonException e)
        {
            throw new FormatException("The report is no JSON: " + e.Message, e);
        }

        if (Text(root, "schema") != ReportSchema)
        {
            throw new FormatException($"Report schema '{Text(root, "schema")}' is not supported; expected {ReportSchema}.");
        }

        var theorem = Text(root, "theorem") ?? throw new FormatException("theorem is missing.");
        var checkLine = Number(root, "checkLine") ?? throw new FormatException("checkLine is missing.");
        var exitCode = Number(root, "exitCode") ?? throw new FormatException("exitCode is missing.");
        var output = Text(root, "output") ?? throw new FormatException("output is missing.");
        var messages = Messages(output);
        if (messages.FirstOrDefault(m => Text(m, "severity") == "error") is { } error)
        {
            var data = Text(error, "data") ?? "";
            return new VerifyReport
            {
                Verified = false,
                Stage = "lean",
                Theorem = theorem,
                FailureKind = Kind(Text(error, "kind"), data),
                FailureMessage = data,
                FailureFile = Text(error, "fileName"),
                FailureLine = error["pos"] is JsonObject pos ? Number(pos, "line") : null,
            };
        }

        if (exitCode != 0)
        {
            return new VerifyReport
            {
                Verified = false,
                Stage = "lean",
                Theorem = theorem,
                // 128 + SIGKILL: nobody but the system ends Lean this way, and it does so when memory runs out.
                FailureKind = exitCode == 137 ? "memory-limit" : "tool-error",
                FailureMessage = $"Lean exited with code {exitCode.ToString(CultureInfo.InvariantCulture)} without an error message.",
            };
        }

        string At(int offset, string what)
        {
            var found = messages.Where(m => Text(m, "severity") == "information" && m["pos"] is JsonObject pos && Number(pos, "line") == checkLine + offset).ToList();
            return found.Count == 1 ? Text(found[0], "data") ?? "" : throw new FormatException($"Lean's output names {found.Count} {what}.");
        }

        var statement = At(0, "statements");
        // Which of the two the rule needs is decided where the rule is known.
        if (Whitespace().Replace(statement, " ") is var stated && stated != RequiredStatement(theorem) && stated != RequiredStatement(theorem, throws: true))
        {
            throw new FormatException("The statement checked is not the required one.");
        }

        var digest = DigestMessage().Match(At(1, "assembly digests"));
        if (!digest.Success || digest.Groups[1].Value != Space(theorem) + ".Extracted")
        {
            throw new FormatException("The assembly digest has an unknown format or belongs to a different extraction.");
        }

        List<string> Axioms(int offset, string about)
        {
            var list = AxiomsMessage().Match(At(offset, "axiom lists"));
            return list.Success && list.Groups[1].Value == about
                ? [.. list.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
                : throw new FormatException("The axiom list has an unknown format or names a different theorem.");
        }

        // Without these two messages the file does not claim that the precondition can be met.
        var axioms = Axioms(2, theorem);
        var satisfiable = messages.Exists(m => Text(m, "severity") == "information" && m["pos"] is JsonObject pos && Number(pos, "line") > checkLine + 2);
        if (satisfiable)
        {
            var witness = Space(theorem) + ".satisfiable";
            var shown = Whitespace().Replace(At(3, "statements about the precondition"), " ");
            if (shown != $"{witness} : {Space(theorem)}.contract.Satisfiable" && shown != $"{witness} : {Space(theorem)}.contract.Satisfiable {Space(theorem)}.Extracted.body")
            {
                throw new FormatException("The statement about the precondition is not the required one.");
            }

            axioms.AddRange(Axioms(4, witness));
        }

        return new VerifyReport
        {
            Verified = true,
            Stage = "lean",
            Theorem = theorem,
            Statement = statement,
            AssemblySha256 = digest.Groups[2].Value,
            Satisfiable = satisfiable,
            Axioms = axioms.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(),
        };
    }

    /// <summary>Failure kinds after the message: an open goal, used-up memory, another used-up limit, any other error.</summary>
    private static string Kind(string? kind, string data)
    {
        if (kind == "Tactic.unsolvedGoals" || data.StartsWith("unsolved goals", StringComparison.Ordinal))
        {
            return "unsolved-goal";
        }

        if (data.Contains("excessive memory consumption", StringComparison.Ordinal))
        {
            return "memory-limit";
        }

        string[] budget = ["maximum recursion depth", "heartbeats", "deterministic timeout", "maximum number of steps"];
        return budget.Any(b => data.Contains(b, StringComparison.Ordinal)) ? "resource-limit" : "elaboration-error";
    }

    private static string? Text(JsonObject o, string name)
        => o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? Number(JsonObject o, string name)
        => o[name] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static string FirstLines(string text)
        => string.Join(" | ", text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4));
}
