using System.Collections.Generic;
using Selvage;

namespace Objects.Functions;

// 16 · Iterator with yield return.
public static class Batches
{
    public static IEnumerable<int> Sizes(int total, int size)
    {
        for (var rest = total; rest > 0; rest -= size)
            yield return Next(rest, size);
    }

    [Verify]
    public static int Next(int rest, int size)
    {
        Spec.Requires(rest > 0 && size > 0);
        Spec.Ensures((int r) => r >= 1 && r <= rest && r <= size);
        Spec.Ensures((int r) => r == rest || r == size);

#if REFUTED
        // Broken variant: the last batch is larger than the rest.
        return size;
#else
        return rest < size ? rest : size;
#endif
    }
}
