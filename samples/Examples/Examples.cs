using Sizzle;

namespace Examples;

/// <summary>
/// Zehn kleine Methoden, die Sizzle beim Build selbst beweist. Jede zeigt eine andere Form:
/// Verzweigungen, Konstanten, zusammengesetzte Bedingungen, int, bool und gemischte Parameter.
/// </summary>
public static class Limits
{
    // 1 · Verschachtelte Verzweigung ueber drei Parameter.
    [Verify]
    public static long Clamp(long value, long min, long max)
    {
        Spec.Requires(min <= max);
        Spec.Ensures((long r) => r >= min && r <= max);
        Spec.Ensures((long r) => (value < min || value > max) || r == value);

        if (value < min)
            return min;
        if (value > max)
            return max;
        return value;
    }

    // 2 · Gepruefte Subtraktion in beiden Zweigen.
    [Verify]
    public static long Distance(long a, long b)
    {
        Spec.Requires(a >= 0L && b >= 0L);
        Spec.Ensures((long r) => r >= 0L);
        Spec.Ensures((long r) => a >= b ? r == checked(a - b) : r == checked(b - a));

        return a >= b ? checked(a - b) : checked(b - a);
    }

    // 3 · Kleinster von drei Werten.
    [Verify]
    public static long Min3(long a, long b, long c)
    {
        Spec.Ensures((long r) => r <= a && r <= b && r <= c);
        Spec.Ensures((long r) => r == a || r == b || r == c);

        if (a <= b)
            return a <= c ? a : c;
        return b <= c ? b : c;
    }
}

public static class Fees
{
    private const long Flat = 250L, Cap = 1_000_000L;

    // 4 · Konstante als Operand, mit Obergrenze in der Vorbedingung.
    [Verify]
    public static long AddFee(long amount)
    {
        Spec.Requires(amount >= 0L && amount <= Cap);
        Spec.Ensures((long r) => r == checked(amount + 250L));
        Spec.Ensures((long r) => r > amount);

        return checked(amount + Flat);
    }

    // 5 · Multiplikation mit einer Konstanten.
    [Verify]
    public static long Twice(long amount)
    {
        Spec.Requires(amount >= 0L && amount <= Cap);
        Spec.Ensures((long r) => r == checked(amount + amount));

        return checked(amount * 2L);
    }

    // 6 · Zusammengesetzte Bedingung mit && und Konstanten.
    [Verify]
    public static long Capped(long amount)
    {
        Spec.Ensures((long r) => r >= 0L && r <= 1_000_000L);
        Spec.Ensures((long r) => (amount < 0L || amount > 1_000_000L) || r == amount);

        if (amount >= 0L && amount <= Cap)
            return amount;
        return amount < 0L ? 0L : Cap;
    }
}

public static class Checks
{
    // 7 · long-Parameter, bool-Rueckgabe.
    [Verify]
    public static bool InRange(long value, long low, long high)
    {
        Spec.Ensures((bool inside) => inside == (value >= low && value <= high));

        return value >= low && value <= high;
    }

    // 8 · int-Rueckgabe aus einem long-Vergleich.
    [Verify]
    public static int Sign(long value)
    {
        Spec.Ensures((int s) => value > 0L ? s == 1 : (value < 0L ? s == -1 : s == 0));

        if (value > 0L)
            return 1;
        return value < 0L ? -1 : 0;
    }

    // 9 · Gemischte Parameter: bool waehlt zwischen zwei long-Werten.
    [Verify]
    public static long Pick(bool first, long a, long b)
    {
        Spec.Ensures((long r) => first ? r == a : r == b);

        return first ? a : b;
    }

    // 10 · int-Arithmetik mit Gleichheit und ||.
    [Verify]
    public static int Remaining(int capacity, int used)
    {
        Spec.Requires(capacity >= 0 && used >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= capacity);
        Spec.Ensures((int r) => (used >= capacity || capacity == 0) ? r == 0 : r == checked(capacity - used));

        if (capacity == 0 || used >= capacity)
            return 0;
        return checked(capacity - used);
    }
}
