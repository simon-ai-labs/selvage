using Selvage;

namespace Objects.Types;

// 5 · Interface with a static method and two implementations.
public interface IShipping
{
    long Price(long orderValue);

    [Verify]
    static long FreeAbove(long orderValue, long limit, long fee)
    {
        Spec.Requires(fee >= 0L);
        Spec.Ensures((long r) => orderValue >= limit ? r == 0L : r == fee);

#if REFUTED
        // Broken variant: an order of exactly the limit still pays.
        return orderValue > limit ? 0L : fee;
#else
        return orderValue >= limit ? 0L : fee;
#endif
    }
}
