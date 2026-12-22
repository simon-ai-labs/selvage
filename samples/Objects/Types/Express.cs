namespace Objects.Types;

public sealed class Express : IShipping
{
    public long Price(long orderValue) => IShipping.FreeAbove(orderValue, limit: 200_00L, fee: 12_90L);
}
