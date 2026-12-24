using Selvage;

namespace Programs;

/// <summary>A struct whose static methods carry the rules. A clause of theirs needs no <c>this</c>, which no lambda in a struct can read.</summary>
public readonly record struct Weight(int Grams, bool Fragile)
{
    // 34 · A rule at a static method of a struct, with the struct itself as parameter and result.
    [Verify]
    public static Weight Packed(Weight goods, int boxes)
    {
        Spec.Requires(goods.Grams >= 0 && goods.Grams <= 30_000 && boxes >= 1 && boxes <= 10);
        Spec.Ensures((Weight r) => r.Grams == checked(goods.Grams + 250 * boxes) && r.Fragile == goods.Fragile);

#if REFUTED
        // Broken variant: only one box is weighed.
        return new(checked(goods.Grams + 250), goods.Fragile);
#else
        return new(checked(goods.Grams + 250 * boxes), goods.Fragile);
#endif
    }
}
