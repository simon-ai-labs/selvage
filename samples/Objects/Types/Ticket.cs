using Selvage;

namespace Objects.Types;

// 6 · Abstract base class with overrides.
public abstract class Ticket(int age)
{
    protected int Age { get; } = age;

    public abstract int Price { get; }

    [Verify]
    public static int ByAge(int age, int child, int adult, int senior)
    {
        Spec.Requires(age >= 0);
        Spec.Ensures((int r) => age < 14 ? r == child : (age >= 65 ? r == senior : r == adult));

#if REFUTED
        // Broken variant: at 14 the child price still applies.
        if (age <= 14)
            return child;
        return age >= 65 ? senior : adult;
#else
        if (age < 14)
            return child;
        return age >= 65 ? senior : adult;
#endif
    }
}
