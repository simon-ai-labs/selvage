namespace Selvage.Cli.Answers;

/// <summary>The methods of a project with a verdict about each.</summary>
public sealed record CandidatesAnswer : Answer
{
    public const string ToolName = "selvage_candidates";

    /// <summary>The number of methods with each verdict, before any filter.</summary>
    public required IReadOnlyDictionary<string, int> Totals { get; init; }

    /// <summary>The methods that match the filters, on this page and on all others.</summary>
    public required int Matching { get; init; }

    public required IReadOnlyList<MethodForecast> Methods { get; init; }

    /// <summary>What to hand over with <c>--cursor</c> for the entries behind these; absent on the last page.</summary>
    public string? Cursor { get; init; }
}

/// <summary>What is asked about the methods of a project.</summary>
public sealed record CandidatesQuery
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 500;

    /// <summary>A file or a directory below the directory of the project.</summary>
    public string? Path { get; init; }

    /// <summary>The full name of a type, with its namespace.</summary>
    public string? Type { get; init; }

    public CandidateVerdict? Verdict { get; init; }

    public string? Cursor { get; init; }

    public int Limit { get; init; } = DefaultLimit;

    /// <summary>
    /// The page that is asked for. The cursor belongs to one list: with a list that changed in between, entries would be left out or come twice, so it is refused.
    /// </summary>
    public CandidatesAnswer Answer(IReadOnlyList<MethodForecast> methods)
    {
        ArgumentNullException.ThrowIfNull(methods);
        var matching = methods.Where(Matches).ToList();
        var identity = Hashing.Sha256Hex(EvidenceJson.Write(matching))[..16];
        var start = 0;
        if (Cursor is not null)
        {
            var parts = Cursor.Split('-');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out start) || start == 0 || start >= matching.Count || parts[1] != identity)
            {
                throw new UsageException($"The cursor '{Cursor}' is not one of this list. The project or the filters have changed; begin again without --cursor.");
            }
        }

        var page = matching.Skip(start).Take(Limit).ToList();
        var end = start + page.Count;
        var totals = Enum.GetValues<CandidateVerdict>().ToDictionary(v => JsonNamingPolicy.CamelCase.ConvertName(v.ToString()), v => methods.Count(m => m.Verdict == v), StringComparer.Ordinal);
        var readable = methods.Count(m => m.Verdict == CandidateVerdict.Readable);
        return new CandidatesAnswer
        {
            Tool = CandidatesAnswer.ToolName, Scope = AnswerScope.Project, Totals = totals, Matching = matching.Count, Methods = page,
            Cursor = end < matching.Count ? end.ToString(CultureInfo.InvariantCulture) + "-" + identity : null,
            Summary = $"{methods.Count} methods, {readable} of them readable without a rule. {(page.Count == 0 ? "None matches." : $"Shown are {start + 1} to {end} of {matching.Count}.")} Readable means that Selvage can read the code, not that a rule can be shown to hold.",
            Next = readable > 0 ? new NextStep(NextKind.AskUser, "Choose the readable methods that decide something for the business, and ask what must hold there. A rule taken from the code repeats its defects.")
                : new NextStep(NextKind.SplitMethod, "Move a decision out of a method that is outside into a method of its own, and ask again."),
        };
    }

    private bool Matches(MethodForecast method)
        => (Verdict is null ? method.Verdict != CandidateVerdict.NotUseful : method.Verdict == Verdict)
            && (Path is null || Below(method.Place.File, Path.Replace('\\', '/').TrimEnd('/')))
            && (Type is null || method.Symbol?.ContainingType.ToDisplayString() == Type);

    private static bool Below(string file, string path) => file == path || path == "." || file.StartsWith((path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path) + "/", StringComparison.Ordinal);
}
