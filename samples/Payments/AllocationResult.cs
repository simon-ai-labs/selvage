using System.Collections.Generic;

namespace Payments;

/// <summary>How a payment was spread. The credit is what no invoice needed.</summary>
public sealed record AllocationResult(IReadOnlyList<Allocation> Allocations, long CreditCents);
