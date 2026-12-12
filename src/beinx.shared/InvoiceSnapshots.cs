using pax.XRechnung.NET;
using pax.XRechnung.NET.BaseDtos;
using pax.XRechnung.NET.Invoicing;
using pax.XRechnung.NET.XmlModels;

namespace beinx.shared;

public enum ZugferdRelease { V233, V26 }

// The original XML and its selected release travel with the form through autosave and backup.
// The cached form is never serialized or used as the editable instance.
public sealed record InvoiceSource(int Version, string Format, string Xml)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public InvoiceTarget Target => (Version, Format) switch
    {
        (1, "ubl-3.0.2") => InvoiceTargets.XRechnung.V302.Ubl,
        (1, "zugferd-2.3.3") => InvoiceTargets.Zugferd.V233.En16931,
        (1, "zugferd-2.6") => InvoiceTargets.Zugferd.V26.En16931,
        _ => throw new NotSupportedException("ConversionUnavailable")
    };
}

public sealed class InvoiceDataException(IReadOnlyList<InvoiceDiagnostic> findings)
    : InvalidOperationException(string.Join(Environment.NewLine, findings.Select(d => $"{d.Code} ({d.Path}) {d.Message}")))
{
    public IReadOnlyList<InvoiceDiagnostic> Findings { get; } = findings;
}

public static class InvoiceSnapshots
{
    public static XmlInvoice ForUbl(this InvoiceModel snapshot)
    {
        var unsupported = InvoiceMetadata.For(InvoiceTargets.XRechnung.V302.Ubl).Check(snapshot)
            .Where(item => item.Code == "INV-UNSUPPORTED").ToArray();
        if (unsupported.Length != 0) throw new InvoiceDataException(unsupported);
        var ubl = InvoiceForms.ToLegacy(snapshot);
        // A CII source may omit the process. Supply the existing BeInX default only on UBL output.
        if (string.IsNullOrEmpty(ubl.ProfileId)) ubl.ProfileId = new BlazorInvoiceDto().ProfileId;
        return ubl;
    }

    // Older records may predate draft input requirements. Let the selected XML validator
    // report their actual rule violations. Never bypass source or declaration checks.
    public static InvoiceModel OutputSnapshot(this BlazorInvoiceDto dto)
    {
        try { return dto.Snapshot(); }
        catch (InvoiceDataException) when (!dto.HasDeclaredAmounts())
        {
            return InvoiceForms.FromLegacy(new BlazorInvoiceMapper().ToXml(dto));
        }
    }

    public static InvoiceTarget Target(this ZugferdRelease release) => release switch
    {
        ZugferdRelease.V233 => InvoiceTargets.Zugferd.V233.En16931,
        ZugferdRelease.V26 => InvoiceTargets.Zugferd.V26.En16931,
        _ => throw new NotSupportedException("ConversionUnavailable")
    };

    public static BlazorInvoiceDto OpenSource(string xml, InvoiceModelResult read)
    {
        if (!read.IsSuccess || read.Model == null || read.Source == null)
            throw new InvoiceDataException(read.Diagnostics);
        var target = read.Source;
        var source = new InvoiceSource(1, target.IsUbl ? "ubl-3.0.2" : $"zugferd-{target.Version}", xml);
        if (source.Target != target) throw new NotSupportedException("ConversionUnavailable");
        var form = Open(read.Model, target);
        var dto = Project(InvoiceForms.ToLegacy(read.Model), target);
        dto.Source = source;
        dto.OriginalForm = (source, form);
        if (!target.IsUbl) InvoiceConversion.Require(dto, read.Model);
        return dto;
    }

    private static InvoiceForm<BlazorInvoiceDto> Open(InvoiceModel model, InvoiceTarget target) =>
        InvoiceForms.Open(model, xml => Project(xml, target), new BlazorInvoiceMapper().ToXml);

    public static BlazorInvoiceDto Project(XmlInvoice xml, InvoiceTarget target)
    {
        var dto = new BlazorInvoiceMapper().FromXml(xml);
        if (!target.IsUbl)
        {
            if (string.IsNullOrEmpty(dto.ProfileId)) dto.ProfileId = new BlazorInvoiceDto().ProfileId;
            foreach (var line in dto.InvoiceLines) line.Description ??= string.Empty;
            RestoreLegacyAddress(dto.BuyerParty);
            RestoreLegacyAddress(dto.SellerParty);
        }
        return dto;
    }

    // Early BeInX CII files placed the second street line in LineThree.
    private static void RestoreLegacyAddress(PartyDetails party)
    {
        if (party.AdditionalStreetName == null && party.AddressLine != null)
        {
            party.AdditionalStreetName = party.AddressLine;
            party.AddressLine = null;
        }
    }

    public static InvoiceModel Snapshot(this BlazorInvoiceDto dto)
    {
        if (dto.Source is { } source)
        {
            if (dto.OriginalForm is not { } cached || cached.Source != source)
            {
                var read = InvoiceReader.ReadModel(source.Xml, source.Target);
                if (!read.IsSuccess || read.Model == null) throw new InvoiceDataException(read.Diagnostics);
                cached = (source, Open(read.Model, source.Target));
                dto.OriginalForm = cached;
            }
            if (!cached.Form.Data.SameFinancialFields(dto))
                throw new InvalidOperationException("DeclaredAmountsLocked");
            return Require(cached.Form.Build(dto));
        }
        if (!dto.HasDeclaredAmounts()) return Require(InvoiceForms.Calculate(dto));
        // Older DTOs lack source metadata. Preserve the existing declarations in their own right.
        return InvoiceForms.FromLegacy(new BlazorInvoiceMapper().ToXml(dto));
    }

    private static InvoiceModel Require(InvoiceModelResult result) =>
        result.IsSuccess && result.Model != null ? result.Model : throw new InvoiceDataException(result.Diagnostics);
}
