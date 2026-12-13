namespace beinx.shared.Interfaces;

public interface IPdfJsInterop
{
    ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Layout2);
    ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceLayout layout = InvoiceLayout.Layout2);
    ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Layout2);
    ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Layout2);
    ValueTask<string?> GetXmlString(byte[] pdfBytes);
}
