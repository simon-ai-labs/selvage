using System;
using Selvage;

namespace Programs;

/// <summary>Unsigned and narrow integers, bits and division.</summary>
public static class Numbers
{
    // 60 · Bits of a byte.
    [Verify]
    public static byte LowNibble(byte value)
    {
        Spec.Ensures((byte r) => r <= 15 && r == value % 16);

#if REFUTED
        // Broken variant: one bit too many.
        return (byte)(value & 0x1F);
#else
        return (byte)(value & 0x0F);
#endif
    }

    // 61 · A 64-bit number from two halves.
    [Verify]
    public static ulong Combine(uint high, uint low)
    {
        Spec.Ensures((ulong r) => r == (ulong)high * 4294967296UL + low);

#if REFUTED
        // Broken variant: the halves are swapped.
        return ((ulong)low << 32) | high;
#else
        return ((ulong)high << 32) | low;
#endif
    }

    // 62 · A division that rounds up.
    [Verify]
    public static int Pages(int items, int size)
    {
        Spec.Requires(items >= 0 && items <= 1_000_000 && size >= 1 && size <= 1_000);
        Spec.Ensures((int r) => r * size >= items && (r - 1) * size < items);

#if REFUTED
        // Broken variant: the last page is missing.
        return items / size;
#else
        return (items + size - 1) / size;
#endif
    }

    // 63 · Overflow of a narrow type: the largest number has no successor.
    [Verify]
    public static ushort Next(ushort number)
    {
        Spec.Throws<OverflowException>(number == 65535);
        Spec.Ensures((ushort r) => r == number + 1);

#if REFUTED
        // Broken variant: starts again at zero.
        return unchecked((ushort)(number + 1));
#else
        return checked((ushort)(number + 1));
#endif
    }

    // 64 · The distance between two signed bytes does not fit into one, but into a byte.
    [Verify]
    public static byte Distance(sbyte a, sbyte b)
    {
        Spec.Ensures((byte r) => r == (a >= b ? a - b : b - a));

#if REFUTED
        // Broken variant: the order of the two is ignored.
        return unchecked((byte)(a - b));
#else
        return (byte)(a >= b ? a - b : b - a);
#endif
    }
}
