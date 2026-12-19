namespace beinx.shared.Interfaces;

public interface IPdfJsInterop
{
    ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName, InvoiceOptions options);
    ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceOptions options);
    ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
        InvoiceConversion? amounts, InvoiceOptions options);
    ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceConversion? amounts, InvoiceOptions options);

    ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdf(invoice, cultureName, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdfA3(invoice, cultureName, hexId, xmlText, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdfBytes(invoice, cultureName, amounts, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText, amounts, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    ValueTask<string?> GetXmlString(byte[] pdfBytes);
    ValueTask<PdfInvoiceInspection> InspectInvoice(byte[] pdfBytes);
}
