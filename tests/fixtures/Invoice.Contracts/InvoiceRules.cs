using Sizzle.Contracts;

namespace Invoice.Contracts;

/// <summary>
/// Die drei Pflichtregeln des Rechnungspiloten (Abschnitt 19 des Umsetzungsplans).
/// Jede Nachbedingung legt den exakten Wert fest: eine blosse Forderung nach einem nicht
/// negativen Ergebnis liesse eine Implementierung zu, die immer null zurueckgibt.
/// </summary>
public static class InvoiceRules
{
    /// <summary>I01: Fuer t, p &gt;= 0 gilt r = max(0, t - p).</summary>
    public static readonly IRule I01 = Verify.For<long, long, long>(Amounts.Outstanding)
        .Rule("I01")
        .Requires((total, paid) => total >= 0L && paid >= 0L)
        .Ensures((total, paid, result) =>
            result >= 0L &&
            (total >= paid
                ? result == checked(total - paid)
                : result == 0L));

    /// <summary>I02: Fuer 0 &lt;= d &lt;= b gilt r = b - d.</summary>
    public static readonly IRule I02 = Verify.For<long, long, long>(Amounts.ApplyDiscount)
        .Rule("I02")
        .Requires((amount, discount) => 0L <= discount && discount <= amount)
        .Ensures((amount, discount, result) => result == checked(amount - discount));

    /// <summary>
    /// I03: Fuer n, v &gt;= 0 und n &lt;= MaxInt64 - v gilt r = n + v.
    /// Die Vorbedingung prueft zuerst v &gt;= 0; danach kann MaxInt64 - v nicht ueberlaufen.
    /// </summary>
    public static readonly IRule I03 = Verify.For<long, long, long>(Amounts.Gross)
        .Rule("I03")
        .Requires((net, vat) => net >= 0L && vat >= 0L && net <= long.MaxValue - vat)
        .Ensures((net, vat, result) => result == checked(net + vat));

    public static IReadOnlyList<IRule> All { get; } = [I01, I02, I03];
}
