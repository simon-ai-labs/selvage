using System;
using Selvage;

namespace Guards;

/// <summary>Methods that refuse an input: the rule names the input and the exception.</summary>
public sealed class Till
{
    private long _cash;

    public Till(long cash) => _cash = cash;

    public long Cash => _cash;

    // 1 · Two different refusals, and what happens to the field otherwise.
    [Verify]
    public void PayOut(long amount)
    {
        Spec.Throws<ArgumentOutOfRangeException>(amount <= 0L);
        Spec.Throws<InvalidOperationException>(amount > 0L && amount > _cash);
        Spec.Ensures(() => _cash == Spec.Old(_cash) - amount);

        if (amount <= 0L)
            throw new ArgumentOutOfRangeException(nameof(amount));
#if !REFUTED
        // The broken variant lacks this guard and pays out more than there is.
        if (amount > _cash)
            throw new InvalidOperationException("Not enough cash.");
#endif
        _cash -= amount;
    }

    // 2 · An exception the runtime raises itself is part of the result as well.
    [Verify]
    public static int Share(int total, int guests)
    {
        Spec.Requires(total >= 0);
        Spec.Throws<DivideByZeroException>(guests == 0);
        Spec.Ensures((int r) => r == total / guests);

#if REFUTED
        // Broken variant: nobody at the table is not refused.
        return guests == 0 ? 0 : total / guests;
#else
        return total / guests;
#endif
    }
}
