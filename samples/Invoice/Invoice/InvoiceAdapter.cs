namespace Invoice;

/// <summary>
/// Beispieladapter vor dem Rechnungskern. Er setzt die Vorbedingungen der Vertraege
/// durch, damit ungueltige Eingaben die Kernmethoden nicht erreichen (LS-06, Abschnitt 19).
/// Die Pruefungen selbst duerfen nicht ueberlaufen.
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
        // Zuerst die Nichtnegativitaet von vat pruefen, dann MaxInt64 - vat bilden.
        if (net < 0 || vat < 0 || net > long.MaxValue - vat)
        {
            return false;
        }

        gross = Amounts.Gross(net, vat);
        return true;
    }
}
