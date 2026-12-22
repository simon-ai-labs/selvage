using Selvage;

namespace Objects.Collections;

// 20 · Linked, immutable objects with recursion in the shell.
public sealed record Node(int Value, Node? Next)
{
    public int Depth => Next is null ? 1 : Deeper(Next.Depth);

    /// <summary>Counts one level and stops at 1000.</summary>
    [Verify]
    public static int Deeper(int depth)
    {
        Spec.Requires(depth >= 1);
        Spec.Ensures((int r) => r >= 1 && r <= 1000);
        Spec.Ensures((int r) => depth >= 1000 || r == checked(depth + 1));

#if REFUTED
        // Broken variant: the count does not stop at 1000.
        return checked(depth + 1);
#else
        return depth >= 1000 ? 1000 : checked(depth + 1);
#endif
    }
}
