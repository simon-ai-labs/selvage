using Sizzle;

public static class Totals
{
    [Verify]
    public static long Gross(long net, long vat)
    {
        Spec.Requires(net >= 0L && vat >= 0L && net <= long.MaxValue - vat);
        Spec.Ensures((long result) => result == checked(net + vat));

        return checked(net + vat);
    }
}
