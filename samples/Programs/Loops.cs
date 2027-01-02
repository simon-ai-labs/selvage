using System;
using System.Collections.Generic;
using System.Linq;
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

    // 73 · A search in an array: the entry is at the position that is returned. What the loop has passed needs no word.
    [Verify]
    public static int FirstAbove(int[] prices, int limit)
    {
        Spec.Requires(prices != null);
        Spec.Ensures((int r) => r >= -1 && r < prices.Length);

#if REFUTED
        // Broken variant: reads one entry too many.
        for (var i = 0; i <= prices.Length; i++)
#else
        for (var i = 0; i < prices.Length; i++)
#endif
        {
            Spec.Invariant(() => 0 <= i && i <= prices.Length);
            Spec.Decreases(() => (long)prices.Length - i);
            if (prices[i] > limit)
                return i;
        }

        return -1;
    }

    // 74 · A loop that keeps an object in a local variable and writes to one it has made.
    [Verify]
    public static Survey Collect(IReadOnlyList<Ware> wares)
    {
        Spec.Requires(wares != null);
        Spec.Ensures((Survey r) => r != null && 0 <= r.Count && r.Count <= wares.Count && 0 <= r.Dearest && r.Dearest <= 1000);

        var survey = new Survey();
        Ware? dearest = null;
        for (var i = 0; i < wares.Count; i++)
        {
            Spec.Invariant(() => 0 <= i && i <= wares.Count && 0 <= survey.Count && survey.Count <= i && survey.Dearest == 0);
            Spec.Invariant(() => dearest == null || 0 <= dearest.Price && dearest.Price <= 1000);
            Spec.Decreases(() => (long)wares.Count - i);

            var ware = wares[i];
#if REFUTED
            // Broken variant: a price of more than 1000 is taken too.
            if (ware == null || ware.Price < 0)
                continue;
#else
            if (ware == null || ware.Price < 0 || ware.Price > 1000)
                continue;
#endif
            survey.Count++;
            if (dearest == null || ware.Price > dearest.Price)
                dearest = ware;
        }

        survey.Dearest = dearest == null ? 0 : dearest.Price;
        return survey;
    }

    // 75 · The first entry that meets a condition: the one returned does, none before it does, and -1 comes only if none does.
    [Verify]
    public static int FirstWithin(IReadOnlyList<Ware> wares, int limit)
    {
        Spec.Requires(wares != null);
        Spec.Ensures((int r) => r >= -1 && r < wares.Count);
        Spec.Ensures((int r) => r == -1 || wares[r] != null && wares[r].Price <= limit);
        Spec.Ensures((int r) => !wares.Take(r).Any(w => w != null && w.Price <= limit));
        Spec.Ensures((int r) => r != -1 || !wares.Any(w => w != null && w.Price <= limit));

        for (var i = 0; i < wares.Count; i++)
        {
            Spec.Invariant(() => 0 <= i && i <= wares.Count && !wares.Take(i).Any(w => w != null && w.Price <= limit));
            Spec.Decreases(() => (long)wares.Count - i);

            var ware = wares[i];
#if REFUTED
            // Broken variant: a ware at exactly the limit is passed over.
            if (ware != null && ware.Price < limit)
#else
            if (ware != null && ware.Price <= limit)
#endif
                return i;
        }

        return -1;
    }
}

public sealed class Ware
{
    public int Price;
}

public sealed class Survey
{
    public int Count;
    public int Dearest;
}
