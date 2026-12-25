using System;
using System.IO;
using Selvage;

namespace Programs;

/// <summary>Bookings that fail now and then. Some failures become a result, the others stay with the caller.</summary>
public static class Retries
{
    private static int Booked(int seats, int free)
    {
        if (seats <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seats));
        }

        if (seats > free)
        {
            throw new InvalidOperationException("The hall is full.");
        }

        return checked(seats * 250);
    }

    // 39 · An exception filter that asks for the type: two exceptions share a handler.
    [Verify]
    public static int Price(int seats, int free)
    {
        Spec.Throws<InvalidOperationException>(seats > 0 && seats > free);
        Spec.Ensures((int cents) => cents == (seats <= 0 || seats * 250L > int.MaxValue ? -1 : seats * 250L));

        try
        {
            return Booked(seats, free);
        }
#if REFUTED
        // Broken variant: the overflow is forgotten.
        catch (Exception e) when (e is IOException or ArgumentException)
#else
        catch (Exception e) when (e is IOException or ArgumentException or OverflowException)
#endif
        {
            return -1;
        }
    }

    // 40 · An exception filter that asks for a value: after the last attempt the caller gets the exception. The finally runs either way.
    [Verify]
    public static int Attempt(int seats, int free, int attempt)
    {
        Spec.Requires(seats > 0 && seats <= 1000 && attempt >= 0);
        Spec.Throws<InvalidOperationException>(seats > free && attempt >= 3);
        Spec.Ensures((int result) => result == (seats > free ? -attempt - 1L : seats * 250L + 1L));

        var used = 0;
        try
        {
            try
            {
                return Booked(seats, free) + 1;
            }
            finally
            {
                used = attempt;
            }
        }
#if REFUTED
        // Broken variant: one attempt too many.
        catch (InvalidOperationException) when (attempt <= 3)
#else
        catch (InvalidOperationException) when (attempt < 3)
#endif
        {
            return -used - 1;
        }
    }
}
