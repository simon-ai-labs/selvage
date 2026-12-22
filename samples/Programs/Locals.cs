using Selvage;

namespace Programs;

/// <summary>Local variables, <c>switch</c> and patterns.</summary>
public static class Locals
{
    // 1 · Local variables that change.
    [Verify]
    public static long Total(long net, long shipping, bool express)
    {
        Spec.Requires(net >= 0L && net <= 1_000_000L && shipping >= 0L && shipping <= 10_000L);
        Spec.Ensures((long r) => r == checked(checked(net + shipping) + (express ? 990L : 0L)));

        var total = net;
        total += shipping;
#if REFUTED
        // Broken variant: the surcharge replaces the shipping costs instead of joining them.
        if (express)
            total = checked(net + 990L);
#else
        if (express)
            total = checked(total + 990L);
#endif
        return total;
    }

    // 2 · A switch statement with a jump table.
    [Verify]
    public static int DaysIn(int month, bool leapYear)
    {
        Spec.Requires(month >= 1 && month <= 12);
        Spec.Ensures((int days) => days >= 28 && days <= 31);
        Spec.Ensures((int days) => (days < 30) == (month == 2));
        Spec.Ensures((int days) => days != 29 || leapYear);

        switch (month)
        {
            case 2:
#if REFUTED
                // Broken variant: every February has 29 days.
                return 29;
#else
                return leapYear ? 29 : 28;
#endif
            case 4:
            case 6:
            case 9:
            case 11:
                return 30;
            default:
                return 31;
        }
    }

    // 3 · A switch expression over an enum.
    [Verify]
    public static Step Next(Step current, bool failed)
    {
        Spec.Ensures((Step next) => !failed || next == Step.Stopped);
        Spec.Ensures((Step next) => failed || current != Step.Paid || next == Step.Shipped);
        Spec.Ensures((Step next) => next != current || next == Step.Stopped);

        if (failed)
            return Step.Stopped;
        return current switch
        {
            Step.New => Step.Paid,
#if REFUTED
            // Broken variant: a paid order stays where it is.
            Step.Paid => Step.Paid,
#else
            Step.Paid => Step.Shipped,
#endif
            _ => Step.Stopped,
        };
    }

    // 4 · Relational patterns.
    [Verify]
    public static int Grade(int points)
    {
        Spec.Ensures((int grade) => grade >= 1 && grade <= 4);
        Spec.Ensures((int grade) => (grade == 1) == (points >= 90));
        Spec.Ensures((int grade) => (grade == 4) == (points < 50));

        return points switch
        {
#if REFUTED
            // Broken variant: 90 points are missing the best grade.
            > 90 => 1,
#else
            >= 90 => 1,
#endif
            >= 70 and < 90 => 2,
            < 50 => 4,
            _ => 3,
        };
    }
}

public enum Step { New, Paid, Shipped, Stopped }
