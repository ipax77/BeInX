using beinx.shared;

namespace beinx.pdf;

/// <summary>Renders a plain invoice PDF without a browser or JavaScript runtime.</summary>
public static class InvoicePdf
{
    public static byte[] Render(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        Render(invoice, cultureName, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    public static byte[] Render(BlazorInvoiceDto invoice, string cultureName, InvoiceOptions options) =>
        new InvoiceDocument(invoice, cultureName, InvoiceConversion.Require(invoice, pdf: true), options).Render();
}
