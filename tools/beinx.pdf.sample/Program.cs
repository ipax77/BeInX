using beinx.shared;
using beinx.Tests.Fixtures;
using beinx.pdf;

const string usage = "Usage: dotnet run --project tools/beinx.pdf.sample -- [output.pdf] [de|en|fr|es] [layout1|layout2] [--qr]";
if (args is ["-h" or "--help"])
{
    Console.WriteLine(usage);
    return 0;
}

var qr = args.Contains("--qr");
if (qr) args = args.Where(arg => arg != "--qr").ToArray();
if (args is ["layout1" or "layout2"])
    args = [Path.Combine("artifacts", "pdf", $"sample-invoice-{args[0]}{(qr ? "-qr" : "")}.pdf"), "de", args[0]];

var output = args.Length > 0 ? args[0] : Path.Combine("artifacts", "pdf", "sample-invoice.pdf");
var language = args.Length > 1 ? args[1].ToLowerInvariant() : "de";
var layout = args.Length > 2 ? args[2].ToLowerInvariant() : "layout2";
if (args.Length > 3 || layout is not ("layout1" or "layout2") || !output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
    || language is not ("de" or "en" or "fr" or "es"))
{
    Console.Error.WriteLine(usage);
    return 1;
}

var invoice = qr ? SampleInvoice.CreateForQr() : SampleInvoice.Create();
if (qr && layout == "layout1") invoice.PaymentMeans.PaymentId = "REF-83";
if (layout == "layout2")
{
    // This example assumes receipt on the issue date.
    invoice.Id = $"INV-{invoice.IssueDate.Year}-0001";
    invoice.DueDate = invoice.IssueDate.Date.AddDays(14);
    invoice.PaymentMeans.Name = invoice.SellerParty.DisplayName();
}

var logoPath = Path.Combine(AppContext.BaseDirectory, "artifacts", "pHlogo.png");
if (File.Exists(logoPath))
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

var pdf = InvoicePdf.Render(invoice, language, layout == "layout2" ? InvoiceLayout.Layout2 : InvoiceLayout.Layout1, showPaymentQrCode: qr);
var path = Path.GetFullPath(output);
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
File.WriteAllBytes(path, pdf);
Console.WriteLine($"Created {path} ({pdf.Length:N0} bytes)");
return 0;
