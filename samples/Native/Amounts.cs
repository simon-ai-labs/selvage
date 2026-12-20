using Sizzle;

public static class Amounts
{
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L &&
            (total >= paid ? result == checked(total - paid)
                           : result == 0L));

        return total > paid ? checked(total - paid) : 0L;
    }
}
