using Selvage;

namespace Programs;

/// <summary>A price with an optional discount and an optional floor.</summary>
public sealed class Offer
{
    public long? Floor { get; private set; }

    // 19 · A value that may be missing: both cases stand in one rule.
    [Verify]
    public long Price(long list, long? discount)
    {
        Spec.Requires(list >= 0L && (discount == null || discount >= 0L && discount <= list));
        Spec.Ensures((long price) => Floor == null || price >= Floor);
        Spec.Ensures((long price) => Floor != null || price == list - (discount ?? 0L));

        var price = list - (discount ?? 0L);
#if REFUTED
        // Broken variant: the comparison is the wrong way round.
        return Floor.HasValue && price > Floor.Value ? Floor.Value : price;
#else
        return Floor.HasValue && price < Floor.Value ? Floor.Value : price;
#endif
    }

    // 20 · A method that sets a value and removes it.
    [Verify]
    public void SetFloor(long amount)
    {
        Spec.Ensures(() => amount > 0L ? Floor == amount : Floor == null);

#if REFUTED
        // Broken variant: zero is a floor and not the absence of one.
        Floor = amount >= 0L ? amount : null;
#else
        Floor = amount > 0L ? amount : null;
#endif
    }

    // 58 · A price of its own or that of the list: C# writes one call for ?? with a parameter behind it.
    [Verify]
    public static long Agreed(long? own, long list)
    {
        Spec.Ensures((long price) => price == (own ?? list));

#if REFUTED
        // Broken variant: the own price is forgotten.
        return list;
#else
        return own ?? list;
#endif
    }
}
