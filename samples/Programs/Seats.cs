using System;
using Selvage;

namespace Programs;

/// <summary>The seats of a hall. While someone looks for one, the hall is held, and it is released however the search ends.</summary>
public sealed class Hall
{
    private readonly object _gate = new();
    private bool _held;
    private int _free;

    /// <summary>Holds the hall until it is disposed.</summary>
    private sealed class Hold : IDisposable
    {
        private readonly Hall _hall;

        public Hold(Hall hall)
        {
            _hall = hall;
            hall._held = true;
        }

        public void Dispose()
        {
#if REFUTED
            // Broken variant: a hall without free seats stays held.
            _hall._held = _hall._free == 0;
#else
            _hall._held = false;
#endif
        }
    }

    // 29 · A using: Dispose runs however the block is left, here by a return from its middle.
    [Verify]
    public bool Book(int seats)
    {
        Spec.Requires(seats > 0 && _free >= 0);
        Spec.Ensures((bool booked) => booked == (Spec.Old(_free) >= seats));
        Spec.Ensures((bool booked) => _free == (booked ? Spec.Old(_free) - seats : Spec.Old(_free)));
        Spec.Ensures((bool booked) => !_held);

        using var hold = new Hold(this);
        if (_free < seats)
        {
            return false;
        }

        _free -= seats;
        return true;
    }

    // 30 · A lock around a change of the state.
    [Verify]
    public int Release(int seats)
    {
        Spec.Requires(_gate != null);
        Spec.Requires(seats > 0 && _free >= 0 && _free <= 1_000_000 && seats <= 1_000_000);
        Spec.Ensures((int free) => free == Spec.Old(_free) + seats && _free == free);

        lock (_gate)
        {
#if REFUTED
            // Broken variant: the seats of an empty hall are counted from one.
            _free = _free == 0 ? seats + 1 : _free + seats;
#else
            _free += seats;
#endif
            return _free;
        }
    }
}
