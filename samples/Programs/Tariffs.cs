using System.Collections.Generic;
using Selvage;

namespace Programs;

/// <summary>What a post office knows: the price of each country and the countries it does not send to.</summary>
public sealed class Tariffs
{
    private readonly Dictionary<string, int> _cents;
    private readonly HashSet<string> _blocked;

    public Tariffs(Dictionary<string, int> cents, HashSet<string> blocked) { _cents = cents; _blocked = blocked; }

    // 64 · A set and a dictionary in fields: a blocked country has no price, an unknown one neither, and every other one has its own.
    [Verify]
    public int PriceFor(string country)
    {
        Spec.Requires(_cents != null && _blocked != null && country != null);
        Spec.Ensures((int cents) => !_blocked.Contains(country) || cents == -1);
        Spec.Ensures((int cents) => _cents.ContainsKey(country) || cents == -1);
        Spec.Ensures((int cents) => _blocked.Contains(country) || !_cents.ContainsKey(country) || cents == _cents[country]);

#if REFUTED
        // Broken variant: nobody asks whether the country is blocked.
        return _cents.TryGetValue(country, out var price) ? price : -1;
#else
        return !_blocked.Contains(country) && _cents.TryGetValue(country, out var price) ? price : -1;
#endif
    }

    // 65 · Behind an interface that only reads: the seat that is given out is free, or there is none.
    [Verify]
    public static int Seat(IReadOnlySet<int> taken, int wish, int other)
    {
        Spec.Requires(taken != null && wish > 0 && other > 0);
        Spec.Ensures((int seat) => seat == 0 || !taken.Contains(seat));
        Spec.Ensures((int seat) => taken.Contains(wish) || seat == wish);

        if (!taken.Contains(wish)) return wish;
#if REFUTED
        // Broken variant: the second wish is given out without a question.
        return other;
#else
        return taken.Contains(other) ? 0 : other;
#endif
    }
}
