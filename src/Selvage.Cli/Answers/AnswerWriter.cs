namespace Selvage.Cli.Answers;

/// <summary>Writes an answer as text or as JSON, and decides which of the two is asked for.</summary>
public static class AnswerWriter
{
    /// <summary>Whether <c>--format</c> asks for JSON. Without the option an answer is text.</summary>
    public static bool IsJson(Arguments a) => (a.Single(OptionNames.Format) ?? Formats.Text) switch
    {
        Formats.Json => true,
        Formats.Text => false,
        var other => throw new UsageException($"--format expects {Formats.Text} or {Formats.Json}: '{other}'."),
    };

    /// <summary>Writes the answer and returns its exit code.</summary>
    /// <param name="text">The same for a person.</param>
    public static int Write<T>(bool json, T answer, Func<T, string> text) where T : Answer
    {
        Console.Out.Write(json ? EvidenceJson.Write(answer) : text(answer).ReplaceLineEndings("\n").TrimEnd('\n') + "\n");
        return answer.ExitCode;
    }

    /// <summary>A failure: JSON on standard output, so that a reader always gets one document there, or text on standard error.</summary>
    public static int Fail(bool json, string tool, AnswerScope scope, string code, string problem)
    {
        if (json)
        {
            return Write(json, new ProblemAnswer { Tool = tool, Scope = scope, ExitCode = ExitCodes.TechnicalError, Code = code, Problem = problem, Summary = "The question could not be answered." }, a => a.Problem);
        }

        Console.Error.WriteLine($"Error: {code}: {problem}");
        return ExitCodes.TechnicalError;
    }
}
