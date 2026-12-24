using Selvage;

namespace Programs;

/// <summary>How many files may be uploaded at once. The limits are fields, not constants, so that another assembly need not be compiled again.</summary>
public static class Quota
{
    public static readonly int Guest = 3;
    public static readonly int Member = 50;

    // 23 · A static readonly field with a constant.
    [Verify]
    public static int Allowed(int wanted, bool member)
    {
        Spec.Requires(wanted >= 0);
        Spec.Ensures((int allowed) => allowed <= wanted && allowed <= (member ? 50 : 3));
        Spec.Ensures((int allowed) => allowed == wanted || allowed == (member ? 50 : 3));

        var most = member ? Member : Guest;
#if REFUTED
        // Broken variant: the limits are mixed up.
        most = member ? Guest : Member;
#endif
        return wanted < most ? wanted : most;
    }
}
