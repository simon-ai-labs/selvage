using System;
using System.Numerics;
using Selvage;

namespace Programs;

/// <summary>A ledger in cents over all years. A sum of many amounts does not fit into a <c>long</c>, so it is kept as a <c>BigInteger</c>.</summary>
public sealed class Ledger
{
    private BigInteger _balance;

    public BigInteger Balance => _balance;

    // 41 · A range check on numbers without a width.
    [Verify]
    public static bool Fits(BigInteger amount, BigInteger lowest, BigInteger highest)
    {
        Spec.Ensures((bool fits) => fits == (amount >= lowest && amount <= highest));

#if REFUTED
        // Broken variant: the highest amount itself is refused.
        return amount >= lowest && amount < highest;
#else
        return amount >= lowest && amount <= highest;
#endif
    }

    // 42 · Two long multiplied without an overflow, and a constant with a sign.
    [Verify]
    public static BigInteger Settled(long price, long count, bool refund)
    {
        Spec.Ensures((BigInteger total) => total == (refund ? -((BigInteger)price * count) : (BigInteger)price * count));

        var total = BigInteger.One * price * count;
#if REFUTED
        // Broken variant: the product is computed with 64 bits first.
        total = unchecked(price * count);
#endif
        return refund ? BigInteger.Zero - total : total;
    }

    // 43 · Back to int: what does not fit ends in OverflowException.
    [Verify]
    public static int Cents(BigInteger amount)
    {
        Spec.Throws<OverflowException>(amount < int.MinValue || amount > int.MaxValue);
        Spec.Ensures((int cents) => cents == amount);

#if REFUTED
        // Broken variant: a large amount is cut off instead.
        if (amount > int.MaxValue)
        {
            return int.MaxValue;
        }

#endif
        return (int)amount;
    }

    // 44 · A field of a class; the property reads it.
    [Verify]
    public bool Book(long cents)
    {
        Spec.Ensures((bool open) => _balance == Spec.Old(_balance) + cents);
        Spec.Ensures((bool open) => open == !Balance.IsZero);

        _balance += cents;
#if REFUTED
        // Broken variant: a balance of one cent counts as settled as well.
        return !_balance.IsZero && !_balance.IsOne;
#else
        return !_balance.IsZero;
#endif
    }
}
