using Selvage;

public static class Amounts
{
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L &&
            (total >= paid ? result == checked(total - paid)
                           : result == 0L));

#if REFUTED
        // Broken variant: an overpayment gives a negative amount.
        return checked(total - paid);
#else
        return total > paid ? checked(total - paid) : 0L;
#endif
    }
}
