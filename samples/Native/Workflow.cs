using Selvage;

public static class Workflow
{
    private const int ApproveA = 0, ApproveB = 1, Edit = 2,
                      Cancel = 3, Send = 4, SendOther = 5;
    private const int EmitV1 = 22, EmitV2 = 39;

    // The projection in the pilot is small enough for a complete case analysis.
    // 0..3 are open, 6 and 7 sent, 8..11 cancelled.
    // 2 and 3 are open and approved by B for the current version.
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

        if (state < 0 || state >= 12 || state == 4 || state == 5 ||
            action < 0 || action >= 6)
            return -1;

        if (state >= 4)
            return state;
#if REFUTED
        // Broken variant: self-approval by A is enough.
        if ((action == ApproveA || action == ApproveB) && state < 2)
#else
        if (action == ApproveB && state < 2)
#endif
            return state + 2;
        if (action == Edit && (state == 0 || state == 2))
            return 1;
        if (action == Cancel)
            return state + 8;
        if (action == Send && state == 2)
            return EmitV1;
        if (action == Send && state == 3)
            return EmitV2;
        return state;
    }
}
