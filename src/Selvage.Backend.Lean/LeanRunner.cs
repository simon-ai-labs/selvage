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
    
    /// <summary>The digest of the proof file, as Lean printed it from the file it checked.</summary>
    public string? ProofSha256 { get; init; }

    /// <summary>The file also proves that the precondition can be met.</summary>
    public bool Satisfiable { get; init; }

    /// <summary>The file also proves that the rule holds although other threads write (ADR-47).</summary>
    public bool Independent { get; init; }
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
/// <c>#print</c> of the digest of the file and <c>#print axioms</c>. This class makes
/// no business decision; it reports what Lean said.
/// </summary>
/// <param name="lake">The Lake executable.</param>
/// <param name="timeout">The time budget of one call.</param>
/// <param name="environment">Variables for the processes, or null.</param>
/// <param name="gate">Where a process that needs the memory of a proof waits for its place. Null: it never does.</param>
/// <param name="prepared">For the verification of an edit: the imports of an earlier process. Null for every build.</param>
public sealed partial class LeanRunner(string lake, TimeSpan timeout, IReadOnlyDictionary<string, string?>? environment = null, LeanGate? gate = null, PreparedLean? prepared = null)
{
    public const string ReportSchema = "selvage.lean-run/1";

    /// <summary>The kind of a failure that only the exit code tells.</summary>
    private const string ToolError = "tool-error";

    public string Lake { get; } = lake;

    public LeanGate? Gate { get; } = gate;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^Lean \(version (\d+\.\d+\.\d+[^,]*),", RegexOptions.Multiline)]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^'(.+)' (?:depends on axioms: \[(.*)\]|does not depend on any axioms)$", RegexOptions.Singleline)]
    private static partial Regex AxiomsMessage();

    [GeneratedRegex(@"^Unknown constant `([^`]+)`")]
    private static partial Regex UnknownMessage();

    [GeneratedRegex(@"^def (.+)\.proofSha256 : String :=\s*""([0-9a-f]{64})""$")]
    private static partial Regex DigestMessage();

    /// <summary>
    /// What Lean writes to standard error when it passes the limit of <c>--memory</c> outside of a proof step that could report it (<c>memory_exception</c> in
    /// <c>src/runtime/exception.cpp</c> of Lean 4.37.1). The sentence is the one of that exception; no other end of a process counts as a limit (ADR-72).
    /// </summary>
    [GeneratedRegex(@"^(?:.*: )?excessive memory consumption detected at '[^'\r\n]*' \(potential solution: increase memory consumption threshold\)(?=\r?$)", RegexOptions.Multiline)]
    private static partial Regex MemoryPassed();

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LeanEnvironment> _environments = new(StringComparer.Ordinal);

    private Task<ProcessResult> RunLake(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken ct, TimeSpan? limit = null)
        => ProcessRunner.RunAsync(Lake, arguments, workingDirectory, limit ?? timeout, environment, ct);

    /// <summary>Starts Lean itself: Lake in between would work out the same variables for every call. Without them Lean is not started, and there is no other way to it.</summary>
    /// <returns>The process of Lean, or the failed question for its environment.</returns>
    private async Task<ToolCall<ProcessResult>> RunLean(IReadOnlyList<string> arguments, string proofRoot, CancellationToken ct, TimeSpan? limit = null)
    {
        var asked = await EnvironmentAsync(proofRoot, ct, limit).ConfigureAwait(false);
        if (asked.Value is not { } lean)
        {
            return new ToolCall<ProcessResult>(asked.Outcome, null, asked.Diagnostic, asked.Process);
        }

        var p = await ProcessRunner.RunAsync(lean.Lean, arguments, proofRoot, limit ?? timeout, new Dictionary<string, string?>([.. environment ?? new Dictionary<string, string?>(), .. lean.Variables]), ct).ConfigureAwait(false);
        return new ToolCall<ProcessResult>(ToolOutcome.Ok, p, "", p);
    }

    /// <summary>Has Lean check a file. It gets as much memory as a proof may use, so it waits for a place first.</summary>
    /// <param name="budget">What it may take of the time and what it took is noted there. Null: the limit of the runner. If nothing is left, Lean is not started.</param>
    private async Task<ToolCall<ProcessResult>> RunLarge(IReadOnlyList<string> options, string file, string proofRoot, CancellationToken ct, LeanBudget? budget = null)
    {
        using var place = Gate is null ? null : await Gate.EnterAsync(ct).ConfigureAwait(false);
        var left = budget?.Left;
        if (left == 0)
        {
            return new ToolCall<ProcessResult>(ToolOutcome.TimedOut, null, "The time for questions is used up.", null);
        }

        List<string> arguments = ["--json", "--memory=" + MemoryLimit.ToString(CultureInfo.InvariantCulture), .. options];
        if (prepared is not null && await prepared.ImportsAsync(proofRoot, await File.ReadAllTextAsync(file, ct).ConfigureAwait(false), timeout, ct).ConfigureAwait(false) is { } imports)
        {
            arguments.Add("--incr-load=" + imports);
        }

        var call = await RunLean([.. arguments, file], proofRoot, ct, left is { } ms ? TimeSpan.FromMilliseconds(ms) : null).ConfigureAwait(false);
        budget?.Spend(call.Process?.Elapsed ?? TimeSpan.Zero);
        return call;
    }

    /// <summary>Asks Lake for the Lean of the proof package, once for each package. The first call of a run is <see cref="ToolchainAsync"/>, so the later ones find the answer.</summary>
    public async Task<ToolCall<LeanEnvironment>> EnvironmentAsync(string proofRoot, CancellationToken ct = default, TimeSpan? limit = null)
    {
        var package = Path.GetFullPath(proofRoot);
        if (_environments.TryGetValue(package, out var known))
        {
            return new ToolCall<LeanEnvironment>(ToolOutcome.Ok, known, "", null);
        }

        var p = await RunLake(["env"], proofRoot, ct, limit ?? TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        if (p.Outcome != ToolOutcome.Ok)
        {
            return Classify<LeanEnvironment>(p, LeanEnvironment.Command);
        }

        var (read, problem) = LeanEnvironment.Read(p.StandardOutput);
        return read is null
            ? new ToolCall<LeanEnvironment>(ToolOutcome.InvalidReport, null, problem, p)
            : new ToolCall<LeanEnvironment>(ToolOutcome.Ok, _environments.GetOrAdd(package, read), "", p);
    }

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

        // Lake names what failed in its output and writes no more than "build failed" to standard error.
        var said = string.Join('\n', p.StandardOutput.Split('\n').Where(l => l.StartsWith("error: ", StringComparison.Ordinal)).Append(p.StandardError));
        return new ToolCall<T>(ToolOutcome.Failed, default, ToolText.Exited(what, p.ExitCode, string.IsNullOrWhiteSpace(said) ? p.StandardOutput : said, []), p);
    }

    /// <summary>The Lean toolchain the proof package resolves to, in the notation of the toolchain lock.</summary>
    /// <param name="limit">Longer than a minute where elan may first have to fetch the toolchain.</param>
    public async Task<ToolCall<string>> ToolchainAsync(string proofRoot, CancellationToken ct = default, TimeSpan? limit = null)
    {
        var call = await RunLean(["--version"], proofRoot, ct, limit ?? TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        if (call.Value is not { } p)
        {
            return new ToolCall<string>(call.Outcome, null, call.Diagnostic, call.Process);
        }

        if (p.Outcome != ToolOutcome.Ok)
        {
            return Classify<string>(p, "lean --version");
        }

        var version = VersionLine().Match(p.StandardOutput);
        return version.Success
            ? new ToolCall<string>(ToolOutcome.Ok, "leanprover/lean4:v" + version.Groups[1].Value, "", p)
            : new ToolCall<string>(ToolOutcome.InvalidReport, null, "The output of lean --version has an unknown format.", p);
    }

    /// <summary>Builds the reviewed library of the proof package (a no-op when it is built).</summary>
    public async Task<ToolCall<bool>> BuildLibraryAsync(string proofRoot, CancellationToken ct = default)
    {
        var p = await RunLake(["build", "Selvage"], proofRoot, ct).ConfigureAwait(false);
        return p.Outcome != ToolOutcome.Ok ? Classify<bool>(p, "lake build Selvage") : new ToolCall<bool>(ToolOutcome.Ok, true, "", p);
    }

    /// <summary>Megabytes Lean may use for one proof file. One method must not take down the machine that builds it.</summary>
    public const int MemoryLimit = 4096;

    /// <summary>The file in the output directory of a rule with everything Lean wrote to standard error.</summary>
    public const string ErrorFile = "lean.stderr.txt";

    private const string RestOfErrors = " ... (all of it is in " + ErrorFile + " in the output directory of the rule)";

    /// <summary>
    /// Checks the proof file <paramref name="hullPath"/> in the proof package. The original report
    /// (<see cref="LeanCheck.Raw"/>) carries Lean's output unchanged together with the exit code.
    /// A run that ended with an error which no message of Lean names is a failed call; its report stays with it.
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
        // Lean gets the full path: if the package is a link, the system takes ".." from its target, and another project's proof file may lie there.
        var full = Path.GetFullPath(hullPath);
        // A compiled file needs a module name: its path below the root. With the directory of the rule in it, the proofs of a run can be read together (SecondKernel).
        string[] compiled = module is null ? [] : ["--root=" + Path.GetDirectoryName(Path.GetDirectoryName(full)), "-o", Path.GetFullPath(module)];
        var call = await RunLarge(compiled, full, proofRoot, ct).ConfigureAwait(false);
        if (call.Value is not { } p)
        {
            return new ToolCall<LeanCheck>(call.Outcome, null, call.Diagnostic, call.Process);
        }

        if (!p.Started || p.TimedOut)
        {
            return Classify<LeanCheck>(p, "lean");
        }

        var report = new JsonObject
        {
            ["schema"] = ReportSchema,
            ["theorem"] = theorem,
            ["file"] = file,
            ["checkLine"] = checkLine,
            ["exitCode"] = p.ExitCode,
            ["output"] = p.StandardOutput,
        };
        if (p.ExitCode != 0 && MemoryPassed().Match(p.StandardError) is { Success: true } passed)
        {
            // Standard error is not part of the report. This line is, because the decision is made from the evidence alone.
            report["limit"] = passed.Value;
        }

        var raw = report.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        string[] generated = module is null ? [full, file] : [full, file, Path.GetFullPath(module)];
        try
        {
            var check = new LeanCheck(raw, Decode(raw));
            // What Lean wrote to standard error is the only explanation then, and it is not part of the report.
            return check.Report.FailureKind == ToolError
                ? new ToolCall<LeanCheck>(ToolOutcome.Failed, check, ToolText.Ended(p.ExitCode, p.StandardError, generated, RestOfErrors), p)
                : new ToolCall<LeanCheck>(ToolOutcome.Ok, check, "", p);
        }
        catch (FormatException e)
        {
            return new ToolCall<LeanCheck>(ToolOutcome.InvalidReport, null,
                $"Lean's output cannot be read (code {p.ExitCode}): {e.Message} {ToolText.Quote(p.StandardError, generated, RestOfErrors)}", p);
        }
    }

    /// <summary>What <see cref="Asking"/> has Lean say about a theorem that its kernel accepted, followed by the name.</summary>
    private const string Held = "The kernel holds ";

    /// <summary>
    /// The commands at the end of a question, whose output <see cref="Proves"/> reads. Lean elaborates a proof beside the file and knows the statement first. If an error ends
    /// more than the proof, as used-up heartbeats do, the kernel never gets the theorem: <c>#check</c> still prints the statement, and <c>#print axioms</c> finds nothing and says
    /// that there are no axioms. The last command asks the environment of the kernel, which <c>#print axioms</c> reads as well.
    /// </summary>
    [Verify]
    public static string Asking(string theorem, string statement)
    {
        Spec.Ensures((string r) => r == $"#check ({theorem} : {statement})\n#print axioms {theorem}\nrun_cmd if let some (.thmInfo _) := (← Lean.getEnv).checked.get.find? `{theorem} then Lean.logInfo \"{Held}{theorem}\"\n");

        return $"#check ({theorem} : {statement})\n#print axioms {theorem}\nrun_cmd if let some (.thmInfo _) := (← Lean.getEnv).checked.get.find? `{theorem} then Lean.logInfo \"{Held}{theorem}\"\n";
    }

    /// <summary>
    /// Which of these theorems Lean accepts with exactly this statement and allowed axioms only. For questions whose answer decides no
    /// rule: every other outcome is a no. The file ends with <see cref="Asking"/> for each of them. An error in one theorem says nothing about the others; a failed one
    /// rests on <c>sorryAx</c> or on itself, or the kernel does not hold it.
    /// </summary>
    public async Task<IReadOnlyList<bool>> ProvenAsync(string proofRoot, string file, IReadOnlyList<(string Theorem, string Statement)> theorems, IReadOnlyCollection<string> allowedAxioms, CancellationToken ct = default, LeanBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(theorems);
        var p = (await RunLarge([], Path.GetFullPath(file), proofRoot, ct, budget).ConfigureAwait(false)).Value;
        return theorems.Select(t => p is { Started: true, TimedOut: false } && Proves(p.StandardOutput, t.Theorem, t.Statement, allowedAxioms)).ToList();
    }

    /// <summary>
    /// The same for a file that <paramref name="write"/> writes for the theorems it is given, by position. A run that ended before it came to some of them said nothing about these, and the
    /// one it ended at may be the reason. Each of them is asked once more in a file of its own; what gets no answer there either is not proven.
    /// </summary>
    /// <param name="write">The text of the file with these theorems, in this order.</param>
    public async Task<IReadOnlyList<bool>> EachProvenAsync(string proofRoot, string file, int count, Func<IReadOnlyList<int>, (string Text, IReadOnlyList<(string Theorem, string Statement)> Theorems)> write,
        IReadOnlyCollection<string> allowedAxioms, CancellationToken ct = default, LeanBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(write);
        async Task<List<bool?>> Ask(List<int> which)
        {
            var (text, theorems) = write(which);
            await File.WriteAllTextAsync(file, text, ct).ConfigureAwait(false);
            var said = await SaidAsync(proofRoot, file, ct, budget).ConfigureAwait(false);
            return theorems.Select(t => Answered(said, t.Theorem) ? Proves(said, t.Theorem, t.Statement, allowedAxioms) : (bool?)null).ToList();
        }

        var answers = await Ask([.. Enumerable.Range(0, count)]).ConfigureAwait(false);
        for (var i = 0; count > 1 && i < count; i++)
        {
            answers[i] ??= (await Ask([i]).ConfigureAwait(false))[0];
        }

        return answers.ConvertAll(a => a == true);
    }

    /// <summary>
    /// The same for a file that holds only the theorems Lean found a proof for. One that it looked for in vain is not proven; null stands for one that it did not come to before the process ended,
    /// also if the time was used up.
    /// </summary>
    public async Task<IReadOnlyList<bool?>> AnswersAsync(string proofRoot, string file, IReadOnlyList<(string Theorem, string Statement)> theorems, IReadOnlyCollection<string> allowedAxioms, CancellationToken ct = default, LeanBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(theorems);
        var said = await SaidAsync(proofRoot, file, ct, budget).ConfigureAwait(false);
        return [.. theorems.Select(t => Answered(said, t.Theorem) ? Proves(said, t.Theorem, t.Statement, allowedAxioms) : Answered(said, t.Theorem, UnknownMessage()) ? false : (bool?)null)];
    }

    private async Task<string> SaidAsync(string proofRoot, string file, CancellationToken ct, LeanBudget? budget)
        => Whole((await RunLarge([], Path.GetFullPath(file), proofRoot, ct, budget).ConfigureAwait(false)).Value?.StandardOutput ?? "");

    /// <summary>The output without its last line if that is no message: a process that was stopped may have been writing it.</summary>
    private static string Whole(string output)
    {
        var text = output.TrimEnd();
        var last = text.LastIndexOf('\n') + 1;
        try
        {
            _ = Messages(text[last..]);
            return text;
        }
        catch (FormatException)
        {
            return text[..last];
        }
    }

    /// <summary>Whether Lean came to the report about the theorem, whatever it says.</summary>
    /// <param name="message">How the report names the theorem: with its axioms, if nothing else is given.</param>
    private static bool Answered(string output, string theorem, Regex? message = null)
    {
        try
        {
            return Messages(output).Select(m => (message ?? AxiomsMessage()).Match(Text(m, "data") ?? "")).Any(m => m.Success && m.Groups[1].Value == theorem);
        }
        catch (FormatException)
        {
            return false;
        }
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
        return said.Contains(Held + theorem)
            && said.Exists(d => Whitespace().Replace(d, " ") == $"{theorem} : {statement}")
            && said.Select(d => AxiomsMessage().Match(d)).FirstOrDefault(m => m.Success && m.Groups[1].Value == theorem) is { } axioms
            && axioms.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(allowedAxioms.Contains);
    }

    /// <summary>
    /// The assignment that the SAT solver of Lean names for the question in the file, by position of the input. Empty for every other outcome: no answer is not
    /// an answer.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, ulong>> AskAsync(string proofRoot, string file, CancellationToken ct = default, LeanBudget? budget = null)
    {
        var p = (await RunLarge([], Path.GetFullPath(file), proofRoot, ct, budget).ConfigureAwait(false)).Value;
        return p is { Started: true, TimedOut: false } ? Assignment(p.StandardOutput) : new Dictionary<int, ulong>();
    }

    public sealed record FailedCall(int Index, int Caller, int Offset, int Target);

    /// <summary>Search on closed inputs, then check the selected input and prefix independently in the kernel.</summary>
    public async Task<FailedCall?> FindCallAsync(string proofRoot, string file, string declarations, string id, int fuel,
        IReadOnlyList<string> starts, CancellationToken ct)
    {
        if (starts.Count == 0)
        {
            return null;
        }

        var end = $"\nend SelvageGenerated.{id}\n";
        async Task<ProcessResult?> Check(string text)
        {
            await File.WriteAllTextAsync(file, declarations + text + end, ct).ConfigureAwait(false);
            return (await RunLarge([], Path.GetFullPath(file), proofRoot, ct).ConfigureAwait(false)).Value;
        }

        var bound = fuel.ToString(CultureInfo.InvariantCulture);
        var search = await Check($"#eval IO.println (Selvage.Program.findViolation contract calls Extracted.body {bound} [{string.Join(",\n", starts)}])").ConfigureAwait(false);
        if (search is not { Outcome: ToolOutcome.Ok })
        {
            return null;
        }

        var answer = Messages(search.StandardOutput).Select(m => Text(m, "data")?.Trim()).FirstOrDefault(t => t?.StartsWith("call ", StringComparison.Ordinal) == true);
        if (answer?.Split(' ') is not ["call", var at, var from, var pc, var to]
            || !int.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0 || index >= starts.Count
            || !int.TryParse(from, NumberStyles.None, CultureInfo.InvariantCulture, out var caller)
            || !int.TryParse(pc, NumberStyles.None, CultureInfo.InvariantCulture, out var offset)
            || !int.TryParse(to, NumberStyles.None, CultureInfo.InvariantCulture, out var target))
        {
            return null;
        }

        var proof = FormattableString.Invariant($"set_option maxHeartbeats 1000000 in\ntheorem failedCall : contract.ViolatesCall calls Extracted.body {starts[index]} ⟨{caller}, {offset}, {target}⟩ :=\n  Selvage.Program.confirms {fuel} (by decide +kernel)\n");
        var confirmed = await Check(proof).ConfigureAwait(false);
        return confirmed is { Outcome: ToolOutcome.Ok } ? new FailedCall(index, caller, offset, target) : null;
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

    /// <summary>A name that stands twice in an object is no JSON here. Otherwise the object would throw only when it is read.</summary>
    private static readonly JsonDocumentOptions Once = new() { AllowDuplicateProperties = false };

    private static List<JsonObject> Messages(string output)
    {
        var messages = new List<JsonObject>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                messages.Add(JsonNode.Parse(line, documentOptions: Once) as JsonObject ?? throw new FormatException("A message of Lean is not an object."));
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
    public static string RequiredStatement(string theorem, bool throws = false, bool calls = false)
    {
        var space = Space(theorem);
        string Rule(string of) => $"{of}.contract.{(throws ? "Throwing" : "Obligation")}{(calls ? "WithCalls" : "")}{(throws ? $" {of}.asked" : "")}{(calls ? $" {of}.calls" : "")} {of}.Extracted.body";
        // This one carries a kept proof about the program without tokens over to the bytes of the DLL (ADR-68).
        return $"{theorem} : {(theorem.EndsWith(".carried", StringComparison.Ordinal) ? Rule(space + ".Portable") + " → " : "")}{Rule(space)}";
    }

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
            root = JsonNode.Parse(raw, documentOptions: Once) as JsonObject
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
                FailureKind = MemoryPassed().IsMatch(Text(root, "limit") ?? "") ? "memory-limit" : ToolError,
                FailureMessage = $"Lean exited with code {exitCode.ToString(CultureInfo.InvariantCulture)} without an error message.",
            };
        }

        string At(int offset, string what)
        {
            var found = messages.Where(m => Text(m, "severity") == "information" && m["pos"] is JsonObject pos && Number(pos, "line") == checkLine + offset).ToList();
            return found.Count == 1 ? Text(found[0], "data") ?? "" : throw new FormatException($"Lean's output names {found.Count} {what}.");
        }

        var statement = At(0, "statements");
        // Which statement the rule needs is decided where the rule is known.
        if (Whitespace().Replace(statement, " ") is var stated && stated != RequiredStatement(theorem) && stated != RequiredStatement(theorem, throws: true)
            && stated != RequiredStatement(theorem, calls: true) && stated != RequiredStatement(theorem, throws: true, calls: true))
        {
            throw new FormatException("The statement checked is not the required one.");
        }

        var digest = DigestMessage().Match(At(1, "proof file digests"));
        if (!digest.Success || digest.Groups[1].Value != Space(theorem))
        {
            throw new FormatException("The digest of the proof file has an unknown format or belongs to a different rule.");
        }

        List<string> Axioms(int offset, string about)
        {
            var list = AxiomsMessage().Match(At(offset, "axiom lists"));
            return list.Success && list.Groups[1].Value == about
                ? [.. list.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
                : throw new FormatException("The axiom list has an unknown format or names a different theorem.");
        }

        // Two messages each say that the precondition can be met and that the rule holds although other threads write. Without them the file does not claim it.
        var axioms = Axioms(2, theorem);
        var next = 3;
        bool Claims(string name, string what, params string[] statements)
        {
            var about = $"{Space(theorem)}.{name}";
            if (!messages.Exists(m => Text(m, "severity") == "information" && m["pos"] is JsonObject pos && Number(pos, "line") == checkLine + next
                && (Text(m, "data") ?? "").StartsWith(about + " :", StringComparison.Ordinal)))
            {
                return false;
            }

            if (!statements.Contains(Whitespace().Replace(At(next, "statements about " + what), " "), StringComparer.Ordinal))
            {
                throw new FormatException($"The statement about {what} is not the required one.");
            }

            axioms.AddRange(Axioms(next + 1, about));
            next += 2;
            return true;
        }

        var space = Space(theorem);
        var satisfiable = Claims("satisfiable", "the precondition", $"{space}.satisfiable : {space}.contract.Satisfiable", $"{space}.satisfiable : {space}.contract.Satisfiable {space}.Extracted.body");
        var independent = Claims("independent", "other threads", $"{space}.independent : Selvage.Program.Independent {space}.Extracted.body", $"{space}.independent : Program.Independent {space}.Extracted.body");
        if (messages.Exists(m => Text(m, "severity") == "information" && m["pos"] is JsonObject pos && Number(pos, "line") >= checkLine + next))
        {
            throw new FormatException("Lean's output says something behind the statements that are required.");
        }

        return new VerifyReport
        {
            Verified = true,
            Stage = "lean",
            Theorem = theorem,
            Statement = statement,
            ProofSha256 = digest.Groups[2].Value,
            Satisfiable = satisfiable,
            Independent = independent,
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

        string[] budget = ["maximum recursion depth", "(kernel) deep recursion detected", "heartbeats", "deterministic timeout", "maximum number of steps"];
        return budget.Any(b => data.Contains(b, StringComparison.Ordinal)) ? "resource-limit" : "elaboration-error";
    }

    private static string? Text(JsonObject o, string name)
        => o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static int? Number(JsonObject o, string name)
        => o[name] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
}
