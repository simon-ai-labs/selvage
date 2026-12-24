using System;
using Selvage;

namespace Programs;

/// <summary>Adds up what a customer used. While it does so, <see cref="_busy"/> is set, and it is cleared however the method ends.</summary>
public sealed class Meter
{
    private bool _busy;
    private long _total;

    // 25 · A finally that puts the state in order.
    [Verify]
    public long Add(int units)
    {
        Spec.Throws<ArgumentOutOfRangeException>(units < 0);
        Spec.Requires(_total >= 0 && _total <= 1_000_000_000_000);
        Spec.Ensures((long total) => total == Spec.Old(_total) + units && _total == total);
        Spec.Ensures((long total) => !_busy);

        _busy = true;
        try
        {
            if (units < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(units));
            }

            _total = checked(_total + units);
        }
        finally
        {
#if REFUTED
            // Broken variant: the state is only put in order as long as nothing was used.
            _busy = _total != 0;
#else
            _busy = false;
#endif
        }

        return _total;
    }
}
