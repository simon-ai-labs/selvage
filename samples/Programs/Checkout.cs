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
}
