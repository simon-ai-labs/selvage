using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sizzle;

namespace Objects.Functions;

// 9 · Lambda in a LINQ filter.
public static class Products
{
    public sealed record Product(string Name, int Price, bool InStock);

    public static IReadOnlyList<Product> Affordable(IEnumerable<Product> all, int budget)
        => all.Where(p => Matches(p.InStock, p.Price, budget)).ToList();

    [Verify]
    public static bool Matches(bool inStock, int price, int budget)
    {
        Spec.Ensures((bool r) => r == (inStock && price <= budget));

        return inStock && price <= budget;
    }
}

// 10 · Method group as the step of a fold.
public static class Highest
{
    public static int Of(IEnumerable<int> values) => values.Aggregate(int.MinValue, Larger);

    [Verify]
    public static int Larger(int a, int b)
    {
        Spec.Ensures((int r) => r >= a && r >= b && (r == a || r == b));

        return a >= b ? a : b;
    }
}

// 11 · Higher-order function: returns a lambda that captures a variable.
public static class Limiter
{
    public static Func<long, long> AtMost(long maximum) => value => Limit(value, maximum);

    [Verify]
    public static long Limit(long value, long maximum)
    {
        Spec.Ensures((long r) => r <= maximum && r <= value && (r == value || r == maximum));

        return value <= maximum ? value : maximum;
    }
}

// 12 · Event with subscribers.
public sealed class Thermostat(int limit)
{
    private int _last = int.MinValue;

    public event Action<int>? TooHot;

    public void Measure(int degrees)
    {
        if (Crosses(_last, degrees, limit))
            TooHot?.Invoke(degrees);
        _last = degrees;
    }

    [Verify]
    public static bool Crosses(int before, int now, int limit)
    {
        Spec.Ensures((bool r) => r == (before <= limit && now > limit));

        return before <= limit && now > limit;
    }
}

// 13 · Extension method, callable as 7.Between(1, 10).
public static class IntExtensions
{
    [Verify]
    public static bool Between(this int value, int low, int high)
    {
        Spec.Ensures((bool r) => r == !(value < low || value > high));

        return value >= low && value <= high;
    }
}

// 14 · Async method that repeats an operation.
public static class Retry
{
    public static async Task<T> RunAsync<T>(Func<Task<T>> action, int maximum)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception e) when (Again(e is TimeoutException, attempt, maximum))
            {
                await Task.Yield();
            }
        }
    }

    [Verify]
    public static bool Again(bool transient, int attempt, int maximum)
    {
        Spec.Ensures((bool r) => !r || (transient && attempt < maximum));
        Spec.Ensures((bool r) => r || !transient || attempt >= maximum);

        return transient && attempt < maximum;
    }
}

// 15 · Nullable value: a setting that may be missing.
public sealed class Settings
{
    public int? Timeout { get; init; }

    public int EffectiveTimeout => OrDefault(Timeout.HasValue, Timeout.GetValueOrDefault(), fallback: 30);

    [Verify]
    public static int OrDefault(bool present, int value, int fallback)
    {
        Spec.Requires(fallback > 0);
        Spec.Ensures((int r) => r > 0);
        Spec.Ensures((int r) => present && value > 0 ? r == value : r == fallback);

        return present && value > 0 ? value : fallback;
    }
}

// 16 · Iterator with yield return.
public static class Batches
{
    public static IEnumerable<int> Sizes(int total, int size)
    {
        for (var rest = total; rest > 0; rest -= size)
            yield return NextSize(rest, size);
    }

    [Verify]
    public static int NextSize(int rest, int size)
    {
        Spec.Requires(rest > 0 && size > 0);
        Spec.Ensures((int r) => r >= 1 && r <= rest && r <= size);
        Spec.Ensures((int r) => r == rest || r == size);

        return rest < size ? rest : size;
    }
}
