using System.Collections.Generic;
using System.Linq;
using Selvage;

namespace Objects.Functions;

// 10 · Method group as the step of a fold.
public static class Highest
{
    public static int Of(IEnumerable<int> values) => values.Aggregate(int.MinValue, Larger);

    [Verify]
    public static int Larger(int a, int b)
    {
        Spec.Ensures((int r) => r >= a && r >= b && (r == a || r == b));

#if REFUTED
        // Broken variant: returns the smaller value.
        return a >= b ? b : a;
#else
        return a >= b ? a : b;
#endif
    }
}
