using Microsoft.AspNetCore.Components.Forms;
using pax.XRechnung.NET;
using pax.XRechnung.NET.Invoicing;
using beinx.shared;
using System.Xml.Schema;

namespace beinx.web;

public partial class InvoiceEditComponent
{
    private ValidationMessageStore? findings;
    private InvoiceTarget ValidationTarget => validationFormat == ValidationFormat.XRechnung
        ? InvoiceTargets.XRechnung.V302.Ubl : release.Target();

    protected override void UpdateEditContext()
    {
        base.UpdateEditContext();
        CancelPreview();
        previewOptions = InvoiceConversion.PreviewOptions(CurrentDraft.Data.InvoiceDto);
        findings = new(EditContext);
        invoiceValidationResult = null;
    }

    private void ClearFindings()
    {
        findings?.Clear();
        EditContext?.NotifyValidationStateChanged();
    }

    private void CheckTarget()
    {
        try
        {
            var model = CurrentDraft.Data.InvoiceDto.Snapshot();
            ShowFindings(InvoiceMetadata.For(ValidationTarget).Check(model));
        }
        catch (InvoiceDataException ex) { ShowFindings(ex.Findings); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException or ArithmeticException)
        {
            // Keep unfinished inputs available to autosave. Explicit validation reports the error.
            ClearFindings();
        }
    }

    private void ToggleValidation()
    {
        ShowValidation = !ShowValidation;
        if (ShowValidation) CheckTarget();
        else ClearFindings();
    }

    private string Describe(InvoiceDiagnostic item)
    {
        var hint = Loc[item.Code];
        return hint.ResourceNotFound ? $"{Loc["CheckInvoiceField", item.Path]} — {item.Message}" : hint.Value;
    }

    private InvoiceValidationResult ShowFindings(IReadOnlyList<InvoiceDiagnostic> items)
    {
        findings?.Clear();
        var rows = new List<pax.XRechnung.NET.ValidationMessage>();
        foreach (var item in items)
        {
            var error = item.Severity == "error";
            var code = item.RuleId ?? item.Code;
            var text = Describe(item);
            if (error && Field(item) is { } field) findings?.Add(field, $"{code} · {text}");
            rows.Add(new(null!, text, error ? XmlSeverityType.Error : XmlSeverityType.Warning)
            {
                Code = code, Path = item.XmlPath ?? item.Path, RuleSeverity = item.Severity
            });
        }
        EditContext.NotifyValidationStateChanged();
        return new(rows) { Conformity = ValidationTarget.ToString() };
    }

    private FieldIdentifier? Field(InvoiceDiagnostic item)
    {
        var dto = CurrentDraft.Data.InvoiceDto;
        var path = item.Path;
        if (item.Term == InvoiceFields.BuyerReferences || path.StartsWith("BuyerReferences", StringComparison.Ordinal))
            return new(dto.BuyerParty, nameof(dto.BuyerParty.BuyerReference));
        if (path.EndsWith(".ExemptionReason", StringComparison.Ordinal)) return new(dto, nameof(dto.ExemptionReason));
        if (path.EndsWith(".Vat", StringComparison.Ordinal)) return new(dto, nameof(dto.GlobalTax));
        if (path.StartsWith("Lines[", StringComparison.Ordinal) && path.IndexOf(']') is var end && end > 6 &&
            int.TryParse(path.AsSpan(6, end - 6), out var index) && index >= 0 && index < dto.InvoiceLines.Count)
        {
            var name = path[(end + 1)..].TrimStart('.');
            return new(dto.InvoiceLines[index], name == "UnitCode" ? "QuantityCode" : name);
        }
        return path switch
        {
            "Number" => new(dto, nameof(dto.Id)),
            "CurrencyCode" => new(dto, nameof(dto.DocumentCurrencyCode)),
            "IssueDate" or "DueDate" or "InvoiceTypeCode" => new(dto, path),
            _ => null
        };
    }
}
