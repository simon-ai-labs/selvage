using Selvage;

namespace Shop;

/// <summary>The first example of the README. All amounts are whole cents.</summary>
public static class Discounts
{
    private const long MaxCents = 10_000L;

    /// <summary>Nothing below 100.00, then 5 %; from 500.00 on 10 %, for members 15 %; never more than 100.00.</summary>
    [Verify]
    public static long DiscountCents(long totalCents, bool isMember)
    {
        Spec.Requires(totalCents >= 0L && totalCents <= 1_000_000L);
        Spec.Ensures((long result) => result >= 0L && result <= totalCents);
        Spec.Ensures((long result) => result <= 10_000L);

        if (totalCents < 10_000L)
            return 0L;
        if (totalCents < 50_000L)
            return totalCents / 20L;
        if (isMember)
#if REFUTED
            // Broken variant: the cap is missing in this branch.
            return totalCents / 100L * 15L;
#else
            return Capped(totalCents / 100L * 15L);
#endif
        return Capped(totalCents / 10L);
    }

    private static long Capped(long discount) => discount > MaxCents ? MaxCents : discount;
}
