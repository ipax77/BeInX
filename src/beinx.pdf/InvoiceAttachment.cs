using System.Text;
using MiPdf;
using MiPdf.Invoicing;
using MiPdf.Objects;

namespace BlazorInvoice.Pdf;

internal static class InvoiceAttachment
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly string[] Names = ["invoice.xml", "factur-x.xml", "zugferd-invoice.xml"];
    private static readonly PdfName UnicodeFile = PdfName.Get("UF");

    internal static void Attach(PdfDocument pdf, string hexId, string xml)
    {
        var id = new PdfString(Convert.FromHexString(hexId), hex: true);
        // The writer retains the permanent ID and creates a new revision ID on save.
        pdf.Trailer[PdfName.ID] = new PdfArray(id, id);
        FacturX.Attach(pdf, Utf8.GetBytes(xml), FacturXProfile.EN16931);
    }

    internal static string? Read(byte[] bytes)
    {
        using var pdf = PdfDocument.Open(bytes);
        var files = pdf.Attachments.Select(a => (Name: (string?)a.Name, Spec: a.FileSpec)).ToList();
        // Older producers sometimes only supply catalog /AF, without an EmbeddedFiles tree.
        if (pdf.Catalog.GetArray(PdfName.Get("AF")) is { } associated)
            for (int i = 0; i < associated.Count; i++)
                if (associated.GetDictionary(i) is { } spec)
                    files.Add((null, spec));

        foreach (var name in Names)
        {
            foreach (var (key, spec) in files)
            {
                bool Matches(string? value) => string.Equals(name, value, StringComparison.OrdinalIgnoreCase);
                if (!Matches(key) && !Matches(spec.GetText(UnicodeFile)) && !Matches(spec.GetText(PdfName.F))) continue;
                var embedded = spec.GetDictionary(PdfName.Get("EF"));
                var stream = embedded?.GetStream(UnicodeFile) ?? embedded?.GetStream(PdfName.F);
                if (stream == null) continue;
                var data = stream.GetBytes().AsSpan();
                if (data.StartsWith(Encoding.UTF8.Preamble)) data = data[Encoding.UTF8.Preamble.Length..];
                return Utf8.GetString(data);
            }
        }
        return null;
    }
}
