using Selvage;

namespace Programs;

/// <summary>Names that are put together from parts. A part that is null counts as the empty text, as in every <c>+</c> of C#.</summary>
public sealed class Names
{
    public string? Room { get; private set; }

    // 34 · A qualified name: the separator stands only where there is something in front of it.
    [Verify]
    public static string Qualified(string? space, string name)
    {
        Spec.Requires(name != null);
        Spec.Ensures((string r) => r == (space == null ? name : space + "." + name));

#if REFUTED
        // Broken variant: the separator is forgotten.
        return space is null ? name : space + name;
#else
        return space is null ? name : space + "." + name;
#endif
    }

    // 35 · Two holes in an interpolated string.
    [Verify]
    public static string Entry(string? key, string? value)
    {
        Spec.Ensures((string r) => r == key + ": " + value);

#if REFUTED
        // Broken variant: the parts are swapped.
        return $"{value}: {key}";
#else
        return $"{key}: {value}";
#endif
    }

    // 36 · Three parts, one of which can be null, and a field that keeps the text.
    [Verify]
    public void Move(string? building, string number)
    {
        Spec.Requires(number != null && number.Length < 100 && (building == null || building.Length < 100));
        Spec.Ensures(() => Room == building + "/" + number);
        Spec.Ensures(() => Room != null && Room.Length == (building == null ? 0 : building.Length) + 1 + number.Length);

#if REFUTED
        // Broken variant: null is taken for the text "null".
        Room = (building ?? "null") + "/" + number;
#else
        Room = building + "/" + number;
#endif
    }

    // 56 · Five parts: C# puts them into an array and joins that.
    [Verify]
    public static string Label(string? code, string? zone, string? name)
    {
        Spec.Ensures((string r) => r == code + "-" + zone + "-" + name);

#if REFUTED
        // Broken variant: zone and name are swapped.
        return code + "-" + name + "-" + zone;
#else
        return code + "-" + zone + "-" + name;
#endif
    }

    // 57 · Interpolation with five parts: C# builds that text piece by piece in a struct of .NET.
    [Verify]
    public static string Sign(string? street, string? number, string? town)
    {
        Spec.Ensures((string r) => r == street + " " + (number ?? "s/n") + ", " + town);

#if REFUTED
        // Broken variant: a missing number leaves a gap.
        return $"{street} {number}, {town}";
#else
        return $"{street} {number ?? "s/n"}, {town}";
#endif
    }
}
