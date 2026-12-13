using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Serialization;
using pax.XRechnung.NET.AnnotatedDtos;
using pax.XRechnung.NET.BaseDtos;
using pax.XRechnung.NET.XmlModels;

namespace beinx.shared;

public static class PartyExtensions
{
    public static string AccountLabel(this BlazorPaymentAnnotationDto payment)
    {
        var account = string.IsNullOrWhiteSpace(payment.Name) ? payment.Iban : payment.Name;
        return payment.BankName == null ? account : $"{account} · {payment.BankName}";
    }

    public static string DisplayName(this IPartyBaseDto party) =>
        string.IsNullOrWhiteSpace(party.Name) ? party.RegistrationName : party.Name;

    private static XmlPartyTaxScheme? LocalScheme(PartyDetails party) =>
        party.PartyTaxSchemes.FirstOrDefault(t => !string.Equals(t.TaxScheme.Id.Content, "VAT", StringComparison.OrdinalIgnoreCase));

    public static string? LocalTaxNumber(this PartyDetails party) => LocalScheme(party)?.CompanyId;

    public static void SetLocalTaxNumber(this PartyDetails party, string? number)
    {
        var entry = LocalScheme(party);
        if (string.IsNullOrWhiteSpace(number))
        {
            if (entry != null) party.PartyTaxSchemes.Remove(entry);
            return;
        }
        if (entry == null)
        {
            entry = new() { TaxScheme = new() { Id = new() { Content = "FC" } } };
            party.PartyTaxSchemes.Add(entry);
        }
        entry.CompanyId = number;
    }

    public static bool HasEndpoint(this IPartyBaseDto party)
    {
        var endpoint = ((PartyDetails)party).EndpointId;
        if (endpoint != null && (string.IsNullOrWhiteSpace(endpoint.SchemeId) || string.IsNullOrWhiteSpace(endpoint.Content)))
            return false;
        if (endpoint != null && endpoint.SchemeId != "EM") return true;
        var email = endpoint?.Content ?? party.Email;
        return MailAddress.TryCreate(email, out var address) && address.Address == email && address.Host.Contains('.');
    }
}

public static class InvoiceJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new LegacyPartyConverter<SellerAnnotationDto>(), new LegacyPartyConverter<BlazorBuyerAnnotationDto>() }
    };

    // Old BeInX stored the Steuernummer (also CII FC) in CompanyId. 0.4.0 always writes
    // PartyTaxSchemes, even when empty. Leave original database/backup bytes intact on read.
    private sealed class LegacyPartyConverter<T> : JsonConverter<T> where T : PartyDetails, IPartyBaseDto
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var json = JsonElement.ParseValue(ref reader);
            var party = json.Deserialize<T>(JsonSerializerOptions.Web)!;
            if (!json.EnumerateObject().Any(p => p.Name.Equals("partyTaxSchemes", StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrWhiteSpace(party.CompanyId))
            {
                party.SetLocalTaxNumber(party.CompanyId);
                party.CompanyId = null;
            }
            return party;
        }

        public override void Write(Utf8JsonWriter writer, T party, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, party, JsonSerializerOptions.Web);
    }
}
