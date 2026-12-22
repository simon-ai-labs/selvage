using System.Collections.Generic;
using System.Linq;
using Selvage;

namespace Objects.Functions;

// 9 · Lambda in a LINQ filter.
public static class Products
{
    public static IReadOnlyList<Product> Affordable(IEnumerable<Product> all, int budget)
        => all.Where(p => Matches(p.InStock, p.Price, budget)).ToList();

    [Verify]
    public static bool Matches(bool inStock, int price, int budget)
    {
        Spec.Ensures((bool r) => r == (inStock && price <= budget));

#if REFUTED
        // Broken variant: sold-out products match too.
        return price <= budget;
#else
        return inStock && price <= budget;
#endif
    }
}
