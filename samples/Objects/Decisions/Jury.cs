using System;
using Selvage;

namespace Objects.Decisions;

// 23 · Majority of three votes.
public sealed class Jury(Func<string, bool> first, Func<string, bool> second, Func<string, bool> third)
{
    public bool Accepts(string entry) => Majority(first(entry), second(entry), third(entry));

    [Verify]
    public static bool Majority(bool a, bool b, bool c)
    {
        Spec.Ensures((bool r) => r == ((a && b) || (a && c) || (b && c)));

#if REFUTED
        // Broken variant: the third vote alone is enough.
        return (a && b) || c;
#else
        return a ? b || c : b && c;
#endif
    }
}
