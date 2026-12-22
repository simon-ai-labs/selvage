using Sizzle;

namespace Objects.Machines;

public enum Light { Red, Green, Yellow }

// 28 · Enum and object around a cyclic state machine. Action 0 switches on, action 1 is a fault (red).
public sealed class TrafficLight
{
    public Light Current { get; private set; } = Light.Red;

    public void Switch(bool fault = false) => Current = (Light)Next((int)Current, fault ? 1 : 0);

    [Verify]
    [Transition(InitialState = 0, StateCount = 3, ActionCount = 2)]
    public static int Next(int state, int action)
    {
        Spec.Step(action == 1 ? 0 : (state == 0 ? 1 : (state == 1 ? 2 : 0)));
        Spec.Ensures((int r) => action == 0 || r == 0);

        if (state < 0 || state > 2 || action < 0 || action > 1)
            return -1;
        if (action == 1 || state == 2)
            return 0;
        return state == 0 ? 1 : 2;
    }
}

// 29 · Turnstile: 0 locked, 1 open; action 0 coin, action 1 push.
public sealed class Turnstile
{
    private int _state;

    public int Visitors { get; private set; }

    public void Coin() => _state = Turn(_state, 0);

    public void Push()
    {
        if (_state == 1)
            Visitors++;
        _state = Turn(_state, 1);
    }

    [Verify]
    [Transition(InitialState = 0, StateCount = 2, ActionCount = 2)]
    public static int Turn(int state, int action)
    {
        Spec.Step(action == 0 ? 1 : 0);

        if (state < 0 || state > 1 || action < 0 || action > 1)
            return -1;
        return action == 0 ? 1 : 0;
    }
}

public enum OrderState { New, Paid, Shipped, Cancelled }

public enum OrderAction { Pay, Ship, Cancel }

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
        return state == 1 && action == 1 ? 2 : state;
    }
}
