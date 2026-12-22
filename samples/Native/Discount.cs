using Selvage;

public static class Discount
{
    [Verify]
    public static long ApplyDiscount(long amount, long discount)
    {
        Spec.Requires(amount >= 0 && discount >= 0 && discount <= amount);
        Spec.Ensures((long result) => result == checked(amount - discount));

#if REFUTED
        // Broken variant: the discount is added.
        return checked(amount + discount);
#else
        return checked(amount - discount);
#endif
    }
}
