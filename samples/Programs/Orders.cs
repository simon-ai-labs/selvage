using System.Globalization;
using Selvage;

namespace Programs;

public enum OrderState
{
    Open,
    Paid,
    Shipped = 10,
}

/// <summary>What a shop writes about an order: its number and the name of its state.</summary>
public static class Orders
{
    // 68 · A number as text: the reference on the invoice is "R-" and the decimal text of the number, the same on every machine.
    [Verify]
    public static string Reference(int number)
    {
        Spec.Requires(number > 0);
        Spec.Ensures((string text) => text == "R-" + number.ToString(CultureInfo.InvariantCulture));

#if REFUTED
        // Broken variant: the first order gets no number.
        return number == 1 ? "R-" : "R-" + number.ToString(CultureInfo.InvariantCulture);
#else
        return "R-" + number.ToString(CultureInfo.InvariantCulture);
#endif
    }

    // 69 · An enum as text: the name of the state, except that an open order is called new.
    [Verify]
    public static string Label(OrderState state)
    {
        Spec.Ensures((string text) => state != OrderState.Open || text == "New");
        Spec.Ensures((string text) => state != OrderState.Paid || text == "Paid");
        Spec.Ensures((string text) => state != OrderState.Shipped || text == "Shipped");

#if REFUTED
        // Broken variant: the exception for open orders is missing.
        return state.ToString();
#else
        return state == OrderState.Open ? "New" : state.ToString();
#endif
    }
}
