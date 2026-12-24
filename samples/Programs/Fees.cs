using System;
using Selvage;

namespace Programs;

/// <summary>Fees in cents. More than fits is charged as the highest fee there is.</summary>
public static class Fees
{
    private static int Total(int units)
    {
        if (units < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(units));
        }

        return checked(units * 250);
    }

    // 31 · A catch: the exceptions of a called method become results.
    [Verify]
    public static int Capped(int units)
    {
        Spec.Ensures((int fee) => fee == (units < 0 ? 0 : units * 250L > int.MaxValue ? int.MaxValue : units * 250L));

        try
        {
            return Total(units);
        }
        catch (OverflowException)
        {
#if REFUTED
            // Broken variant: the cap is one short.
            return int.MaxValue - 1;
#else
            return int.MaxValue;
#endif
        }
        catch (ArgumentException)
        {
            return 0;
        }
    }
}
