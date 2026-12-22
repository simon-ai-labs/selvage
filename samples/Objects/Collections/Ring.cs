using Selvage;

namespace Objects.Collections;

public static class Ring
{
    [Verify]
    public static int Advance(int index, int last)
    {
        Spec.Requires(index >= 0 && index <= last);
        Spec.Ensures((int r) => r >= 0 && r <= last);
        Spec.Ensures((int r) => index == last ? r == 0 : r == checked(index + 1));

#if REFUTED
        // Broken variant: the index runs out of the array.
        return checked(index + 1);
#else
        return index == last ? 0 : checked(index + 1);
#endif
    }
}
