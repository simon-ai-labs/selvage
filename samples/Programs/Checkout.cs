using System.Collections.Generic;
using System.Linq;
using Selvage;

namespace Programs;

/// <summary>One line of a cart.</summary>
public sealed class CartLine
{
    public int Units { get; init; }
    public long Cents { get; init; }
}

/// <summary>What a shop asks about all lines of a cart at once.</summary>
public static class Checkout
{
    // 66 · All: a cart can be ordered exactly if it has lines, and each of them is there, has units and a price that is not negative.
    [Verify]
    public static bool CanOrder(List<CartLine> lines)
    {
        Spec.Requires(lines != null);
        Spec.Ensures((bool ready) => ready == (lines.Count > 0 && lines.All(l => l != null && l.Units > 0 && l.Cents >= 0)));

#if REFUTED
        // Broken variant: All is true for a cart without lines.
        return lines.All(l => l is not null && l.Units > 0 && l.Cents >= 0);
#else
        return lines.Count > 0 && lines.All(l => l is not null && l.Units > 0 && l.Cents >= 0);
#endif
    }

    // 67 · Any: the fee for heavy goods is due exactly if one weight is above the limit.
    [Verify]
    public static int HeavyFee(int[] grams, int fee)
    {
        Spec.Requires(grams != null && fee > 0);
        Spec.Ensures((int due) => due == (grams.Any(g => g > 30_000) ? fee : 0));

#if REFUTED
        // Broken variant: the limit itself counts as heavy.
        return grams.Any(g => g >= 30_000) ? fee : 0;
#else
        return grams.Any(g => g > 30_000) ? fee : 0;
#endif
    }

    // 73 · Two conditions in one rule, and one of them names a parameter: no line has more units than one may order, and no price is negative.
    [Verify]
    public static bool IsWithin(List<CartLine> lines, int most)
    {
        Spec.Requires(lines != null);
        Spec.Ensures((bool fits) => fits == (lines.All(l => l != null && l.Units <= most) && lines.All(l => l != null && l.Cents >= 0)));

#if REFUTED
        // Broken variant: what one may order just so is refused.
        return lines.All(l => l is not null && l.Units < most) && lines.All(l => l is not null && l.Cents >= 0);
#else
        return lines.All(l => l is not null && l.Units <= most) && lines.All(l => l is not null && l.Cents >= 0);
#endif
    }

    // 74 · A condition that names the result: the box holds more than each of the goods weighs.
    [Verify]
    public static int BoxFor(int[] grams, int heaviest)
    {
        Spec.Requires(grams != null && heaviest < 30_000 && grams.All(g => g <= heaviest));
        Spec.Ensures((int holds) => grams.All(g => g < holds));

#if REFUTED
        // Broken variant: the heaviest one weighs as much as the box holds.
        return heaviest;
#else
        return heaviest + 1;
#endif
    }
}
