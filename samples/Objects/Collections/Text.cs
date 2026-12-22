using System;
using Selvage;

namespace Objects.Collections;

// 21 · Spans: a safe start position for a slice.
public static class Text
{
    public static ReadOnlySpan<char> Skip(ReadOnlySpan<char> text, int count) => text[Start(count, text.Length)..];

    [Verify]
    public static int Start(int count, int length)
    {
        Spec.Requires(length >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= length);
        Spec.Ensures((int r) => count < 0 || count > length || r == count);

#if REFUTED
        // Broken variant: a negative start position passes.
        return count > length ? length : count;
#else
        if (count < 0)
            return 0;
        return count > length ? length : count;
#endif
    }
}
