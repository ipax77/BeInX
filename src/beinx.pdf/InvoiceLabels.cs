using System.Globalization;

namespace beinx.pdf;

internal sealed class InvoiceLabels
{
    private InvoiceLabels() { }

    internal required string Language { get; init; }
    internal required string Invoice { get; init; }
    internal required string EmptyDraft { get; init; }
    internal required string Number { get; init; }
    internal required string BuyerReference { get; init; }
    internal required string Date { get; init; }
    internal required string Page { get; init; }

    internal required string Position { get; init; }
    internal required string Description { get; init; }
    internal required string Quantity { get; init; }
    internal required string Price { get; init; }
    internal required string Amount { get; init; }
    internal required string Hours { get; init; }

    internal required string Activity { get; init; }
    internal required string Start { get; init; }
    internal required string End { get; init; }
    internal required string Duration { get; init; }

    internal required string Net { get; init; }
    internal required string Vat { get; init; }
    internal required string Total { get; init; }
    internal required string AmountDue { get; init; }
    internal required string DueBy { get; init; }
    internal required string PayByQr { get; init; }
    internal required string BillTo { get; init; }
    internal required string Transfer { get; init; }
    internal required string Contact { get; init; }
    internal required string Reference { get; init; }
    internal required string Bank { get; init; }
    internal required string AccountHolder { get; init; }
    internal required string Regards { get; init; }

    internal required string Phone { get; init; }
    internal required string Email { get; init; }
    internal required string Website { get; init; }
    internal required string VatId { get; init; }
    internal required string TaxNumber { get; init; }
    internal required string Registration { get; init; }

    internal static InvoiceLabels For(string culture) =>
        culture.Split('-')[0].ToLowerInvariant() switch
        {
            "de" => German,
            "fr" => French,
            "es" => Spanish,
            _ => English
        };

    private static readonly InvoiceLabels German = new()
    {
        Language = "de",
        BillTo = "Rechnung an",
        Transfer = "Überweisung",
        Contact = "Kontakt",
        Invoice = "Rechnung",
        EmptyDraft = "Entwurf · Noch keine Rechnungspositionen",
        Number = "Rechnungsnummer",
        BuyerReference = "Käuferreferenz",
        Date = "Rechnungsdatum",
        Page = "Seite",

        Position = "Pos.",
        Description = "Bezeichnung",
        Quantity = "Menge",
        Price = "Einzelpreis",
        Amount = "Gesamtpreis",
        Hours = "Std.",

        Activity = "Tätigkeit",
        Start = "Start",
        End = "Ende",
        Duration = "Dauer (h)",

        Net = "Nettobetrag",
        Vat = "USt.",
        Total = "Rechnungsbetrag",
        AmountDue = "Zu zahlen",
        DueBy = "Fällig am",
        PayByQr = "Per QR-Code bezahlen",
        Reference = "Verwendungszweck",
        AccountHolder = "Kontoinhaber",
        Bank = "Bank",
        Regards = "Mit freundlichen Grüßen",

        Phone = "Telefon",
        Email = "E-Mail",
        Website = "Website",
        VatId = "USt-IdNr.",
        TaxNumber = "Steuernummer",
        Registration = "Registernummer",
    };

    private static readonly InvoiceLabels French = new()
    {
        Language = "fr",
        BillTo = "Facturer à",
        Transfer = "Virement bancaire",
        Contact = "Contact",
        Invoice = "Facture",
        EmptyDraft = "Brouillon · Aucune ligne de facture",
        Number = "Numéro de facture",
        BuyerReference = "Référence de l’acheteur",
        Date = "Date de facture",
        Page = "Page",

        Position = "N°",
        Description = "Désignation",
        Quantity = "Quantité",
        Price = "Prix unitaire",
        Amount = "Montant",
        Hours = "h",

        Activity = "Activité",
        Start = "Début",
        End = "Fin",
        Duration = "Durée (h)",

        Net = "Total HT",
        Vat = "TVA",
        Total = "Total TTC",
        AmountDue = "Net à payer",
        DueBy = "Date d’échéance",
        PayByQr = "Payer par code QR",
        Reference = "Référence de paiement",
        AccountHolder = "Titulaire du compte",
        Bank = "Banque",
        Regards = "Cordialement",

        Phone = "Téléphone",
        Email = "E-mail",
        Website = "Site web",
        VatId = "N° de TVA",
        TaxNumber = "N° fiscal",
        Registration = "N° d’immatriculation",
    };

    private static readonly InvoiceLabels Spanish = new()
    {
        Language = "es",
        BillTo = "Facturar a",
        Transfer = "Transferencia bancaria",
        Contact = "Contacto",
        Invoice = "Factura",
        EmptyDraft = "Borrador · Sin líneas de factura",
        Number = "Número de factura",
        BuyerReference = "Referencia del comprador",
        Date = "Fecha de factura",
        Page = "Página",

        Position = "N.º",
        Description = "Descripción",
        Quantity = "Cantidad",
        Price = "Precio unitario",
        Amount = "Importe",
        Hours = "h",

        Activity = "Actividad",
        Start = "Inicio",
        End = "Fin",
        Duration = "Duración (h)",

        Net = "Total neto",
        Vat = "IVA",
        Total = "Total factura",
        AmountDue = "Importe a pagar",
        DueBy = "Fecha de vencimiento",
        PayByQr = "Pagar con código QR",
        Reference = "Referencia de pago",
        AccountHolder = "Titular de la cuenta",
        Bank = "Banco",
        Regards = "Atentamente",

        Phone = "Teléfono",
        Email = "Correo electrónico",
        Website = "Sitio web",
        VatId = "NIF-IVA",
        TaxNumber = "NIF",
        Registration = "N.º de registro",
    };

    private static readonly InvoiceLabels English = new()
    {
        Language = "en",
        BillTo = "Bill to",
        Transfer = "Bank transfer",
        Contact = "Contact",
        Invoice = "Invoice",
        EmptyDraft = "Draft · No invoice lines yet",
        Number = "Invoice number",
        BuyerReference = "Buyer reference",
        Date = "Invoice date",
        Page = "Page",

        Position = "Item",
        Description = "Description",
        Quantity = "Quantity",
        Price = "Unit price",
        Amount = "Amount",
        Hours = "hr",

        Activity = "Activity",
        Start = "Start",
        End = "End",
        Duration = "Duration (h)",

        Net = "Net total",
        Vat = "VAT",
        Total = "Invoice total",
        AmountDue = "Amount due",
        DueBy = "Due date",
        PayByQr = "Pay by QR code",
        Reference = "Payment reference",
        AccountHolder = "Account holder",
        Bank = "Bank",
        Regards = "Best regards",

        Phone = "Phone",
        Email = "Email",
        Website = "Website",
        VatId = "VAT ID",
        TaxNumber = "Tax number",
        Registration = "Registration number",
    };

    internal string FormatPageNumber(int current, int total) => $"{Page} {current}/{total}";

    internal string FormatVatLabel(string percentage) =>
        Language == "de" ? $"zzgl. {percentage} {Vat}" : $"{Vat} ({percentage})";

    internal string Percentage(decimal rate) => Decimal(rate) + (Language == "en" ? "%" : " %");

    private CultureInfo Culture => CultureInfo.GetCultureInfo(Language);

    internal string Money(decimal amount)
    {
        var number = amount.ToString("N2", Culture).Replace('\u202F', ' ').Replace('\u00A0', ' ');
        return Language == "en" ? $"€{number}" : $"{number} €";
    }

    internal string Decimal(decimal value) => value.ToString("0.############################", Culture);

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
        return date.ToString(format, Culture);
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
