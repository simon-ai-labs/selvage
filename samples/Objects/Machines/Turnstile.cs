using Selvage;

namespace Objects.Machines;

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
#if REFUTED
        // Broken variant: the turnstile stays open after a push.
        return action == 0 ? 1 : state;
#else
        return action == 0 ? 1 : 0;
#endif
    }
}
