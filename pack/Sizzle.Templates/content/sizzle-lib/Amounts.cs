using Sizzle;

namespace SizzleLib;

public static class Amounts
{
    // [Verify] markiert die Methode. Spec.Requires und Spec.Ensures sind die Regel.
    // dotnet build -c Release beweist sie fuer alle zulaessigen Eingaben gegen die gebaute DLL.
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L);
        Spec.Ensures((long result) => total >= paid ? result == checked(total - paid) : result == 0L);

        return total > paid ? checked(total - paid) : 0L;
    }
}
