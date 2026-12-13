using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace beinx.pdf;

public sealed class PdfJsInterop(IJSRuntime jsRuntime, NavigationManager nav) : IPdfJsInterop, IAsyncDisposable
{
    private readonly Lazy<Task<IJSObjectReference>> preview = new(() =>
        jsRuntime.InvokeAsync<IJSObjectReference>("import", nav.ToAbsoluteUri("_content/beinx.pdf/preview.js").AbsoluteUri).AsTask());

    public async ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName,
        InvoiceLayout layout = InvoiceLayout.Layout2, bool showPaymentQrCode = false) =>
        await CreateUrl(InvoicePdf.Render(invoice, cultureName, layout, showPaymentQrCode));

    public async ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId,
        string xmlText, InvoiceLayout layout = InvoiceLayout.Layout2, bool showPaymentQrCode = false) =>
        await CreateUrl(await CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText, layout: layout, showPaymentQrCode: showPaymentQrCode));

    private async ValueTask<string> CreateUrl(byte[] bytes) =>
        await (await preview.Value).InvokeAsync<string>("createObjectUrl", bytes);

    public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
        InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Layout2, bool showPaymentQrCode = false) =>
        ValueTask.FromResult(new InvoiceDocument(invoice, cultureName,
            amounts ?? InvoiceConversion.Require(invoice, pdf: true), layout, showPaymentQrCode).Render());

    public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId,
        string xmlText, InvoiceConversion? amounts = null, InvoiceLayout layout = InvoiceLayout.Layout2, bool showPaymentQrCode = false) =>
        ValueTask.FromResult(new InvoiceDocument(invoice, cultureName,
            amounts ?? InvoiceConversion.Require(invoice, pdf: true), layout, showPaymentQrCode).RenderHybrid(hexId, xmlText));

    public ValueTask<string?> GetXmlString(byte[] pdfBytes) => ValueTask.FromResult(InvoiceAttachment.Read(pdfBytes));

    public async ValueTask DisposeAsync()
    {
        if (preview.IsValueCreated) await (await preview.Value).DisposeAsync();
    }
}
