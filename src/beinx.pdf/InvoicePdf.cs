using beinx.shared;

namespace beinx.pdf;

/// <summary>Renders a plain invoice PDF without a browser or JavaScript runtime.</summary>
public static class InvoicePdf
{
    public static byte[] Render(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        Render(invoice, cultureName, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    public static byte[] Render(BlazorInvoiceDto invoice, string cultureName, InvoiceOptions options) =>
        new InvoiceDocument(invoice, cultureName, InvoiceConversion.Require(invoice, pdf: true), options).Render();

    /// <summary>Allows the editor to display an empty draft without creating an invoice line.</summary>
    public static byte[] RenderPreview(BlazorInvoiceDto invoice, string cultureName, InvoiceOptions options) =>
        InvoiceConversion.CanPreviewEmptyDraft(invoice)
            ? new InvoiceDocument(invoice, cultureName, new(0, 0, 0, invoice.GlobalTaxCategory, invoice.ExemptionReason), options).Render()
            : Render(invoice, cultureName, options);
}
