using System;

namespace Payments;

/// <summary>An unpaid invoice. Until <paramref name="DiscountUntil"/> the discounted amount settles it.</summary>
public sealed record OpenInvoice(
    string Number, DateOnly DueDate, DateOnly DiscountUntil, long OpenCents, long DiscountedCents, bool Disputed)
{
    public long OpenCents { get; } = OpenCents;

    public long DiscountedCents { get; } = PaymentRules.AreValidAmounts(OpenCents, DiscountedCents)
        ? DiscountedCents
        : throw new ArgumentOutOfRangeException(nameof(DiscountedCents), "The amounts must satisfy 0 < discounted <= open.");
}
