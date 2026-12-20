using beinx.shared;
using Microsoft.AspNetCore.Components.Forms;
using pax.XRechnung.NET;
using pax.XRechnung.NET.XmlModels;
using System.Text;
using System.Text.Json;

namespace beinx.web;

public partial class InvoiceImportComponent
{
    private class InvoiceImportResult
    {
        public string XmlText { get; set; } = string.Empty;
        public string ZXmlText { get; set; } = string.Empty;
        public string JsonText { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public InvoiceValidationResult? SchemaResult { get; set; }
        public XmlInvoice? XmlInvoice { get; set; }
        public BlazorInvoiceDto? InvoiceDto { get; set; }
    }

    private const int FileLimit = 5 * 1024 * 1024;
    private string xmlTextInput = string.Empty;
    private InvoiceImportResult? importResult;
    private PdfInvoiceInspection? inspection;
    private string? pendingXml;
    private InvoiceTarget[] candidates = [];
    private InvoiceTarget? selectedSource;
    private int inputVersion;
    private int filePickerKey;
    private bool isLoading;
    private bool isSaving;
    private bool Confirmed { get; set; }
    private bool NeedsReview => inspection?.RequiresConfirmation == true;
    private bool IsEligible => importResult is { InvoiceDto: not null, SchemaResult.IsValid: true }
        && (pendingXml == null || selectedSource != null);
    private bool CanImport => !isLoading && !isSaving && IsEligible && (!NeedsReview || Confirmed);

    private void ClearResult()
    {
        inputVersion++;
        isLoading = false;
        ClearValidation();
    }

    private void ClearValidation()
    {
        importResult = null;
        pendingXml = null;
        selectedSource = null;
        candidates = [];
        inspection = null;
        Confirmed = false;
    }

    private void Reset()
    {
        xmlTextInput = string.Empty;
        filePickerKey++;
        ClearResult();
    }

    private Task LoadFile(InputFileChangeEventArgs e)
    {
        ClearResult();
        xmlTextInput = string.Empty;
        var file = e.File;
        var extension = Path.GetExtension(file.Name).ToLowerInvariant();
        if (extension is not (".json" or ".xml" or ".pdf") || file.Size > FileLimit)
        {
            importResult = new() { Message = file.Size > FileLimit ? "ImportTooLarge" : "ImportUnsupported" };
            return Task.CompletedTask;
        }

        return ProcessInput(extension, file);
    }

    private async Task EditText()
    {
        filePickerKey++;
        ClearResult();
        if (string.IsNullOrWhiteSpace(xmlTextInput)) return;
        var version = inputVersion;
        await Task.Delay(300);
        if (version == inputVersion)
            await ProcessInput(xmlTextInput.TrimStart().StartsWith('{') ? ".json" : ".xml", null);
    }

    private async Task ProcessInput(string extension, IBrowserFile? file)
    {
        var version = inputVersion;
        isLoading = true;
        try
        {
            var text = xmlTextInput;
            if (file != null)
            {
                await using var input = file.OpenReadStream(FileLimit);
                using var stream = new MemoryStream();
                await input.CopyToAsync(stream);
                if (version != inputVersion) return;
                if (extension == ".pdf")
                {
                    var result = await PdfJsInterop.InspectInvoice(stream.ToArray());
                    if (version == inputVersion) await ValidatePdf(result);
                    return;
                }
                text = Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length).TrimStart('\uFEFF');
            }

            if (extension == ".json")
                await ValidateJson(JsonSerializer.Deserialize<BlazorInvoiceDto>(text, InvoiceJson.Options));
            else
                await ValidateXml(text);
        }
        catch (Exception ex)
        {
            if (version != inputVersion) return;
            var message = extension switch
            {
                ".pdf" => "ImportUnreadablePdf",
                ".json" => "ImportInvalidJson",
                _ => "ImportInvalidXml"
            };
            importResult = new() { Message = message, Details = ex.Message };
        }
        finally
        {
            if (version == inputVersion) isLoading = false;
        }
    }

    private Task ValidatePdf(PdfInvoiceInspection result) => ReadInvoice(result.Xml, result);

    private Task ValidateXml(string? xml) => ReadInvoice(xml, null);

    private Task ReadInvoice(string? xml, PdfInvoiceInspection? pdf)
    {
        ClearValidation();
        inspection = pdf;
        if (string.IsNullOrWhiteSpace(xml))
        {
            importResult = new() { Message = pdf == null ? "ImportInvalidXml" : "ImportMissingXml" };
            return Task.CompletedTask;
        }
        var read = InvoiceReader.ReadModel(xml);
        if (read.Diagnostics.Any(d => d.Code == "INV-AMBIGUOUS"))
        {
            candidates = read.Candidates.Where(t => t.Format == InvoiceFormat.ZugferdEn16931).ToArray();
            if (candidates.Length > 0)
            {
                pendingXml = xml;
                return Task.CompletedTask;
            }
        }
        AcceptSource(xml, read);
        return Task.CompletedTask;
    }

    private async Task ValidateJson(BlazorInvoiceDto? dto)
    {
        if (dto is null)
        {
            importResult = new InvoiceImportResult { Message = "ImportInvalidJson" };
            return;
        }

        var xmlInvoice = dto.Source == null ? new BlazorInvoiceMapper().ToXml(dto) : dto.Snapshot().ForUbl();
        var version = inputVersion;
        var result = await XmlInvoiceValidator.ValidateSchematron(xmlInvoice);
        if (version != inputVersion || !SetValidationResult(result)) return;

        if (dto.Source == null)
        {
            // Restore local display fields after the XML round trip.
            var validated = new BlazorInvoiceMapper().FromXml(xmlInvoice);
            validated.SellerParty.PdfSubtitle = dto.SellerParty.PdfSubtitle;
            validated.PaymentMeans.BankName = dto.PaymentMeans.BankName;
            dto = validated;
        }
        CompleteValidation(dto);
    }

    private Task SelectSource(InvoiceTarget target)
    {
        if (!isSaving && pendingXml is { } xml && candidates.Contains(target))
        {
            Confirmed = false;
            selectedSource = target;
            AcceptSource(xml, InvoiceReader.ReadModel(xml, target));
        }
        return Task.CompletedTask;
    }

    private void AcceptSource(string xml, InvoiceModelResult read)
    {
        importResult = null;
        if (read.Validation == null)
        {
            importResult = new() { Message = "ImportInvalidXml", Details = string.Join(" ", read.Diagnostics.Select(d => d.Message)) };
            return;
        }
        if (!SetValidationResult(read.Validation)) return;
        if (!read.IsSuccess || read.Source?.Format is not (InvoiceFormat.XRechnungUbl or InvoiceFormat.ZugferdEn16931))
        {
            importResult!.Message = "MappingFailed";
            importResult.Details = string.Join(" ", read.Diagnostics.Select(d => $"{d.Code} {d.Path} {d.Message}"));
            return;
        }
        try
        {
            CompleteValidation(InvoiceSnapshots.OpenSource(xml, read));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            importResult = new() { SchemaResult = read.Validation, Message = "ConversionUnavailable", Details = ex.Message };
        }
    }

    private bool SetValidationResult(InvoiceValidationResult result)
    {
        importResult = new InvoiceImportResult { SchemaResult = result };
        if (!result.IsValid)
        {
            importResult.Message = "ValFailed";
            return false;
        }
        return true;
    }

    private void CompleteValidation(BlazorInvoiceDto dto)
    {
        var model = dto.Snapshot();
        importResult!.XmlInvoice = model.ForUbl();
        importResult.XmlText = XmlInvoiceWriter.Serialize(importResult.XmlInvoice);
        importResult.JsonText = JsonSerializer.Serialize(dto, new JsonSerializerOptions(InvoiceJson.Options) { WriteIndented = true });
        importResult.InvoiceDto = dto;
        // An unavailable alternate preview must not block a valid UBL import.
        if (InvoiceConversion.TryGet(dto, model, false, out _) &&
            dto.SellerParty.HasEndpoint() && dto.BuyerParty.HasEndpoint())
        {
            var target = dto.Source?.Target is { IsUbl: false } source ? source : InvoiceTargets.Zugferd.V233.En16931;
            importResult.ZXmlText = InvoiceWriter.Export(model, target).Xml ?? "";
        }
    }

    private string ValidationSummary(ValidationMessage entry)
    {
        if (entry.Code is { Length: > 0 } code && Loc[code] is { ResourceNotFound: false } localized)
            return localized.Value;

        // Keep the full rule identifier and path in the expandable details.
        var text = entry.Message.Trim();
        var end = text.IndexOf(']');
        if (text.StartsWith('[') && end > 0 && end < text.Length - 1)
            text = text[(end + 1)..].TrimStart(' ', '-');
        return text;
    }

    private string FindingLabel(PdfInvoiceFinding finding) => finding.BusinessTerm switch
    {
        "BT-1" => Loc["InvoiceId"],
        "BT-2" => Loc["Issue Date"],
        "BT-9" => Loc["Due Date"],
        "BT-10" => Loc["Buyer Reference"],
        "BT-27" => Loc["Seller"],
        "BT-44" => Loc["Buyer"],
        "BT-31" => Loc["ImportSellerVat"],
        "BT-32" => Loc["LocalTax"],
        "BT-83" => Loc["ImportPaymentReference"],
        "BT-84" => "IBAN",
        "BT-86" => "BIC",
        "BT-109" => Loc["Amount (tax exclusive)"],
        "BT-110" => Loc["ImportVatAmount"],
        "BT-112" => Loc["Amount (tax inclusive)"],
        "BT-115" => Loc["AmountDue"],
        _ => finding.Name
    };

    private async Task Import()
    {
        if (!CanImport)
        {
            ToastService.ShowError(Loc["No invoice to import."]);
            return;
        }

        isSaving = true;
        try
        {
            var result = await InvoiceService.ImportInvoice(importResult!.InvoiceDto!);
            if (!string.IsNullOrEmpty(result.Error))
                ToastService.ShowError(result.Error);
            else
                ToastService.ShowSuccess(Loc["Invoice saved successfully."]);
        }
        finally
        {
            isSaving = false;
        }
    }
}
