using System;
using System.Collections.Generic;
using System.Linq;

namespace Reconciliation;

internal static class Program
{
    // SequenceEqual uses Equals only. This comparer is private and never used as a hash key.
    private static readonly EqualityComparer<Line?> ByValue = EqualityComparer<Line?>.Create(Comparison.SameLine);

    private static bool SameManifest(IEnumerable<Line?> expected, IEnumerable<Line?> actual)
        => expected.SequenceEqual(actual, ByValue);

    // Keep repeated lines. Order by every component, including the distinction between null and zero.
    private static IEnumerable<Line?> Sorted(IEnumerable<Line?> lines)
        => lines.OrderBy(l => l is not null).ThenBy(l => l?.Sku).ThenBy(l => l?.Units).ThenBy(l => l?.UnitCents);

    private static bool SameContents(IEnumerable<Line?> expected, IEnumerable<Line?> actual)
        => SameManifest(Sorted(expected), Sorted(actual));

    private static void Main()
    {
        var checks = 0;
        void Check(bool satisfied, string scenario)
        {
            if (!satisfied) throw new InvalidOperationException(scenario);
            checks++;
        }

        var book = new Line(10, 2, 1999);
        var pen = new Line(20, 1, 150);
        var original = new Shipment(42, book, pen);
        var copy = Comparison.Snapshot(original);
        Check(copy == original && !ReferenceEquals(copy, original), "new dispatch document");
        Check(Comparison.Snapshot(new Shipment(42, book, null)).Second is null, "partial dispatch");
        var expected = new List<Line?> { book, pen, book, null };
        var actual = expected.Select(l => l is null ? null : l with { }).ToList();
        Check(SameManifest(expected, actual), "new instances, repeated item and empty position");
        actual.EnsureCapacity(200);
        Check(Manifests.SamePositions(expected, actual), "different list capacities");
        Check(Manifests.SamePositions(expected, expected), "aliased list");
        Check(Manifests.SamePositions(null, null) && !Manifests.SamePositions(null, []) &&
            !Manifests.SamePositions([], null) && Manifests.SamePositions([], []), "null and empty lists");
        Check(!Manifests.SamePositions(expected, [book, pen, book]), "short list");
        actual[^1] = pen;
        Check(!Manifests.SamePositions(expected, actual), "late list mismatch");
        actual[^1] = null;
        Check(Comparison.SameAmounts([0, long.MaxValue], [0, long.MaxValue]) &&
            !Comparison.SameAmounts([0, long.MinValue], [0, long.MaxValue]), "amount arrays");
        List<Line?> longOrder = [null, book, pen, book, null, book, pen, book];
        List<Line?> late = [.. longOrder];
        late[^1] = book with { UnitCents = 2000 };
        Check(!Manifests.SamePositions(longOrder, late) && !Manifests.SameSequence(longOrder, late) &&
            !Manifests.SameContents(longOrder, late) && !Comparison.SameLines(longOrder.ToArray(), late.ToArray()), "final price after index three");
        Check(!Manifests.SameContents([book, book, pen], [book, pen, pen]), "duplicate quantities");
        Check(Manifests.SameContents(longOrder, longOrder) && Manifests.SameContents([], []), "shared list and empty lists");
        Check(Manifests.SameContents([null, book, null], [null, null, book with { }]), "repeated null, distinct equal line");
        int[][] scans = [[], [0], [1, 2], [1, 3], [2, 2], [int.MinValue, 0, int.MaxValue]];
        foreach (var left in scans)
        foreach (var right in scans)
            Check(Manifests.RecentFirst(left, right) == left.AsSpan().SequenceEqual(right), "recent scans first");

        actual.Reverse();
        Check(!SameManifest(expected, actual) && SameContents(expected, actual), "packing order");
        actual[1] = pen;
        Check(!Manifests.SameContents(expected, actual), "counts distinguish repeated lines");
        Check(!SameContents(expected, actual), "same set with different quantities of each line");
        Check(!SameManifest(expected, expected.SkipLast(1)), "short lazy sequence");
        Check(!SameManifest(expected, expected.Append(null)), "extra empty position");
        Check(!SameManifest(expected, expected.Select(l => l == pen ? pen with { UnitCents = 151 } : l)), "price drift");
        Check(SameManifest([], []), "empty manifests");

        // Independent oracle for this particular record. Exercise List, array and iterator paths.
        Line?[] alphabet = [null, new(0, 0, 0), book, book with { }, book with { Units = int.MinValue },
            book with { UnitCents = long.MaxValue }, book with { Sku = int.MaxValue }];
        var pairs = (from a in alphabet from b in alphabet select new List<Line?> { a, b }).ToArray();
        foreach (var a in pairs)
        foreach (var b in pairs)
        {
            var ordered = a[0] == b[0] && a[1] == b[1];
            Check(Manifests.SamePositions(a, b) == ordered, "indexed list comparison");
            Check(Comparison.SameLines(a.ToArray(), b.ToArray()) == ordered, "array comparison");
            Check(Manifests.SameSequence(a, b) == ordered, "bound sequence comparer");
            Check(Manifests.SameContents(a, b) == (ordered || (a[0] == b[1] && a[1] == b[0])), "counts without sorting");
            Check(SameManifest(a, b) == ordered, "list comparison");
            Check(SameManifest(a.ToArray(), b.Select(x => x)) == ordered, "iterator comparison");
            Check(SameContents(a, b) == (ordered || (a[0] == b[1] && a[1] == b[0])), "multiplicity");
        }

        Console.WriteLine($"{checks} runtime checks passed.");
    }
}
