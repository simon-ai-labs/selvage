using System.Collections.Generic;
using System.Linq;
using Selvage;

namespace Reconciliation;

/// <summary>The rules of <see cref="Comparison"/> for lists: with an index, with a comparer, and without regard to the order.</summary>
public static class Manifests
{
    [Verify]
    public static bool SamePositions(List<Line?>? expected, List<Line?>? actual)
    {
        Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));

        if (expected is null) return actual is null;
        if (actual is null || expected.Count != actual.Count) return false;
#if REFUTED
        const int first = 1; // The first position is never looked at.
#else
        const int first = 0;
#endif
        for (var i = first; i < expected.Count; i++)
        {
            if (!Comparison.SameLine(expected[i], actual[i])) return false;
        }

        return true;
    }

    // SequenceEqual is only as good as its comparer. The rule is about the one that is passed.
    [Verify]
    public static bool SameSequence(List<Line?> expected, List<Line?> actual)
    {
        Spec.Requires(expected is not null && actual is not null);
        Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));

#if REFUTED
        return expected.SequenceEqual(actual, EqualityComparer<Line?>.Create(SameArticle));
#else
        return expected.SequenceEqual(actual, EqualityComparer<Line?>.Create(Comparison.SameLine));
#endif
    }

    // Packed in any order, but every line as often as ordered.
    [Verify]
    public static bool SameContents(List<Line?> ordered, List<Line?> packed)
    {
        Spec.Requires(ordered is not null && packed is not null);
        Spec.Ensures((bool same) => same == Spec.SameValuesInAnyOrder(ordered, packed));

        if (ordered.Count != packed.Count) return false;
        for (var i = 0; i < ordered.Count; i++)
        {
#if REFUTED
            // Every line is there, but perhaps not as often.
            if (Occurrences(packed, ordered[i]) == 0) return false;
#else
            if (Occurrences(ordered, ordered[i]) != Occurrences(packed, ordered[i])) return false;
#endif
        }

        return true;
    }

    private static int Occurrences(List<Line?> lines, Line? wanted)
    {
        var count = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (Comparison.SameLine(lines[i], wanted)) count++;
        }

        return count;
    }

#if REFUTED
    private static bool SameArticle(Line? a, Line? b) => a is null ? b is null : b is not null && a.Sku == b.Sku;
#endif

    // Compare recent scans first. Both iterators are finite and neither escapes.
    [Verify]
    public static bool RecentFirst(int[] expected, int[] actual)
    {
        Spec.Requires(expected is not null && actual is not null);
        Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));

#if REFUTED
        return Enumerable.SequenceEqual(Enumerable.Reverse(expected), Enumerable.Reverse(expected));
#else
        return Enumerable.SequenceEqual(Enumerable.Reverse(expected), Enumerable.Reverse(actual));
#endif
    }
}
