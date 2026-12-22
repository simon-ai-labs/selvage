using Selvage;

namespace Examples;

public static class Checks
{
    // 7 · long parameters, bool return.
    [Verify]
    public static bool InRange(long value, long low, long high)
    {
        Spec.Ensures((bool inside) => inside == (value >= low && value <= high));

#if REFUTED
        // Broken variant: the upper bound itself is excluded.
        return value >= low && value < high;
#else
        return value >= low && value <= high;
#endif
    }

    // 8 · int return from a long comparison.
    [Verify]
    public static int Sign(long value)
    {
        Spec.Ensures((int s) => value > 0L ? s == 1 : (value < 0L ? s == -1 : s == 0));

#if REFUTED
        // Broken variant: zero counts as positive.
        return value >= 0L ? 1 : -1;
#else
        if (value > 0L)
            return 1;
        return value < 0L ? -1 : 0;
#endif
    }

    // 9 · Mixed parameters: bool selects between two long values.
    [Verify]
    public static long Pick(bool first, long a, long b)
    {
        Spec.Ensures((long r) => first ? r == a : r == b);

#if REFUTED
        // Broken variant: the two values are swapped.
        return first ? b : a;
#else
        return first ? a : b;
#endif
    }

    // 10 · int arithmetic with equality and ||.
    [Verify]
    public static int Remaining(int capacity, int used)
    {
        Spec.Requires(capacity >= 0 && used >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= capacity);
        Spec.Ensures((int r) => (used >= capacity || capacity == 0) ? r == 0 : r == checked(capacity - used));

#if REFUTED
        // Broken variant: more used than available gives a negative rest.
        return checked(capacity - used);
#else
        if (capacity == 0 || used >= capacity)
            return 0;
        return checked(capacity - used);
#endif
    }
}
