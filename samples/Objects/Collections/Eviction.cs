using Selvage;

namespace Objects.Collections;

public static class Eviction
{
    [Verify]
    public static bool Needed(bool known, int count, int capacity)
    {
        Spec.Requires(count >= 0 && capacity > 0);
        Spec.Ensures((bool r) => r == (!known && count >= capacity));

#if REFUTED
        // Broken variant: overwriting a known key drops an entry.
        return count >= capacity;
#else
        return !known && count >= capacity;
#endif
    }
}
