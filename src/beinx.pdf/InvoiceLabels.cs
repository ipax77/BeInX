using System.Globalization;

namespace BlazorInvoice.Pdf;

internal sealed record InvoiceLabels(
    string Language, string Invoice, string Date, string Phone, string Email, string Website,
    string Net, string Tax, string Total, string Regards, string Number, string Start, string End,
    string Duration, string Activity, string VatId, string TaxNumber, string Registration)
{
    internal static InvoiceLabels For(string culture) => culture.Split('-')[0].ToLowerInvariant() switch
    {
        "de" => new("de", "Rechnung", "Datum", "Telefon", "E-Mail", "Internet",
            "Summe Netto", "Zzgl. USt.", "Gesamtsumme", "Mit freundlichen Grüßen", "Rechnungsnummer",
            "Start", "Ende", "Dauer/h", "Tätigkeit", "USt-IdNr.", "St.-Nr.", "Registernummer"),
        "fr" => new("fr", "Facture", "Date", "Téléphone", "Email", "Site web",
            "Total HT", "TVA", "Total TTC", "Cordialement", "Numéro de facture",
            "Début", "Fin", "Durée/h", "Activité", "N° de TVA", "N° fiscal", "N° d’immatriculation"),
        "es" => new("es", "Factura", "Fecha", "Teléfono", "Correo electrónico", "Sitio web",
            "Total neto", "IVA", "Total", "Atentamente", "Número de factura",
            "Inicio", "Fin", "Dur./h", "Actividad", "NIF-IVA", "NIF", "N.º de registro"),
        _ => new("en", "Invoice", "Date", "Phone", "Email", "Website",
            "Net total", "VAT", "Total", "Best regards", "Invoice number",
            "Start", "End", "Dur./h", "Activity", "VAT ID", "Tax number", "Registration ID")
    };

    internal record LetterLabels(string Greeting, string Introduction, string Position, string Quantity,
        string Unit, string Description, string Price, string Amount, string Hours, string Net, string Total);

    internal LetterLabels Letter => Language switch
    {
        "de" => new("Sehr geehrte Damen und Herren,", "vielen Dank für Ihren Auftrag. Ich berechne Ihnen folgende Leistungen:",
            "Position", "Anzahl", "Einheit", "Bezeichnung", "Einzelpreis", "Gesamtpreis", "Std.", "Nettopreis", "Rechnungsbetrag"),
        "fr" => new("Madame, Monsieur,", "Merci pour votre commande. Voici le détail des prestations facturées.",
            "N°", "Qté", "Unité", "Désignation", "Prix unitaire", "Montant", "h", Net, Total),
        "es" => new("Estimado cliente:", "Gracias por su pedido. Le facturo los siguientes servicios:",
            "N.º", "Cant.", "Unidad", "Descripción", "Precio unit.", "Importe", "h", Net, Total),
        _ => new("Dear customer,", "Thank you for your order. Please find the services provided below.",
            "Item", "Qty", "Unit", "Description", "Unit price", "Amount", "hr", Net, Total)
    };

    private readonly CultureInfo culture = CultureInfo.GetCultureInfo(Language);
    internal string Money(decimal amount)
    {
        var number = amount.ToString("N2", culture).Replace('\u202F', ' ').Replace('\u00A0', ' ');
        return Language == "en" ? $"€{number}" : $"{number} €";
    }

    internal string Decimal(decimal value) => value.ToString("0.############################", culture);

    internal string FormatDate(DateTime date, bool fullYear = false)
    {
        var pattern = Language switch { "de" => "dd.MM.", "en" => "MM'/'dd'/'", _ => "dd'/'MM'/'" };
        return date.ToString(pattern + (fullYear ? "yyyy" : "yy"), CultureInfo.InvariantCulture);
    }

    internal string Period(DateTime? start, DateTime? end)
    {
        if (start is not { } from || end is not { } to) return "";
        if (from.Date == to.Date) return FormatDate(from);
        if (from.Month == to.Month && from.Year == to.Year)
            return $"{from.Day:00}-{FormatDate(to)}";
        var pattern = Language switch
        {
            "de" => "dd.MM.", "en" => "MM'/'dd", "es" => "d'/'M", _ => "dd'/'MM"
        };
        return from.ToString(pattern, CultureInfo.InvariantCulture) + "-" + to.ToString(pattern, CultureInfo.InvariantCulture);
    }
}
