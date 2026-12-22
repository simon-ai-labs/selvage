using Selvage;

namespace Invoice;

/// <summary>
/// Pure invoice core over integer cent amounts. No external calls, no loops,
/// no mutable references. Each method carries its own rule: [Verify] marks it,
/// Spec.Requires and Spec.Ensures are the contract. Selvage generates the proof during the build.
/// The broken variants (MUTANT_I01 to I03) serve the acceptance: each must be refuted.
/// </summary>
public static class Amounts
{
    /// <summary>I01: outstanding amount max(0, total - paid) for total, paid &gt;= 0.</summary>
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L);
        Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

#if MUTANT_I01
        // Broken variant: clamp to zero removed. (0, 1) returns -1 instead of 0.
        return checked(total - paid);
#else
        return total > paid ? checked(total - paid) : 0L;
#endif
    }

    /// <summary>I02: amount minus discount for 0 &lt;= discount &lt;= amount.</summary>
    [Verify]
    public static long ApplyDiscount(long amount, long discount)
    {
        Spec.Requires(0L <= discount && discount <= amount);
        Spec.Ensures((long result) => result == checked(amount - discount));

#if MUTANT_I02
        // Broken variant: the discount is added. (100, 20) returns 120 instead of 80.
        return checked(amount + discount);
#else
        return checked(amount - discount);
#endif
    }

    /// <summary>I03: gross total net + vat for net, vat &gt;= 0 and net &lt;= MaxInt64 - vat.</summary>
    [Verify]
    public static long Gross(long net, long vat)
    {
        Spec.Requires(net >= 0L && vat >= 0L && net <= long.MaxValue - vat);
        Spec.Ensures((long result) => result == checked(net + vat));

#if MUTANT_I03
        // Broken variant: the second component is missing. (100, 19) returns 100 instead of 119.
        return net;
#else
        return checked(net + vat);
#endif
    }
}
