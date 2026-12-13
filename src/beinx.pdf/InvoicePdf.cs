using beinx.shared;

namespace BlazorInvoice.Pdf;

public enum InvoiceLayout
{
    Layout1,
    Layout2
}

/// <summary>Renders a plain invoice PDF without a browser or JavaScript runtime.</summary>
public static class InvoicePdf
{
    public static byte[] Render(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Layout1) =>
        new InvoiceDocument(invoice, cultureName, InvoiceConversion.Require(invoice, pdf: true), layout).Render();
}
