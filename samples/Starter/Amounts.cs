using Sizzle;

namespace Starter;

/// <summary>
/// Example for Sizzle: the rule is written in the method, the build proves it.
/// This project contains no proof file; Sizzle generates and checks the proofs itself.
/// </summary>
public static class Amounts
{
    /// <summary>Outstanding amount in cents. Overpayments yield 0.</summary>
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L &&
            (total >= paid ? result == checked(total - paid)
                           : result == 0L));

        return total > paid ? checked(total - paid) : 0L;
    }

    /// <summary>Amount after deducting a discount that does not exceed the amount.</summary>
    [Verify]
    public static long ApplyDiscount(long amount, long discount)
    {
        Spec.Requires(0L <= discount && discount <= amount);
        Spec.Ensures((long result) => result == checked(amount - discount));

        return checked(amount - discount);
    }

    /// <summary>The larger of two amounts.</summary>
    [Verify]
    public static long Larger(long a, long b)
    {
        Spec.Ensures((long result) => result >= a && result >= b && (result == a || result == b));

        if (a >= b)
        {
            return a;
        }

        return b;
    }

    /// <summary>Sum of two bounded amounts.</summary>
    [Verify]
    public static long Sum(long a, long b)
    {
        Spec.Requires(0L <= a && a <= 1000000L);
        Spec.Requires(0L <= b && b <= 1000000L);
        Spec.Ensures((long result) => result == checked(a + b));

        return checked(a + b);
    }
}
