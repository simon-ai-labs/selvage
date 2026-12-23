using Selvage;

namespace Programs;

/// <summary>Records as parameters and results, <c>new</c> and calls of other methods.</summary>
public sealed record Money(long Cents)
{
    // 9 · Reading a record parameter that can be null.
    [Verify]
    public static bool Covers(Money? paid, Money price)
    {
        Spec.Requires(price is not null);
        Spec.Ensures((bool ok) => ok == (paid is not null && paid.Cents >= price.Cents));

#if REFUTED
        // Broken variant: the check for null is missing.
        return paid!.Cents >= price.Cents;
#else
        return paid is not null && paid.Cents >= price.Cents;
#endif
    }

    // 10 · A new object as the result; the old one stays as it is.
    [Verify]
    public Money Plus(Money other)
    {
        Spec.Requires(other != null && Cents >= 0L && Cents <= 1_000_000L && other.Cents >= 0L && other.Cents <= 1_000_000L);
        Spec.Ensures((Money sum) => sum != null && !ReferenceEquals(sum, this) && sum.Cents == checked(Cents + other.Cents));
        Spec.Ensures((Money sum) => Cents == Spec.Old(Cents));

#if REFUTED
        // Broken variant: the other amount is taken twice.
        return new Money(checked(other.Cents + other.Cents));
#else
        return new Money(checked(Cents + other.Cents));
#endif
    }

    private Money Twice() => Plus(this);

    // 11 · Calls are executed: new, two methods of the record and a getter.
    [Verify]
    public static long Fourfold(long cents)
    {
        Spec.Requires(cents >= 0L && cents <= 100_000L);
        Spec.Ensures((long r) => r == checked(checked(cents + cents) + checked(cents + cents)));

#if REFUTED
        // Broken variant: doubled only once.
        return new Money(cents).Twice().Cents;
#else
        return new Money(cents).Twice().Twice().Cents;
#endif
    }

    // 12 · with copies the record and changes one property of the copy.
    [Verify]
    public Money AtLeast(long minimum)
    {
        Spec.Ensures((Money r) => r != null && r.Cents >= minimum && r.Cents >= Cents);
        Spec.Ensures((Money r) => Cents == Spec.Old(Cents));

#if REFUTED
        // Broken variant: the minimum becomes a maximum.
        return Cents > minimum ? this with { Cents = minimum } : this;
#else
        return Cents < minimum ? this with { Cents = minimum } : this;
#endif
    }
}
