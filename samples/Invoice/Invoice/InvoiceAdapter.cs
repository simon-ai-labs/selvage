namespace Invoice;

/// <summary>
/// Sample adapter in front of the invoice core. It enforces the preconditions of the contracts
/// so that invalid inputs do not reach the core methods (LS-06, section 19).
/// The checks themselves must not overflow.
/// </summary>
public static class InvoiceAdapter
{
    public static bool TryOutstanding(long total, long paid, out long outstanding)
    {
        outstanding = 0;
        if (total < 0 || paid < 0)
        {
            return false;
        }

        outstanding = Amounts.Outstanding(total, paid);
        return true;
    }

    public static bool TryApplyDiscount(long amount, long discount, out long discounted)
    {
        discounted = 0;
        if (discount < 0 || discount > amount)
        {
            return false;
        }

        discounted = Amounts.ApplyDiscount(amount, discount);
        return true;
    }

    public static bool TryGross(long net, long vat, out long gross)
    {
        gross = 0;
        // First check that vat is non-negative, then compute MaxInt64 - vat.
        if (net < 0 || vat < 0 || net > long.MaxValue - vat)
        {
            return false;
        }

        gross = Amounts.Gross(net, vat);
        return true;
    }
}
