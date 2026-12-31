namespace Selvage.Cli.Pipeline;

/// <summary>The rules that Lean is asked about in this moment, so that a long proof can be told from a tool that hangs.</summary>
public sealed class RulesAtWork
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<object, string> _rules = new();

    /// <summary>The rule is at work until the result is disposed.</summary>
    public IDisposable Enter(string rule)
    {
        var work = new Work(_rules);
        _rules[work] = rule;
        return work;
    }

    /// <summary>The line about them, or none if there are none.</summary>
    public string? Line(int seconds)
        => _rules.Values.Order(StringComparer.Ordinal).ToList() is { Count: > 0 } rules
            ? string.Create(CultureInfo.InvariantCulture, $"Selvage: still proving after {seconds} s: {string.Join(", ", rules)}.") : null;

    /// <summary>Says every half minute what is at work, until the result is disposed.</summary>
    public IAsyncDisposable Report(Action<string> say) => new Reporter(this, say);

    private sealed class Work(ConcurrentDictionary<object, string> rules) : IDisposable
    {
        public void Dispose() => rules.TryRemove(this, out _);
    }

    private sealed class Reporter : IAsyncDisposable
    {
        private readonly PeriodicTimer _timer = new(Interval);
        private readonly Task _task;

        public Reporter(RulesAtWork work, Action<string> say) => _task = RunAsync(work, say);

        private async Task RunAsync(RulesAtWork work, Action<string> say)
        {
            for (var seconds = (int)Interval.TotalSeconds; await _timer.WaitForNextTickAsync().ConfigureAwait(false); seconds += (int)Interval.TotalSeconds)
            {
                if (work.Line(seconds) is { } line)
                {
                    say(line);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _timer.Dispose();
            await _task.ConfigureAwait(false);
        }
    }
}
