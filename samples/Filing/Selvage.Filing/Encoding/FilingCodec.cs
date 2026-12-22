namespace Selvage.Filing.Encoding;

/// <summary>Phase of a case. The numeric values are part of the encoding.</summary>
public enum FilingPhase
{
    /// <summary>The case can be edited, approved, cancelled or sent.</summary>
    Open = 0,

    /// <summary>The send intent was emitted. Final state.</summary>
    Sent = 1,

    /// <summary>The case was cancelled. Final state.</summary>
    Cancelled = 2,
}

/// <summary>Events of the model. The numeric values are part of the encoding.</summary>
public enum FilingAction
{
    /// <summary>Approval attempt by the creating person A (no effect).</summary>
    ApproveA = 0,

    /// <summary>Approval of the current version by B.</summary>
    ApproveB = 1,

    /// <summary>Change to the document; revokes the approval.</summary>
    Edit = 2,

    /// <summary>Cancellation.</summary>
    Cancel = 3,

    /// <summary>Send attempt within the own tenant.</summary>
    Send = 4,

    /// <summary>Send attempt from a foreign tenant.</summary>
    SendOther = 5,
}

/// <summary>State of a case in the model: version 1 or 2, approval flag, phase.</summary>
public readonly record struct FilingState(int Version, bool Approved, FilingPhase Phase)
{
    /// <summary>Initial state: version 1, not approved, open.</summary>
    public static FilingState Initial => new(1, false, FilingPhase.Open);
}

/// <summary>Result of a decision: successor state and send intent (0 = none).</summary>
public readonly record struct FilingDecision(FilingState Next, int EmittedVersion)
{
    /// <summary>True if a send intent was emitted.</summary>
    public bool Emits => EmittedVersion != 0;
}

/// <summary>
/// Encoding <c>state = v + 2 * a + 4 * p</c> and <c>output = next + 16 * emittedVersion</c>.
/// It corresponds to <c>Filing.encState</c>, <c>Filing.encAction</c> and <c>Filing.decOutput</c> in
/// <c>proofs/Filing/Encoding.lean</c>. Invalid values are never read as a valid state.
/// </summary>
public static class FilingCodec
{
    /// <summary>Encodes a state. States that cannot be represented throw an exception.</summary>
    public static int Encode(FilingState state)
    {
        if (!IsValid(state))
        {
            throw new ArgumentException($"State {state} lies outside the model.", nameof(state));
        }

        return (state.Version - 1) + (state.Approved ? 2 : 0) + 4 * (int)state.Phase;
    }

    /// <summary>Encodes an event.</summary>
    public static int Encode(FilingAction action)
    {
        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown event.");
        }

        return (int)action;
    }

    /// <summary>Decodes a state. Returns <c>false</c> for every invalid number, including 4 and 5.</summary>
    public static bool TryDecodeState(int code, out FilingState state)
    {
        state = default;
        if (code < 0 || code > 11)
        {
            return false;
        }

        var candidate = new FilingState((code & 1) + 1, (code & 2) != 0, (FilingPhase)(code >> 2));
        if (!IsValid(candidate))
        {
            return false;
        }

        state = candidate;
        return true;
    }

    /// <summary>Decodes the output of the decision kernel. The error value and every unknown number yield <c>false</c>.</summary>
    public static bool TryDecodeOutput(int output, out FilingDecision decision)
    {
        decision = default;
        if (output < 0)
        {
            return false;
        }

        int emitted = output >> 4;
        if (emitted > 2 || !TryDecodeState(output & 15, out var next))
        {
            return false;
        }

        // A send intent exists only together with the transition to "sent" and for the current version.
        if (emitted != 0 && (next.Phase != FilingPhase.Sent || emitted != next.Version))
        {
            return false;
        }

        decision = new FilingDecision(next, emitted);
        return true;
    }

    /// <summary>Admissible are version 1 or 2 and every phase; "sent" requires an approval.</summary>
    public static bool IsValid(FilingState state)
        => state.Version is 1 or 2
            && Enum.IsDefined(state.Phase)
            && (state.Phase != FilingPhase.Sent || state.Approved);
}
