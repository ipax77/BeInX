using beinx.shared;
using MiPdf.Graphics;
using MiPdf.Layout;

namespace beinx.pdf;

internal sealed partial class InvoiceDocument
{
    private void DrawPageRule(PageContext page, double y, double size)
    {
        double right = page.ContentArea.Right;
        if (options.ShowPageNumbers)
        {
            string number = labels.FormatPageNumber(page.PageNumber, page.TotalPages);
            double width = medium.Value.GetTextWidth(number, size);
            Label(page, number, right, y - 3, width, size, medium.Value, right: true, color: Muted);
            right -= width + 10;
        }
        page.Canvas.DrawLine(page.ContentArea.Left, y, right, y, Rule, 0.7);
    }

    private static void Separator(Table table) =>
        table.AddCell(new Cell(table.ColumnCount) { Background = Rule, Padding = new Thickness(0, 0.35) });

    private double Items(LayoutDocument layout)
    {
        bool studio = options.Layout == InvoiceLayout.Studio;
        double headerSize = studio ? 8 : 9.5;
        const double valueSize = 10;
        var emphasisFont = studio ? bold : medium.Value;
        var padding = studio ? new Thickness(0, 13) : new Thickness(8, 8);
        var gutter = studio ? 16 : padding.Horizontal;
        string[] columns = [labels.Position, labels.Description, labels.Quantity, labels.Price, labels.Amount];
        if (studio) columns = columns.Select(c => c.ToUpperInvariant()).ToArray();
        var rows = ordered.Select(line => new
        {
            Line = line,
            Position = Printable(line.Id, BodyFont),
            Quantity = $"{labels.Decimal(line.Quantity)} {labels.Hours}",
            Price = labels.Money(line.UnitPrice),
            Amount = labels.Money(line.LineTotal)
        }).ToArray();

        var headerWidths = columns.Select(name =>
            Math.Ceiling(emphasisFont.GetTextWidth(name, headerSize)) + gutter).ToArray();
        double ValueWidth(string value, bool emphasis = false) =>
            Math.Ceiling((emphasis ? emphasisFont : BodyFont).GetTextWidth(value, valueSize)) + gutter;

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
        if (studio)
        {
            widths[0] = Math.Max(39, widths[0]);
            widths[3] = Math.Max(108, widths[3]);
            widths[4] = Math.Max(103, widths[4]);
        }
        FitLineColumns(widths, headerWidths, available, summaryWidth);

        var table = new Table(widths)
        {
            BorderWidth = 0, CellPadding = padding, HeaderBackground = studio ? PdfColor.White : Tint, RepeatHeader = true
        };
        for (int i = 0; i < columns.Length; i++)
            table.AddHeaderCell(new Cell { Padding = studio ? new Thickness(0, 8) : padding }
                .Add(Text(columns[i], headerSize, emphasisFont, right: i >= 2).SetColor(studio ? Muted : Ink)));
        if (studio)
            table.AddHeaderCell(new Cell(columns.Length) { Background = Ink, Padding = new Thickness(0, 0.6) });

        if (rows.Length == 0)
            table.AddCell(new Cell(columns.Length).Add(Text(labels.EmptyDraft).SetColor(Muted)));

        foreach (var row in rows)
        {
            var line = row.Line;
            table.AddCell(Text(row.Position, valueSize).SetColor(Muted));
            var description = new Cell().Add(Text(line.Name, studio ? 11 : 10.5, emphasisFont).SetColor(Ink));
            if (line.StartDate is { } start && line.EndDate is { } end)
            {
                description.Add(Text(ItemPeriod(start, end), 9).SetSpacing(3, 0).SetColor(Muted));
            }
            if (studio) description.Padding = new Thickness(0, 13, 8, 13);
            table.AddCell(description);
            table.AddCell(Text(row.Quantity, valueSize, right: true));
            table.AddCell(Text(row.Price, valueSize, right: true));
            table.AddCell(Text(row.Amount, valueSize, emphasisFont, right: true));
            Separator(table);
        }
        layout.Add(table);
        return Math.Max(widths[4], summaryWidth);
    }

    private string ItemPeriod(DateTime start, DateTime end)
    {
        var first = labels.LetterDate(start, true);
        bool sameDay = start.Date == end.Date;
        if (IsDateOnly(start, end))
            return sameDay ? first : $"{first} – {labels.LetterDate(end, true)}";

        return sameDay
            ? $"{first} · {Time(start)}–{Time(end)}"
            : $"{first} · {Time(start)} – {labels.LetterDate(end, true)} · {Time(end)}";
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
}
