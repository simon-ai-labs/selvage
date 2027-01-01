using System.Collections.Generic;
using Selvage;

namespace Programs;

/// <summary>Tuples as parameters, results, local variables and entries of a list. The names of their parts are for the reader; the place of a part decides.</summary>
public static class Shares
{
    // 73 · A tuple as the result. Both parts have the same type, so only a rule notices when they are exchanged.
    [Verify]
    public static (long Fee, long Payout) Split(long cents, long fee)
    {
        Spec.Requires(fee >= 0L && cents >= fee);
        Spec.Ensures(((long Fee, long Payout) r) => r.Fee == fee && r.Payout == cents - fee);

#if REFUTED
        // Broken variant: the two parts are exchanged.
        return (cents - fee, fee);
#else
        return (fee, cents - fee);
#endif
    }

    // 74 · A tuple as a parameter and in a local variable, and == of two tuples.
    [Verify]
    public static (int Count, string? Problem) Checked((int Count, string? Problem) read, int limit)
    {
        Spec.Ensures(((int Count, string? Problem) r) => r == (read.Problem == null && read.Count > limit ? (limit, "too many") : (read.Count, read.Problem)));

        var result = read;
        if (read.Problem == null && read.Count > limit)
        {
#if REFUTED
            // Broken variant: the count stays above the limit.
            result = (read.Count, "too many");
#else
            result = (limit, "too many");
#endif
        }

        return result;
    }

    // 75 · An entry of a list that is a tuple.
    [Verify]
    public static long Opening(IReadOnlyList<(int Day, long Cents)> balances, long otherwise)
    {
        Spec.Requires(balances != null);
        Spec.Ensures((long r) => r == (balances.Count > 0 ? balances[0].Cents : otherwise));

#if REFUTED
        // Broken variant: the day in place of the amount.
        return balances.Count > 0 ? balances[0].Day : otherwise;
#else
        return balances.Count > 0 ? balances[0].Cents : otherwise;
#endif
    }
}
