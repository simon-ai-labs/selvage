using Selvage.Contracts;

namespace Invoice.Contracts;

/// <summary>
/// The three required rules of the invoice pilot (section 19 of the implementation plan).
/// Every postcondition fixes the exact value: merely demanding a non-negative
/// result would admit an implementation that always returns zero.
/// </summary>
public static class InvoiceRules
{
    /// <summary>I01: for t, p &gt;= 0, r = max(0, t - p) holds.</summary>
    public static readonly IRule I01 = Verify.For<long, long, long>(Amounts.Outstanding)
        .Rule("I01")
        .Requires((total, paid) => total >= 0L && paid >= 0L)
        .Ensures((total, paid, result) =>
            result >= 0L &&
            (total >= paid
                ? result == checked(total - paid)
                : result == 0L));

    /// <summary>I02: for 0 &lt;= d &lt;= b, r = b - d holds.</summary>
    public static readonly IRule I02 = Verify.For<long, long, long>(Amounts.ApplyDiscount)
        .Rule("I02")
        .Requires((amount, discount) => 0L <= discount && discount <= amount)
        .Ensures((amount, discount, result) => result == checked(amount - discount));

    /// <summary>
    /// I03: for n, v &gt;= 0 and n &lt;= MaxInt64 - v, r = n + v holds.
    /// The precondition checks v &gt;= 0 first; after that MaxInt64 - v cannot overflow.
    /// </summary>
    public static readonly IRule I03 = Verify.For<long, long, long>(Amounts.Gross)
        .Rule("I03")
        .Requires((net, vat) => net >= 0L && vat >= 0L && net <= long.MaxValue - vat)
        .Ensures((net, vat, result) => result == checked(net + vat));

    public static IReadOnlyList<IRule> All { get; } = [I01, I02, I03];
}
