using beinx.shared;
using pax.XRechnung.NET;

namespace beinx.db.Services;

public static class ZugferdMapper
{
    public static InvoiceValidationResult ValidateZugferdXml(string xmlText) => ZugferdXmlValidator.Validate(xmlText);

    // Previews and the existing unchecked 2.3.3 export setting do not run Schematron.
    public static string MapToZugferd(BlazorInvoiceDto invoice) =>
        Preview(invoice, invoice.OutputSnapshot(), InvoiceTargets.Zugferd.V233.En16931);

    public static string Preview(BlazorInvoiceDto invoice, InvoiceModel model, InvoiceTarget target)
    {
        Check(invoice, model);
        try { return System.Text.Encoding.UTF8.GetString(ZugferdXmlWriter.SerializeModelUtf8(model, target)); }
        catch (NotSupportedException ex) { throw new NotSupportedException("ConversionUnavailable", ex); }
    }

    private static void Check(BlazorInvoiceDto invoice, InvoiceModel model)
    {
        InvoiceConversion.Require(invoice, model);
        if (!invoice.SellerParty.HasEndpoint() || !invoice.BuyerParty.HasEndpoint())
            throw new NotSupportedException("InvalidEndpoint");
    }

    internal static string Export(BlazorInvoiceDto invoice, InvoiceModel model, AppConfigDto config)
    {
        var target = config.ZugferdRelease.Target();
        if (!config.ExportValidate && config.ZugferdRelease == ZugferdRelease.V233)
            return Preview(invoice, model, target);
        Check(invoice, model);
        var result = InvoiceWriter.Export(model, target);
        return result.Xml ?? throw new NotSupportedException("ZUGFeRD XML validation failed. " +
            new InvoiceDataException(result.Diagnostics).Message);
    }

    public static BlazorInvoiceDto MapFromZugferd(string xmlText)
    {
        var read = InvoiceReader.ReadModel(xmlText, InvoiceTargets.Zugferd.V233.En16931);
        if (!read.IsSuccess) throw new NotSupportedException("ConversionUnavailable");
        return InvoiceSnapshots.OpenSource(xmlText, read);
    }

    public static BlazorInvoiceDto MapFromZugferd(ZugferdReadResult result)
    {
        if (!result.IsSuccess || result.Invoice == null) throw new NotSupportedException("ConversionUnavailable");
        var dto = InvoiceSnapshots.Project(result.Invoice, InvoiceTargets.Zugferd.V233.En16931);
        InvoiceConversion.Require(dto);
        return dto;
    }
}
