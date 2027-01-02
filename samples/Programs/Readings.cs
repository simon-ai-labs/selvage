using System.Collections.Generic;
using System.Linq;
using Selvage;

namespace Programs;

/// <summary>Loops with foreach. The invariant gets the number of entries gone through, and says what holds for them.</summary>
public static class Readings
{
    // 80 · All entries meet the condition, or not: the loop ends at the first one that does not.
    [Verify]
    public static bool AllWithin(IReadOnlyList<int> readings, int limit)
    {
        Spec.Requires(readings != null);
        Spec.Ensures((bool r) => r == readings.All(x => x <= limit));

        foreach (var reading in readings)
        {
            Spec.Invariant((int passed) => readings.Take(passed).All(x => x <= limit));
#if REFUTED
            // Broken variant: a reading at the limit counts as one above it.
            if (reading >= limit)
#else
            if (reading > limit)
#endif
                return false;
        }

        return true;
    }

    // 81 · The position of the first entry that meets a condition. The counter is a variable of the method, and the invariant says that it is the number of entries gone through.
    [Verify]
    public static int FirstFailed(List<Reading> readings)
    {
        Spec.Requires(readings != null);
        Spec.Ensures((int r) => r >= -1 && r < readings.Count);
        // The one returned has failed, none before it has, and -1 comes only if none has.
        Spec.Ensures((int r) => r == -1 || readings[r] != null && readings[r].Value < 0);
        Spec.Ensures((int r) => readings.Take(r).All(x => x == null || x.Value >= 0));
        Spec.Ensures((int r) => r != -1 || readings.All(x => x == null || x.Value >= 0));

        var at = 0;
        foreach (var reading in readings)
        {
            Spec.Invariant((int passed) => at == passed && readings.Take(passed).All(x => x == null || x.Value >= 0));
#if REFUTED
            // Broken variant: an entry that is missing is not counted.
            if (reading == null)
                continue;
#endif
            if (reading != null && reading.Value < 0)
                return at;
            at++;
        }

        return -1;
    }

    // 82 · The largest entry: none is above it, and it is one of them.
    [Verify]
    public static int Highest(int[] readings)
    {
        Spec.Requires(readings != null && readings.Length > 0);
        Spec.Ensures((int r) => readings.All(x => x <= r) && readings.Any(x => x == r));

#if REFUTED
        // Broken variant: readings that are all below zero give zero.
        var highest = 0;
#else
        var highest = readings[0];
#endif
        foreach (var reading in readings)
        {
            Spec.Invariant((int passed) => readings.Take(passed).All(x => x <= highest) && readings.Any(x => x == highest));
            if (reading > highest)
                highest = reading;
        }

        return highest;
    }
}

public sealed class Reading
{
    public int Value;
}
