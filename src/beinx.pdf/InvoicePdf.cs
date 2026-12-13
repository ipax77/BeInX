using beinx.shared;

namespace beinx.pdf;

/// <summary>Renders a plain invoice PDF without a browser or JavaScript runtime.</summary>
public static class InvoicePdf
{
    public static byte[] Render(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Layout2, bool showPaymentQrCode = false) =>
        new InvoiceDocument(invoice, cultureName, InvoiceConversion.Require(invoice, pdf: true), layout, showPaymentQrCode).Render();
}
