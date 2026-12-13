using beinx.shared;
using MiPdf;
using MiPdf.Graphics;
using MiPdf.Images;
using MiPdf.Layout;

namespace beinx.pdf;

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
        LetterItemsAndTotals(layout);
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

    private void LetterItemsAndTotals(LayoutDocument layout)
    {
        const double headerSize = 9.5, valueSize = 10;
        var padding = new Thickness(8, 8);
        string[] columns = [labels.Position, labels.Description, labels.Quantity, labels.Price, labels.Amount];
        var rows = ordered.Select(line => new
        {
            Line = line,
            Position = Printable(line.Id, BodyFont),
            Quantity = $"{labels.Decimal(line.Quantity)} {labels.Hours}",
            Price = labels.Money(line.UnitPrice),
            Amount = labels.Money(line.LineTotal)
        }).ToArray();

        var headerWidths = columns.Select(name =>
            Math.Ceiling(medium.Value.GetTextWidth(name, headerSize)) + padding.Horizontal).ToArray();
        double ValueWidth(string value, bool emphasis = false) =>
            Math.Ceiling((emphasis ? medium.Value : BodyFont).GetTextWidth(value, valueSize)) + padding.Horizontal;

        var widths = headerWidths.ToArray();
        foreach (var row in rows)
        {
            widths[0] = Math.Max(widths[0], ValueWidth(row.Position));
            widths[2] = Math.Max(widths[2], ValueWidth(row.Quantity));
            widths[3] = Math.Max(widths[3], ValueWidth(row.Price));
            widths[4] = Math.Max(widths[4], ValueWidth(row.Amount, emphasis: true));
        }

        var available = layout.ContentArea.Width;
        var summaryWidth = Math.Max(Math.Ceiling(bold.GetTextWidth(labels.Money(amounts.Gross), 14)) + padding.Horizontal,
            Math.Max(ValueWidth(labels.Money(amounts.Net)), ValueWidth(labels.Money(amounts.Vat))));
        FitLineColumns(widths, headerWidths, available, summaryWidth);

        var table = new Table(widths)
        {
            BorderWidth = 0, CellPadding = padding, HeaderBackground = Tint, RepeatHeader = true
        };
        for (int i = 0; i < columns.Length; i++)
            table.AddHeaderCell(new Cell().Add(Text(columns[i], headerSize, medium.Value, right: i >= 2).SetColor(Ink)));

        foreach (var row in rows)
        {
            var line = row.Line;
            table.AddCell(Text(row.Position, valueSize).SetColor(Muted));
            var description = new Cell().Add(Text(line.Name, 10.5, medium.Value).SetColor(Ink));
            if (line.StartDate is { } start && line.EndDate is { } end)
            {
                var period = start.Date == end.Date
                    ? $"{labels.LetterDate(start, true)} · {Time(start)}–{Time(end)}"
                    : $"{labels.LetterDate(start, true)} · {Time(start)} – {labels.LetterDate(end, true)} · {Time(end)}";
                description.Add(Text(period, 9).SetSpacing(3, 0).SetColor(Muted));
            }
            table.AddCell(description);
            table.AddCell(Text(row.Quantity, valueSize, right: true));
            table.AddCell(Text(row.Price, valueSize, right: true));
            table.AddCell(Text(row.Amount, valueSize, medium.Value, right: true));
            Separator(table);
        }
        layout.Add(table);
        LetterSummary(layout, Math.Max(widths[4], summaryWidth));
    }

    private static void FitLineColumns(double[] widths, double[] headerWidths, double available, double summaryWidth)
    {
        const int position = 0, description = 1, quantity = 2, price = 3, amount = 4;
        // Reserve a quarter of the page body for descriptions. Wrap IDs before numeric cells.
        widths[description] = Math.Max(headerWidths[description], available / 4);
        var remaining = available - widths.Sum();
        foreach (int column in new[] { position, quantity, price, amount })
        {
            if (remaining >= 0) break;
            var reduction = Math.Min(-remaining, widths[column] - headerWidths[column]);
            widths[column] -= reduction;
            remaining += reduction;
        }

        // Align the summary with the amount column when the larger bold total fits.
        if (summaryWidth > widths[amount] && summaryWidth - widths[amount] <= remaining)
        {
            remaining -= summaryWidth - widths[amount];
            widths[amount] = summaryWidth;
        }
        widths[description] += remaining;
    }

    private void LetterSummary(LayoutDocument layout, double amountWidth)
    {
        var totals = new Table(layout.ContentArea.Width - amountWidth, amountWidth)
        {
            BorderWidth = 0, CellPadding = new Thickness(8, 4), SpacingBefore = 4
        };
        Total(labels.Net, amounts.Net);
        Total(labels.FormatVatLabel(labels.Percentage(invoice.GlobalTax)), amounts.Vat);
        Total(labels.Total, amounts.Gross, highlight: true);

        // Keep totals, transfer details and payment terms together across page breaks.
        var summary = new Table(1) { BorderWidth = 0, CellPadding = 0 };
        var section = new Cell().Add(totals);
        if (!string.IsNullOrWhiteSpace(amounts.Exemption)) section.Add(Text(amounts.Exemption, 10));
        section.Add(new Spacer(SectionGap)).Add(PaymentBlock());
        if (!string.IsNullOrWhiteSpace(invoice.PaymentTermsNote))
            section.Add(new Spacer(SectionGap)).Add(Text(invoice.PaymentTermsNote, 10));
        summary.AddCell(section);
        layout.Add(summary);

        void Total(string name, decimal amount, bool highlight = false)
        {
            var font = highlight ? bold : BodyFont;
            totals.AddCell(Text(name, highlight ? 12 : 10, font, right: true).SetColor(highlight ? Ink : Muted));
            totals.AddCell(Text(labels.Money(amount), highlight ? 14 : 10, font, right: true).SetColor(Ink));
        }
    }

    private Table PaymentBlock()
    {
        var payment = invoice.PaymentMeans;
        var qr = PaymentQr();
        var labelWidth = qr == null ? 28 : 36;
        var table = new Table(labelWidth, 100 - labelWidth) { BorderWidth = 0, CellPadding = new Thickness(14, 2) };
        var headingPadding = new Thickness(14, 11, 14, 6);
        table.AddCell(new Cell { Background = Tint, Padding = headingPadding }
            .Add(Text(labels.AmountDue, 13, bold).SetColor(Accent)));
        table.AddCell(new Cell { Background = Tint, Padding = headingPadding }
            .Add(Text(labels.Money(amounts.Gross), 13, bold).SetColor(Accent)));
        if (invoice.DueDate is { } due) Field(labels.DueBy, labels.LetterDate(due));
        Field(labels.Reference, PaymentReference);
        Field(labels.AccountHolder, payment.Name);
        Field(labels.Bank, payment.BankName);
        if (!string.IsNullOrWhiteSpace(payment.Iban)) Field("IBAN", FormatIban(payment.Iban));
        Field("BIC", payment.Bic);
        table.AddCell(new Cell(2) { Background = Tint, Padding = new Thickness(0, 5) });
        if (qr == null) return table;

        var block = new Table(74, 26) { BorderWidth = 0, CellPadding = 0 };
        block.AddCell(new Cell { Background = Tint, VerticalAlignment = VerticalAlignment.Middle }.Add(table));
        qr.Background = Tint;
        qr.Padding = new Thickness(0, 8, 10, 8);
        block.AddCell(qr);
        return block;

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
        const double ruleY = 84;
        const double pageSize = 8.5;
        var pageNumber = labels.FormatPageNumber(page.PageNumber, page.TotalPages);
        var pageWidth = medium.Value.GetTextWidth(pageNumber, pageSize);
        page.Canvas.DrawLine(left, ruleY, right - pageWidth - 10, ruleY, Rule, 0.7);
        Label(page, pageNumber, right, ruleY - 3, pageWidth, pageSize, medium.Value, right: true, color: Muted);
        Label(page, sellerName, left, 68, 140, 9, bold, color: Ink);
        Label(page, seller.StreetName, left, 55, 140, 8.5, color: Muted);
        Label(page, $"{seller.PostCode} {seller.City}", left, 42, 140, 8.5, color: Muted);
        Column(left + 150, 165, false, Field(labels.Phone, seller.Telefone),
            Field(labels.Email, seller.Email), Field(labels.Website, seller.Website));
        Column(right, 162, true, Field(labels.VatId, seller.TaxId), Field(labels.TaxNumber, seller.LocalTaxNumber()),
            Field(labels.Registration, seller.CompanyId));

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
