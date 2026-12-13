using pax.XRechnung.NET.BaseDtos;
using pax.XRechnung.NET;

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
        try { return TryGet(invoice, invoice.OutputSnapshot(), pdf, out result); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArithmeticException or ArgumentException)
        {
            return false;
        }
    }

    // Only the editor may show zero totals before the first line is entered.
    public static bool CanPreviewEmptyDraft(BlazorInvoiceDto invoice) =>
        invoice.InvoiceLines.Count == 0 && !invoice.HasDeclaredAmounts() &&
        invoice.DocumentCurrencyCode == "EUR" && invoice.TaxCurrencyCode == null &&
        invoice.AllowanceCharges.Count == 0 && invoice.AdvancePayments.Count == 0 &&
        invoice.AdditionalPaymentMeans.Count == 0 && invoice.PaymentMeans.PaymentMeansTypeCode is "30" or "58";

    public static (bool Pdf, bool Cii) PreviewOptions(BlazorInvoiceDto invoice)
    {
        if (invoice.InvoiceLines.Count == 0) return (CanPreviewEmptyDraft(invoice), false);
        // These declarations always rule out both previews. Avoid parsing the
        // original XML on editor load just to rediscover that restriction.
        if (invoice.LegalMonetaryTotal is { } totals &&
            (totals.PrepaidAmount?.Value is not (null or 0) ||
             totals.PayableRoundingAmount?.Value is not (null or 0)))
            return (false, false);
        try
        {
            var model = invoice.OutputSnapshot();
            var allowed = TryGet(invoice, model, false, out _);
            return (allowed && SupportsPdf(model), allowed);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArithmeticException or ArgumentException)
        {
            return (false, false);
        }
    }

    private static bool SupportsPdf(InvoiceModel model) =>
        model.CurrencyCode == "EUR" && model.Lines.All(l => l.InvoicedQuantity.UnitCode == "HUR") &&
        !model.Lines.Select(l => l.PriceDetails.PriceAmount.Value).Distinct().Skip(1).Any();

    public static InvoiceConversion Require(BlazorInvoiceDto invoice, InvoiceModel model, bool pdf = false) =>
        TryGet(invoice, model, pdf, out var result) ? result! : throw new NotSupportedException("ConversionUnavailable");

    public static bool TryGet(BlazorInvoiceDto invoice, InvoiceModel model, bool pdf, out InvoiceConversion? result)
    {
        result = null;
        if (pdf && !SupportsPdf(model)) return false;
        if (model.Payments.Count != 1 || model.Payments[0].MeansCode is not ("30" or "58") ||
            model.Adjustments.Count != 0 || model.AdvancePayments.Count != 0 || model.TaxCurrencyCode != null ||
            model.Lines.Count == 0 || model.Lines.Any(l =>
                l.PriceDetails.PriceBaseQuantity != null || l.Allowances.Count != 0 ||
                l.PriceDetails.AllowanceCharge != null || l.PriceDetails.GrossPrice != null ||
                l.LineExtensionAmount.Value != InvoiceMapperUtils.RoundAmount(l.InvoicedQuantity.Value * l.PriceDetails.PriceAmount.Value))) return false;

        var totals = model.Totals;
        var net = totals.TaxExclusiveAmount.Value;
        var gross = totals.TaxInclusiveAmount.Value;
        if (model.TaxTotals.Count != 1 || model.TaxTotals[0].Subtotals.Count != 1 ||
            totals.PrepaidAmount?.Value is not (null or 0) || totals.PayableRoundingAmount?.Value is not (null or 0) ||
            net != totals.LineExtensionAmount.Value || net != model.Lines.Sum(l => l.LineExtensionAmount.Value) ||
            gross != totals.PayableAmount.Value) return false;

        var tax = model.TaxTotals[0];
        var group = tax.Subtotals[0];
        var category = group.TaxCategory;
        var vat = tax.TaxAmount.Value;
        if (group.TaxableAmount.Value != net || group.TaxAmount.Value != vat || net + vat != gross ||
            tax.TaxAmount.CurrencyCode != model.CurrencyCode ||
            category.Percent != invoice.GlobalTax || category.TaxScheme.Id.Content != invoice.GlobalTaxScheme ||
            model.Lines.Any(l => l.Item.ClassifiedTaxCategory.Id.Content != category.Id.Content ||
                l.Item.ClassifiedTaxCategory.Percent != category.Percent ||
                l.Item.ClassifiedTaxCategory.TaxScheme.Id.Content != category.TaxScheme.Id.Content)) return false;

        result = new(net, vat, gross, category.Id.Content, category.ExemptionReason);
        return true;
    }
}
