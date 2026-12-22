using Selvage;

namespace Filing;

/// <summary>
/// Decision core for approval and dispatch. A pure function over two integers:
/// <code>
/// state  = v + 2 * a + 4 * p     v: 0 = Version 1, 1 = Version 2
///                                a: 1 = B has approved the current version
///                                p: 0 = open, 1 = sent, 2 = cancelled
/// action = 0..5                  approve_A, approve_B, edit, cancel, send, send_other
/// output = nextState + 16 * emittedVersion     emittedVersion 0 = no send intent
/// error value = -1
/// </code>
/// The encodings 4 and 5 (sent without approval) are invalid. Every invalid input
/// yields -1; it is never silently treated as a valid state. The caller checks
/// the error value before decoding the output.
/// </summary>
public static class Core
{
    public const int Error = -1;

    private const int ApproveA = 0, ApproveB = 1, Edit = 2,
                      Cancel = 3, Send = 4, SendOther = 5;
    private const int EmitV1 = 22, EmitV2 = 39;

    [Verify]
    [Transition(InitialState = 0, StateCount = 12, ActionCount = 6)]
    public static int Decide(int state, int action)
    {
        Spec.State((int s) => s != 4 && s != 5);

        // Intended transition for valid pairs of state and event.
        Spec.Step(
            state >= 4 ? state :
            action == Cancel ? state + 8 :
            action == Edit && (state == 0 || state == 2) ? 1 :
            action == ApproveB && state < 2 ? state + 2 :
            action == Send && state == 2 ? EmitV1 :
            action == Send && state == 3 ? EmitV2 : state);

        // An output must come from the currently approved version.
        Spec.Ensures((int r) => r < 16 ||
            (r == EmitV1 && state == 2) || (r == EmitV2 && state == 3));

        // Self-approval has no effect. A new approval requires B.
        Spec.Ensures((int r) => (action != ApproveA || r == state) &&
            (r < 16 || state == 2 || state == 3) &&
            ((r != 2 && r != 3) || r == state || action == ApproveB));

        // Only the event of the own tenant triggers an output.
        Spec.Ensures((int r) => r < 16 || action == Send);

        // Dispatch requires an open state and closes the case.
        Spec.Ensures((int r) => r < 16 ||
            (state < 4 && (r == EmitV1 || r == EmitV2)));

        // A permitted dispatch must actually be emitted.
        Spec.Ensures((int r) => action != Send ||
            (state != 2 && state != 3) || r >= 16);

        // Rejected send attempts leave the case unchanged.
        Spec.Ensures((int r) => (action != SendOther &&
            (action != Send || state == 2 || state == 3)) || r == state);

        // A final state stays unchanged.
        Spec.Ensures((int r) => state < 4 || r == state);

        if (state < 0 || state > 11 || action < 0 || action > 5)
        {
            return Error;
        }

        if (state == 4 || state == 5)
        {
            return Error;
        }

#if MUTANT_M4
        // Broken variant: double dispatch. A sent case sends again.
        if ((state == 6 || state == 7) && action == 4)
        {
            return state + 16 * (state - 5);
        }
#endif
#if MUTANT_M6
        // Broken variant: dispatch after cancellation.
        if ((state == 10 || state == 11) && action == 4)
        {
            return state - 4 + 16 * (state - 9);
        }
#endif

        // Sent or cancelled: no event changes the state.
        if (state >= 4)
        {
            return state;
        }

#if MUTANT_M2
        // Broken variant: self-approval is enough.
        if (action == 0)
        {
            return state < 2 ? state + 2 : state;
        }
#endif

        // Open: state = v + 2 * a.
        if (action == 1)
        {
            return state < 2 ? state + 2 : state;
        }

        if (action == 2)
        {
#if MUTANT_M1
            // Broken variant: the old approval stays effective after the edit.
            return state == 0 ? 1 : state == 2 ? 3 : state;
#else
            return state == 0 || state == 2 ? 1 : state;
#endif
        }

        if (action == 3)
        {
            return state + 8;
        }

#if MUTANT_M3
        // Broken variant: a foreign tenant is accepted.
        if (action == 4 || action == 5)
#else
        if (action == 4)
#endif
        {
#if MUTANT_M5
            // Broken variant: every dispatch is blocked.
            return state;
#else
            return state >= 2 ? state + 4 + 16 * (state - 1) : state;
#endif
        }

        return state;
    }
}
