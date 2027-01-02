using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Selvage;

namespace Programs;

/// <summary>A weight that was measured, and whether the scale was calibrated.</summary>
public readonly struct IntakeReading(int grams, bool calibrated)
{
    public readonly int Grams = grams;
    public readonly bool Calibrated = calibrated;
}

/// <summary>More sequences than arrays and lists: what stands behind IEnumerable, an ImmutableArray, and entries that are structs or strings.</summary>
public static class Intake
{
    // 79 · IEnumerable as a parameter, with structs as entries.
    [Verify]
    public static bool IsUsable(IEnumerable<IntakeReading> readings, int least)
    {
        Spec.Requires(readings != null);
        Spec.Ensures((bool r) => r == readings.All(x => x.Calibrated && x.Grams >= least));

#if REFUTED
        // Broken variant: the smallest weight that is allowed counts as too little.
        return readings.All(x => x.Calibrated && x.Grams > least);
#else
        return readings.All(x => x.Calibrated && x.Grams >= least);
#endif
    }

    // 80 · An ImmutableArray. The one of default has no array, and Length throws for it.
    [Verify]
    public static int Missing(ImmutableArray<int> delivered, int ordered)
    {
        Spec.Requires(ordered >= 0);
        Spec.Throws<NullReferenceException>(delivered.IsDefault);
        Spec.Ensures((int r) => r == (delivered.Length < ordered ? ordered - delivered.Length : 0));

#if REFUTED
        // Broken variant: the one of default counts as empty.
        if (delivered.IsDefaultOrEmpty)
        {
            return ordered;
        }
#endif
        return delivered.Length < ordered ? ordered - delivered.Length : 0;
    }

    // 81 · A loop over an ImmutableArray that looks at each entry.
    [Verify]
    public static bool IsPositive(ImmutableArray<int> amounts)
    {
        Spec.Requires(!amounts.IsDefault);
        Spec.Ensures((bool r) => r == amounts.All(x => x > 0));

#if REFUTED
        // Broken variant: the first amount is left out.
        for (var i = 1; i < amounts.Length; i++)
#else
        for (var i = 0; i < amounts.Length; i++)
#endif
        {
            if (amounts[i] <= 0)
            {
                return false;
            }
        }

        return true;
    }

    // 82 · Strings as entries, in the condition of the clause.
    [Verify]
    public static bool Contains(IReadOnlyList<string?> names, string? name)
    {
        Spec.Requires(names != null);
        Spec.Ensures((bool r) => r == names.Any(x => x == name));

        for (var i = 0; i < names.Count; i++)
        {
            if (names[i] == name)
            {
#if REFUTED
                // Broken variant: only the first one counts.
                return i == 0;
#else
                return true;
#endif
            }
        }

        return false;
    }
}
