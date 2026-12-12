using beinx.shared;
using pax.XRechnung.NET;
using System.Text.Json;

namespace beinx.Tests;

[TestClass]
public sealed class SemanticInvoiceTests
{
    [TestMethod]
    [DataRow(19, "30", "1", "100", "119")]
    [DataRow(19, "58", "1.25", "100", "148.75")]
    [DataRow(1, "30", "1", "0.50", "0.51")]
    [DataRow(0, "30", "1", "1000000000000000.01", "1000000000000000.01")]
    public void SaveKeepsDraftEditable(int tax, string code, string quantity, string price, string expected)
    {
        static decimal Number(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var dto = MapTests.GetInvoiceAnnDto();
        dto.PaymentMeans.PaymentMeansTypeCode = code;
        dto.GlobalTax = tax;
        dto.BuyerParty.BuyerReference = "";
        dto.InvoiceLines[0].Quantity = Number(quantity);
        dto.InvoiceLines[0].UnitPrice = Number(price);
        dto.InvoiceLines[0].StartDate = new(2024, 2, 29, 8, 30, 0);
        var legacy = new BlazorInvoiceMapper().ToXml(dto);
        dto.UpdateAmount();
        var saved = JsonSerializer.Deserialize<BlazorInvoiceDto>(JsonSerializer.Serialize(dto, InvoiceJson.Options), InvoiceJson.Options)!;
        Assert.AreEqual(Number(expected), saved.PayableAmount);
        Assert.AreEqual(legacy.LegalMonetaryTotal.PayableAmount.Value, saved.PayableAmount);
        Assert.IsFalse(saved.HasDeclaredAmounts());
        Assert.AreEqual(dto.InvoiceLines[0].StartDate, saved.InvoiceLines[0].StartDate);
        var model = saved.Snapshot();
        Assert.AreEqual(code, model.Payments.Single().MeansCode);
        Assert.AreEqual(legacy.TaxTotals[0].TaxSubTotal[0].TaxCategory.ExemptionReason,
            model.TaxTotals.Single().Subtotals.Single().TaxCategory.ExemptionReason);
        Assert.IsTrue(InvoiceMetadata.For(InvoiceTargets.XRechnung.V302.Ubl).Check(model).Any(d => d.Term == "BT-10"));
        Assert.IsFalse(InvoiceMetadata.For(InvoiceTargets.Zugferd.V26.En16931).Check(model).Any(d => d.Term == "BT-10"));
        saved.InvoiceLines[0].UnitPrice = 2m;
        saved.UpdateAmount();
        Assert.AreNotEqual(model.Totals.PayableAmount.Value, saved.PayableAmount);
    }

    [TestMethod]
    public void LineDeclarationsAndIncompleteFormsNeverReceiveCalculatedTotals()
    {
        var dto = MapTests.GetInvoiceAnnDto();
        dto.InvoiceLines[0].LineExtensionAmount = 100;
        Assert.IsTrue(dto.HasDeclaredAmounts());
        Assert.IsNull(InvoiceForms.Calculate(dto).Model);
        dto.InvoiceLines.Clear();
        dto.IssueDate = default;
        var error = Assert.Throws<InvoiceDataException>(dto.UpdateAmount);
        Assert.IsTrue(error.Findings.Any(d => d.Path == "Lines"));
        Assert.AreEqual(119m, dto.PayableAmount);
        Assert.IsFalse(dto.HasDeclaredAmounts());
    }

    [TestMethod]
    public void ExplicitExemptionSurvivesReopeningAndCopy()
    {
        var dto = MapTests.GetInvoiceAnnDto();
        dto.GlobalTaxCategory = "E";
        dto.GlobalTax = 0;
        Assert.Throws<InvoiceDataException>(dto.UpdateAmount);
        dto.ExemptionReason = "Exempt service";
        dto.UpdateAmount();
        var model = dto.Snapshot();
        Assert.AreEqual(100m, dto.PayableAmount);
        foreach (var target in new[] { InvoiceTargets.XRechnung.V302.Ubl, ZugferdRelease.V233.Target(), ZugferdRelease.V26.Target() })
        {
            var output = InvoiceWriter.Export(model, target);
            Assert.IsNotNull(output.Xml, string.Join("\n", output.Diagnostics));
            var reopened = InvoiceSnapshots.OpenSource(output.Xml, InvoiceReader.ReadModel(output.Xml, target));
            Assert.AreEqual("Exempt service", reopened.Snapshot().TaxTotals.Single().Subtotals.Single().TaxCategory.ExemptionReason);
            var copy = new InvoiceDtoInfo { InvoiceDto = reopened }.NewCopy().InvoiceDto;
            Assert.IsFalse(copy.HasDeclaredAmounts());
            Assert.AreEqual("Exempt service", copy.ExemptionReason);
        }
    }
}
