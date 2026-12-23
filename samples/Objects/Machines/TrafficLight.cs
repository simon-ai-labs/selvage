using System;
using Selvage;

namespace Objects.Machines;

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
#if REFUTED
        // Broken variant: the fault is ignored.
        if (state == 2)
#else
        if (action == 1 || state == 2)
#endif
            return 0;
        return state == 0 ? 1 : 2;
    }
}
