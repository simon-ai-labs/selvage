using System.Collections.Generic;
using Selvage;

namespace Objects.Collections;

// 18 · Dictionary of stock levels.
public sealed class Inventory
{
    private readonly Dictionary<string, int> _stock = [];

    public void Store(string article, int amount) => _stock[article] = amount;

    public int Reserve(string article, int wanted)
    {
        var available = _stock.GetValueOrDefault(article);
        var left = Left(available, wanted);
        _stock[article] = left;
        return available - left;
    }

    [Verify]
    public static int Left(int available, int wanted)
    {
        Spec.Requires(available >= 0 && wanted >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= available);
        Spec.Ensures((int r) => wanted >= available || r == checked(available - wanted));

#if REFUTED
        // Broken variant: more is reserved than available.
        return checked(available - wanted);
#else
        return wanted >= available ? 0 : checked(available - wanted);
#endif
    }
}
