using beinx.shared;
using beinx.Tests.Fixtures;
using beinx.pdf;

const string usage = "Usage: dotnet run --project tools/beinx.pdf.sample -- [output.pdf] [de|en|fr|es] [minimal|classic|studio] [--qr] [--no-pages] [--no-decorations] [--no-logo] [--accent=#RRGGBB]";
if (args is ["-h" or "--help"])
{
    Console.WriteLine(usage);
    return 0;
}

var qr = args.Contains("--qr");
var pages = !args.Contains("--no-pages");
var decorations = !args.Contains("--no-decorations");
var logo = !args.Contains("--no-logo");
var accent = args.FirstOrDefault(a => a.StartsWith("--accent=", StringComparison.Ordinal))?["--accent=".Length..];
args = args.Where(a => a is not ("--qr" or "--no-pages" or "--no-decorations" or "--no-logo")
    && !a.StartsWith("--accent=", StringComparison.Ordinal)).ToArray();
if (args.Length == 1 && ParseLayout(args[0]) != null)
    args = [Path.Combine("artifacts", "pdf", $"sample-invoice-{args[0]}{(qr ? "-qr" : "")}.pdf"), "de", args[0]];

var output = args.Length > 0 ? args[0] : Path.Combine("artifacts", "pdf", "sample-invoice.pdf");
var language = args.Length > 1 ? args[1].ToLowerInvariant() : "de";
var layout = args.Length > 2 ? ParseLayout(args[2]) : InvoiceLayout.Classic;
if (args.Length > 3 || layout == null || !output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
    || language is not ("de" or "en" or "fr" or "es"))
{
    Console.Error.WriteLine(usage);
    return 1;
}

var invoice = qr ? SampleInvoice.CreateForQr() : SampleInvoice.Create();
if (qr && layout == InvoiceLayout.Minimal) invoice.PaymentMeans.PaymentId = "REF-83";
if (layout != InvoiceLayout.Minimal)
{
    // This example assumes receipt on the issue date.
    invoice.Id = $"INV-{invoice.IssueDate.Year}-0001";
    invoice.DueDate = invoice.IssueDate.Date.AddDays(14);
    invoice.PaymentMeans.Name = invoice.SellerParty.DisplayName();
}

if (layout == InvoiceLayout.Studio)
{
    invoice.InvoiceLines.Single().Id = "01";
    invoice.PaymentTermsNote = "";
    if (qr) invoice.PaymentMeans.BankName = "Example Bank";
}

var logoPath = Path.Combine(AppContext.BaseDirectory, "artifacts", "pHlogo.png");
if (logo && File.Exists(logoPath))
{
    invoice.EmbedSellerLogo(new()
    {
        Id = "seller-logo",
        FileName = Path.GetFileName(logoPath),
        MimeCode = "image/png",
        DocumentDescription = "Seller Logo",
        Content = Convert.ToBase64String(File.ReadAllBytes(logoPath))
    });
}

var pdf = InvoicePdf.Render(invoice, language, new InvoiceOptions
{
    Layout = layout.Value,
    ShowPaymentQrCode = qr,
    ShowPageNumbers = pages,
    ShowDecorations = decorations,
    AccentColor = accent ?? InvoiceOptions.DefaultAccentColor
});
var path = Path.GetFullPath(output);
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
File.WriteAllBytes(path, pdf);
Console.WriteLine($"Created {path} ({pdf.Length:N0} bytes)");
return 0;

static InvoiceLayout? ParseLayout(string name) => name.ToLowerInvariant() switch
{
    "minimal" or "layout1" => InvoiceLayout.Minimal,
    "classic" or "layout2" => InvoiceLayout.Classic,
    "studio" => InvoiceLayout.Studio,
    _ => null
};
