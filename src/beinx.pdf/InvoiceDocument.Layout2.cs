using beinx.shared;
using MiPdf;
using MiPdf.Graphics;
using MiPdf.Images;
using MiPdf.Layout;

namespace BlazorInvoice.Pdf;

internal sealed partial class InvoiceDocument
{
    private static readonly PdfColor Band = PdfColor.Gray(0.855);

    private void RenderLayout2(PdfDocument pdf, PdfImage? logo)
    {
        using var layout = new LayoutDocument(pdf, PageSize.A4, new Thickness(70, 96, 70, 106));
        layout.Header = page =>
        {
            double y = page.PageArea.Top - 48;
            if (logo != null) DrawLogo(page, logo, y);
            if (page.PageNumber > 1)
                Label(page, $"{sellerName}  /  {labels.Number}: {invoice.Id}", page.ContentArea.Left, y, 360);
        };
        layout.Footer = LetterFooter;
        LetterAddresses(layout);
        layout.Add(Text(labels.Invoice, 21, after: 22));
        var terms = labels.Letter;
        layout.Add(Text(terms.Greeting, 10, after: 12));
        layout.Add(Text(terms.Introduction, 10, after: 10));
        if (!string.IsNullOrWhiteSpace(invoice.Note)) layout.Add(Text(invoice.Note, 10, after: 8));
        layout.AddSpace(12);
        LetterLines(layout);
        LetterSummary(layout);
    }

    private void LetterAddresses(LayoutDocument layout)
    {
        var buyer = invoice.BuyerParty;
        var seller = invoice.SellerParty;
        var addresses = new Table(56, 44) { BorderWidth = 0, CellPadding = 0, SpacingAfter = 34 };
        var recipient = new Cell { Padding = new Thickness(0, 40, 12, 0) };
        var sender = $"{sellerName} – {seller.StreetName} – {seller.PostCode} {seller.City}";
        recipient.Add(Text(sender, 8, after: 4).SetColor(PdfColor.DarkGray));
        foreach (var line in new[] { buyer.RegistrationName, buyer.StreetName, buyer.AdditionalStreetName,
                     $"{buyer.PostCode} {buyer.City}" })
            if (!string.IsNullOrWhiteSpace(line)) recipient.Add(Text(line, 10, after: 2));
        addresses.AddCell(recipient);

        var details = new Cell();
        foreach (var line in new[] { sellerName, sellerName != seller.RegistrationName ? seller.RegistrationName : null,
                     seller.StreetName, seller.AdditionalStreetName, $"{seller.PostCode} {seller.City}" })
            if (!string.IsNullOrWhiteSpace(line)) details.Add(Text(line, 10, right: true, after: 2));
        details.Add(new Spacer(20));
        details.Add(Text($"{labels.Date}: {labels.FormatDate(invoice.IssueDate, true)}", 10, right: true, after: 2));
        details.Add(Text($"{labels.Number}: {invoice.Id}", 10, right: true));
        addresses.AddCell(details);
        layout.AddSpace(16);
        layout.Add(addresses);
    }

    private static void Separator(Table table) =>
        table.AddCell(new Cell(table.ColumnCount) { Background = Band, Padding = new Thickness(0, 0.4) });

    private void LetterLines(LayoutDocument layout)
    {
        var terms = labels.Letter;
        var table = new Table(49, 45, 50, 151, 78, 82)
        {
            BorderWidth = 0, CellPadding = new Thickness(5, 5), HeaderBackground = Band, RepeatHeader = true
        };
        string[] columns = [terms.Position, terms.Quantity, terms.Unit, terms.Description, terms.Price, terms.Amount];
        for (int i = 0; i < columns.Length; i++)
            table.AddHeaderCell(new Cell().Add(Text(columns[i], 9, bold, right: i >= 4)));

        foreach (var line in ordered)
        {
            table.AddCell(Text(line.Id, 9.5));
            table.AddCell(Text(labels.Decimal(line.Quantity), 9.5));
            table.AddCell(Text(terms.Hours, 9.5));
            var description = new Cell().Add(Text(line.Name, 9.5));
            if (line.StartDate is { } start && line.EndDate is { } end)
            {
                var period = $"{labels.Period(start, end)}  {Time(start)}–{Time(end)}";
                description.Add(Text(period, 8).SetColor(PdfColor.DarkGray));
            }
            table.AddCell(description);
            table.AddCell(Text(labels.Money(line.UnitPrice), 9.5, right: true));
            table.AddCell(Text(labels.Money(line.LineTotal), 9.5, right: true));
            Separator(table);
        }
        layout.Add(table);
    }

    private void LetterSummary(LayoutDocument layout)
    {
        if (layout.RemainingHeight < 170) layout.NewPage();
        var totals = new Table(70, 30) { BorderWidth = 0, CellPadding = new Thickness(5, 5), SpacingAfter = 20 };
        Total(labels.Letter.Net, amounts.Net);
        Separator(totals);
        var rate = labels.Decimal(invoice.GlobalTax);
        Total(labels.Language == "de" ? $"Zzgl. {rate} % USt." : $"{labels.Tax} {rate}%", amounts.Vat);
        Total(labels.Letter.Total, amounts.Gross, highlight: true);
        layout.Add(totals);
        foreach (var note in new[] { amounts.Exemption, invoice.PaymentTermsNote })
            if (!string.IsNullOrWhiteSpace(note)) layout.Add(Text(note, 10, after: 14));
        var closing = new Table(1) { BorderWidth = 0, CellPadding = 0 };
        closing.AddCell(new Cell().Add(Text(labels.Regards, 10, after: 10)).Add(Text(sellerName, 10)));
        layout.Add(closing);

        void Total(string name, decimal amount, bool highlight = false)
        {
            var font = highlight ? bold : regular;
            totals.AddCell(new Cell { Background = highlight ? Band : null }.Add(Text(name, 10, font)));
            totals.AddCell(new Cell { Background = highlight ? Band : null }.Add(Text(labels.Money(amount), 10, font, right: true)));
        }
    }

    private void LetterFooter(PageContext page)
    {
        var seller = invoice.SellerParty;
        var payment = invoice.PaymentMeans;
        var left = page.ContentArea.Left;
        var right = page.ContentArea.Right;
        Column(left, 154, false, sellerName, seller.StreetName, $"{seller.PostCode} {seller.City}",
            Field(labels.Phone, seller.Telefone), Field(labels.Email, seller.Email));
        Column(left + 164, 157, false, payment.Name,
            string.IsNullOrWhiteSpace(payment.Iban) ? null : $"IBAN: {FormatIban(payment.Iban)}",
            Field("BIC", payment.Bic));
        Column(right, 124, true, Field(labels.VatId, seller.TaxId), Field(labels.TaxNumber, seller.LocalTaxNumber()),
            Field(labels.Registration, seller.CompanyId), Field(labels.Website, seller.Website));
        if (page.TotalPages > 1)
            Label(page, $"{page.PageNumber}/{page.TotalPages}", right, 22, 50, 8, right: true);

        static string? Field(string label, string? value) => string.IsNullOrWhiteSpace(value) ? null : $"{label}: {value}";

        void Column(double x, double width, bool alignRight, params string?[] lines)
        {
            double y = 76;
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Label(page, line, x, y, width, 7.5, bold, alignRight, PdfColor.DarkGray);
                y -= 10;
            }
        }
    }
}
