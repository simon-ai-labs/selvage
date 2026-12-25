using System;
using Selvage;

namespace Programs;

/// <summary>A trip between two places. Two trips are equal if they name the same places.</summary>
public sealed class Trip : IEquatable<Trip>
{
    public string From { get; private set; } = "";
    public string To { get; private set; } = "";
    public int Stops { get; private set; }

    // 52 · An Equals that compares two strings of two objects.
    [Verify]
    public bool Equals(Trip? other)
    {
        Spec.Ensures((bool equal) => equal == (other != null && From == other.From && To == other.To));

#if REFUTED
        // Broken variant: the second place is forgotten.
        return other != null && From == other.From;
#else
        return other != null && From == other.From && To == other.To;
#endif
    }

    // 53 · The same with a number between them; the rule names the fields in another order.
    [Verify]
    public bool SameRide(Trip? other)
    {
        Spec.Ensures((bool same) => same == (other != null && To == other.To && Stops == other.Stops && From == other.From));

#if REFUTED
        // Broken variant: a ride with more stops counts as the same.
        return other is not null && From == other.From && Stops <= other.Stops && To == other.To;
#else
        return other is not null && From == other.From && Stops == other.Stops && To == other.To;
#endif
    }

    public override bool Equals(object? obj) => Equals(obj as Trip);

    public override int GetHashCode() => HashCode.Combine(From, To);
}
