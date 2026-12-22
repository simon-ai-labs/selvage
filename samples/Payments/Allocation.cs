namespace Payments;

/// <summary>The part of a payment that goes to one invoice, and what stays open there.</summary>
public sealed record Allocation(string InvoiceNumber, long PaidCents, long RemainingCents);
