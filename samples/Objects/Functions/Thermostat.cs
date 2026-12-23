using System;
using Selvage;

namespace Objects.Functions;

// 12 · Event with subscribers.
public sealed class Thermostat(int limit)
{
    private int _last = int.MinValue;

    public event Action<int>? TooHot;

    public void Measure(int degrees)
    {
        if (Crosses(_last, degrees, limit))
            TooHot?.Invoke(degrees);
        _last = degrees;
    }

    [Verify]
    public static bool Crosses(int before, int now, int limit)
    {
        Spec.Ensures((bool r) => r == (before <= limit && now > limit));

#if REFUTED
        // Broken variant: fires at every measurement above the limit, not only when it is crossed.
        return now > limit;
#else
        return before <= limit && now > limit;
#endif
    }
}
