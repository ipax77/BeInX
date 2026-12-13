using MiPdf.Barcodes;
using MiPdf.Graphics;
using MiPdf.Layout;

namespace beinx.pdf;

internal sealed partial class InvoiceDocument
{
    private string PaymentReference => string.IsNullOrWhiteSpace(invoice.PaymentMeans.PaymentId)
        ? invoice.Id : invoice.PaymentMeans.PaymentId;

    private Cell? PaymentQr()
    {
        var payment = invoice.PaymentMeans;
        if (!options.ShowPaymentQrCode || invoice.DocumentCurrencyCode != "EUR" ||
            IsCreditNote(invoice.InvoiceTypeCode) ||
            payment.PaymentMeansTypeCode is not ("30" or "58") ||
            amounts.Gross is <= 0 or > 999999999.99m || decimal.Round(amounts.Gross, 2) != amounts.Gross ||
            string.IsNullOrWhiteSpace(payment.Name) || string.IsNullOrWhiteSpace(payment.Iban) ||
            string.IsNullOrWhiteSpace(PaymentReference)) return null;

        // EPC fields are line delimited. Never let invoice text introduce extra fields.
        if (payment.Name.Any(char.IsControl) || PaymentReference.Any(char.IsControl) ||
            payment.Iban.Any(char.IsControl) || payment.Bic?.Any(char.IsControl) == true) return null;
        var iban = CompactIban(payment.Iban);
        var bic = payment.Bic?.Trim().ToUpperInvariant() ?? "";
        if (!ValidIban(iban) || !ValidSepaBank(iban[..2], bic)) return null;

        QrCode code;
        try
        {
            // Conversion guarantees that gross equals the balance due for supported PDFs.
            code = EpcQrCode.Create(new EpcPayment
            {
                Name = payment.Name, Iban = iban, Bic = bic, Amount = amounts.Gross, Text = PaymentReference
            });
        }
        catch (ArgumentException)
        {
            // miPDFlib checks field lengths and the combined UTF-8 payload limit.
            return null;
        }

        code.Background = PdfColor.White;
        const double size = 32 * 72 / 25.4;
        return new Cell { VerticalAlignment = VerticalAlignment.Middle }
            .Add(new BarcodeElement(code, size) { Alignment = TextAlignment.Center, AlternateText = labels.PayByQr })
            .Add(Text(labels.PayByQr, 9, bold).SetAlignment(TextAlignment.Center));
    }

    // UNTDID 1001 includes several credit note variants with positive face amounts.
    private static bool IsCreditNote(string? type) => type?.Trim() is
        "81" or "83" or "261" or "262" or "296" or "308" or "381" or "396" or "420" or "532";

    private static string CompactIban(string value) =>
        string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static bool ValidIban(string iban)
    {
        if (iban.Length is < 15 or > 34 || !char.IsAsciiLetterUpper(iban[0]) || !char.IsAsciiLetterUpper(iban[1]) ||
            !char.IsAsciiDigit(iban[2]) || !char.IsAsciiDigit(iban[3]) || !iban.All(char.IsAsciiLetterOrDigit))
            return false;

        int remainder = 0;
        foreach (var c in iban[4..] + iban[..4])
            remainder = char.IsAsciiDigit(c)
                ? (remainder * 10 + c - '0') % 97
                : (remainder * 100 + c - 'A' + 10) % 97;
        return remainder == 1;
    }

    // EPC409-09 v8.0, IBAN prefixes. EPC069-12 version 002 permits an empty BIC within the EEA.
    private static bool ValidSepaBank(string country, string bic)
    {
        bool eea = country is "AT" or "BE" or "BG" or "HR" or "CY" or "CZ" or "DK" or "EE" or "FI" or "FR"
            or "DE" or "GR" or "HU" or "IS" or "IE" or "IT" or "LV" or "LI" or "LT" or "LU"
            or "MT" or "NL" or "NO" or "PL" or "PT" or "RO" or "SK" or "SI" or "ES" or "SE";
        if (bic.Length == 0) return eea;
        if (!eea && country is not ("AL" or "AD" or "MD" or "MC" or "ME" or "MK" or "SM" or "RS" or "CH" or "GB" or "VA"))
            return false;
        return bic.Length is 8 or 11 && bic[..6].All(char.IsAsciiLetterUpper) && bic[6..].All(char.IsAsciiLetterOrDigit);
    }
}
