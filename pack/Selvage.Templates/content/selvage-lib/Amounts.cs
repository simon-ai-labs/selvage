using Selvage;

namespace SelvageLib;

public static class Amounts
{
    // [Verify] marks the method. Spec.Requires and Spec.Ensures are the rule.
    // dotnet build -c Release proves it for all admissible inputs against the built DLL.
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L);
        Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

        return total > paid ? checked(total - paid) : 0L;
    }
}
