using pax.XRechnung.NET.BaseDtos;
using pax.XRechnung.NET.XmlModels;

namespace beinx.shared;

// BeInX limits editing and PDF conversion to a single VAT group and unadjusted lines.
public sealed record InvoiceConversion(decimal Net, decimal Vat, decimal Gross, string Category, string? Exemption)
{
    public static InvoiceConversion Require(BlazorInvoiceDto invoice, bool pdf = false)
    {
        if (!TryGet(invoice, pdf, out var result)) throw new NotSupportedException("ConversionUnavailable");
        return result!;
    }

    public static bool TryGet(BlazorInvoiceDto invoice, bool pdf, out InvoiceConversion? result)
    {
        result = null;
        if (pdf && (invoice.DocumentCurrencyCode != "EUR" ||
            invoice.InvoiceLines.Any(l => l.QuantityCode != "HUR") ||
            invoice.InvoiceLines.Select(l => l.ExactUnitPrice).Distinct().Skip(1).Any())) return false;
        if (invoice.PaymentMeans.PaymentMeansTypeCode is not ("30" or "58") ||
            invoice.AdditionalPaymentMeans.Count != 0 || invoice.AllowanceCharges.Count != 0 ||
            invoice.TaxCurrencyCode != null || invoice.InvoiceLines.Any(l =>
                l.PriceBaseQuantity != null || l.Allowances.Count != 0 || l.PriceDiscount != null ||
                l.NetAmount != InvoiceMapperUtils.RoundAmount(l.ExactQuantity * l.ExactUnitPrice))) return false;

        XmlInvoice xml;
        try { xml = new BlazorInvoiceMapper().ToXml(invoice); }
        catch (InvalidOperationException) { return false; }
        var totals = xml.LegalMonetaryTotal;
        var net = totals.TaxExclusiveAmount.Value;
        var gross = totals.TaxInclusiveAmount.Value;
        if (xml.TaxTotals.Count != 1 || xml.TaxTotals[0].TaxSubTotal.Count != 1 ||
            totals.PrepaidAmount?.Value is not (null or 0) || totals.PayableRoundingAmount?.Value is not (null or 0) ||
            net != totals.LineExtensionAmount.Value || gross != totals.PayableAmount.Value) return false;

        var tax = xml.TaxTotals[0];
        var group = tax.TaxSubTotal[0];
        var category = group.TaxCategory;
        var vat = tax.TaxAmount.Value;
        if (group.TaxableAmount.Value != net || group.TaxAmount.Value != vat || net + vat != gross ||
            tax.TaxAmount.CurrencyID != invoice.DocumentCurrencyCode ||
            category.Percent != (decimal)invoice.GlobalTax || category.TaxScheme.Id.Content != invoice.GlobalTaxScheme ||
            xml.InvoiceLines.Any(l => l.Item.ClassifiedTaxCategory.Id.Content != category.Id.Content ||
                l.Item.ClassifiedTaxCategory.Percent != category.Percent ||
                l.Item.ClassifiedTaxCategory.TaxScheme.Id.Content != category.TaxScheme.Id.Content)) return false;

        result = new(net, vat, gross, category.Id.Content, category.ExemptionReason);
        return true;
    }
}
