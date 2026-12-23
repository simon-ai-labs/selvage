using Selvage;

namespace Objects.Decisions;

// 27 · Lift that moves one floor at a time.
public sealed class Lift
{
    public int Floor { get; private set; }

    public void MoveTo(int target)
    {
        while (Floor != target)
            Floor = Step(Floor, target);
    }

    [Verify]
    public static int Step(int floor, int target)
    {
        Spec.Ensures((int r) => floor == target ? r == floor : (floor < target ? r == checked(floor + 1) : r == checked(floor - 1)));

#if REFUTED
        // Broken variant: the lift leaves the target floor again.
        return floor < target ? checked(floor + 1) : checked(floor - 1);
#else
        if (floor == target)
            return floor;
        return floor < target ? checked(floor + 1) : checked(floor - 1);
#endif
    }
}
