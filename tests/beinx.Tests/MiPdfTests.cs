using System.Text;
using beinx.db.Services;
using beinx.shared;
using BlazorInvoice.Pdf;
using MiPdf;
using MiPdf.Objects;

namespace beinx.Tests;

[TestClass]
public sealed class MiPdfTests
{
    // Byte generation and extraction must never require the browser module.
    private static PdfJsInterop Renderer(InvoiceLayout layout = InvoiceLayout.Layout1) => new(null!, null!) { Layout = layout };
    private const string DocumentId = "00112233445566778899aabbccddeeff";

    [TestMethod]
    public void SharedFontsKeepUnicodeMapsSeparateAcrossConcurrentRenders()
    {
        Parallel.Invoke(
            () => Verify(InvoiceLayout.Layout1, 'Ø', 'Ž'),
            () => Verify(InvoiceLayout.Layout2, 'Ž', 'Ø'));

        static void Verify(InvoiceLayout layout, char included, char excluded)
        {
            var invoice = Fixtures.SampleInvoice.Create();
            // The seller name and note exercise bold and light in both layouts.
            invoice.SellerParty.Name = $"Seller {included}";
            invoice.Note = $"Note {included}";
            using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "en", layout));
            StringAssert.Contains(pdf.ExtractText(), invoice.Note);
            var fonts = pdf.GetPage(1).Resources.GetDictionary(PdfName.Font)!;
            Assert.AreEqual(2, fonts.Count);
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
        var data = await renderer.CreateInvoicePdfBytes(invoice, locale);
        Assert.IsNull(await renderer.GetXmlString(data));
        using var pdf = PdfDocument.Open(data);
        var text = pdf.ExtractText();
        StringAssert.Contains(text, label);
        StringAssert.Contains(text, total);
        StringAssert.Contains(text, "000/000/0000 0");
        StringAssert.Contains(text, "DE12 1234 1234 1234 1234 12");
    }

    [TestMethod]
    [DataRow("de", "Bezeichnung", "Rechnungsbetrag", "119,00 €")]
    [DataRow("en", "Description", "Total", "€119.00")]
    [DataRow("fr", "Désignation", "Total TTC", "119,00 €")]
    [DataRow("es", "Descripción", "Total", "119,00 €")]
    public void LetterLayoutUsesLocalizedColumnsAndTotals(string locale, string description, string total, string amount)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, locale, InvoiceLayout.Layout2));
        Assert.AreEqual(1, pdf.Pages.Count);
        var text = pdf.ExtractText();
        foreach (var value in new[] { description, total, amount, "Test Job", "Buyer Name", "Seller Name", "09:00–10:00",
                     "Test Note", "DE12 1234 1234 1234 1234 12", "000/000/0000 0" })
            StringAssert.Contains(text, value);
    }

    [TestMethod]
    [DataRow("Guten Tag Frau Müller,\nhier sind die vereinbarten Leistungen.")]
    [DataRow("")]
    [DataRow("   ")]
    public void LetterLayoutUsesOnlyTheInvoiceNoteAsIntroduction(string note)
    {
        var invoice = Fixtures.SampleInvoice.Create();
        invoice.Note = note;
        using var pdf = PdfDocument.Open(InvoicePdf.Render(invoice, "de", InvoiceLayout.Layout2));
        var text = pdf.ExtractText().ReplaceLineEndings("\n");
        StringAssert.Contains(text, $"\nRechnung\n{(note.Trim().Length == 0 ? "" : note + "\n")}Position");
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Layout1, "Tätigkeit")]
    [DataRow(InvoiceLayout.Layout2, "Bezeichnung")]
    public async Task HybridEmbedsExactCiiAndKeepsPermanentId(InvoiceLayout layout, string heading)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.Note = "Prüfung & Abnahme";
        var xml = ZugferdMapper.MapToZugferd(invoice);
        await using var renderer = Renderer(layout);
        var bytes = await renderer.CreateInvoicePdfA3Bytes(invoice, "de", DocumentId, xml);
        Assert.AreEqual(xml, await renderer.GetXmlString(bytes));
        using var pdf = PdfDocument.Open(bytes);
        StringAssert.Contains(pdf.ExtractText(), heading);
        var attachment = pdf.Attachments.Single();
        Assert.AreEqual("factur-x.xml", attachment.FileName);
        Assert.AreEqual(AttachmentRelationship.Alternative, attachment.Relationship);
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(xml), attachment.GetData());
        CollectionAssert.AreEqual(Convert.FromHexString(DocumentId), pdf.Trailer.GetArray(PdfName.ID)!.GetString(0)!.Bytes);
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
        var actual = await renderer.GetXmlString(buffer.ToArray());
        Assert.AreEqual((await xml.ReadToEndAsync()).ReplaceLineEndings(), actual?.ReplaceLineEndings());
    }

    [TestMethod]
    public async Task InvoiceXmlTakesPriorityAndAssociatedFilesAreReadable()
    {
        await using var renderer = Renderer();
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("other.xml", "<other/>"u8.ToArray());
        pdf.AddAttachment("factur-x.xml", "<second/>"u8.ToArray());
        pdf.AddAttachment("INVOICE.XML", "<first/>"u8.ToArray());
        Assert.AreEqual("<first/>", await renderer.GetXmlString(pdf.ToArray()));
        pdf.Catalog.Remove(PdfName.Get("Names"));
        Assert.AreEqual("<first/>", await renderer.GetXmlString(pdf.ToArray()));
    }

    [TestMethod]
    public async Task InvalidUtf8IsRejected()
    {
        await using var renderer = Renderer();
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("ZUGFeRD-invoice.xml", [0xff]);
        await Assert.ThrowsExactlyAsync<DecoderFallbackException>(async () => await renderer.GetXmlString(pdf.ToArray()));
    }

    [TestMethod]
    [DataRow(InvoiceLayout.Layout1, "01:30")]
    [DataRow(InvoiceLayout.Layout2, "08:00–09:30")]
    public async Task MultipagePreviewSortsWithoutChangingDraftAndUsesProvidedTotals(InvoiceLayout layout, string time)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.InvoiceLines.Clear();
        for (int i = 85; i >= 1; i--)
            invoice.InvoiceLines.Add(new() { Id = i.ToString(), QuantityCode = "HUR", Name = $"Position-{i:000}",
                Quantity = 1.5m, UnitPrice = 100m, StartDate = new(2025, 2, 1, 8, 0, 0), EndDate = new(2025, 2, 1, 9, 30, 0) });
        var amounts = new InvoiceConversion(12750m, 2422.50m, 15172.50m, "S", "Special note");
        await using var renderer = Renderer(layout);
        var bytes = await renderer.CreateInvoicePdfBytes(invoice, "en", amounts);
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
