namespace Payments.Tests;

[TestClass]
public sealed class PaymentAllocatorTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    [TestMethod]
    public void OldestDueDateIsPaidFirst()
    {
        var result = Allocate(300L, Invoice("late", dueInDays: 20), Invoice("early", dueInDays: 1), Invoice("middle", dueInDays: 10));

        CollectionAssert.AreEqual(new[] { "early", "middle", "late" }, Numbers(result));
    }

    [TestMethod]
    public void SameDueDateIsPaidInOrderOfTheNumber()
    {
        var result = Allocate(200L, Invoice("R-2"), Invoice("R-1"));

        CollectionAssert.AreEqual(new[] { "R-1", "R-2" }, Numbers(result));
    }

    [TestMethod]
    public void MoneyThatRunsOutLeavesARemainderAndSkipsTheRest()
    {
        var result = Allocate(150L, Invoice("A", dueInDays: 1), Invoice("B", dueInDays: 2), Invoice("C", dueInDays: 3));

        AssertResult(result, 0L, new Allocation("A", 100L, 0L), new Allocation("B", 50L, 50L));
    }

    [TestMethod]
    public void PaymentThatSettlesOneInvoiceExactlyDoesNotTouchTheNext()
    {
        var result = Allocate(100L, Invoice("A", dueInDays: 1), Invoice("B", dueInDays: 2));

        AssertResult(result, 0L, new Allocation("A", 100L, 0L));
    }

    [TestMethod]
    public void MoneyThatNoInvoiceNeedsBecomesCredit()
        => AssertResult(Allocate(130L, Invoice("A")), 30L, new Allocation("A", 100L, 0L));

    [TestMethod]
    public void DisputedInvoiceIsSkipped()
    {
        var result = Allocate(100L, Invoice("disputed", dueInDays: 1, disputed: true), Invoice("B", dueInDays: 2));

        AssertResult(result, 0L, new Allocation("B", 100L, 0L));
    }

    [TestMethod]
    public void DiscountCountsUpToAndIncludingItsLastDay()
        => AssertResult(Allocate(100L, Invoice("A", discounted: 98L, discountInDays: 0)), 2L, new Allocation("A", 98L, 0L));

    [TestMethod]
    public void DiscountIsLostOneDayLater()
        => AssertResult(Allocate(98L, Invoice("A", discounted: 98L, discountInDays: -1)), 0L, new Allocation("A", 98L, 2L));

    [TestMethod]
    public void PartialPaymentInTimeGetsNoDiscount()
        => AssertResult(Allocate(97L, Invoice("A", discounted: 98L)), 0L, new Allocation("A", 97L, 3L));

    [TestMethod]
    public void WithoutInvoicesTheWholePaymentIsCredit()
        => AssertResult(Allocate(500L), 500L);

    [TestMethod]
    public void PaymentOfZeroIsAllocatedToNothing()
        => AssertResult(Allocate(0L, Invoice("A")), 0L);

    [TestMethod]
    public void LargestAmountIsAllocatedWithoutOverflow()
        => AssertResult(
            Allocate(long.MaxValue, Invoice("A", open: long.MaxValue, discounted: long.MaxValue)),
            0L,
            new Allocation("A", long.MaxValue, 0L));

    [TestMethod]
    public void NegativePaymentIsRejected()
    {
        var error = Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Allocate(-1L, Invoice("A")));

        Assert.AreEqual("paymentCents", error.ParamName);
    }

    [TestMethod]
    [DataRow(100L, 101L, DisplayName = "discounted above open")]
    [DataRow(100L, 0L, DisplayName = "discounted is zero")]
    [DataRow(-1L, -1L, DisplayName = "negative")]
    public void InvoiceWithInvalidAmountsIsRejected(long open, long discounted)
    {
        var error = Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Invoice("A", open: open, discounted: discounted));

        Assert.AreEqual("DiscountedCents", error.ParamName);
    }

    private static OpenInvoice Invoice(
        string number, int dueInDays = 30, long open = 100L, long discounted = 100L, int discountInDays = 0, bool disputed = false)
        => new(number, Today.AddDays(dueInDays), Today.AddDays(discountInDays), open, discounted, disputed);

    private static AllocationResult Allocate(long payment, params OpenInvoice[] invoices)
        => PaymentAllocator.Allocate(invoices, payment, Today);

    private static string[] Numbers(AllocationResult result)
        => [.. result.Allocations.Select(allocation => allocation.InvoiceNumber)];

    private static void AssertResult(AllocationResult result, long credit, params Allocation[] allocations)
    {
        CollectionAssert.AreEqual(allocations, result.Allocations.ToArray());
        Assert.AreEqual(credit, result.CreditCents);
    }
}
