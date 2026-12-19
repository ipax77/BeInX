using System.Text;
using beinx.db.Services;
using beinx.shared;
using beinx.pdf;
using MiPdf;
using MiPdf.Objects;
using MiPdf.Text;

namespace beinx.Tests;

[TestClass]
public sealed class MiPdfTests
{
    // Byte generation and extraction must never require the browser module.
    private static PdfJsInterop Renderer() => new(null!, null!);
    private const string DocumentId = "00112233445566778899aabbccddeeff";

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Studio)]
    public void EmptyDraftPreviewsZeroWithoutChangingSavedAmountsOrEnablingExport(InvoiceLayout layout)
    {
        var invoice = Fixtures.SampleInvoice.CreateForQr();
        var line = invoice.InvoiceLines.Single();
        invoice.InvoiceLines.Clear();
        var options = new InvoiceOptions { Layout = layout, ShowPaymentQrCode = true };
        Assert.AreEqual((true, false), InvoiceConversion.PreviewOptions(invoice));
        using var pdf = PdfDocument.Open(InvoicePdf.RenderPreview(invoice, "de", options));
        var text = pdf.ExtractText();
        StringAssert.Contains(text, "Entwurf");
        StringAssert.Contains(text, "0,00 €");
        Assert.DoesNotContain("119,00 €", text);
        Assert.DoesNotContain("Per QR-Code bezahlen", text);
        Assert.IsEmpty(invoice.InvoiceLines);
        Assert.AreEqual(119m, invoice.PayableAmount);
        Assert.Throws<NotSupportedException>(() => InvoicePdf.Render(invoice, "de", options));
        invoice.InvoiceLines.Add(line);
        Assert.AreEqual((true, true), InvoiceConversion.PreviewOptions(invoice));
        using var populated = PdfDocument.Open(InvoicePdf.RenderPreview(invoice, "de", options));
        StringAssert.Contains(populated.ExtractText(), "119,00 €");
        Assert.DoesNotContain("Entwurf", populated.ExtractText());
    }

    [TestMethod]
    public void EmptyPreviewDoesNotOverrideUnsupportedFinancialData()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.InvoiceLines.Clear();
        invoice.DocumentCurrencyCode = "USD";
        Assert.IsFalse(InvoiceConversion.PreviewOptions(invoice).Pdf);
        invoice.DocumentCurrencyCode = "EUR";
        invoice.AdvancePayments.Add(new());
        Assert.IsFalse(InvoiceConversion.PreviewOptions(invoice).Pdf);
        invoice.AdvancePayments.Clear();
        invoice.LegalMonetaryTotal = new();
        Assert.IsFalse(InvoiceConversion.PreviewOptions(invoice).Pdf);
    }

    [TestMethod]
    public void PageNumbersCanBeHiddenWithoutChangingInvoiceContent()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        foreach (var layout in Enum.GetValues<InvoiceLayout>())
        {
            var options = new InvoiceOptions { Layout = layout };
            using var numbered = PdfDocument.Open(InvoicePdf.Render(invoice, "de", options));
            using var plain = PdfDocument.Open(InvoicePdf.Render(invoice, "de", options with { ShowPageNumbers = false }));
            StringAssert.Contains(numbered.ExtractText(), "1/1");
            Assert.DoesNotContain("1/1", plain.ExtractText());
            StringAssert.Contains(plain.ExtractText(), "119,00 €");
            Assert.AreEqual(numbered.Pages.Count, plain.Pages.Count);
        }
    }

    [TestMethod]
    public void AccentColorAndDecorationsApplyOnlyToStudio()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        var options = new InvoiceOptions { Layout = InvoiceLayout.Studio };
        string Content(InvoiceOptions settings)
        {
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "de", settings));
            return Encoding.ASCII.GetString(pdf.GetPage(1).GetContentBytes());
        }

        string studio = Content(options);
        StringAssert.Contains(studio, " c\n");
        Assert.AreEqual(studio, Content(options with { AccentColor = "broken" }));
        string clean = Content(options with { ShowDecorations = false, AccentColor = "#FFFF00" });
        Assert.DoesNotContain(" c\n", clean);
        StringAssert.Contains(clean, "1 1 0 rg");
        foreach (var layout in new[] { InvoiceLayout.Minimal, InvoiceLayout.Classic })
        {
            var original = options with { Layout = layout };
            Assert.AreEqual(Content(original), Content(original with { ShowDecorations = false, AccentColor = "#FFFF00" }));
        }
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Studio)]
    public void SellerSubtitleAppearsBelowHeadlineAndKeepsLegalName(InvoiceLayout layout)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        var seller = invoice.SellerParty;
        seller.RegistrationName = "Alex Fischer";
        seller.ContactName = seller.RegistrationName;
        seller.Name = "";
        string Render(string? subtitle)
        {
            seller.PdfSubtitle = subtitle;
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "de", layout));
            return pdf.GetPage(1).ExtractText();
        }

        var original = Render(null);
        Assert.AreEqual(original, Render("   "));
        var text = Render("IT Dienstleistungen");
        StringAssert.Contains(text, "Alex Fischer");
        StringAssert.Contains(text, "IT Dienstleistungen");
        Assert.IsTrue(text.IndexOf("Alex Fischer", StringComparison.Ordinal) < text.IndexOf("IT Dienstleistungen", StringComparison.Ordinal));

        seller.Name = "Fischer Digital";
        var withTradingName = Render("IT Dienstleistungen");
        StringAssert.Contains(withTradingName, "Fischer Digital");
        StringAssert.Contains(withTradingName, "IT Dienstleistungen");
        StringAssert.Contains(withTradingName, "Alex Fischer");
        Assert.IsTrue(withTradingName.IndexOf("IT Dienstleistungen", StringComparison.Ordinal) < withTradingName.IndexOf("Alex Fischer", StringComparison.Ordinal));
        Assert.AreEqual(Render(null), Render("Alex Fischer"));
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Studio)]
    public void OptionalBankNameKeepsAccountHolderAndOmitsBlankRows(InvoiceLayout layout)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.PaymentMeans.Bic = "";
        string Render(string? bankName)
        {
            invoice.PaymentMeans.BankName = bankName;
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", layout));
            return pdf.ExtractText();
        }

        var original = Render(null);
        Assert.DoesNotContain("Bank", original.Replace("Bank transfer", ""));
        Assert.AreEqual(original, Render(""));
        Assert.AreEqual(original, Render("   "));
        var text = Render("Example Bank");
        StringAssert.Contains(text, layout == InvoiceLayout.Minimal ? "Example Bank" : "Bank Example Bank");
        StringAssert.Contains(text, "Seller Account");
        StringAssert.Contains(text, "IBAN");
    }

    [TestMethod]
    [DataRow("en", "Pay by QR code")]
    [DataRow("de", "Per QR-Code bezahlen")]
    [DataRow("fr", "Payer par code QR")]
    [DataRow("es", "Pagar con código QR")]
    public void PaymentQrAppearsOnceWithTransferDetailsOnLastPage(string locale, string caption)
    {
        var invoice = Fixtures.SampleInvoice.CreateForQr();
        invoice.PaymentMeans.PaymentMeansTypeCode = "58";
        invoice.PaymentMeans.Bic = "";
        invoice.PaymentMeans.PaymentId = "REF-83";
        invoice.PaymentMeans.Name = "Müller & Fils";
        invoice.PaymentMeans.BankName = "Example International Cooperative Bank for Trade and Industry Frankfurt";
        for (int i = 2; i <= 45; i++)
        {
            var line = Fixtures.SampleInvoice.Create().InvoiceLines.Single();
            line.Id = i.ToString();
            invoice.InvoiceLines.Add(line);
        }
        invoice.PayableAmount = 45 * 119m;

        foreach (var layout in Enum.GetValues<InvoiceLayout>())
        {
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, locale, layout, showPaymentQrCode: true));
            Assert.IsGreaterThan(1, pdf.Pages.Count);
            var last = pdf.Pages.Last().ExtractText();
            StringAssert.Contains(last, caption);
            StringAssert.Contains(last, "REF-83");
            StringAssert.Contains(last, "Müller & Fils");
            StringAssert.Contains(last, "Example International");
            StringAssert.Contains(last, "Frankfurt");
            Assert.AreEqual(2, pdf.ExtractText().Split(caption).Length);
        }
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Studio)]
    public void PaymentQrIsOptionalAndInvalidDataKeepsOriginalLayout(InvoiceLayout layout)
    {
        var invoice = Fixtures.SampleInvoice.CreateForQr();
        invoice.Id = "INV-001";
        string Render(bool enabled)
        {
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", layout, enabled));
            return pdf.ExtractText();
        }
        Assert.DoesNotContain("Pay by QR code", Render(false));
        var enabled = Render(true);
        StringAssert.Contains(enabled, "Pay by QR code");
        StringAssert.Contains(enabled, "INV-001");
        if (layout == InvoiceLayout.Studio) StringAssert.Contains(enabled, "Payment reference");
        else StringAssert.Contains(enabled, layout == InvoiceLayout.Minimal ? "Payment reference: INV-001" : "Payment reference INV-001");
        foreach (Action<BlazorInvoiceDto> invalidate in new Action<BlazorInvoiceDto>[]
        {
            i => i.PaymentMeans.Name = " ",
            i => i.PaymentMeans.Name = "Name\nExtra field",
            i => i.PaymentMeans.Name = new string('A', 71),
            i => i.PaymentMeans.Iban = Fixtures.SampleInvoice.Create().PaymentMeans.Iban,
            i => i.PaymentMeans.Bic = "INVALID",
            i => { i.PaymentMeans.Iban = "GB82 WEST 1234 5698 7654 32"; i.PaymentMeans.Bic = ""; },
            i => i.PaymentMeans.PaymentId = new string('X', 141),
            i => i.PaymentMeans.PaymentId = new string('€', 120),
            i => i.InvoiceTypeCode = "381",
            i => { i.InvoiceLines[0].UnitPrice = 0; i.PayableAmount = 0; },
            i => { i.InvoiceLines[0].UnitPrice = -100; i.PayableAmount = -119; }
        })
        {
            invoice = Fixtures.SampleInvoice.CreateForQr();
            invalidate(invoice);
            Assert.AreEqual(Render(false), Render(true));
        }
    }

    [TestMethod]
    public void SharedFontsKeepUnicodeMapsSeparateAcrossConcurrentRenders()
    {
        Parallel.Invoke(
            () => Verify(InvoiceLayout.Minimal, 'Ø', 'Ž'),
            () => Verify(InvoiceLayout.Classic, 'Ž', 'Ø'));

        static void Verify(InvoiceLayout layout, char included, char excluded)
        {
            var invoice = Fixtures.SampleInvoice.Create();
            // Exercise every weight, including the medium invoice heading in layout 2.
            invoice.SellerParty.Name = $"Seller {included}";
            invoice.Id = $"INV-{included}";
            invoice.Note = $"Note {included}";
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", layout));
            StringAssert.Contains(pdf.ExtractText(), invoice.Note);
            var fonts = pdf.GetPage(1).Resources.GetDictionary(PdfName.Font)!;
            Assert.AreEqual(layout == InvoiceLayout.Minimal ? 2 : 3, fonts.Count);
            foreach (var key in fonts.Keys)
            {
                var map = fonts.GetDictionary(key)!.GetStream(PdfName.ToUnicode)!;
                var text = Encoding.ASCII.GetString(map.GetBytes());
                StringAssert.Contains(text, $"> <{(int)included:X4}>");
                Assert.DoesNotContain($"> <{(int)excluded:X4}>", text);
            }
        }
    }

    [TestMethod]
    [DataRow("de-DE", "Rechnungsnummer", "119,00 €")]
    [DataRow("en", "Invoice number", "€119.00")]
    [DataRow("fr", "Numéro de facture", "119,00 €")]
    [DataRow("es", "Número de factura", "119,00 €")]
    [DataRow("it", "Invoice number", "€119.00")]
    public async Task PlainInvoiceUsesSelectedLanguageAndNoAttachment(string locale, string label, string total)
    {
        await using var renderer = Renderer();
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        var data = await renderer.CreateInvoicePdfBytes(invoice, locale, layout: InvoiceLayout.Minimal);
        Assert.IsNull(await renderer.GetXmlString(data));
        Assert.AreEqual(PdfComparison.MissingInvoice, (await renderer.InspectInvoice(data)).Comparison);
        using var pdf = PdfDocument.Open(data);
        var text = pdf.ExtractText();
        StringAssert.Contains(text, label);
        StringAssert.Contains(text, total);
        StringAssert.Contains(text, "000/000/0000 0");
        StringAssert.Contains(text, "DE12 1234 1234 1234 1234 12");
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Studio)]
    public void LineTimesAreOmittedOnlyWhenBothAreMidnight(InvoiceLayout layout)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        var line = invoice.InvoiceLines.Single();
        line.Quantity = 1.5m;
        invoice.PayableAmount = 178.5m;
        var date = new DateTime(2026, 10, 24);

        string Render(DateTime start, DateTime end)
        {
            line.StartDate = start;
            line.EndDate = end;
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "de", layout));
            return pdf.ExtractText();
        }

        var single = Render(date, date);
        Assert.DoesNotContain("00:00", single);
        Assert.DoesNotContain("·", single);
        StringAssert.Contains(single, layout == InvoiceLayout.Minimal ? "24.10.26" : "24. Okt. 2026");
        StringAssert.Contains(single, layout == InvoiceLayout.Minimal ? "01:30" : "1,5 Std.");
        StringAssert.Contains(single, "150,00 €");

        var range = Render(date, date.AddDays(1));
        Assert.DoesNotContain("00:00", range);
        StringAssert.Contains(range, layout == InvoiceLayout.Minimal ? "24-25.10.26" : "24. Okt. 2026 – 25. Okt. 2026");

        var early = Render(date, date.AddMinutes(90));
        StringAssert.Contains(early, layout == InvoiceLayout.Minimal ? "00:00 01:30" : "00:00–01:30");
        var late = Render(date.AddHours(22), date.AddDays(1));
        StringAssert.Contains(late, "22:00");
        StringAssert.Contains(late, "00:00");
    }

    [TestMethod]
    [DataRow("de", "Pos. Bezeichnung", "Rechnungsbetrag", "119,00 €", "zzgl. 19 % USt.", "Seite 1/1")]
    [DataRow("en", "Item Description", "Invoice total", "€119.00", "VAT (19%)", "Page 1/1")]
    [DataRow("fr", "N° Désignation", "Total TTC", "119,00 €", "TVA (19 %)", "Page 1/1")]
    [DataRow("es", "N.º Descripción", "Total factura", "119,00 €", "IVA (19 %)", "Página 1/1")]
    public void LetterLayoutUsesLocalizedColumnsAndTotals(string locale, string headers, string total,
        string amount, string vat, string page)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, locale));
        Assert.AreEqual(1, pdf.Pages.Count);
        var text = pdf.ExtractText();
        foreach (var value in new[] { headers, total, amount, vat, page, "Test Job", "Buyer Name", "Seller Name", "09:00–10:00",
                     "Test Note", "DE12 1234 1234 1234 1234 12", "000/000/0000 0" })
            StringAssert.Contains(text, value);
    }

    [TestMethod]
    [DataRow("de", "1234,125 Std.", "123.456.789,12 €", "152.361.109.872,72 €", "181.456.634.327,59 €")]
    [DataRow("en", "1234.125 hr", "€123,456,789.12", "€152,361,109,872.72", "€181,456,634,327.59")]
    [DataRow("fr", "1234,125 h", "123 456 789,12 €", "152 361 109 872,72 €", "181 456 634 327,59 €")]
    [DataRow("es", "1234,125 h", "123.456.789,12 €", "152.361.109.872,72 €", "181.456.634.327,59 €")]
    public void FiveColumnLayoutsFitWidestFormattedRow(string locale, string quantity, string price, string amount, string gross)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        var first = invoice.InvoiceLines.Single();
        first.UnitPrice = 123456789.12m;
        first.Name = "Workshop";
        invoice.InvoiceLines.Add(new()
        {
            Id = "99887766", Name = "Consulting", QuantityCode = "HUR",
            Quantity = 1234.125m, UnitPrice = first.UnitPrice
        });
        invoice.PayableAmount = 181456634327.59m;
        foreach (var layout in new[] { InvoiceLayout.Classic, InvoiceLayout.Studio })
        {
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, locale, layout));
            var page = pdf.GetPage(1);
            var text = page.ExtractText();
            StringAssert.Contains(text, $"99887766 Consulting {quantity} {price} {amount}");
            StringAssert.Contains(text, gross);
            var words = PdfTextExtractor.ExtractWords(page);
            var firstX = words.Single(word => word.Text == "Workshop").Bounds.Left;
            var secondX = words.Single(word => word.Text == "Consulting").Bounds.Left;
            Assert.AreEqual(firstX, secondX, 0.1);
        }
    }

    [TestMethod]
    public void LetterLayoutWrapsOversizedPositionWithoutCrowdingDescriptionOrAmounts()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        var line = invoice.InvoiceLines.Single();
        line.Id = new string('8', 100);
        line.Name = "Consulting and implementation of the new accounting and reporting system";
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", InvoiceLayout.Classic));
        var page = pdf.GetPage(1);
        var words = PdfTextExtractor.ExtractWords(page);
        Assert.AreEqual(line.Id, string.Concat(words.Where(w => w.Text.All(c => c == '8')).Select(w => w.Text)));
        StringAssert.Contains(page.ExtractText(), "1 hr €100.00 €100.00");
        var description = words.Single(w => w.Text == "Description");
        var quantity = words.Single(w => w.Text == "Quantity");
        Assert.IsGreaterThan(100d, quantity.Bounds.Left - description.Bounds.Left);
        Assert.IsTrue(words.Any(w => w.Text == "system"));
    }

    [TestMethod]
    [DataRow("Guten Tag Frau Müller,\nhier sind die vereinbarten Leistungen.")]
    [DataRow("")]
    [DataRow("   ")]
    public void LetterLayoutUsesOnlyTheInvoiceNoteAsIntroductionWhenBuyerReferenceIsEmpty(string note)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.BuyerParty.BuyerReference = "";
        invoice.Note = note;
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "de", InvoiceLayout.Classic));
        var text = pdf.ExtractText().ReplaceLineEndings("\n");
        var heading = text.IndexOf("\nRechnung ", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, heading);
        var start = text.IndexOf('\n', heading + 1) + 1;
        var end = text.IndexOf("Pos. Bezeichnung", start, StringComparison.Ordinal);
        Assert.AreEqual(note.Trim(), text[start..end].Trim());
    }

    [TestMethod]
    public void LetterLayoutGroupsTransferDetailsAndUsesExplicitDatesAndReference()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.Id = "INV-2026-0001";
        invoice.IssueDate = new(2026, 12, 13);
        invoice.DueDate = new(2027, 1, 5);
        invoice.PaymentMeans.PaymentId = "REF-83";
        invoice.PaymentTermsNote = "Please use the reference above.\nThank you.";
        var line = invoice.InvoiceLines.Single();
        line.StartDate = invoice.IssueDate.AddHours(9);
        line.EndDate = invoice.IssueDate.AddHours(10);
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", InvoiceLayout.Classic));
        var text = pdf.ExtractText().ReplaceLineEndings("\n");
        StringAssert.Contains(text, "Item Description Quantity Unit price Amount");
        StringAssert.Contains(text, "Test Job 1 hr €100.00 €100.00");
        StringAssert.Contains(text, "13 Dec 2026 · 09:00–10:00");
        var start = text.IndexOf("Amount due", StringComparison.Ordinal);
        StringAssert.Contains(text[..start], "Invoice total €119.00");
        StringAssert.Contains(text, $"BIC BICABCDE\n{invoice.PaymentTermsNote}");
        Assert.DoesNotContain("Best regards", text);
        var note = text.IndexOf(invoice.PaymentTermsNote, StringComparison.Ordinal);
        Assert.AreEqual(note, text.LastIndexOf(invoice.PaymentTermsNote, StringComparison.Ordinal));
        var payment = text[start..note];
        foreach (var value in new[] { "€119.00", "Due date 5 January 2027",
                     "Payment reference REF-83", "Account holder Seller Account", "IBAN DE12 1234 1234 1234 1234 12", "BIC BICABCDE" })
            StringAssert.Contains(payment, value);
    }

    [TestMethod]
    public void LetterLayoutKeepsFreeTextTermsWithoutInventingADueDate()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.Id = "INV-1234";
        invoice.PaymentMeans.Name = "";
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", InvoiceLayout.Classic));
        var text = pdf.ExtractText();
        StringAssert.Contains(text, "Payment reference INV-1234");
        StringAssert.Contains(text, invoice.PaymentTermsNote);
        Assert.DoesNotContain("Due date", text);
        Assert.DoesNotContain("Account holder", text);
    }

    [TestMethod]
    public void LetterLayoutOmitsClosingWhenPaymentTermsAreBlank()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.PaymentTermsNote = "   ";
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "de", InvoiceLayout.Classic));
        var text = pdf.ExtractText();
        StringAssert.Contains(text, "BIC BICABCDE");
        Assert.DoesNotContain("Mit freundlichen Grüßen", text);
    }

    [TestMethod]
    public void LetterLayoutKeepsPaymentDetailsWithTerms()
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.DueDate = invoice.IssueDate.AddDays(14);
        for (int i = 2; i <= 8; i++)
        {
            var line = Fixtures.SampleInvoice.Create().InvoiceLines.Single();
            line.Id = i.ToString();
            invoice.InvoiceLines.Add(line);
        }
        invoice.PayableAmount = 952m;
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", InvoiceLayout.Classic));
        var lastPage = pdf.Pages.Last().ExtractText();
        foreach (var value in new[] { "Invoice total €952.00", "Amount due", "IBAN", invoice.PaymentTermsNote })
            StringAssert.Contains(lastPage, value);

        using var german = PdfDocument.Open(InvoicePdf.Render(invoice, "de-DE", InvoiceLayout.Classic));
        Assert.AreEqual(2, german.Pages.Count);
        StringAssert.Contains(german.GetPage(1).ExtractText(), "Seite 1/2");
        StringAssert.Contains(german.GetPage(2).ExtractText(), "Seite 2/2");
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal, "Tätigkeit")]
    [DataRow(InvoiceLayout.Classic, "Bezeichnung")]
    [DataRow(InvoiceLayout.Studio, "BEZEICHNUNG")]
    public async Task HybridEmbedsExactCiiAndKeepsPermanentId(InvoiceLayout layout, string heading)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.Note = "Prüfung & Abnahme";
        invoice.PaymentMeans = Fixtures.SampleInvoice.CreateForQr().PaymentMeans;
        var xml = ZugferdMapper.MapToZugferd(invoice);
        invoice.PaymentMeans.BankName = "Musterbank";
        invoice.SellerParty.PdfSubtitle = "IT Dienstleistungen";
        Assert.AreEqual(xml, ZugferdMapper.MapToZugferd(invoice));
        await using var renderer = Renderer();
        var bytes = await renderer.CreateInvoicePdfA3Bytes(invoice, "de", DocumentId, xml, layout: layout, showPaymentQrCode: true);
        Assert.AreEqual(xml, await renderer.GetXmlString(bytes));
        var inspection = await renderer.InspectInvoice(bytes);
        Assert.AreEqual(xml, inspection.Xml);
        Assert.AreEqual(PdfComparison.Completed, inspection.Comparison);
        Assert.IsEmpty(inspection.Findings, string.Join(", ", inspection.Findings));
        Assert.IsFalse(inspection.RequiresConfirmation);
        using var pdf = PdfDocument.Open(bytes);
        StringAssert.Contains(pdf.ExtractText(), heading);
        StringAssert.Contains(pdf.ExtractText(), "Per QR-Code bezahlen");
        StringAssert.Contains(pdf.ExtractText(), "Musterbank");
        StringAssert.Contains(pdf.ExtractText(), "IT Dienstleistungen");
        var attachment = pdf.Attachments.Single();
        Assert.AreEqual("factur-x.xml", attachment.FileName);
        Assert.AreEqual(AttachmentRelationship.Alternative, attachment.Relationship);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(xml), attachment.GetData());
        CollectionAssert.AreEqual(Convert.FromHexString(DocumentId), pdf.Trailer.GetArray(PdfName.ID)!.GetString(0)!.Bytes);
    }

    [TestMethod]
    [DataRow("de", "Käuferreferenz")]
    [DataRow("en", "Buyer reference")]
    [DataRow("es", "Referencia del comprador")]
    [DataRow("fr", "Référence de l’acheteur")]
    public void BuyerReferenceIsLocalizedAndSeparateFromThePaymentReference(string locale, string label)
    {
        var invoice = Fixtures.SampleInvoice.CreateForQr();
        invoice.BuyerParty.BuyerReference = "BUYER-100";
        invoice.PaymentMeans.PaymentId = "PAY-200";
        foreach (var layout in Enum.GetValues<InvoiceLayout>())
        {
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, locale, layout, showPaymentQrCode: true));
            var text = pdf.ExtractText();
            StringAssert.Contains(text, layout == InvoiceLayout.Studio ? label.ToUpperInvariant() : label);
            Assert.AreEqual(2, text.Split("BUYER-100").Length);
            StringAssert.Contains(text, "PAY-200");
            if (layout == InvoiceLayout.Classic)
                Assert.IsTrue(text.IndexOf("BUYER-100", StringComparison.Ordinal) < text.IndexOf(invoice.Note!, StringComparison.Ordinal));
        }
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Studio)]
    public void BlankBuyerReferenceOmitsLabelAndSpacing(InvoiceLayout layout)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        byte[] Content(string value)
        {
            invoice.BuyerParty.BuyerReference = value;
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", layout));
            Assert.DoesNotContain("BUYER REFERENCE", pdf.ExtractText().ToUpperInvariant());
            return pdf.GetPage(1).GetContentBytes();
        }
        CollectionAssert.AreEqual(Content(""), Content("   "));
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Studio)]
    public async Task HybridWithoutBuyerReferenceNeedsNoConfirmation(InvoiceLayout layout)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.BuyerParty.BuyerReference = "";
        var xml = ZugferdMapper.MapToZugferd(invoice);
        Assert.DoesNotContain("BuyerReference", xml);
        await using var renderer = Renderer();
        var bytes = await renderer.CreateInvoicePdfA3Bytes(invoice, "en", DocumentId, xml, layout: layout);
        var inspection = await renderer.InspectInvoice(bytes);
        Assert.AreEqual(PdfComparison.Completed, inspection.Comparison);
        Assert.IsFalse(inspection.RequiresConfirmation, string.Join(", ", inspection.Findings));
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Classic)]
    [DataRow(InvoiceLayout.Minimal)]
    [DataRow(InvoiceLayout.Studio)]
    public async Task LongBuyerReferenceWrapsWithoutTruncationOrConsistencyWarnings(InvoiceLayout layout)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.BuyerParty.BuyerReference = new string('W', 110);
        var xml = ZugferdMapper.MapToZugferd(invoice);
        await using var renderer = Renderer();
        var bytes = await renderer.CreateInvoicePdfA3Bytes(invoice, "en", DocumentId, xml, layout: layout);
        var inspection = await renderer.InspectInvoice(bytes);
        Assert.AreEqual(PdfComparison.Completed, inspection.Comparison);
        Assert.IsEmpty(inspection.Findings, string.Join(", ", inspection.Findings));
        using var pdf = PdfDocument.Open(bytes);
        var words = PdfTextExtractor.ExtractWords(pdf.GetPage(1)).Where(w => w.Text.All(c => c == 'W')).ToArray();
        Assert.AreEqual(invoice.BuyerParty.BuyerReference, string.Concat(words.Select(w => w.Text)));
        Assert.IsGreaterThan(1, words.Length);
        Assert.IsTrue(words.All(w => w.Bounds.Left >= 40 && w.Bounds.Right <= 555));
        StringAssert.Contains(pdf.ExtractText(), invoice.Note!);
    }

    [TestMethod]
    public async Task MissingPaymentReferenceIsReportedWithItsXmlValue()
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.PaymentMeans.PaymentId = "ONLY-IN-XML-84721";
        var xml = ZugferdMapper.MapToZugferd(invoice);
        invoice.PaymentMeans.PaymentId = "VISIBLE-331";
        await using var renderer = Renderer();
        var bytes = await renderer.CreateInvoicePdfA3Bytes(invoice, "en", DocumentId, xml);
        var result = await renderer.InspectInvoice(bytes);
        Assert.AreEqual(PdfComparison.Completed, result.Comparison);
        Assert.IsTrue(result.RequiresConfirmation);
        var finding = result.Findings.Single(f => f.BusinessTerm == "BT-83");
        Assert.AreEqual("ONLY-IN-XML-84721", finding.Value);
    }

    [TestMethod]
    public async Task BlankPageWithUtf8BomInvoiceReportsMissingValues()
    {
        var xml = ZugferdMapper.MapToZugferd(ZugferdTests.GetInvoiceAnnDto());
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("factur-x.xml", Encoding.UTF8.GetBytes("\uFEFF" + xml));
        await using var renderer = Renderer();
        var result = await renderer.InspectInvoice(pdf.ToArray());
        Assert.AreEqual(xml, result.Xml);
        Assert.AreEqual(PdfComparison.Completed, result.Comparison);
        Assert.IsTrue(result.Findings.Any(f => f.BusinessTerm == "BT-1"));
    }

    [TestMethod]
    public async Task UblWithFacturXFilenameCannotPassAsACleanComparison()
    {
        var ubl = new BlazorInvoiceMapper().ToXml(ZugferdTests.GetInvoiceAnnDto());
        var xml = pax.XRechnung.NET.XmlInvoiceWriter.Serialize(ubl);
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("factur-x.xml", Encoding.UTF8.GetBytes(xml));
        await using var renderer = Renderer();
        var inspection = await renderer.InspectInvoice(pdf.ToArray());
        Assert.AreEqual(xml, inspection.Xml);
        Assert.AreEqual(PdfComparison.Unavailable, inspection.Comparison);
        Assert.IsTrue(inspection.RequiresConfirmation);
    }

    [TestMethod]
    public async Task ReadsOriginalPdfLibInvoice()
    {
        var assembly = typeof(MiPdfTests).Assembly;
        using var pdf = assembly.GetManifestResourceStream("legacy-invoice.pdf")!;
        using var xml = new StreamReader(assembly.GetManifestResourceStream("legacy-invoice.xml")!);
        using var buffer = new MemoryStream();
        await pdf.CopyToAsync(buffer);
        await using var renderer = Renderer();
        var expected = (await xml.ReadToEndAsync()).ReplaceLineEndings();
        Assert.AreEqual(expected, (await renderer.GetXmlString(buffer.ToArray()))?.ReplaceLineEndings());
        var result = await renderer.InspectInvoice(buffer.ToArray());
        Assert.AreEqual(expected, result.Xml?.ReplaceLineEndings());
        Assert.AreEqual(PdfComparison.Unavailable, result.Comparison);
        Assert.IsTrue(result.RequiresConfirmation);
    }

    [TestMethod]
    public async Task InvoiceXmlTakesPriorityAndAssociatedFilesAreReadable()
    {
        await using var renderer = Renderer();
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("other.xml", "<other/>"u8.ToArray());
        var second = ZugferdMapper.MapToZugferd(ZugferdTests.GetInvoiceAnnDto());
        pdf.AddAttachment("factur-x.xml", Encoding.UTF8.GetBytes(second));
        var first = second.Replace("04011000-12345-34", "BUYER-FIRST", StringComparison.Ordinal);
        Assert.AreNotEqual(first, second);
        pdf.AddAttachment("INVOICE.XML", Encoding.UTF8.GetBytes(first));
        Assert.AreEqual(first, await renderer.GetXmlString(pdf.ToArray()));
        var result = await renderer.InspectInvoice(pdf.ToArray());
        Assert.AreEqual(first, result.Xml);
        Assert.AreEqual(PdfComparison.Unavailable, result.Comparison);
        Assert.IsEmpty(result.Findings);
        pdf.Catalog.Remove(PdfName.Get("Names"));
        Assert.AreEqual(first, await renderer.GetXmlString(pdf.ToArray()));
        Assert.AreEqual(PdfComparison.Unavailable, (await renderer.InspectInvoice(pdf.ToArray())).Comparison);
    }

    [TestMethod]
    public async Task InvalidUtf8IsRejected()
    {
        await using var renderer = Renderer();
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("ZUGFeRD-invoice.xml", [0xff]);
        await Assert.ThrowsExactlyAsync<DecoderFallbackException>(async () => await renderer.GetXmlString(pdf.ToArray()));
        await Assert.ThrowsExactlyAsync<DecoderFallbackException>(async () => await renderer.InspectInvoice(pdf.ToArray()));
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Minimal, "01:30")]
    [DataRow(InvoiceLayout.Classic, "08:00–09:30")]
    [DataRow(InvoiceLayout.Studio, "08:00–09:30")]
    public async Task MultipagePreviewSortsWithoutChangingDraftAndUsesProvidedTotals(InvoiceLayout layout, string time)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.InvoiceLines.Clear();
        for (int i = 85; i >= 1; i--)
            invoice.InvoiceLines.Add(new() { Id = i.ToString(), QuantityCode = "HUR", Name = $"Position-{i:000}",
                Quantity = 1.5m, UnitPrice = 100m, StartDate = new(2025, 2, 1, 8, 0, 0), EndDate = new(2025, 2, 1, 9, 30, 0) });
        var amounts = new InvoiceConversion(12750m, 2422.50m, 15172.50m, "S", "Special note");
        await using var renderer = Renderer();
        var bytes = await renderer.CreateInvoicePdfBytes(invoice, "en", amounts, layout);
        using var pdf = PdfDocument.Open(bytes);
        var text = pdf.ExtractText();
        Assert.IsTrue(pdf.Pages.Count > 1);
        Assert.AreEqual("85", invoice.InvoiceLines[0].Id);
        StringAssert.Contains(text, "Special note");
        StringAssert.Contains(text, time);
        StringAssert.Contains(text, "€15,172.50");
        int previous = -1;
        for (int i = 1; i <= 85; i++)
        {
            int position = text.IndexOf($"Position-{i:000}", StringComparison.Ordinal);
            Assert.IsTrue(position > previous, $"Missing or misplaced line {i}");
            previous = position;
        }
    }

    [TestMethod]
    public async Task UnsupportedUnitsStillBlockConversion()
    {
        await using var renderer = Renderer();
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.InvoiceLines[0].QuantityCode = "C62";
        await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await renderer.CreateInvoicePdfBytes(invoice, "de"));
    }
}
