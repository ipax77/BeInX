using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BlazorInvoice.Pdf;

// Keep the original API. Only the two browser preview methods need JavaScript.
public sealed class PdfJsInterop(IJSRuntime jsRuntime, NavigationManager nav) : IPdfJsInterop, IAsyncDisposable
{
    private readonly Lazy<Task<IJSObjectReference>> preview = new(() =>
        jsRuntime.InvokeAsync<IJSObjectReference>("import", nav.ToAbsoluteUri("_content/beinx.pdf/preview.js").AbsoluteUri).AsTask());

    public async ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName) =>
        await CreateUrl(await CreateInvoicePdfBytes(invoice, cultureName));

    public async ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText) =>
        await CreateUrl(await CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText));

    private async ValueTask<string> CreateUrl(byte[] bytes) =>
        await (await preview.Value).InvokeAsync<string>("createObjectUrl", bytes);

    public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName) =>
        CreateInvoicePdfBytes(invoice, cultureName, InvoiceConversion.Require(invoice, pdf: true));

    public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName, InvoiceConversion amounts) =>
        ValueTask.FromResult(new InvoiceDocument(invoice, cultureName, amounts).Render());

    public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText) =>
        CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText, InvoiceConversion.Require(invoice, pdf: true));

    public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId,
        string xmlText, InvoiceConversion amounts) =>
        ValueTask.FromResult(new InvoiceDocument(invoice, cultureName, amounts).RenderHybrid(hexId, xmlText));

    public ValueTask<string?> GetXmlString(byte[] pdfBytes) => ValueTask.FromResult(InvoiceAttachment.Read(pdfBytes));

    public async ValueTask DisposeAsync()
    {
        if (preview.IsValueCreated) await (await preview.Value).DisposeAsync();
    }
}
