using Sizzle;

namespace Invoice;

/// <summary>
/// Reiner Rechnungskern ueber ganzzahlige Centbetraege. Keine externen Aufrufe, keine Schleifen,
/// keine veraenderlichen Referenzen. Jede Methode traegt ihre Regel selbst: [Verify] markiert sie,
/// Spec.Requires und Spec.Ensures sind der Vertrag. Den Beweis erzeugt Sizzle beim Build.
/// Die Fehlervarianten (MUTANT_I01 bis I03) dienen der Abnahme: jede muss widerlegt werden.
/// </summary>
public static class Amounts
{
    /// <summary>I01: Restbetrag max(0, total - paid) fuer total, paid &gt;= 0.</summary>
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L);
        Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

#if MUTANT_I01
        // Fehlervariante: Begrenzung auf null entfernt. (0, 1) liefert -1 statt 0.
        return checked(total - paid);
#else
        return total > paid ? checked(total - paid) : 0L;
#endif
    }

    /// <summary>I02: Betrag abzueglich Nachlass fuer 0 &lt;= discount &lt;= amount.</summary>
    [Verify]
    public static long ApplyDiscount(long amount, long discount)
    {
        Spec.Requires(0L <= discount && discount <= amount);
        Spec.Ensures((long result) => result == checked(amount - discount));

#if MUTANT_I02
        // Fehlervariante: Nachlass wird addiert. (100, 20) liefert 120 statt 80.
        return checked(amount + discount);
#else
        return checked(amount - discount);
#endif
    }

    /// <summary>I03: Bruttosumme net + vat fuer net, vat &gt;= 0 und net &lt;= MaxInt64 - vat.</summary>
    [Verify]
    public static long Gross(long net, long vat)
    {
        Spec.Requires(net >= 0L && vat >= 0L && net <= long.MaxValue - vat);
        Spec.Ensures((long result) => result == checked(net + vat));

#if MUTANT_I03
        // Fehlervariante: zweite Komponente fehlt. (100, 19) liefert 100 statt 119.
        return net;
#else
        return checked(net + vat);
#endif
    }
}
