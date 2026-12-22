using System;
using System.Collections.Generic;
using System.Linq;

namespace Payments;

public static class PaymentAllocator
{
    /// <summary>Spreads a payment over the undisputed invoices, the one due first at the front.</summary>
    public static AllocationResult Allocate(IEnumerable<OpenInvoice> invoices, long paymentCents, DateOnly receivedOn)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(paymentCents);

        var allocations = new List<Allocation>();
        var available = paymentCents;
        foreach (var invoice in InOrderOfPayment(invoices))
        {
            if (available == 0L)
                break;

            var allocation = Settle(invoice, available, receivedOn);
            allocations.Add(allocation);
            available = checked(available - allocation.PaidCents);
        }

        return new AllocationResult(allocations, available);
    }

    private static IEnumerable<OpenInvoice> InOrderOfPayment(IEnumerable<OpenInvoice> invoices)
        => invoices
            .Where(invoice => !invoice.Disputed)
            .OrderBy(invoice => invoice.DueDate)
            .ThenBy(invoice => invoice.Number, StringComparer.Ordinal);

    private static Allocation Settle(OpenInvoice invoice, long available, DateOnly receivedOn)
    {
        var inTime = receivedOn <= invoice.DiscountUntil;
        var paid = PaymentRules.Paid(available, invoice.OpenCents, invoice.DiscountedCents, inTime);
        var remaining = PaymentRules.Remaining(paid, invoice.OpenCents, invoice.DiscountedCents, inTime);
        return new Allocation(invoice.Number, paid, remaining);
    }
}
