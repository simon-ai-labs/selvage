using Selvage;

namespace Examples;

/// <summary>
/// Ten small methods that Selvage proves by itself during the build. Each shows a different form:
/// branches, constants, compound conditions, int, bool and mixed parameters.
/// </summary>
public static class Limits
{
    // 1 · Nested branch over three parameters.
    [Verify]
    public static long Clamp(long value, long min, long max)
    {
        Spec.Requires(min <= max);
        Spec.Ensures((long r) => r >= min && r <= max);
        Spec.Ensures((long r) => (value < min || value > max) || r == value);

#if REFUTED
        // Broken variant: the upper bound is forgotten.
        return value < min ? min : value;
#else
        if (value < min)
            return min;
        if (value > max)
            return max;
        return value;
#endif
    }

    // 2 · Checked subtraction in both branches.
    [Verify]
    public static long Distance(long a, long b)
    {
        Spec.Requires(a >= 0L && b >= 0L);
        Spec.Ensures((long r) => r >= 0L);
        Spec.Ensures((long r) => a >= b ? r == checked(a - b) : r == checked(b - a));

#if REFUTED
        // Broken variant: the order of the operands is not checked, so the distance can be negative.
        return checked(a - b);
#else
        return a >= b ? checked(a - b) : checked(b - a);
#endif
    }

    // 3 · Smallest of three values.
    [Verify]
    public static long Min3(long a, long b, long c)
    {
        Spec.Ensures((long r) => r <= a && r <= b && r <= c);
        Spec.Ensures((long r) => r == a || r == b || r == c);

#if REFUTED
        // Broken variant: the third value is never looked at.
        return a <= b ? a : b;
#else
        if (a <= b)
            return a <= c ? a : c;
        return b <= c ? b : c;
#endif
    }
}
