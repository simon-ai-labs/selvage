using Selvage;

namespace Examples;

public static class Fees
{
    private const long Flat = 250L, Cap = 1_000_000L;

    // 4 · Constant as an operand, with an upper bound in the precondition.
    [Verify]
    public static long AddFee(long amount)
    {
        Spec.Requires(amount >= 0L && amount <= Cap);
        Spec.Ensures((long r) => r == checked(amount + 250L));
        Spec.Ensures((long r) => r > amount);

#if REFUTED
        // Broken variant: the fee is subtracted.
        return checked(amount - Flat);
#else
        return checked(amount + Flat);
#endif
    }

    // 5 · Multiplication by a constant.
    [Verify]
    public static long Twice(long amount)
    {
        Spec.Requires(amount >= 0L && amount <= Cap);
        Spec.Ensures((long r) => r == checked(amount + amount));

#if REFUTED
        // Broken variant: wrong factor.
        return checked(amount * 3L);
#else
        return checked(amount * 2L);
#endif
    }

    // 6 · Compound condition with && and constants.
    [Verify]
    public static long Capped(long amount)
    {
        Spec.Ensures((long r) => r >= 0L && r <= 1_000_000L);
        Spec.Ensures((long r) => (amount < 0L || amount > 1_000_000L) || r == amount);

#if REFUTED
        // Broken variant: negative amounts pass.
        return amount > Cap ? Cap : amount;
#else
        if (amount >= 0L && amount <= Cap)
            return amount;
        return amount < 0L ? 0L : Cap;
#endif
    }
}
