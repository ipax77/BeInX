using beinx.shared;
using MiPdf;
using MiPdf.Graphics;
using MiPdf.Images;
using MiPdf.Layout;

namespace BlazorInvoice.Pdf;

internal sealed partial class InvoiceDocument
{
    private static readonly PdfColor Ink = PdfColor.FromRgb(25, 32, 54);
    private static readonly PdfColor Muted = PdfColor.FromRgb(80, 90, 112);
    private static readonly PdfColor Accent = PdfColor.FromRgb(42, 44, 142);
    private static readonly PdfColor Tint = PdfColor.FromRgb(242, 244, 252);
    private static readonly PdfColor Rule = PdfColor.FromRgb(211, 217, 232);
    private const double SectionGap = 18;

    private void RenderLayout2(PdfDocument pdf, PdfImage? logo)
    {
        using var layout = new LayoutDocument(pdf, PageSize.A4, new Thickness(54, 54, 54, 100));
        layout.Header = page =>
        {
            if (page.PageNumber == 1) return;
            double y = page.PageArea.Top - 32;
            if (logo != null) DrawLogo(page, logo, y + 3, 60, 42);
            Label(page, $"{sellerName}  /  {labels.Number}: {invoice.Id}", page.ContentArea.Left, y, 400, 10, medium.Value);
        };
        layout.Footer = LetterFooter;
        LetterAddresses(layout, logo);
        var title = Text(labels.Invoice, 23, medium.Value).SetColor(Ink)
            .Add("  " + Printable(invoice.Id, medium.Value), medium.Value, 16, Accent);
        var heading = new Table(64, 36) { BorderWidth = 0, CellPadding = 0, SpacingAfter = SectionGap };
        heading.AddCell(title);
        heading.AddCell(new Cell { VerticalAlignment = VerticalAlignment.Middle }
            .Add(Text(labels.LetterDate(invoice.IssueDate), 10.5, right: true).SetColor(Muted)));
        layout.Add(heading);
        if (!string.IsNullOrWhiteSpace(invoice.Note)) layout.Add(Text(invoice.Note, 10.5, after: SectionGap));
        var terms = labels.Letter;
        LetterLines(layout, terms);
        LetterSummary(layout, terms);
    }

    private void LetterAddresses(LayoutDocument layout, PdfImage? logo)
    {
        var buyer = invoice.BuyerParty;
        var seller = invoice.SellerParty;
        var addresses = logo == null ? new Table(56, 44) : new Table(52, 31, 17);
        addresses.BorderWidth = 0;
        addresses.CellPadding = 0;
        addresses.SpacingAfter = 24;
        var recipient = new Cell { Padding = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Middle };
        var sender = $"{sellerName} – {seller.StreetName} – {seller.PostCode} {seller.City}";
        recipient.Add(Text(sender, 8.5, after: 6).SetColor(Muted));
        recipient.Add(Text(buyer.RegistrationName, 11, medium.Value, after: 2));
        foreach (var line in new[] { buyer.StreetName, buyer.AdditionalStreetName, $"{buyer.PostCode} {buyer.City}" })
            if (!string.IsNullOrWhiteSpace(line)) recipient.Add(Text(line, 10, after: 2));
        addresses.AddCell(recipient);

        var details = new Cell { VerticalAlignment = VerticalAlignment.Middle };
        details.Add(Text(sellerName, 12, bold, right: true, after: 3).SetColor(Ink));
        foreach (var line in new[] { sellerName != seller.RegistrationName ? seller.RegistrationName : null,
                     seller.StreetName, seller.AdditionalStreetName, $"{seller.PostCode} {seller.City}" })
            if (!string.IsNullOrWhiteSpace(line)) details.Add(Text(line, 9.5, right: true, after: 2).SetColor(Muted));
        addresses.AddCell(details);
        if (logo != null)
            addresses.AddCell(new Cell { VerticalAlignment = VerticalAlignment.Middle }
                .Add(new ImageElement(logo, height: 78) { Alignment = TextAlignment.Right }));
        layout.Add(addresses);
    }

    private static void Separator(Table table) =>
        table.AddCell(new Cell(table.ColumnCount) { Background = Rule, Padding = new Thickness(0, 0.35) });

    private void LetterLines(LayoutDocument layout, InvoiceLabels.LetterLabels terms)
    {
        var table = new Table(34, 188, 74, 94, 97)
        {
            BorderWidth = 0, CellPadding = new Thickness(8, 8), HeaderBackground = Tint, RepeatHeader = true
        };
        string[] columns = ["#", terms.Description, terms.Quantity, terms.Price, terms.Amount];
        for (int i = 0; i < columns.Length; i++)
            table.AddHeaderCell(new Cell().Add(Text(columns[i], 9.5, medium.Value, right: i >= 2).SetColor(Ink)));

        foreach (var line in ordered)
        {
            table.AddCell(Text(line.Id, 10).SetColor(Muted));
            var description = new Cell().Add(Text(line.Name, 10.5, medium.Value).SetColor(Ink));
            if (line.StartDate is { } start && line.EndDate is { } end)
            {
                var period = start.Date == end.Date
                    ? $"{labels.LetterDate(start, true)} · {Time(start)}–{Time(end)}"
                    : $"{labels.LetterDate(start, true)} · {Time(start)} – {labels.LetterDate(end, true)} · {Time(end)}";
                description.Add(Text(period, 9).SetSpacing(3, 0).SetColor(Muted));
            }
            table.AddCell(description);
            table.AddCell(Text($"{labels.Decimal(line.Quantity)} {terms.Hours}", 10, right: true));
            table.AddCell(Text(labels.Money(line.UnitPrice), 10, right: true));
            table.AddCell(Text(labels.Money(line.LineTotal), 10, medium.Value, right: true));
            Separator(table);
        }
        layout.Add(table);
    }

    private void LetterSummary(LayoutDocument layout, InvoiceLabels.LetterLabels terms)
    {
        var totals = new Table(390, 97) { BorderWidth = 0, CellPadding = new Thickness(8, 4), SpacingBefore = 4 };
        Total(terms.Net, amounts.Net);
        var rate = labels.Decimal(invoice.GlobalTax);
        Total(labels.Language == "de" ? $"USt. {rate} %" : $"{labels.Tax} {rate}%", amounts.Vat);
        Total(terms.Total, amounts.Gross, highlight: true);

        // Keep totals, transfer details and sign-off together across page breaks.
        var summary = new Table(1) { BorderWidth = 0, CellPadding = 0 };
        var section = new Cell().Add(totals);
        if (!string.IsNullOrWhiteSpace(amounts.Exemption)) section.Add(Text(amounts.Exemption, 10));
        section.Add(new Spacer(SectionGap)).Add(PaymentBlock(terms)).Add(new Spacer(SectionGap));
        section.Add(Text(labels.Regards, 10, after: 5)).Add(Text(sellerName, 10, medium.Value));
        summary.AddCell(section);
        layout.Add(summary);

        void Total(string name, decimal amount, bool highlight = false)
        {
            var font = highlight ? bold : BodyFont;
            totals.AddCell(Text(name, highlight ? 12 : 10, font, right: true).SetColor(highlight ? Ink : Muted));
            totals.AddCell(Text(labels.Money(amount), highlight ? 14 : 10, font, right: true).SetColor(Ink));
        }
    }

    private Table PaymentBlock(InvoiceLabels.LetterLabels terms)
    {
        var payment = invoice.PaymentMeans;
        var table = new Table(34, 66) { BorderWidth = 0, CellPadding = new Thickness(14, 2) };
        table.AddCell(new Cell(2) { Background = Tint, Padding = new Thickness(14, 11, 14, 6) }
            .Add(Text($"{terms.AmountDue}   {labels.Money(amounts.Gross)}", 13, bold).SetColor(Accent)));
        if (invoice.DueDate is { } due) Field(terms.DueBy, labels.LetterDate(due));
        if (!string.IsNullOrWhiteSpace(invoice.PaymentTermsNote))
            table.AddCell(new Cell(2) { Background = Tint }.Add(Text(invoice.PaymentTermsNote, 10)));
        Field(terms.Reference, string.IsNullOrWhiteSpace(payment.PaymentId) ? invoice.Id : payment.PaymentId);
        Field(terms.AccountHolder, payment.Name);
        if (!string.IsNullOrWhiteSpace(payment.Iban)) Field("IBAN", FormatIban(payment.Iban));
        Field("BIC", payment.Bic);
        table.AddCell(new Cell(2) { Background = Tint, Padding = new Thickness(0, 5) });
        return table;

        void Field(string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            table.AddCell(new Cell { Background = Tint }.Add(Text(name, 9.5).SetColor(Muted)));
            table.AddCell(new Cell { Background = Tint }.Add(Text(value, 10, medium.Value).SetColor(Ink)));
        }
    }

    private void LetterFooter(PageContext page)
    {
        var seller = invoice.SellerParty;
        var left = page.ContentArea.Left;
        var right = page.ContentArea.Right;
        page.Canvas.DrawLine(left, 84, right, 84, Rule, 0.7);
        Label(page, sellerName, left, 68, 140, 9, bold, color: Ink);
        Label(page, seller.StreetName, left, 55, 140, 8.5, color: Muted);
        Label(page, $"{seller.PostCode} {seller.City}", left, 42, 140, 8.5, color: Muted);
        Column(left + 150, 165, false, Field(labels.Phone, seller.Telefone),
            Field(labels.Email, seller.Email), Field(labels.Website, seller.Website));
        Column(right, 162, true, Field(labels.VatId, seller.TaxId), Field(labels.TaxNumber, seller.LocalTaxNumber()),
            Field(labels.Registration, seller.CompanyId));
        if (page.TotalPages > 1)
            Label(page, $"{page.PageNumber}/{page.TotalPages}", right, 22, 50, 8.5, right: true);

        static string? Field(string label, string? value) => string.IsNullOrWhiteSpace(value) ? null : $"{label}: {value}";

        void Column(double x, double width, bool alignRight, params string?[] lines)
        {
            double y = 68;
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Label(page, line, x, y, width, 8.5, right: alignRight, color: Muted);
                y -= 13;
            }
        }
    }
}
