using System.Collections.Generic;
using Selvage;

namespace Programs;

/// <summary>One round of a driver. The minutes of its stops are collected in a list.</summary>
public static class Rounds
{
    // 75 · A list the method makes itself: both names stand for the same list, the entry added first stays the first, and every Add makes the list longer by one.
    [Verify]
    public static int Minutes(int drive, bool pickup)
    {
        Spec.Requires(drive >= 0 && drive <= 600);
        Spec.Ensures((int minutes) => minutes == drive + (pickup ? 20 : 10));

        var stops = new List<int>();
        stops.Add(drive);
#if REFUTED
        // Broken variant: the pickup goes into a copy, not into the list that is counted.
        var round = new List<int> { drive };
#else
        var round = stops;
#endif
        if (pickup) round.Add(15);
        return stops[0] + 10 * stops.Count;
    }

    // 76 · A list that a loop fills has another length in each round: the clauses say how long it is when the loop decides whether to go on, and what its first entry is then.
    [Verify]
    public static int Planned(int drive, int count)
    {
        Spec.Requires(drive >= 0 && drive <= 600 && count >= 1 && count <= 50);
        Spec.Ensures((int minutes) => minutes == drive + 10 * count);

        var stops = new List<int>();
        for (var i = 0; i < count; i++)
        {
            Spec.Invariant(() => i >= 0 && i <= count && stops.Count == i);
#if !REFUTED
            Spec.Invariant(() => i == 0 || stops[0] == drive);
#endif
            Spec.Decreases(() => count - i);
#if REFUTED
            // Broken variant: the drive to the first stop is left out.
            stops.Add(15);
#else
            stops.Add(i == 0 ? drive : 15);
#endif
        }

        return stops[0] + 10 * stops.Count;
    }
}
