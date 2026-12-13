using beinx.shared;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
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

    private string xmlTextInput = string.Empty;
    private InvoiceImportResult? importResult;
    private InputFile? inputFile;

    private bool isLoading = false;
    private string? pendingXml;
    private InvoiceTarget[] candidates = [];

    private void ClearResult()
    {
        importResult = null;
        pendingXml = null;
        candidates = [];
    }

    private void Reset()
    {
        xmlTextInput = string.Empty;
        ClearResult();
        isLoading = false;
    }

    private async Task LoadFile(InputFileChangeEventArgs e)
    {
        ClearResult();
        isLoading = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            var file = e.File;
            if (file is null)
            {
                ToastService.ShowError(Loc["No file selected."]);
                return;
            }

            // Determine file type
            var fileName = file.Name.ToLowerInvariant();
            using var stream = new MemoryStream();
            await file.OpenReadStream(maxAllowedSize: 5 * 1024 * 1024).CopyToAsync(stream);
            stream.Position = 0;

            if (fileName.EndsWith(".json"))
            {
                stream.Position = 0;
                var dto = await JsonSerializer.DeserializeAsync<BlazorInvoiceDto>(stream, InvoiceJson.Options);
                await ValidateJson(dto);
            }
            else if (fileName.EndsWith(".xml"))
            {
                var xml = Encoding.UTF8.GetString(stream.ToArray());
                await ValidateXml(xml);
            }
            else if (fileName.EndsWith(".pdf"))
            {
                var pdfBytes = stream.ToArray();
                var extractedXml = await PdfJsInterop.GetXmlString(pdfBytes);
                await ValidateXml(extractedXml);
            }
            else
            {
                ToastService.ShowError("Unsupported file type. Please choose .xml or .pdf.");
            }
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Failed to load file: " + ex.Message);
        }
        finally
        {
            isLoading = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ValidateText()
    {
        ClearResult();
        if (string.IsNullOrEmpty(xmlTextInput))
        {
            return;
        }
        isLoading = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            if (xmlTextInput.StartsWith('{'))
            {
                var dto = JsonSerializer.Deserialize<BlazorInvoiceDto>(xmlTextInput, InvoiceJson.Options);
                await ValidateJson(dto);
            }
            else
            {
                await ValidateXml(xmlTextInput);
            }
        }
        catch (Exception ex)
        {
            ToastService.ShowError("Failed to load file: " + ex.Message);
        }
        finally
        {
            isLoading = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ValidateJson(BlazorInvoiceDto? dto)
    {
        if (dto is null)
        {
            importResult = new InvoiceImportResult { Message = "Failed reading json data." };
            return;
        }

        var xmlInvoice = dto.Source == null ? new BlazorInvoiceMapper().ToXml(dto) : dto.Snapshot().ForUbl();
        var result = await XmlInvoiceValidator.ValidateSchematron(xmlInvoice);
        if (!SetValidationResult(result)) return;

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

    private Task ValidateXml(string? xml)
    {
        ClearResult();
        if (string.IsNullOrWhiteSpace(xml))
        {
            importResult = new() { Message = "Failed getting xml data" };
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

    private Task SelectSource(InvoiceTarget target)
    {
        if (pendingXml is { } xml && candidates.Contains(target))
            AcceptSource(xml, InvoiceReader.ReadModel(xml, target));
        return Task.CompletedTask;
    }

    private void AcceptSource(string xml, InvoiceModelResult read)
    {
        importResult = null;
        if (read.Validation == null)
        {
            importResult = new() { Message = "Unknown xml format." };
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
            importResult = new() { SchemaResult = read.Validation, Message = "ConversionUnavailable" };
        }
    }

    private bool SetValidationResult(InvoiceValidationResult result)
    {
        importResult = new InvoiceImportResult { SchemaResult = result };
        if (!result.IsValid)
        {
            importResult.Message = "ValFailed";
            ToastService.ShowError(Loc[importResult.Message]);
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
        importResult.Message = "XML parsed and validated successfully.";
        // An unavailable alternate preview must not block a valid UBL import.
        if (InvoiceConversion.TryGet(dto, model, false, out _) &&
            dto.SellerParty.HasEndpoint() && dto.BuyerParty.HasEndpoint())
        {
            var target = dto.Source?.Target is { IsUbl: false } source ? source : InvoiceTargets.Zugferd.V233.En16931;
            importResult.ZXmlText = InvoiceWriter.Export(model, target).Xml ?? "";
        }
    }

    private async Task Import()
    {
        if (importResult?.InvoiceDto == null || importResult.SchemaResult?.IsValid != true)
        {
            ToastService.ShowError("No invoice to import.");
            return;
        }

        var result = await InvoiceService.ImportInvoice(importResult.InvoiceDto);
        if (!string.IsNullOrEmpty(result.Error))
        {
            ToastService.ShowError(result.Error);
        }
        else
        {
            ToastService.ShowSuccess(Loc["Invoice saved successfully."]);
        }
    }
}
