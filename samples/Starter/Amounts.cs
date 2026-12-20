using Sizzle.Contracts;

namespace Starter;

public static class Amounts
{
    [Rule("S01", Title = "Restbetrag ist nie negativ")]
    [Requires("total >= 0L && paid >= 0L")]
    [Ensures("result >= 0L && (total >= paid ? result == checked(total - paid) : result == 0L)")]
    [Example(100L, 30L, Returns = 70L)]
    [Example(30L, 100L, Returns = 0L)]
    public static long Outstanding(long total, long paid)
        => total > paid ? checked(total - paid) : 0L;
}
