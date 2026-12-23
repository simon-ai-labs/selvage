using Selvage;

public static class Totals
{
    [Verify]
    public static long Gross(long net, long vat)
    {
        Spec.Requires(net >= 0L && vat >= 0L && net <= long.MaxValue - vat);
        Spec.Ensures((long result) => result == checked(net + vat));

#if REFUTED
        // Broken variant: the tax is missing.
        return net;
#else
        return checked(net + vat);
#endif
    }
}
