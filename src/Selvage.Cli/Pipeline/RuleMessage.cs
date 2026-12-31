namespace Selvage.Cli.Pipeline;

/// <summary>What is said about a rule, at the line the user wrote. The build prints it, the editor shows it.</summary>
public sealed record RuleMessage(SourcePlace? Place, string Code, string Text)
{
    /// <summary>It informs about a proven rule and is no failure.</summary>
    public bool IsHint { get; init; }

    /// <summary>The place in the notation of MSBuild.</summary>
    [JsonIgnore]
    public string Origin => Place is null ? "Selvage" : $"{Place.File}({Place.Line},{Place.Column})";
}

/// <summary>
/// The check of a proof file that runs beside the search for a counterexample. Whoever leaves without having used its result cancels it here, and no process of it is left then.
/// </summary>
internal sealed class EarlyCheck(CancellationToken ct) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

    /// <summary>The check, or null if none was started.</summary>
    public Task<ToolCall<LeanCheck>>? Result { get; private set; }

    public void Start(Func<CancellationToken, Task<ToolCall<LeanCheck>>> check) => Result = check(_stop.Token);

    public async ValueTask DisposeAsync()
    {
        if (Result is not null)
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            await ((Task)Result).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
    }
}
