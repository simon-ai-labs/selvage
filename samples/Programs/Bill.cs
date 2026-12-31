using Selvage;

namespace Programs;

/// <summary>A bill in <c>decimal</c>. Its constants, comparisons, <c>+</c> and <c>-</c> are covered, with the rounding and the overflow of .NET.</summary>
public sealed class Bill
{
    private const decimal Highest = 9_999.99m;

    private decimal _paid;

    public decimal Paid => _paid;

    // 65 · A payment is taken if it is positive and does not go beyond the total.
    [Verify]
    public static bool MayPay(decimal total, decimal paid, decimal amount)
    {
        Spec.Requires(total >= 0m && total <= Highest && paid >= 0m && paid <= total && amount <= Highest);
        Spec.Ensures((bool may) => may == (amount > 0m && paid + amount <= total));

#if REFUTED
        // Broken variant: the last payment, which reaches the total, is refused.
        return amount > 0m && paid + amount < total;
#else
        return amount > 0m && paid + amount <= total;
#endif
    }

    // 66 · A discount in whole euros, which never makes the price negative, whatever the price.
    [Verify]
    public static decimal Reduced(decimal price, int euros)
    {
        Spec.Requires(price >= 0m && euros >= 0);
        Spec.Ensures((decimal reduced) => reduced == (euros > price ? 0m : price - euros));
        Spec.Ensures((decimal reduced) => reduced >= 0m);

#if REFUTED
        // Broken variant: a discount above the price is paid out.
        return price - euros;
#else
        decimal discount = euros;
        return discount > price ? decimal.Zero : price - discount;
#endif
    }

    // 67 · A field of a class. A refused amount changes nothing.
    [Verify]
    public bool Pay(decimal amount)
    {
        Spec.Requires(_paid >= 0m && _paid <= Highest);
        Spec.Ensures((bool taken) => taken == (amount > 0m && amount <= Highest));
        Spec.Ensures((bool taken) => _paid == (taken ? Spec.Old(_paid) + amount : Spec.Old(_paid)));

#if REFUTED
        // Broken variant: an amount above the highest one is taken as well.
        if (amount <= 0m)
#else
        if (amount <= 0m || amount > Highest)
#endif
        {
            return false;
        }

        _paid += amount;
        return true;
    }
}
