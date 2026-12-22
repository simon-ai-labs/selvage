using Selvage;

namespace Objects.Types;

// 2 · Record with an operator.
public sealed record Money(long Cents)
{
    public static Money operator +(Money a, Money b) => new(Add(a.Cents, b.Cents));

    [Verify]
    public static long Add(long a, long b)
    {
        Spec.Requires(a >= 0L && a <= 1_000_000_000L && b >= 0L && b <= 1_000_000_000L);
        Spec.Ensures((long r) => r == checked(a + b) && r >= a && r >= b);

#if REFUTED
        // Broken variant: the operator subtracts.
        return checked(a - b);
#else
        return checked(a + b);
#endif
    }
}
