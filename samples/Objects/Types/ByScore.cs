using System.Collections.Generic;
using Selvage;

namespace Objects.Types;

public sealed class ByScore : IComparer<Player>
{
    public int Compare(Player? x, Player? y) => Order(x?.Score ?? 0, y?.Score ?? 0);

    [Verify]
    public static int Order(int a, int b)
    {
        Spec.Ensures((int r) => (r == -1) == (a < b) && (r == 1) == (a > b) && (r == 0) == (a == b));

#if REFUTED
        // Broken variant: equal scores are not equal.
        return a >= b ? 1 : -1;
#else
        if (a < b)
            return -1;
        return a > b ? 1 : 0;
#endif
    }
}
