using Sizzle.Contracts;

namespace Invoice;

/// <summary>
/// Reiner Rechnungskern ueber ganzzahlige Centbetraege (LS-06, LS-30).
/// Keine externen Aufrufe, keine Schleifen, keine veraenderlichen Referenzen.
/// Jede Methode traegt ihre Regel direkt als Attribut: [Requires] und [Ensures] sind der Vertrag,
/// [Example] sind Fachfaelle, die der Pruefer an der gebauten DLL ausfuehrt. Der Lean-Beweis liegt
/// nach Konvention unter proofs/Invoice/&lt;Methode&gt;.lean als Satz Invoice.&lt;Methode&gt;.obligation.
/// </summary>
public static class Amounts
{
    /// <summary>I01: Restbetrag max(0, total - paid) fuer total, paid &gt;= 0.</summary>
    [Rule("I01", Title = "Restbetrag: fuer t, p >= 0 gilt r = max(0, t - p)", Owner = "Fachbereich Rechnung")]
    [Requires("total >= 0L && paid >= 0L")]
    [Ensures("result >= 0L && (total >= paid ? result == checked(total - paid) : result == 0L)")]
    [Example(100L, 30L, Returns = 70L, Note = "Teilzahlung")]
    [Example(30L, 100L, Returns = 0L, Note = "Ueberzahlung ergibt keinen negativen Restbetrag")]
    [Example(0L, 0L, Returns = 0L)]
    public static long Outstanding(long total, long paid)
#if MUTANT_I01
        // Fehlervariante: Begrenzung auf null entfernt. (100, 120) liefert -20 statt 0.
        => checked(total - paid);
#else
        => total > paid ? checked(total - paid) : 0L;
#endif

    /// <summary>I02: Betrag abzueglich Nachlass fuer 0 &lt;= discount &lt;= amount.</summary>
    [Rule("I02", Title = "Nachlass: fuer 0 <= d <= b gilt r = b - d", Owner = "Fachbereich Rechnung")]
    [Requires("0L <= discount && discount <= amount")]
    [Ensures("result == checked(amount - discount)")]
    [Example(100L, 30L, Returns = 70L)]
    [Example(100L, 100L, Returns = 0L, Note = "voller Nachlass")]
    public static long ApplyDiscount(long amount, long discount)
#if MUTANT_I02
        // Fehlervariante: Nachlass wird addiert. (100, 20) liefert 120 statt 80.
        => checked(amount + discount);
#else
        => checked(amount - discount);
#endif

    /// <summary>I03: Bruttosumme net + vat fuer net, vat &gt;= 0 und net &lt;= MaxInt64 - vat.</summary>
    [Rule("I03", Title = "Bruttosumme: fuer n, v >= 0 und n <= MaxInt64 - v gilt r = n + v", Owner = "Fachbereich Rechnung")]
    [Requires("net >= 0L && vat >= 0L && net <= long.MaxValue - vat")]
    [Ensures("result == checked(net + vat)")]
    [Example(100L, 19L, Returns = 119L)]
    [Example(9223372036854775806L, 1L, Returns = 9223372036854775807L, Note = "groesste darstellbare Summe")]
    public static long Gross(long net, long vat)
#if MUTANT_I03
        // Fehlervariante: zweite Komponente fehlt. (100, 19) liefert 100 statt 119.
        => net;
#else
        => checked(net + vat);
#endif
}
