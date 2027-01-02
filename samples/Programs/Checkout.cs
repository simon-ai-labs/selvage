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

    // 75 · Count with a condition: how many of the goods need a second person.
    [Verify]
    public static int ForTwo(int[] grams, int most)
    {
        Spec.Requires(grams != null);
        Spec.Ensures((int heavy) => heavy == grams.Count(g => g > most));

#if REFUTED
        // Broken variant: what one may carry just so counts as well.
        return grams.Count(g => g >= most);
#else
        return grams.Count(g => g > most);
#endif
    }

    // 76 · FirstOrDefault: the line that is a gift, or null exactly if there is none.
    [Verify]
    public static CartLine? GiftIn(List<CartLine> lines)
    {
        Spec.Requires(lines != null);
        Spec.Ensures((CartLine? gift) => gift == null ? !lines.Any(l => l != null && l.Cents == 0) : gift.Cents == 0);

#if REFUTED
        // Broken variant: a line with a negative price is no gift.
        return lines.FirstOrDefault(l => l is not null && l.Cents <= 0);
#else
        return lines.FirstOrDefault(l => l is not null && l.Cents == 0);
#endif
    }

    // 77 · A list as the result: what comes back is the cart itself, and only if every line of it can be shipped.
    [Verify]
    public static List<CartLine> Shippable(List<CartLine> lines)
    {
        Spec.Requires(lines != null);
        Spec.Ensures((List<CartLine> ready) => ready == null || (ready == lines && ready.All(l => l != null && l.Units > 0)));

#if REFUTED
        // Broken variant: a line without units is shipped as well.
        return lines.All(l => l is not null && l.Units >= 0) ? lines : null;
#else
        return lines.All(l => l is not null && l.Units > 0) ? lines : null;
#endif
    }

    // 78 · A new array behind an interface, read with Count and the index: two instalments that are the price together, and the first is not the smaller one.
    [Verify]
    public static IReadOnlyList<int> Instalments(int cents)
    {
        Spec.Requires(cents >= 0);
        Spec.Ensures((IReadOnlyList<int> parts) => parts.Count == 2 && parts[0] + parts[1] == cents && parts[0] >= parts[1] && parts.All(p => p >= 0));

        var half = cents / 2;
#if REFUTED
        // Broken variant: the odd cent is lost.
        return new[] { half, half };
#else
        return new[] { cents - half, half };
#endif
    }

    // 79 · Where and Select with ToList behind them: the prices of the lines that are no gift.
    [Verify]
    public static List<long> PricesToPay(List<CartLine> lines)
    {
        Spec.Requires(lines != null && lines.All(l => l != null && l.Cents >= 0));
        Spec.Ensures((List<long> prices) => prices.Count == lines.Count(l => l != null && l.Cents > 0) && prices.All(p => p > 0));

#if REFUTED
        // Broken variant: a gift is on the bill with a price of zero.
        return lines.Where(l => l.Cents >= 0).Select(l => l.Cents).ToList();
#else
        return lines.Where(l => l.Cents > 0).Select(l => l.Cents).ToList();
#endif
    }

    // 80 · Select alone: every parcel keeps its place, and with the wrapping none is lighter than that.
    [Verify]
    public static int[] Wrapped(int[] grams)
    {
        Spec.Requires(grams != null && grams.All(g => g >= 0 && g <= 30_000));
        Spec.Ensures((int[] wrapped) => wrapped.Length == grams.Length && wrapped.All(g => g >= 50));

#if REFUTED
        // Broken variant: what weighs nothing is left out.
        return grams.Where(g => g > 0).Select(g => g + 50).ToArray();
#else
        return grams.Select(g => g + 50).ToArray();
#endif
    }
}
