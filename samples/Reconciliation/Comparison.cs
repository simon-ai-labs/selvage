using Selvage;

namespace Reconciliation;

public sealed record Line(int Sku, int Units, long UnitCents);
public sealed record Shipment(int OrderId, Line? First, Line? Second);

public static class Comparison
{
    // One rule for the entire stored value, including nulls and any added fields.
    [Verify]
    public static bool SameLine(Line? a, Line? b)
    {
        Spec.Ensures((bool same) => same == Spec.SameValues(a, b));

        if (a is null) return b is null;
#if REFUTED
        // A price change is missed.
        return b is not null && a.Sku == b.Sku && a.Units == b.Units;
#else
        return b is not null && a.Sku == b.Sku && a.Units == b.Units && a.UnitCents == b.UnitCents;
#endif
    }

    // The same for whole manifests of any length, in order. Nobody writes an invariant for the loop.
    [Verify]
    public static bool SameLines(Line?[]? expected, Line?[]? actual)
    {
        Spec.Ensures((bool same) => same == Spec.SameValues(expected, actual));

        if (expected is null) return actual is null;
#if REFUTED
        // Lines beyond the expected ones go unnoticed.
        if (actual is null || expected.Length > actual.Length) return false;
#else
        if (actual is null || expected.Length != actual.Length) return false;
#endif
        for (var i = 0; i < expected.Length; i++)
        {
            if (!SameLine(expected[i], actual[i])) return false;
        }

        return true;
    }

    // Amounts in cents, position by position.
    [Verify]
    public static bool SameAmounts(long[] booked, long[] paid)
    {
        Spec.Requires(booked is not null && paid is not null);
        Spec.Ensures((bool same) => same == Spec.SameValues(booked, paid));

        if (booked.Length != paid.Length) return false;
        var i = 0;
#if REFUTED
        // The last amount is never looked at.
        while (i < booked.Length - 1 && booked[i] == paid[i]) i++;
        return i >= booked.Length - 1;
#else
        while (i < booked.Length && booked[i] == paid[i]) i++;
        return i == booked.Length;
#endif
    }

    // A dispatch document has two ordered, optional positions. Its lines may be shared.
    [Verify]
    public static Shipment Snapshot(Shipment order)
    {
        Spec.Requires(order is not null);
        Spec.Ensures((Shipment copy) => !ReferenceEquals(copy, order) && Spec.SameValues(copy, Spec.Old(order)));

#if REFUTED
        // The second position is lost.
        return new Shipment(order.OrderId, order.First, null);
#else
        return new Shipment(order.OrderId, order.First, order.Second);
#endif
    }
}
