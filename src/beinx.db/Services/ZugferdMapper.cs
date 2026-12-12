using beinx.shared;
using pax.XRechnung.NET;
using pax.XRechnung.NET.BaseDtos;

namespace beinx.db.Services;

public static class ZugferdMapper
{
    public static InvoiceValidationResult ValidateZugferdXml(string xmlText) => ZugferdXmlValidator.Validate(xmlText);

    public static string MapToZugferd(BlazorInvoiceDto invoice)
    {
        InvoiceConversion.Require(invoice);
        if (!invoice.SellerParty.HasEndpoint() || !invoice.BuyerParty.HasEndpoint())
            throw new NotSupportedException("InvalidEndpoint");

        var model = new BlazorInvoiceMapper().ToXml(invoice);
        try { return ZugferdXmlWriter.Serialize(model); }
        catch (NotSupportedException ex) { throw new NotSupportedException("ConversionUnavailable", ex); }
    }

    public static BlazorInvoiceDto MapFromZugferd(string xmlText) =>
        MapFromZugferd(ZugferdXmlReader.Read(xmlText));

    public static BlazorInvoiceDto MapFromZugferd(ZugferdReadResult result)
    {
        if (!result.IsSuccess || result.Invoice is not { PaymentInstructions.Count: 1 } model)
            throw new NotSupportedException("ConversionUnavailable");

        var dto = new BlazorInvoiceMapper().FromXml(model);
        // CII permits an absent process ID. BeInX's UBL export uses the XRechnung process.
        if (string.IsNullOrEmpty(dto.ProfileId)) dto.ProfileId = new BlazorInvoiceDto().ProfileId;
        foreach (var line in dto.InvoiceLines) line.Description ??= string.Empty;
        // Older BeInX files put the second street line in LineThree and omitted LineTwo.
        RestoreLegacyAddress(dto.BuyerParty);
        RestoreLegacyAddress(dto.SellerParty);
        InvoiceConversion.Require(dto);
        return dto;
    }

    private static void RestoreLegacyAddress(PartyDetails party)
    {
        if (party.AdditionalStreetName == null && party.AddressLine != null)
        {
            party.AdditionalStreetName = party.AddressLine;
            party.AddressLine = null;
        }
    }
}
