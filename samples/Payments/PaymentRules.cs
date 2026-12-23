using Selvage;

namespace Payments;

/// <summary>The proven rules about the amounts, all in cents.</summary>
public static class PaymentRules
{
    // 1 · Guard: what it lets through satisfies the preconditions on the amounts below.
    [Verify]
    public static bool AreValidAmounts(long open, long discounted)
    {
        Spec.Ensures((bool valid) => valid == (discounted > 0L && discounted <= open));

#if REFUTED
        // Broken variant: the discounted amount may exceed the open amount.
        return open > 0L && discounted > 0L;
#else
        return discounted > 0L && discounted <= open;
#endif
    }

    // 2 · How much of the available money goes to one invoice.
    [Verify]
    public static long Paid(long available, long open, long discounted, bool inTime)
    {
        Spec.Requires(available >= 0L && discounted > 0L && discounted <= open);
        // Never more than there is, never more than is owed.
        Spec.Ensures((long paid) => paid >= 0L && paid <= available && paid <= open);
        // In time, the discounted amount is enough.
        Spec.Ensures((long paid) => !(inTime && available >= discounted) || paid == discounted);
        // Without discount, the invoice is paid in full or takes all the money that is left.
        Spec.Ensures((long paid) => (inTime && available >= discounted) || paid == open || paid == available);

#if REFUTED
        // Broken variant: the discount is taken without checking that the money is there.
        if (inTime)
            return discounted;
#else
        if (inTime && available >= discounted)
            return discounted;
#endif
        return available < open ? available : open;
    }

    // 3 · What stays open on the invoice afterwards.
    [Verify]
    public static long Remaining(long paid, long open, long discounted, bool inTime)
    {
        Spec.Requires(paid >= 0L && paid <= open && discounted > 0L && discounted <= open);
        Spec.Ensures((long remaining) => remaining >= 0L && remaining <= open);
        // A discount taken in time settles the invoice; otherwise every missing cent stays open.
        Spec.Ensures((long remaining) => inTime && paid >= discounted ? remaining == 0L : remaining == checked(open - paid));

#if REFUTED
        // Broken variant: the customer is still asked for the discount.
        return checked(open - paid);
#else
        return inTime && paid >= discounted ? 0L : checked(open - paid);
#endif
    }
}
