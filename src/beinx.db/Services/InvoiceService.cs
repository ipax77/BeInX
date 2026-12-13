using beinx.shared;
using beinx.shared.Interfaces;
using pax.XRechnung.NET;
using pax.XRechnung.NET.AnnotatedDtos;
using pax.XRechnung.NET.XmlModels;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace beinx.db.Services;

public partial class InvoiceService(IConfigService configService,
                                    IInvoiceRepository invoiceRepository,
                                    IPdfJsInterop pdfJsInterop,
                                    ISellerRepository sellerRepository,
                                    IBuyerRepository buyerRepository,
                                    IPaymentsRepository paymentsRepository) : IInvoiceService
{
    public async Task<ExportResult> ExportInvoice(int invoiceId)
    {
        try
        {
            var config = await configService.GetConfig();

            var invoiceInfo = await invoiceRepository.GetByIdAsync(invoiceId);
            ArgumentNullException.ThrowIfNull(invoiceInfo, nameof(invoiceInfo));
            var invoiceDto = invoiceInfo.Info.InvoiceDto;
            if (!invoiceDto.BuyerParty.HasEndpoint() || !invoiceDto.SellerParty.HasEndpoint())
                return new(null, "", "InvalidEndpoint");
            if (invoiceDto.PaymentMeans.PaymentMeansTypeCode is "30" or "58" && string.IsNullOrWhiteSpace(invoiceDto.PaymentMeans.Iban))
                return new(null, "", "AccountRequired");
            if (config.ExportType == ExportType.PdfA3) invoiceDto.EmbedPdf(null);
            var model = invoiceDto.OutputSnapshot();
            if (model.Totals.PayableAmount.Value != invoiceDto.PayableAmount)
                return new(null, "", "BalanceMismatch");
            var amounts = config.ExportType == ExportType.Xml ? null : InvoiceConversion.Require(invoiceDto, model, pdf: true);
            var xmlText = config.ExportType == ExportType.PdfA3 ? ZugferdMapper.Export(invoiceDto, model, config) : "";
            var pdfBytes = await GetPdfBytes(invoiceDto, config, xmlText, amounts, config.ShowPaymentQrCode && !invoiceInfo.IsPaid);

            var embed = config.ExportEmbedPdf && config.ExportType is ExportType.XmlAndPdf or ExportType.Pdf;
            if (embed)
            {
                var old = invoiceDto.AdditionalDocumentReferences.FirstOrDefault(d =>
                    d.FileName == "Invoice.pdf" && d.ExternalReference == null);
                invoiceDto.EmbedPdf(new DocumentReferenceAnnotationDto
                {
                    Id = old?.Id ?? Guid.NewGuid().ToString(), FileName = "Invoice.pdf",
                    MimeCode = "application/pdf", DocumentDescription = "PDF", Content = Convert.ToBase64String(pdfBytes)
                });
                model = invoiceDto.OutputSnapshot();
            }
            if (config.ExportType != ExportType.PdfA3)
                xmlText = await ExportUbl(model, config);

            // Archive exactly the XML sent to the renderer or included in the download.
            var finalizeResult = Archive(xmlText);
            if (config.ExportFinalize || embed)
            {
                var current = await CheckStoredInvoice(invoiceId, model);
                if (embed)
                {
                    current.Info.InvoiceDto.EmbedPdf(invoiceDto.AdditionalDocumentReferences.Single(d =>
                        d.FileName == "Invoice.pdf" && d.ExternalReference == null));
                    await invoiceRepository.UpdateAsync(invoiceId, current.Info);
                }
                if (config.ExportFinalize && current.FinalizeResult == null)
                    await invoiceRepository.FinalizeAsync(invoiceId, finalizeResult);
            }

            var fileNameWithoutExtension = $"{invoiceDto.SellerParty.DisplayName()}_{invoiceDto.Id}";
            fileNameWithoutExtension = SanitizeFileName(fileNameWithoutExtension);

            var fileName = config.ExportType switch
            {
                ExportType.Xml => fileNameWithoutExtension + ".xml",
                ExportType.Pdf => fileNameWithoutExtension + ".pdf",
                ExportType.XmlAndPdf => fileNameWithoutExtension + ".zip",
                ExportType.PdfA3 => fileNameWithoutExtension + ".pdf",
                _ => throw new NotSupportedException($"Export type {config.ExportType} is not supported.")
            };

            if (config.ExportType is ExportType.Pdf or ExportType.PdfA3)
            {
                return new(finalizeResult with { Blob = pdfBytes, MimeType = "application/pdf" }, fileName, null);
            }
            else if (config.ExportType == ExportType.Xml)
            {
                return new(finalizeResult with { MimeType = "application/xml" }, fileName, null);
            }
            else
            {
                var zipBytes = CreateZipFile(finalizeResult.Blob, pdfBytes, fileNameWithoutExtension);
                return new(finalizeResult with { Blob = zipBytes, MimeType = "application/zip" }, fileName, null);
            }
        }
        catch (NotSupportedException ex)
        {
            return new(null, "", ex.Message);
        }
        catch (Exception ex)
        {
            return new ExportResult(null, string.Empty, $"Error during export: {ex.Message}");
        }
    }

    private static async Task<string> ExportUbl(InvoiceModel model, AppConfigDto config)
    {
        if (!config.ExportValidate) return XmlInvoiceWriter.Serialize(model.ForUbl());
        if (string.IsNullOrEmpty(model.BusinessProcessId)) model = InvoiceForms.FromLegacy(model.ForUbl());
        var output = InvoiceWriter.Export(model, InvoiceTargets.XRechnung.V302.Ubl);
        if (output.Xml == null)
            throw new NotSupportedException("XML Schematron validation failed. " + new InvoiceDataException(output.Diagnostics).Message);
        if (!string.IsNullOrWhiteSpace(config.SchematronValidationUri))
        {
            var remote = await XmlInvoiceValidator.ValidateSchematron(output.Xml, new Uri(config.SchematronValidationUri));
            if (!remote.IsValid)
                throw new NotSupportedException($"XML Schematron validation failed. {remote.Error} " +
                    string.Join(Environment.NewLine, remote.Validations.Select(v => $"{v.Code}: {v.Message} ({v.Path})")));
        }
        return output.Xml;
    }

    private async Task<byte[]> GetPdfBytes(BlazorInvoiceDto invoiceDto, AppConfigDto config,
        string xmlText, InvoiceConversion? amounts, bool showPaymentQrCode) => config.ExportType switch
    {
        ExportType.Xml => [],
        ExportType.Pdf or ExportType.XmlAndPdf => await pdfJsInterop.CreateInvoicePdfBytes(invoiceDto, config.CultureName, amounts, config.PdfLayout, showPaymentQrCode),
        ExportType.PdfA3 => await pdfJsInterop.CreateInvoicePdfA3Bytes(invoiceDto, config.CultureName,
            GenerateHexDocumentId(), xmlText, amounts, config.PdfLayout, showPaymentQrCode),
        _ => throw new NotSupportedException($"Export type {config.ExportType} is not supported.")
    };

    private static string GenerateHexDocumentId()
    {
        byte[] bytes = new byte[16];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLower();
    }

    private static byte[] CreateZipFile(byte[] xmlBytes, byte[] pdfBytes, string fileNameWithoutExtension)
    {
        using var zipStream = new MemoryStream();
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, true))
        {
            var file1Entry = archive.CreateEntry(fileNameWithoutExtension + ".xml");
            using (var entryStream = file1Entry.Open())
            {
                entryStream.Write(xmlBytes, 0, xmlBytes.Length);
            }

            var file2Entry = archive.CreateEntry(fileNameWithoutExtension + ".pdf");
            using (var entryStream = file2Entry.Open())
            {
                entryStream.Write(pdfBytes, 0, pdfBytes.Length);
            }
        }
        zipStream.Position = 0;
        return zipStream.ToArray();
    }

    private static string SanitizeFileName(string fileName)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(fileName.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray());
        return cleaned.Replace(" ", "_").Trim();
    }

    public async Task<DocumentReferenceAnnotationDto?> AddReplaceOrDeletePdf(string? base64String, int invoiceId)
    {
        var invoice = await invoiceRepository.GetByIdAsync(invoiceId);
        if (invoice == null) return null;

        var pdf = invoice.Info.InvoiceDto.AdditionalDocumentReferences.FirstOrDefault(f => f.FileName == "Invoice.pdf" && f.MimeCode == "application/pdf" && f.ExternalReference == null);

        if (string.IsNullOrEmpty(base64String))
        {
            if (pdf is not null)
            {
                invoice.Info.InvoiceDto.AdditionalDocumentReferences.Remove(pdf);
                await invoiceRepository.UpdateAsync(invoiceId, invoice.Info);
            }
            return null;
        }

        if (pdf is null)
        {
            pdf = new DocumentReferenceAnnotationDto
            {
                Id = Guid.NewGuid().ToString(),
                MimeCode = "application/pdf",
                DocumentDescription = "PDF",
                FileName = "Invoice.pdf",
                Content = base64String
            };
            invoice.Info.InvoiceDto.AdditionalDocumentReferences.Add(pdf);
        }
        else
        {
            pdf.Content = base64String;
        }
        await invoiceRepository.UpdateAsync(invoiceId, invoice.Info);
        return pdf;
    }

    private static FinalizeResult Archive(string xml)
    {
        var bytes = Encoding.UTF8.GetBytes(xml);
        return new(DateTime.UtcNow, Convert.ToBase64String(SHA1.HashData(bytes)), bytes, "application/xml");
    }

    private async Task<InvoiceEntity> CheckStoredInvoice(int invoiceId, InvoiceModel output)
    {
        var invoice = await invoiceRepository.GetByIdAsync(invoiceId);
        ArgumentNullException.ThrowIfNull(invoice);
        var dto = invoice.Info.InvoiceDto;
        var source = dto.OutputSnapshot();
        if (source.CurrencyCode != output.CurrencyCode || source.Totals != output.Totals ||
            dto.PayableAmount != output.Totals.PayableAmount.Value || !source.TaxTotals.Equals(output.TaxTotals) ||
            !source.Lines.Equals(output.Lines))
            throw new InvalidOperationException("BalanceMismatch");
        return invoice;
    }

    public async Task<FinalizeResult> FinalizeInvoice(int invoiceId, XmlInvoice xmlInvoice)
    {
        var model = InvoiceForms.FromLegacy(xmlInvoice);
        var stored = await CheckStoredInvoice(invoiceId, model);
        if (stored.FinalizeResult != null) return stored.FinalizeResult;
        var result = Archive(await ExportUbl(model, await configService.GetConfig()));
        await invoiceRepository.FinalizeAsync(invoiceId, result);
        return result;
    }
}
