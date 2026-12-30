using System;
using Selvage;

namespace Programs;

/// <summary>Loops that are proven for any number of passes. The clauses at the loop only help the proof.</summary>
public static class Loops
{
    // 58 · A for loop: the invariant says what the sum is after i passes.
    [Verify]
    public static long Points(int visits)
    {
        Spec.Throws<ArgumentOutOfRangeException>(visits < 0);
        Spec.Ensures((long r) => r == 10L * visits);

        if (visits < 0)
            throw new ArgumentOutOfRangeException(nameof(visits));

        long points = 0;
#if REFUTED
        // Broken variant: the first visit does not count.
        for (var i = 1; i < visits; i++)
#else
        for (var i = 0; i < visits; i++)
#endif
        {
            Spec.Invariant(() => 0 <= i && i <= visits && points == 10L * i);
            Spec.Decreases(() => (long)visits - i);
            points += 10L;
        }

        return points;
    }

    // 59 · A while loop with a branch: packets of at most 100 until nothing is left.
    [Verify]
    public static int Packets(int items)
    {
        Spec.Requires(items >= 0);
        // Enough packets, and not one too many.
        Spec.Ensures((int r) => 100L * r >= items && 100L * r < items + 100L);

        var rest = items;
        var packets = 0;
        while (rest > 0)
        {
            Spec.Invariant(() => packets >= 0 && rest <= items && rest > -100 && 100L * packets + rest == items);
            Spec.Decreases(() => rest + 100L);
            rest -= 100;
            packets++;
        }

#if REFUTED
        // Broken variant: always one packet in reserve.
        return packets + 1;
#else
        return packets;
#endif
    }
}
