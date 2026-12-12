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

        public async ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<byte[]>("createInvoicePdfBytes", PdfData(invoice), GetCultureName(cultureName));
        }

        public async ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<string>("createInvoicePdfA3", PdfData(invoice), GetCultureName(cultureName), hexId, xmlText);
        }

        public async ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<byte[]>("createInvoicePdfA3Bytes", PdfData(invoice), GetCultureName(cultureName), hexId, xmlText);
        }

        public async ValueTask<string?> GetXmlString(byte[] pdfBytes)
        {
            var module = await moduleTask.Value;
            return await module.InvokeAsync<string?>("getPdfXmlText", pdfBytes);
        }

        private static object PdfData(BlazorInvoiceDto invoice)
        {
            var amounts = InvoiceConversion.Require(invoice, pdf: true);
            return new
            {
                invoice.Id, invoice.IssueDate, invoice.DueDate, invoice.Note, invoice.InvoiceTypeCode,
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
