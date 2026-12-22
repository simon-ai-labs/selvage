using Selvage;

namespace Objects.Machines;

// 30 · Order object: nothing ships unpaid, and a shipped or cancelled order never changes again.
public sealed class Order
{
    public OrderState State { get; private set; } = OrderState.New;

    public bool Apply(OrderAction action)
    {
        var before = State;
        State = (OrderState)Decide((int)before, (int)action);
        return State != before;
    }

    [Verify]
    [Transition(InitialState = 0, StateCount = 4, ActionCount = 3)]
    public static int Decide(int state, int action)
    {
        Spec.Step(state >= 2 ? state : (action == 2 ? 3 : (state == 0 && action == 0 ? 1 : (state == 1 && action == 1 ? 2 : state))));
        Spec.Ensures((int next) => next != 2 || state == 1 || state == 2);
        Spec.Ensures((int next) => state < 2 || next == state);

        if (state < 0 || state > 3 || action < 0 || action > 2)
            return -1;
        if (state >= 2)
            return state;
        if (action == 2)
            return 3;
        if (state == 0 && action == 0)
            return 1;
#if REFUTED
        // Broken variant: an unpaid order ships.
        return action == 1 ? 2 : state;
#else
        return state == 1 && action == 1 ? 2 : state;
#endif
    }
}
