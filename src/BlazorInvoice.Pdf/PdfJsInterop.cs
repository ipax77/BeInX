using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BlazorInvoice.Pdf
{
    public class PdfJsInterop : IAsyncDisposable, IPdfJsInterop
    {
        private readonly Lazy<Task<IJSObjectReference>> moduleTask;
        private static readonly HashSet<string> SupportedCultures = ["en", "fr", "es", "de"];

        public PdfJsInterop(IJSRuntime jsRuntime, NavigationManager nav)
        {
            var baseUri = nav.BaseUri;
            moduleTask = new(() => jsRuntime.InvokeAsync<IJSObjectReference>(
                "import", $"{baseUri}{JsModule.Path}").AsTask());
        }

        public async ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<string>("createInvoicePdf", PdfData(invoice), GetCultureName(cultureName));
        }

        public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName) =>
            CreateInvoicePdfBytes(invoice, cultureName, InvoiceConversion.Require(invoice, pdf: true));

        public async ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName, InvoiceConversion amounts)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<byte[]>("createInvoicePdfBytes", PdfData(invoice, amounts), GetCultureName(cultureName));
        }

        public async ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<string>("createInvoicePdfA3", PdfData(invoice), GetCultureName(cultureName), hexId, xmlText);
        }

        public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText) =>
            CreateInvoicePdfA3Bytes(invoice, cultureName, hexId, xmlText, InvoiceConversion.Require(invoice, pdf: true));

        public async ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText, InvoiceConversion amounts)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<byte[]>("createInvoicePdfA3Bytes", PdfData(invoice, amounts), GetCultureName(cultureName), hexId, xmlText);
        }

        public async ValueTask<string?> GetXmlString(byte[] pdfBytes)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<string?>("getPdfXmlText", pdfBytes);
        }

        private static object PdfData(BlazorInvoiceDto invoice, InvoiceConversion? amounts = null)
        {
            amounts ??= InvoiceConversion.Require(invoice, pdf: true);
            return new
            {
                invoice.Id, invoice.IssueDate, invoice.DueDate, invoice.InvoiceTypeCode,
                Note = string.Join("\n", new[] { invoice.Note, amounts.Exemption }.Where(s => !string.IsNullOrWhiteSpace(s))),
                invoice.DocumentCurrencyCode, invoice.AdditionalDocumentReferences, invoice.BuyerParty.BuyerReference,
                invoice.SellerParty, invoice.BuyerParty, invoice.PaymentMeans, invoice.PaymentTermsNote,
                invoice.InvoiceLines, invoice.GlobalTax, invoice.GlobalTaxCategory, invoice.GlobalTaxScheme,
                LocalTaxNumber = invoice.SellerParty.LocalTaxNumber(),
                NetAmount = amounts.Net, TaxAmount = amounts.Vat, PayableAmount = amounts.Gross
            };
        }

        private static string GetCultureName(string cultureName)
        {
            var baseCulture = cultureName.Split('-')[0];
            return SupportedCultures.Contains(baseCulture) ? baseCulture : "en";
        }

        public async ValueTask DisposeAsync()
        {
            if (moduleTask.IsValueCreated)
            {
                var module = await moduleTask.Value;
                await module.DisposeAsync();
            }
        }
    }
}
