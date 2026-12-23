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
        actual.Reverse();
        Check(!SameManifest(expected, actual) && SameContents(expected, actual), "packing order");
        actual[1] = pen;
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
            Check(SameManifest(a, b) == ordered, "list comparison");
            Check(SameManifest(a.ToArray(), b.Select(x => x)) == ordered, "iterator comparison");
            Check(SameContents(a, b) == (ordered || (a[0] == b[1] && a[1] == b[0])), "multiplicity");
        }

        Console.WriteLine($"{checks} runtime checks passed.");
    }
}
