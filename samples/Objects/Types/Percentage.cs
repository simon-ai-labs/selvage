using Selvage;

namespace Objects.Types;

// 3 · Readonly record struct that normalises its value.
public readonly record struct Percentage
{
    public int Value { get; }

    public Percentage(int value) => Value = Normalise(value);

    [Verify]
    public static int Normalise(int value)
    {
        Spec.Ensures((int r) => r >= 0 && r <= 100);
        Spec.Ensures((int r) => value < 0 || value > 100 || r == value);

#if REFUTED
        // Broken variant: negative values pass.
        return value > 100 ? 100 : value;
#else
        if (value < 0)
            return 0;
        return value > 100 ? 100 : value;
#endif
    }
}
