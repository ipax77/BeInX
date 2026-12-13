using System.Globalization;

namespace BlazorInvoice.Pdf;

internal sealed record InvoiceLabels(
    string Language, string Invoice, string Date, string Phone, string Email, string Website,
    string Net, string Tax, string Total, string Regards, string Number, string Start, string End,
    string Duration, string Activity, string VatId, string TaxNumber, string Registration)
{
    internal static InvoiceLabels For(string culture) =>
        culture.Split('-')[0].ToLowerInvariant() switch
        {
            "de" => new(
                "de", "Rechnung", "Rechnungsdatum",
                "Telefon", "E-Mail", "Website",
                "Nettobetrag", "USt.", "Rechnungsbetrag",
                "Mit freundlichen Grüßen", "Rechnungsnummer",
                "Start", "Ende", "Dauer (h)", "Tätigkeit",
                "USt-IdNr.", "Steuernummer", "Registernummer"),

            "fr" => new(
                "fr", "Facture", "Date de facture",
                "Téléphone", "E-mail", "Site web",
                "Total HT", "TVA", "Total TTC",
                "Cordialement", "Numéro de facture",
                "Début", "Fin", "Durée (h)", "Activité",
                "N° de TVA", "N° fiscal", "N° d’immatriculation"),

            "es" => new(
                "es", "Factura", "Fecha de factura",
                "Teléfono", "Correo electrónico", "Sitio web",
                "Total neto", "IVA", "Total factura",
                "Atentamente", "Número de factura",
                "Inicio", "Fin", "Duración (h)", "Actividad",
                "NIF-IVA", "NIF", "N.º de registro"),

            _ => new(
                "en", "Invoice", "Invoice date",
                "Phone", "Email", "Website",
                "Net total", "VAT", "Invoice total",
                "Best regards", "Invoice number",
                "Start", "End", "Duration (h)", "Activity",
                "VAT ID", "Tax number", "Registration number")
        };

    internal record LetterLabels(
        string Description,
        string Quantity,
        string Price,
        string Amount,
        string Hours,
        string Net,
        string Total,
        string AmountDue,
        string DueBy,
        string Reference,
        string AccountHolder);

    internal LetterLabels Letter => Language switch
    {
        "de" => new(
            "Bezeichnung", "Menge", "Einzelpreis", "Gesamtpreis",
            "Std.", Net, Total,
            "Zu zahlen", "Fällig am",
            "Verwendungszweck", "Kontoinhaber"),

        "fr" => new(
            "Désignation", "Quantité", "Prix unitaire", "Montant",
            "h", Net, Total,
            "Net à payer", "Date d’échéance",
            "Référence de paiement", "Titulaire du compte"),

        "es" => new(
            "Descripción", "Cantidad", "Precio unitario", "Importe",
            "h", Net, Total,
            "Importe a pagar", "Fecha de vencimiento",
            "Referencia de pago", "Titular de la cuenta"),

        _ => new(
            "Description", "Quantity", "Unit price", "Amount",
            "hr", Net, Total,
            "Amount due", "Due date",
            "Payment reference", "Account holder")
    };

    internal string FormatPageNumber(int current, int total) => Language switch
    {
        "de" => $"Seite {current}/{total}",
        "es" => $"Página {current}/{total}",
        _ => $"Page {current}/{total}"
    };

    internal string FormatVatLabel(string percentage) => Language switch
    {
        "de" => $"zzgl. {percentage} {Tax}",
        _ => $"{Tax} ({percentage})"
    };

    internal string Percentage(decimal rate) => Decimal(rate) + (Language == "en" ? "%" : " %");

    private readonly CultureInfo culture = CultureInfo.GetCultureInfo(Language);
    internal string Money(decimal amount)
    {
        var number = amount.ToString("N2", culture).Replace('\u202F', ' ').Replace('\u00A0', ' ');
        return Language == "en" ? $"€{number}" : $"{number} €";
    }

    internal string Decimal(decimal value) => value.ToString("0.############################", culture);

    internal string LetterDate(DateTime date, bool abbreviated = false)
    {
        var format = (Language, abbreviated) switch
        {
            ("de", true) => "d. MMM yyyy",
            ("de", false) => "d. MMMM yyyy",
            ("es", false) => "d 'de' MMMM 'de' yyyy",
            (_, true) => "d MMM yyyy",
            _ => "d MMMM yyyy"
        };
        return date.ToString(format, culture);
    }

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
            "de" => "dd.MM.",
            "en" => "MM'/'dd",
            "es" => "d'/'M",
            _ => "dd'/'MM"
        };
        return from.ToString(pattern, CultureInfo.InvariantCulture) + "-" + to.ToString(pattern, CultureInfo.InvariantCulture);
    }
}
