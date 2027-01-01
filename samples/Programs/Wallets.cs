using System;
using Selvage;

namespace Programs;

/// <summary>A wallet whose content is never negative. That is said once, at the class, and no method repeats it.</summary>
public sealed class Wallet
{
    private long _cents;
    private int _payments;

    private void Holds()
    {
        Spec.Always(_cents >= 0L);
        Spec.Always(_payments >= 0);
    }

    // 70 · A constructor: it starts from an object whose fields are all zero.
    [Verify]
    public Wallet(long cents)
    {
        Spec.Throws<ArgumentOutOfRangeException>(cents < 0L);
        Spec.Ensures(() => _cents == cents);

#if REFUTED
        // Broken variant: a small debt is let through.
        if (cents < -100L)
#else
        if (cents < 0L)
#endif
        {
            throw new ArgumentOutOfRangeException(nameof(cents));
        }

        _cents = cents;
    }

    // 71 · Pays, or refuses and leaves the wallet as it is.
    [Verify]
    public bool Pay(long price)
    {
        Spec.Ensures((bool paid) => paid == (price >= 0L && price <= Spec.Old(_cents)));

        if (price < 0L || price > _cents)
        {
            return false;
        }

        _cents -= price;
#if REFUTED
        // Broken variant: the counter runs over and becomes negative.
        _payments++;
#else
        _payments = _payments == int.MaxValue ? 0 : _payments + 1;
#endif
        return true;
    }

    // 72 · What can be spent under a limit. Without the rule of the class it could be negative.
    [Verify]
    public long Available(long limit)
    {
        Spec.Requires(limit >= 0L);
        Spec.Ensures((long cents) => cents >= 0L && cents <= limit);

#if REFUTED
        // Broken variant: a fee is taken off, also from an empty wallet.
        return Math.Min(limit, _cents - 1L);
#else
        return Math.Min(limit, _cents);
#endif
    }
}
