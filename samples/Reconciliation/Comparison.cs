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
