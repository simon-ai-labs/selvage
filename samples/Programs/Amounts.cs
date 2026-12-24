using Selvage;

namespace Programs;

/// <summary>A struct with methods of its own. The rules here stand at methods of a class that take or return it.</summary>
public readonly record struct Amount(long Cents, bool Net)
{
    public bool Covers(Amount price) => Cents >= price.Cents;

    public Amount Plus(Amount other) => new(checked(Cents + other.Cents), Net);
}

/// <summary>Structs of the assembly as parameters, results and local variables.</summary>
public static class Amounts
{
    // 27 · A struct as parameter and result, and its methods.
    [Verify]
    public static Amount Total(Amount goods, Amount shipping, Amount tip)
    {
        Spec.Requires(goods.Cents >= 0L && goods.Cents <= 1_000_000L && shipping.Cents >= 0L && shipping.Cents <= 1_000_000L && tip.Cents >= 0L && tip.Cents <= 1_000_000L);
        Spec.Ensures((Amount r) => r.Cents == checked(goods.Cents + shipping.Cents + tip.Cents) && r.Net == goods.Net);

#if REFUTED
        // Broken variant: whether the total is net is taken from the shipping.
        return shipping.Plus(goods.Plus(tip));
#else
        return goods.Plus(shipping.Plus(tip));
#endif
    }

    // 28 · A struct in a local variable that starts empty and is copied.
    [Verify]
    public static Amount Lower(Amount offer, Amount list, bool free)
    {
        Spec.Ensures((Amount r) => r.Cents == (free ? 0L : offer.Cents <= list.Cents ? offer.Cents : list.Cents));

        Amount lower = default;
        if (!free)
        {
#if REFUTED
            // Broken variant: the comparison is the wrong way round.
            lower = offer.Covers(list) ? offer : list;
#else
            lower = list.Covers(offer) ? offer : list;
#endif
        }

        return lower;
    }
}
