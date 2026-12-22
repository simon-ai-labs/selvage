namespace Selvage.Frontend.Tests;

/// <summary>Like a user project: compiled without the symbol SELVAGE_SPEC_CALLS.</summary>
internal static class Unmarked
{
    public static int Evaluated { get; private set; }

    public static bool Observed()
    {
        Evaluated++;
        return false;
    }

    [Verify]
    public static long Plain(long a)
    {
        Spec.Requires(Observed());
        Spec.Ensures((long r) => r < 0L);
        return a;
    }
}
