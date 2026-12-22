using System;
using Selvage;

namespace Objects.Types;

// 4 · Constructor that rejects invalid objects with an exception.
public sealed class Month
{
    public int Number { get; }

    public Month(int number)
        => Number = IsValid(number) ? number : throw new ArgumentOutOfRangeException(nameof(number));

    [Verify]
    public static bool IsValid(int number)
    {
        Spec.Ensures((bool ok) => ok == (number >= 1 && number <= 12));

#if REFUTED
        // Broken variant: month 0 is accepted.
        return number >= 0 && number <= 12;
#else
        return number >= 1 && number <= 12;
#endif
    }
}
