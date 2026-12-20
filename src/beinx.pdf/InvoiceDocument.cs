using System.Globalization;
using System.Text;
using beinx.shared;
using MiPdf;
using MiPdf.Fonts;
using MiPdf.Graphics;
using MiPdf.Images;
using MiPdf.Layout;
using pax.XRechnung.NET.AnnotatedDtos;

namespace beinx.pdf;

internal sealed partial class InvoiceDocument(BlazorInvoiceDto invoice, string culture, InvoiceConversion amounts, InvoiceOptions options)
{
    private const double Margin = 50;
    private readonly InvoiceLabels labels = InvoiceLabels.For(culture);
    private readonly string? buyerReference = invoice.BuyerParty.BuyerReference?.Trim();
    private readonly string sellerName = invoice.SellerParty.DisplayName().Trim();
    private readonly string[] sellerDetails = SellerDetails(invoice.SellerParty);

    private readonly List<InvoiceLineAnnotationDto> ordered = invoice.InvoiceLines
        .OrderBy(line => long.TryParse(line.Id, out var n) ? (long?)n : null)
        .ThenBy(line => line.Id, StringComparer.Ordinal).ToList();

    // Share parsed fonts across renders. miPDFlib keeps glyph subsets and Unicode maps per document.
    private static readonly Lazy<PdfFont> light = new(() => Font("Light"));
    private static readonly Lazy<PdfFont> regular = new(() => Font("Regular"));
    private static readonly Lazy<PdfFont> medium = new(() => Font("Medium"));
    private static readonly PdfFont bold = Font("Bold");
    private PdfFont BodyFont => options.Layout == InvoiceLayout.Minimal ? light.Value : regular.Value;

    private static string[] SellerDetails(BlazorSellerAnnotationDto seller)
    {
        var headline = seller.DisplayName().Trim();
        return new[] { seller.PdfSubtitle, seller.RegistrationName?.Trim() }
            .OfType<string>()
            .Where(line => line.Length > 0 && line != headline)
            .Distinct().ToArray();
    }

    private static PdfFont Font(string weight)
    {
        using var stream = typeof(InvoiceDocument).Assembly.GetManifestResourceStream($"beinx.pdf.Inter-{weight}.ttf")
            ?? throw new InvalidOperationException($"Missing Inter {weight} font.");
        return PdfTrueTypeFont.FromStream(stream);
    }

    internal byte[] Render() => Create(null);

    internal byte[] RenderHybrid(string hexId, string xml) =>
        Create(pdf => InvoiceAttachment.Attach(pdf, hexId, xml));

    private byte[] Create(Action<PdfDocument>? attach)
    {
        using var pdf = PdfDocument.Create();
        pdf.Language = labels.Language;
        pdf.Info.Title = invoice.Id;
        pdf.Info.Author = sellerName;
        pdf.Info.Creator = sellerName;
        pdf.Info.CreationDate = pdf.Info.ModificationDate = new DateTimeOffset(invoice.IssueDate);
        var logo = Logo();
        switch (options.Layout)
        {
            case InvoiceLayout.Minimal: RenderMinimal(pdf, logo); break;
            case InvoiceLayout.Classic: RenderClassic(pdf, logo); break;
            case InvoiceLayout.Studio: RenderStudio(pdf, logo); break;
            default: throw new ArgumentOutOfRangeException(nameof(options.Layout));
        }
        attach?.Invoke(pdf);
        return pdf.ToArray();
    }

    private PdfImage? Logo()
    {
        if (string.IsNullOrEmpty(invoice.SellerParty.LogoReferenceId)) return null;
        var reference = invoice.AdditionalDocumentReferences.FirstOrDefault(d => d.Id == invoice.SellerParty.LogoReferenceId);
        return string.IsNullOrEmpty(reference?.Content) ? null : PdfImage.FromBytes(Convert.FromBase64String(reference.Content));
    }

    // Match the preview's substitution policy without altering embedded XML.
    private static string Printable(string? value, PdfFont font)
    {
        var result = new StringBuilder();
        foreach (var rune in (value ?? "").ReplaceLineEndings("\n").EnumerateRunes())
            if (rune.Value == '\n' || font.CanDisplay(rune.Value)) result.Append(rune);
            else result.Append('?');
        return result.ToString();
    }

    private Paragraph Text(string? value, double size = 11, PdfFont? font = null,
        bool right = false, double after = 0) =>
        new(Printable(value, font ?? BodyFont), font ?? BodyFont, size)
        {
            Alignment = right ? TextAlignment.Right : TextAlignment.Left,
            SpacingAfter = after, LineSpacing = 1.05, Kerning = false
        };

    // Fixed page decorations are measured separately from the flowing invoice body.
    private void Label(PageContext page, string? value, double x, double y, double width, double size = 10,
        PdfFont? font = null, bool right = false, PdfColor? color = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        font ??= BodyFont;
        var text = Printable(value, font).Replace('\n', ' ');
        double measured = font.GetTextWidth(text, size);
        if (measured > width) size *= width / measured;
        page.Canvas.DrawText(text, font, size, x, y, color, right ? TextAlignment.Right : TextAlignment.Left);
    }

    private Paragraph? BuyerReferenceLine(PdfFont valueFont, double after) =>
        string.IsNullOrEmpty(buyerReference) ? null :
            Text(labels.BuyerReference + "   ", 10, after: after).SetColor(Muted)
                .Add(Printable(buyerReference, valueFont), valueFont, 10, Ink);

    private void RenderMinimal(PdfDocument pdf, PdfImage? logo)
    {
        using var layout = new LayoutDocument(pdf, PageSize.A4, new Thickness(Margin, 136, Margin, 122));
        layout.Header = page => Header(page, logo);
        layout.Footer = Footer;
        Addresses(layout);
        layout.Add(Text(labels.Invoice, 16, bold, after: 6));
        foreach (var note in new[] { invoice.Note, amounts.Exemption })
            if (!string.IsNullOrWhiteSpace(note)) layout.Add(Text(note, after: 8));
        var reference = BuyerReferenceLine(bold, after: 10);
        layout.Add(Text($"{labels.Number}: {invoice.Id}", 12, bold, after: reference == null ? 12 : 4));
        if (reference != null) layout.Add(reference);
        Lines(layout);
        Summary(layout);
    }

    private void Header(PageContext page, PdfImage? logo)
    {
        var seller = invoice.SellerParty;
        double right = page.ContentArea.Right;
        double top = page.PageArea.Top - 60;
        double x = PageSize.A4.Width / 2;
        if (logo != null)
        {
            right -= DrawLogo(page, logo, top + 5) + 10;
        }
        Label(page, sellerName, x, top, right - x, 16, bold);
        for (int i = 0; i < sellerDetails.Length; i++)
            Label(page, sellerDetails[i], x, top - 18 - 14 * i, right - x, 11);
        Label(page, $"{sellerName} - {seller.StreetName} - {seller.PostCode} {seller.City}", Margin, top - 50, 330);
        Label(page, $"{labels.Date}: {labels.FormatDate(invoice.IssueDate, true)}", page.ContentArea.Right - 150, top - 50, 110);
        if (options.ShowPageNumbers)
            Label(page, $"{page.PageNumber}/{page.TotalPages}", page.ContentArea.Right, top - 50, 38, right: true);
    }

    private static double DrawLogo(PageContext page, PdfImage logo, double centerY, double maxWidth = 75, double maxHeight = 62)
    {
        double scale = Math.Min(maxWidth / logo.Width, maxHeight / logo.Height);
        double width = logo.Width * scale, height = logo.Height * scale;
        page.Canvas.DrawImage(logo, page.ContentArea.Right - width, centerY - height / 2, width, height);
        return width;
    }

    private static string FormatIban(string value)
    {
        var iban = CompactIban(value);
        return string.Join(" ", iban.Chunk(4).Select(chars => new string(chars)));
    }

    private void Footer(PageContext page)
    {
        var seller = invoice.SellerParty;
        var payment = invoice.PaymentMeans;
        if (!string.IsNullOrWhiteSpace(seller.CompanyId))
            Label(page, $"{labels.Registration}: {seller.CompanyId}", Margin, 100, 210);
        Label(page, sellerName, Margin, 85, 210);
        if (!string.IsNullOrWhiteSpace(seller.TaxId))
            Label(page, $"{labels.VatId}: {seller.TaxId}", Margin, 70, 210);
        if (seller.LocalTaxNumber() is { Length: > 0 } number)
            Label(page, $"{labels.TaxNumber}: {number}", Margin, 55, 210);
        const double bankX = 273;
        Label(page, payment.BankName, bankX, 100, 270);
        Label(page, payment.Name, bankX, 85, 270);
        if (!string.IsNullOrWhiteSpace(payment.Bic)) Label(page, $"BIC: {payment.Bic}", bankX, 70, 270);
        if (!string.IsNullOrWhiteSpace(payment.Iban))
            Label(page, $"IBAN: {FormatIban(payment.Iban)}", bankX, 55, 270);
    }

    private void Addresses(LayoutDocument layout)
    {
        var buyer = invoice.BuyerParty;
        var seller = invoice.SellerParty;
        var table = new Table(1, 1) { BorderWidth = 0, CellPadding = 0, SpacingAfter = 23 };
        var address = new Cell { Padding = new Thickness(0, 0, 16, 0) };
        address.Add(Text(buyer.RegistrationName, 15, bold, after: 3));
        address.Add(Text(buyer.StreetName, 13));
        if (!string.IsNullOrWhiteSpace(buyer.AdditionalStreetName)) address.Add(Text(buyer.AdditionalStreetName, 13));
        address.Add(Text($"{buyer.PostCode} {buyer.City}", 14));
        table.AddCell(address);
        var contact = new Cell();
        contact.Add(Text($"{labels.Phone}: {seller.Telefone}"));
        contact.Add(Text($"{labels.Email}: {seller.Email}"));
        if (!string.IsNullOrWhiteSpace(seller.Website)) contact.Add(Text($"{labels.Website}: {seller.Website}"));
        table.AddCell(contact);
        layout.Add(table);
    }

    private static bool IsDateOnly(DateTime? start, DateTime? end) =>
        start is { Hour: 0, Minute: 0 } && end is { Hour: 0, Minute: 0 };

    private static string Time(DateTime? date) => date?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";

    private static string Duration(decimal hours)
    {
        var minutes = decimal.Round(hours * 60, MidpointRounding.AwayFromZero);
        return $"{decimal.Truncate(minutes / 60):00}:{minutes % 60:00}";
    }

    private void Lines(LayoutDocument layout)
    {
        if (ordered.Count == 0)
        {
            layout.Add(Text(labels.EmptyDraft, after: 12));
            return;
        }
        var table = new Table(16, 39, 9, 9, 11, 16)
        {
            CellPadding = new Thickness(0, 2, 4, 2), BorderWidth = 0,
            HeaderBackground = PdfColor.White, RepeatHeader = true, SplitRowsAcrossPages = true,
            SpacingAfter = 6
        };
        foreach (var label in new[] { labels.Date, labels.Activity, labels.Start, labels.End, labels.Duration })
            table.AddHeaderCell(new Cell().Add(Text(label, 10, bold)));
        table.AddHeaderCell(new Cell().Add(Text($"{labels.Decimal(ordered[0].UnitPrice)} €/h", 10, bold, right: true)));

        foreach (var line in ordered)
        {
            table.AddCell(Text(labels.Period(line.StartDate, line.EndDate), 10));
            table.AddCell(Text(line.Name, 10));
            bool dateOnly = IsDateOnly(line.StartDate, line.EndDate);
            table.AddCell(Text(dateOnly ? "" : Time(line.StartDate), 10));
            table.AddCell(Text(dateOnly ? "" : Time(line.EndDate), 10));
            table.AddCell(Text(Duration(line.Quantity), 10));
            table.AddCell(Text(labels.Money(line.LineTotal), 10, right: true));
        }
        layout.Add(table);
    }

    private void Summary(LayoutDocument layout)
    {
        if (layout.RemainingHeight < 130) layout.NewPage();
        var qr = PaymentQr();
        var table = qr == null ? new Table(55, 25, 20) : new Table(25, 20);
        table.BorderWidth = 0;
        table.CellPadding = 2;
        table.SpacingBefore = 4;
        Total(labels.Net, amounts.Net, bold);
        Total($"{labels.Vat} {labels.Decimal(invoice.GlobalTax)}%", amounts.Vat, BodyFont);
        Total(labels.Total, amounts.Gross, bold);
        var terms = string.IsNullOrWhiteSpace(invoice.PaymentTermsNote) ? null : Text(invoice.PaymentTermsNote, after: 12);
        var closing = new Table(1) { BorderWidth = 0, CellPadding = 0 };
        closing.AddCell(new Cell().Add(Text(labels.Regards)).Add(Text(sellerName)));
        if (qr == null)
        {
            var right = layout.ContentArea.Right;
            layout.Canvas.DrawLine(right - 205, layout.CurrentY, right, layout.CurrentY, lineWidth: 1.5);
            table.SpacingAfter = 16;
            layout.Add(table);
            if (terms != null) layout.Add(terms);
            layout.Add(closing);
        }
        else
        {
            var summary = new Table(55, 45) { BorderWidth = 0, CellPadding = 0, SpacingAfter = 16 };
            qr.Padding = new Thickness(0, 0, 18, 0);
            qr.Add(Text($"{labels.Reference}: {PaymentReference}", 9).SetAlignment(TextAlignment.Center).SetSpacing(4, 0));
            summary.AddCell(qr);
            summary.AddCell(new Cell().Add(new HorizontalLine(1.5) { SpacingBefore = 0, SpacingAfter = 0 }).Add(table));
            // Keep the sign-off with the payment section unless the terms exceed one page.
            var section = new Cell().Add(summary);
            if (terms != null) section.Add(terms);
            section.Add(closing);
            var group = new Table(1) { BorderWidth = 0, CellPadding = 0, SplitRowsAcrossPages = true };
            group.AddCell(section);
            layout.Add(group);
        }

        void Total(string name, decimal amount, PdfFont font)
        {
            if (qr == null) table.AddCell(new Cell());
            table.AddCell(Text(name, font: font, right: true));
            table.AddCell(Text(labels.Money(amount), font: font, right: true));
        }
    }
}
