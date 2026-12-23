using Selvage;

namespace Objects.Functions;

// 13 · Extension method, callable as 7.Between(1, 10).
public static class IntExtensions
{
    [Verify]
    public static bool Between(this int value, int low, int high)
    {
        Spec.Ensures((bool r) => r == !(value < low || value > high));

#if REFUTED
        // Broken variant: the bounds themselves are excluded.
        return value > low && value < high;
#else
        return value >= low && value <= high;
#endif
    }
}
