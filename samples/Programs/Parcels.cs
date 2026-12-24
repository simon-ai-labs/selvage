using Selvage;

namespace Programs;

public abstract class Parcel
{
    public long Weight { get; init; }
}

public sealed class Letter : Parcel;

public sealed class Crate : Parcel
{
    public long Deposit { get; init; }
}

/// <summary>Decisions by the class of an object.</summary>
public static class Parcels
{
    // 17 · Asking an object for its class; the variable of the pattern is the same object.
    [Verify]
    public static long Refund(Parcel? parcel)
    {
        Spec.Ensures((long refund) => refund >= 0L && refund <= 10_000L);

#if REFUTED
        // Broken variant: nobody checks that the deposit is not negative.
        if (parcel is Crate crate && crate.Deposit <= 10_000L)
#else
        if (parcel is Crate crate && crate.Deposit >= 0L && crate.Deposit <= 10_000L)
#endif
        {
            return crate.Deposit;
        }

        return 0L;
    }

    // 18 · A switch over the classes of an object, with null as a case of its own.
    [Verify]
    public static int Days(Parcel? parcel)
    {
        Spec.Ensures((int days) => days >= 1 && (parcel == null) == (days == 9));

        return parcel switch
        {
            null => 9,
#if REFUTED
            // Broken variant: a heavy crate gets the number that means "no parcel".
            Crate { Weight: > 30_000L } => 9,
#else
            Crate { Weight: > 30_000L } => 5,
#endif
            Crate => 3,
            Letter => 1,
            _ => 4,
        };
    }
}
