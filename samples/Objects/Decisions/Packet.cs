using Selvage;

namespace Objects.Decisions;

// 24 · Parity bit with exclusive or.
public readonly struct Packet(bool a, bool b, bool c, bool parity)
{
    public bool IsIntact => Odd(a, b, c) == parity;

    [Verify]
    public static bool Odd(bool a, bool b, bool c)
    {
        Spec.Ensures((bool r) => r == ((a != b) != c));

#if REFUTED
        // Broken variant: or instead of exclusive or.
        return a || b || c;
#else
        return a ^ b ^ c;
#endif
    }
}
