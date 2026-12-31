using System;
using Selvage;

namespace Programs;

/// <summary>Calls inside the assembly, virtual methods with a known target and lambdas.</summary>
public static class Prices
{
    private abstract class Tariff
    {
        public abstract long Fee(long weight);
    }

    private sealed class Standard : Tariff
    {
        public override long Fee(long weight) => weight <= 1_000L ? 490L : 990L;
    }

    private sealed class Express(long surcharge) : Tariff
    {
        public override long Fee(long weight) => checked(new Standard().Fee(weight) + surcharge);
    }

    private static long Larger(long a, long b) => a >= b ? a : b;

    // 13 · A call of a helper method.
    [Verify]
    public static long Discounted(long price, long discount)
    {
        Spec.Requires(price >= 0L && discount >= 0L);
        Spec.Ensures((long r) => r >= 0L && r <= price);

#if REFUTED
        // Broken variant: without the lower bound the price can be negative.
        return checked(price - discount);
#else
        return Larger(checked(price - discount), 0L);
#endif
    }

    // 14 · Virtual calls on objects created here: the target is known.
    [Verify]
    public static long Shipping(long weight, bool express)
    {
        Spec.Ensures((long r) => r == checked((weight <= 1_000L ? 490L : 990L) + (express ? 1_500L : 0L)));

#if REFUTED
        // Broken variant: the wrong tariff.
        Tariff tariff = express ? new Standard() : new Express(1_500L);
#else
        Tariff tariff = express ? new Express(1_500L) : new Standard();
#endif
        return tariff.Fee(weight);
    }

    // 15 · A lambda that captures a parameter and a local variable.
    [Verify]
    public static long WithTax(long net, bool reduced)
    {
        Spec.Requires(net >= 0L && net <= 1_000_000L);
        Spec.Ensures((long r) => r == checked(net + (reduced ? 7L : 19L)));

        var tax = reduced ? 7L : 19L;
        Func<long, long> add = amount => checked(amount + tax);
#if REFUTED
        // Broken variant: the lambda sees the variable, not its value at the time it was written.
        tax = 19L;
#endif
        return add(net);
    }

    // 16 · A lambda that captures nothing; the compiler keeps it in a static field.
    [Verify]
    public static int Twice(int value)
    {
        Spec.Requires(value >= -1_000 && value <= 1_000);
        Spec.Ensures((int r) => r == checked(value + value));

#if REFUTED
        // Broken variant: the lambda is applied twice.
        Func<int, int> twice = v => checked(v + v);
        return twice(twice(value));
#else
        Func<int, int> twice = v => checked(v + v);
        return twice(value);
#endif
    }

    // 26 · A product whose factor depends on a condition.
    [Verify]
    public static long Line(bool known, long price, long count)
    {
        Spec.Ensures((long r) => r == (known ? price : 7L) * count);

#if REFUTED
        // Broken variant: another price for an unknown article than the contract promises.
        return (known ? price : 8L) * count;
#else
        return (known ? price : 7L) * count;
#endif
    }

    // A negative coupon is ignored. Discounted requires both arguments to be nonnegative.
    [Verify]
    public static long WithCoupon(long coupon)
    {
        Spec.Requires(coupon >= -1L && coupon <= 100L);
        Spec.Ensures((long r) => r >= 0L);
#if !REFUTED
        if (coupon < 0L) return 100L;
#endif
        return Discounted(100L, coupon);
    }
}
