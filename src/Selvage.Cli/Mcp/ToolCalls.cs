using ModelContextProtocol.Protocol;
using Selvage.Cli.Answers;

namespace Selvage.Cli.Mcp;

/// <summary>
/// Passes a call on to the command, in a process of its own (ADR-69), and passes its answer back. It has no verdict: what is no answer of the command is a technical error.
/// </summary>
/// <param name="root">Where projects may lie.</param>
/// <param name="lockPath">The toolchain lock for commands that read one, if it was named.</param>
/// <param name="run">Runs the command line tool with these arguments.</param>
public sealed partial class ToolCalls(ProjectRoot root, string? lockPath, Func<IReadOnlyList<string>, CancellationToken, Task<ProcessResult>> run) : IDisposable
{
    /// <summary>Two builds would share memory and the output directories.</summary>
    private readonly SemaphoreSlim _building = new(1);

    public async Task<CallToolResult> CallAsync(ToolDefinition tool, IDictionary<string, JsonElement>? given, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ct.ThrowIfCancellationRequested();
        List<string> arguments;
        try
        {
            arguments = Arguments(tool, given ?? new Dictionary<string, JsonElement>());
        }
        catch (UsageException e)
        {
            return Failed(tool, Codes.InvalidArguments, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Failed(tool, Codes.InvalidArguments, "The project cannot be looked up: " + e.Message);
        }

        if (tool.Builds)
        {
            await _building.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            return Answered(tool, await run(arguments, ct).ConfigureAwait(false));
        }
        finally
        {
            if (tool.Builds)
            {
                _building.Release();
            }
        }
    }

    public void Dispose() => _building.Dispose();

    /// <summary>The arguments of the command. Each value is one of its own and reaches no shell.</summary>
    private List<string> Arguments(ToolDefinition tool, IDictionary<string, JsonElement> given)
    {
        var inputs = ToolCatalog.Inputs(tool).ToList();
        if (given.Keys.FirstOrDefault(k => !inputs.Exists(i => i.Name == k)) is { } unknown)
        {
            throw new UsageException($"{tool.Name} has no input '{unknown}'.");
        }

        List<string> arguments = [tool.Command];
        foreach (var input in inputs)
        {
            var value = given.TryGetValue(input.Name, out var element) ? Text(input, element) : null;
            if (input.Name == ToolCatalog.ProjectInput)
            {
                value = root.Project(value);
            }

            if (value is null)
            {
                if (input.Required)
                {
                    throw new UsageException($"{tool.Name} needs the input '{input.Name}'.");
                }

                continue;
            }

            if (input.Option is null)
            {
                // The command would read it as an option.
                arguments.Insert(1, value.StartsWith('-') ? throw new UsageException($"{input.Name} cannot begin with '-': '{value}'.") : value);
            }
            else
            {
                arguments.AddRange(["--" + input.Option, value]);
            }
        }

        if (tool.TakesLock && lockPath is not null)
        {
            arguments.AddRange(["--" + OptionNames.Lock, lockPath]);
        }

        return [.. arguments, "--" + OptionNames.Format, Formats.Json];
    }

    private static string? Text(ToolInput input, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.Number when input.IsNumber && value.TryGetInt32(out var number) => number.ToString(CultureInfo.InvariantCulture),
        JsonValueKind.String when !input.IsNumber && !value.GetString()!.Contains('\0', StringComparison.Ordinal) => value.GetString(),
        _ => throw new UsageException($"{input.Name} expects {(input.IsNumber ? "a whole number" : "a text")}."),
    };

    private static CallToolResult Answered(ToolDefinition tool, ProcessResult result)
    {
        if (!result.Started)
        {
            return Failed(tool, Codes.ToolFailure, "The command could not be started.");
        }

        if (result.StandardOutput.Length == 0 && Refusal().Match(result.StandardError) is { Success: true } refused)
        {
            return Failed(tool, refused.Groups[1].Value, refused.Groups[2].Value.Trim());
        }

        try
        {
            using var document = JsonDocument.Parse(result.StandardOutput);
            var answer = document.RootElement.Clone();
            if (answer.GetProperty("schema").GetString() == Answer.SchemaName && answer.GetProperty("tool").GetString() == tool.Name && answer.GetProperty("exitCode").GetInt32() == result.ExitCode)
            {
                // Refuted and open are answers. An error in the setup or the evidence is none.
                var isError = answer.TryGetProperty("problem", out _) || (answer.TryGetProperty("status", out var status) && status.GetString() == nameof(ResultStatus.Error));
                return new CallToolResult { StructuredContent = answer, Content = [new TextContentBlock { Text = result.StandardOutput.TrimEnd() }], IsError = isError };
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // Not an answer of the command. It is reported below like one of another version.
        }

        return Failed(tool, Codes.ToolFailure, $"The command '{tool.Command}' ended with {result.ExitCode} and without an answer that this version knows. Run it in a shell to see why.");
    }

    private static CallToolResult Failed(ToolDefinition tool, string code, string problem)
    {
        var text = EvidenceJson.Write(new ProblemAnswer { Tool = tool.Name, Scope = AnswerScope.None, ExitCode = ExitCodes.TechnicalError, Code = code, Problem = problem, Summary = "The question could not be answered." });
        using var document = JsonDocument.Parse(text);
        return new CallToolResult { StructuredContent = document.RootElement.Clone(), Content = [new TextContentBlock { Text = text.TrimEnd() }], IsError = true };
    }

    [GeneratedRegex(@"^Error: (SEL[0-9]{4}): (.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Refusal();
}
