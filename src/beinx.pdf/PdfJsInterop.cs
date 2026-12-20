using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace beinx.pdf;

public sealed class PdfJsInterop(IJSRuntime jsRuntime, NavigationManager nav) : IPdfJsInterop, IAsyncDisposable
{
    private readonly Lazy<Task<IJSObjectReference>> preview = new(() =>
        jsRuntime.InvokeAsync<IJSObjectReference>("import", nav.ToAbsoluteUri("_content/beinx.pdf/preview.js").AbsoluteUri).AsTask());

    public ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdf(invoice, cultureName, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    public ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdfA3(invoice, cultureName, hexId, xmlText, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdfBytes(invoice, cultureName, amounts, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Classic, bool showPaymentQrCode = false) =>
        CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText, amounts, new InvoiceOptions { Layout = layout, ShowPaymentQrCode = showPaymentQrCode });

    public async ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName,
        InvoiceOptions options) =>
        await CreateUrl(InvoicePdf.RenderPreview(invoice, cultureName, options));

    public async ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId,
        string xmlText, InvoiceOptions options) =>
        await CreateUrl(await CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText, null, options));

    private async ValueTask<string> CreateUrl(byte[] bytes) =>
        await (await preview.Value).InvokeAsync<string>("createObjectUrl", bytes);

    public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
        InvoiceConversion? amounts, InvoiceOptions options) =>
        ValueTask.FromResult(new InvoiceDocument(invoice, cultureName,
            amounts ?? InvoiceConversion.Require(invoice, pdf: true), options).Render());

    public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId,
        string xmlText, InvoiceConversion? amounts, InvoiceOptions options) =>
        ValueTask.FromResult(new InvoiceDocument(invoice, cultureName,
            amounts ?? InvoiceConversion.Require(invoice, pdf: true), options).RenderHybrid(hexId, xmlText));

    public ValueTask<string?> GetXmlString(byte[] pdfBytes) => ValueTask.FromResult(InvoiceAttachment.Read(pdfBytes));

    public ValueTask<PdfInvoiceInspection> InspectInvoice(byte[] pdfBytes) =>
        ValueTask.FromResult(InvoiceAttachment.Inspect(pdfBytes));

    public async ValueTask DisposeAsync()
    {
        if (preview.IsValueCreated) await (await preview.Value).DisposeAsync();
    }
}
