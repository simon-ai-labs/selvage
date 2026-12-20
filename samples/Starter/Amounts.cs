using Sizzle;

namespace Starter;

/// <summary>
/// Beispiel fuer Sizzle: die Regel steht in der Methode, der Build beweist sie.
/// Es gibt in diesem Projekt keine Beweisdatei; Sizzle erzeugt und prueft die Beweise selbst.
/// </summary>
public static class Amounts
{
    /// <summary>Offener Betrag in Cent. Ueberzahlungen ergeben 0.</summary>
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L &&
            (total >= paid ? result == checked(total - paid)
                           : result == 0L));

        return total > paid ? checked(total - paid) : 0L;
    }

    /// <summary>Betrag nach Abzug eines Nachlasses, der den Betrag nicht uebersteigt.</summary>
    [Verify]
    public static long ApplyDiscount(long amount, long discount)
    {
        Spec.Requires(0L <= discount && discount <= amount);
        Spec.Ensures((long result) => result == checked(amount - discount));

        return checked(amount - discount);
    }

    /// <summary>Der groessere von zwei Betraegen.</summary>
    [Verify]
    public static long Larger(long a, long b)
    {
        Spec.Ensures((long result) => result >= a && result >= b && (result == a || result == b));

        if (a >= b)
        {
            return a;
        }

        return b;
    }

    /// <summary>Summe zweier begrenzter Betraege.</summary>
    [Verify]
    public static long Sum(long a, long b)
    {
        Spec.Requires(0L <= a && a <= 1000000L);
        Spec.Requires(0L <= b && b <= 1000000L);
        Spec.Ensures((long result) => result == checked(a + b));

        return checked(a + b);
    }
}
