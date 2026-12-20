using beinx.shared;
using MiPdf;
using MiPdf.Fonts;
using MiPdf.Graphics;
using MiPdf.Images;
using MiPdf.Layout;

namespace beinx.pdf;

internal sealed partial class InvoiceDocument
{
    private void RenderStudio(PdfDocument pdf, PdfImage? logo)
    {
        var accent = PdfColor.FromHex(InvoiceOptions.NormalizeAccentColor(options.AccentColor));
        var onLight = Luminance(accent) > 0.18;
        var heading = onLight ? Ink : accent;
        using var layout = new LayoutDocument(pdf, PageSize.A4, new Thickness(42, 64, 42, 100));
        layout.Header = page => StudioHeader(page, logo, accent, onLight);
        layout.Footer = StudioFooter;

        // Reserve the large banner only on the first page.
        layout.Add(new Spacer(177));
        var buyer = invoice.BuyerParty;
        const double metadataPercent = 40;
        var details = new Table(100 - metadataPercent, metadataPercent)
        {
            BorderWidth = 0, CellPadding = 0, SpacingAfter = 21
        };
        var recipient = new Cell { Padding = new Thickness(0, 0, 12, 0) }
            .Add(Text(labels.BillTo.ToUpperInvariant(), 8.5, bold, after: 7).SetColor(heading))
            .Add(Text(buyer.RegistrationName, 12, bold, after: 3).SetColor(Ink));
        foreach (var line in new[] { buyer.AdditionalStreetName, buyer.StreetName, $"{buyer.PostCode} {buyer.City}" })
            if (!string.IsNullOrWhiteSpace(line)) recipient.Add(Text(line, 10.5, after: 2).SetColor(Ink));
        details.AddCell(recipient);
        var metadata = new Cell()
            .Add(Text(labels.Date.ToUpperInvariant(), 8.5, bold, right: true, after: 7).SetColor(heading))
            .Add(Text(labels.LetterDate(invoice.IssueDate), 11, bold, right: true).SetColor(Ink));
        Cell? fullWidthReference = null;
        if (!string.IsNullOrEmpty(buyerReference))
        {
            // Text extraction reads across columns. Keep wrapped references clear of the address.
            const double size = 10.5;
            var value = Printable(buyerReference, medium.Value);
            var available = layout.ContentArea.Width * metadataPercent / 100;
            if (value.Contains('\n') || medium.Value.GetTextWidth(value, size) > available)
                fullWidthReference = new Cell(2);
            (fullWidthReference ?? metadata).Add(new Spacer(12))
                .Add(Text(labels.BuyerReference.ToUpperInvariant(), 8.5, bold, right: true, after: 5).SetColor(heading))
                .Add(Text(value, size, medium.Value, right: true).SetColor(Ink));
        }
        details.AddCell(metadata);
        if (fullWidthReference != null) details.AddCell(fullWidthReference);
        layout.Add(details);
        if (!string.IsNullOrWhiteSpace(invoice.Note)) layout.Add(Text(invoice.Note, 10.5, after: 18).SetColor(Ink));
        Items(layout);
        StudioSummary(layout, accent, heading);
    }

    private static double Luminance(PdfColor color)
    {
        static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(color.C1) + 0.7152 * Linear(color.C2) + 0.0722 * Linear(color.C3);
    }

    private void StudioHeader(PageContext page, PdfImage? logo, PdfColor accent, bool onLight)
    {
        var seller = invoice.SellerParty;
        double left = page.ContentArea.Left, right = page.ContentArea.Right, top = page.PageArea.Top;
        double center = top - (page.PageNumber == 1 ? 40 : 32);
        var x = left;
        if (logo != null)
        {
            double scale = Math.Min(44d / logo.Width, 44d / logo.Height);
            page.Canvas.DrawImage(logo, left, center - logo.Height * scale / 2, logo.Width * scale, logo.Height * scale);
            x += logo.Width * scale + 12;
        }
        if (page.PageNumber > 1)
        {
            Label(page, sellerName, x, center - 4, 285 - x, 11, bold, color: Ink);
            Label(page, $"{labels.Invoice}  /  {invoice.Id}", right, center - 4, 250, 10, medium.Value, true, Ink);
            return;
        }

        double nameY = center + (sellerDetails.Length switch { 0 => -5, 1 => 1, _ => 8 });
        Label(page, sellerName, x, nameY, 324 - x, 14, bold, color: Ink);
        for (int i = 0; i < sellerDetails.Length; i++)
            Label(page, sellerDetails[i], x, nameY - 14 * (i + 1), 324 - x, 9.5, color: Muted);
        var address = new[] { seller.StreetName, seller.AdditionalStreetName, $"{seller.PostCode} {seller.City}" }
            .Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        for (int i = 0; i < address.Length; i++)
            Label(page, address[i], right, center - 4 + (address.Length - 1) * 7 - i * 14, 215, 9.5, right: true, color: Muted);

        double bottom = top - 213;
        page.Canvas.DrawRectangle(0, bottom, page.PageArea.Width, 130, fill: accent);
        if (options.ShowDecorations)
        {
            // A fan of cubic curves, clipped to the colored band. Use solid RGB for PDF/A.
            double target = onLight ? 0 : 1;
            double Blend(double c) => c * 0.7 + target * 0.3;
            var wave = PdfColor.Rgb(Blend(accent.C1), Blend(accent.C2), Blend(accent.C3));
            var canvas = page.Canvas.SaveState().Rectangle(0, bottom, page.PageArea.Width, 130).Clip()
                .SetStrokeColor(wave).SetLineWidth(0.38);
            for (int i = 0; i <= 23; i++)
            {
                double t = i / 23d;
                canvas.MoveTo(235 + t * 126, bottom)
                    .CurveTo(297 + t * 74, bottom + 65, 328 + t * 2, bottom + 15, 395 + t * 72, bottom + 130)
                    .Stroke();
            }
            canvas.RestoreState();
        }

        var foreground = onLight ? PdfColor.Black : PdfColor.White;
        var highlight = Luminance(accent) < 0.115 ? PdfColor.FromHex("#97F5E9") : foreground;
        Label(page, labels.Invoice, left, bottom + 62, 242, 35, bold, color: foreground);
        Label(page, invoice.Id, left + 1, bottom + 36, 228, 12.5, bold, color: highlight);
        Label(page, labels.AmountDue.ToUpperInvariant(), right, bottom + 94, 200, 8.5, bold, true, highlight);
        Label(page, labels.Money(amounts.Gross), right, bottom + 60, 222, 29, bold, true, foreground);
        if (invoice.DueDate is { } due)
            Label(page, $"{labels.DueBy} {labels.LetterDate(due)}", right, bottom + 36, 222, 10, right: true, color: foreground);
    }

    private void StudioSummary(LayoutDocument layout, PdfColor accent, PdfColor heading)
    {
        double amountWidth = Math.Max(103, Math.Ceiling(bold.GetTextWidth(labels.Money(amounts.Gross), 16)) + 8);
        var totals = new Table(125, amountWidth) { CellPadding = new Thickness(0, 4), BorderWidth = 0 };
        Total(labels.Net, amounts.Net);
        Total(labels.FormatVatLabel(labels.Percentage(invoice.GlobalTax)), amounts.Vat);
        totals.AddCell(new Cell(2).Add(new HorizontalLine(0.7, Rule) { SpacingBefore = 1, SpacingAfter = 1 }));
        Total(labels.Total, amounts.Gross, true);
        double width = Math.Min(125 + amountWidth, layout.ContentArea.Width - 1);
        var summary = new Table(layout.ContentArea.Width - width, width) { BorderWidth = 0, CellPadding = 0, SpacingBefore = 12 };
        summary.AddCell(new Cell());
        summary.AddCell(totals);

        var section = new Cell().Add(summary);
        if (!string.IsNullOrWhiteSpace(amounts.Exemption)) section.Add(Text(amounts.Exemption, 10));
        var qr = PaymentQr();
        bool terms = !string.IsNullOrWhiteSpace(invoice.PaymentTermsNote);
        // Keep the generous gap on short invoices and compact it before forcing a page break.
        double gap = Math.Clamp(layout.RemainingHeight - (qr == null ? 175 : 218) - (terms ? 30 : 0), 16, 64);
        section.Add(new HorizontalLine(1.3, accent) { SpacingBefore = gap, SpacingAfter = 10 })
            .Add(StudioPayment(heading, qr));
        if (terms) section.Add(Text(invoice.PaymentTermsNote, 10).SetSpacing(12, 0));
        var group = new Table(1) { BorderWidth = 0, CellPadding = 0, SplitRowsAcrossPages = true };
        group.AddCell(section);
        layout.Add(group);

        void Total(string label, decimal value, bool highlight = false)
        {
            totals.AddCell(new Cell { VerticalAlignment = VerticalAlignment.Middle }
                .Add(Text(label, highlight ? 11 : 10, highlight ? bold : BodyFont).SetColor(highlight ? Ink : Muted)));
            totals.AddCell(Text(labels.Money(value), highlight ? 16 : 10, highlight ? bold : BodyFont, right: true)
                .SetColor(highlight ? heading : Ink));
        }
    }

    private Table StudioPayment(PdfColor heading, Cell? qr)
    {
        var payment = invoice.PaymentMeans;
        var block = qr == null ? new Table(46, 54) : new Table(28, 49, 23);
        block.BorderWidth = 0;
        block.CellPadding = 0;
        block.AddCell(new Cell { Padding = new Thickness(0, 0, 12, 0) }
            .Add(Text(labels.Transfer, 15, bold, after: 10).SetColor(heading))
            .Add(Text(labels.Reference, 9, after: 4).SetColor(Muted))
            .Add(Text(PaymentReference, 12, bold).SetColor(Ink)));

        var bank = new Table(30, 70) { BorderWidth = 0, CellPadding = new Thickness(3, 4) };
        Field(labels.AccountHolder, payment.Name);
        Field(labels.Bank, payment.BankName);
        if (!string.IsNullOrWhiteSpace(payment.Iban)) Field("IBAN", FormatIban(payment.Iban), bold);
        Field("BIC", payment.Bic);
        block.AddCell(bank);
        if (qr != null) block.AddCell(qr);
        return block;

        void Field(string label, string? value, PdfFont? font = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            bank.AddCell(Text(label, 9).SetColor(Muted));
            bank.AddCell(Text(value, 9.5, font).SetColor(Ink));
        }
    }

    private void StudioFooter(PageContext page)
    {
        var seller = invoice.SellerParty;
        var left = page.ContentArea.Left;
        var right = page.ContentArea.Right;
        DrawPageRule(page, 86, 8);
        Column(labels.Contact, seller.Email, left, 177);
        Column(labels.Phone, seller.Telefone, left + 188, 124);
        Column(labels.VatId, seller.TaxId, left + 324, 88);
        Column(labels.TaxNumber, seller.LocalTaxNumber(), right, 93, true);
        Label(page, seller.Website, left, 31, 250, 9, color: Muted);
        if (!string.IsNullOrWhiteSpace(seller.CompanyId))
            Label(page, $"{labels.Registration}: {seller.CompanyId}", right, 31, 250, 9, right: true, color: Muted);

        void Column(string name, string? value, double x, double width, bool alignRight = false)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            Label(page, name.ToUpperInvariant(), x, 64, width, 8, bold, alignRight, Muted);
            Label(page, value, x, 46, width, 9, right: alignRight, color: Ink);
        }
    }
}
