using Selvage.Contracts;

namespace Selvage.Backend.Lean;

/// <summary>The time several processes of Lean have together. Waiting for a place costs nothing of it. What is used up is an answer less, never a success.</summary>
/// <param name="total">The milliseconds.</param>
/// <param name="whole">The budget this one is a part of. What is spent here is spent there as well, and there is never more left here than there.</param>
/// <param name="clock">For processes side by side, which share the time that passes: how much has passed. Null: what the processes took is added up.</param>
public sealed class LeanBudget(long total, LeanBudget? whole = null, Func<long>? clock = null)
{
    private long _spent;

    /// <summary>The milliseconds left.</summary>
    public long Left => Math.Min(Limit(total, clock?.Invoke() ?? _spent), whole?.Left ?? long.MaxValue);

    /// <summary>What is left after some of a budget is spent.</summary>
    [Verify]
    public static long Limit(long budget, long spent)
    {
        Spec.Requires(budget >= 0 && spent >= 0);
        Spec.Ensures((long r) => r == (spent < budget ? budget - spent : 0));

        return spent < budget ? budget - spent : 0;
    }

    /// <summary>
    /// The seconds for all questions about a rule whose proof may take <paramref name="timeout"/> seconds: a quarter of them, and at least a minute if the proof has that much.
    /// </summary>
    [Verify]
    public static int ForQuestions(int timeout)
    {
        Spec.Requires(timeout >= 0);
        Spec.Ensures((int r) => r == (timeout <= 60 ? timeout : timeout <= 240 ? 60 : timeout / 4));

        return timeout <= 60 ? timeout : timeout <= 240 ? 60 : timeout / 4;
    }

    /// <summary>An equal share of what is left for the next of <paramref name="questions"/> questions.</summary>
    public LeanBudget Share(int questions) => new(Left / questions, this);

    /// <summary>Notes what a process took.</summary>
    public void Spend(TimeSpan time)
    {
        _spent += (long)time.TotalMilliseconds;
        whole?.Spend(time);
    }
}
