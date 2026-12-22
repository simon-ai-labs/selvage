namespace Objects.Types;

public sealed class Standard : IShipping
{
    public long Price(long orderValue) => IShipping.FreeAbove(orderValue, limit: 50_00L, fee: 4_90L);
}
