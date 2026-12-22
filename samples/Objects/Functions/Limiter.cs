using System;
using Selvage;

namespace Objects.Functions;

// 11 · Higher-order function: returns a lambda that captures a variable.
public static class Limiter
{
    public static Func<long, long> AtMost(long maximum) => value => Limit(value, maximum);

    [Verify]
    public static long Limit(long value, long maximum)
    {
        Spec.Ensures((long r) => r <= maximum && r <= value && (r == value || r == maximum));

#if REFUTED
        // Broken variant: the limit acts as a lower bound.
        return value >= maximum ? value : maximum;
#else
        return value <= maximum ? value : maximum;
#endif
    }
}
