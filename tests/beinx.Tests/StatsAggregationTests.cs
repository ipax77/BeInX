using beinx.db.Services;
using beinx.shared;

namespace beinx.Tests;

[TestClass]
public sealed class StatsAggregationTests
{
    [TestMethod]
    public void AggregateStats_ComputesBothTaxModesOnceAndKeepsUnpaidSeparate()
    {
        InvoiceListItem[] invoices =
        [
            CreateInvoice(new DateTime(2025, 1, 1), true, 119, 100),
            CreateInvoice(new DateTime(2025, 2, 1), true, 59.5m, 50),
            CreateInvoice(new DateTime(2025, 2, 2), true, 23.8m, 20),
            CreateInvoice(new DateTime(2025, 12, 31), true, 10, 10),
            CreateInvoice(new DateTime(2025, 1, 15), false, 238, 200),
            CreateInvoice(new DateTime(2024, 12, 31), true, 999, 999)
        ];

        var result = InvoiceService.AggregateStats(invoices, 2025, 1, 1);

        Assert.AreEqual(6, result.TotalInvoices);
        Assert.HasCount(1, result.UnpaidInvoices);
        Assert.HasCount(12, result.Steps);
        Assert.AreEqual(new DateTime(2025, 1, 1), result.Steps[0].Start);
        Assert.AreEqual(new DateTime(2025, 2, 1), result.Steps[0].End);
        Assert.AreEqual(178.5m, result.Steps[0].TotalAmountWithVat);
        Assert.AreEqual(150m, result.Steps[0].TotalAmountWithoutVat);
        Assert.AreEqual(23.8m, result.Steps[1].TotalAmountWithVat);
        Assert.AreEqual(20m, result.Steps[1].TotalAmountWithoutVat);
        Assert.AreEqual(0m, result.Steps[2].TotalAmountWithVat);
        Assert.AreEqual(212.3m, result.Steps.Sum(step => step.TotalAmountWithVat));
        Assert.AreEqual(180m, result.Steps.Sum(step => step.TotalAmountWithoutVat));
    }

    [TestMethod]
    public void AggregateStats_PreservesQuarterBoundaryBehavior()
    {
        InvoiceListItem[] invoices =
        [
            CreateInvoice(new DateTime(2024, 4, 26), true, 119, 100),
            CreateInvoice(new DateTime(2024, 4, 27), true, 50, 50)
        ];

        var result = InvoiceService.AggregateStats(invoices, 2024, 3, 26);

        Assert.HasCount(4, result.Steps);
        Assert.AreEqual(119m, result.Steps[0].TotalAmountWithVat);
        Assert.AreEqual(100m, result.Steps[0].TotalAmountWithoutVat);
        Assert.AreEqual(50m, result.Steps[1].TotalAmountWithVat);
        Assert.AreEqual(50m, result.Steps[1].TotalAmountWithoutVat);
    }

    private static InvoiceListItem CreateInvoice(
        DateTime issueDate,
        bool isPaid,
        decimal payableAmount,
        decimal taxExclusiveAmount)
        => new()
        {
            IssueDate = issueDate,
            IsPaid = isPaid,
            PayableAmount = payableAmount,
            TaxExclusiveAmount = taxExclusiveAmount
        };
}
