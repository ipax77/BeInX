using MiPdf;
using MiPdf.Text;
using Microsoft.Playwright;
using System.Xml.Linq;
using Microsoft.Playwright.MSTest;
using System.Text.RegularExpressions;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class InvoiceTest : BeInXPageTest
{
    [TestMethod]
    public async Task HasTitle()
    {
        await Page.GotoAsync(AppUrl);
        await Expect(Page).ToHaveTitleAsync(new Regex("Home"));
        await Page.ClickAsync("a[href='invoice']");
        await Expect(Page).ToHaveTitleAsync(new Regex("Invoice"));
    }

    [TestMethod]
    [DataRow("invoices")]
    [DataRow("")]
    public async Task CopyPreviewsBeforeAndAfterAddingFirstLine(string list)
    {
        ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name });
        var preview = Page.Locator("iframe[src^='blob:']");
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Expect(preview).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl + list);
        await Button("Copy").ClickAsync();
        await Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "1_copy" })
            .GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("Seller Account", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByText("No invoice lines yet.")).ToBeVisibleAsync();
        await Expect(preview).ToBeVisibleAsync();
        await Expect(Button("Export")).ToBeDisabledAsync();
        await Button("Hide PDF").ClickAsync();
        await Button("Show PDF").ClickAsync();
        await Expect(preview).ToBeVisibleAsync();

        // A copy made by an older version needs an account selected manually.
        await Page.Locator(".btn-group").Filter(new() { Has = Button("Edit Payment Means") })
            .GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
        await Button("Select or Create Payment Means").ClickAsync();
        await Page.Locator("#paymentsSelectModal select").SelectOptionAsync(new SelectOptionValue { Label = "Seller Account" });
        await Expect(preview).ToBeVisibleAsync();
        await Expect(Button("Export")).ToBeDisabledAsync();
        var emptyUrl = await preview.GetAttributeAsync("src");
        await Button("+ Add New Line").ClickAsync();
        await Page.FillAsync("#bt153", "New job");
        await Page.FillAsync("#bt146", "100");
        await Page.Locator("form").Filter(new() { Has = Page.Locator("#bt153") })
            .GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(Page.GetByText("New job")).ToBeVisibleAsync();
        await Expect(Button("Export")).ToBeEnabledAsync();
        await Expect(preview).Not.ToHaveAttributeAsync("src", emptyUrl!);
    }

    [TestMethod]
    [DataRow("en", "Create Sample Invoice", "Add New Line", "Unit of measure")]
    [DataRow("de", "Beispielrechnung erstellen", "Neue Position hinzufügen", "Maßeinheit")]
    [DataRow("fr", "Créer une facture d'exemple", "Ajouter une nouvelle ligne", "Unité de mesure")]
    [DataRow("es", "Crear factura de ejemplo", "Agregar nueva línea", "Unidad de medida")]
    [DataRow("it", "Create Sample Invoice", "Add New Line", "Unit of measure")]
    public async Task LocalizedHelpAndPdf(string culture, string sample, string add, string help)
    {
        await Page.AddInitScriptAsync($"localStorage.setItem('BlazorCulture', '{culture}')");
        await Page.GotoAsync(AppUrl + "invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = sample }).ClickAsync();
        await Expect(Page.Locator("iframe[src^='blob:']")).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = add }).ClickAsync();
        await Expect(Page.Locator("#bt130desc")).ToBeVisibleAsync();
        await Expect(Page.Locator("#bt130desc")).ToContainTextAsync(help);
        await Expect(Page.Locator("#bt130")).ToHaveAttributeAsync("aria-describedby", "bt130desc");
    }

    [TestMethod]
    [DataRow("V233", "2.3.3", "Classic", "Item Description")]
    [DataRow("V26", "2.6", "Minimal", "Activity")]
    [DataRow("V26", "2.6", "Studio", "Bank transfer")]
    public async Task ExportAndReopenHybridInvoice(string version, string label, string layout, string heading)
    {
        ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        await Page.GotoAsync(AppUrl + "config");
        await Expect(Page.Locator("#zugferd-release")).ToHaveValueAsync("V233");
        if (Environment.GetEnvironmentVariable("BEINX_OFFLINE") == "1")
        {
            await Page.EvaluateAsync("async () => { await navigator.serviceWorker.ready; }");
            await Context.SetOfflineAsync(true);
            await Page.ReloadAsync();
            await Expect(Page.Locator("#zugferd-release")).ToHaveValueAsync("V233");
        }
        await Expect(Page.Locator("#pdf-layout")).ToHaveValueAsync("Classic");
        var paymentQr = Page.Locator("#payment-qr");
        await Expect(paymentQr).Not.ToBeCheckedAsync();
        await paymentQr.CheckAsync();
        await Expect(Page.Locator("#pdf-accent")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#pdf-pages")).ToBeCheckedAsync();
        if (layout != "Classic")
        {
            var sample = Page.Locator("#pdf-layout-preview img");
            await Expect(sample).ToBeHiddenAsync();
            await Page.Locator("#pdf-layout-preview summary").ClickAsync();
            await Expect(sample).ToBeVisibleAsync();
            await Expect(sample).ToHaveAttributeAsync("src", new Regex("classic[.]png$"));
            await sample.EvaluateAsync("img => img.decode()");
            await Page.SelectOptionAsync("#pdf-layout", layout);
            await Expect(sample).ToHaveAttributeAsync("src", new Regex($"{layout.ToLowerInvariant()}[.]png$"));
            await sample.EvaluateAsync("img => img.decode()");
            await Expect(sample).ToBeVisibleAsync();
            await Page.SelectOptionAsync("#zugferd-release", version);
        }
        if (layout == "Studio")
        {
            await Expect(Page.Locator("#pdf-accent-hex")).ToHaveValueAsync("#3028AC");
            await Page.FillAsync("#pdf-accent-hex", "#556644");
            await Button("Reset").ClickAsync();
            await Expect(Page.Locator("#pdf-accent-hex")).ToHaveValueAsync("#3028AC");
            await Page.FillAsync("#pdf-accent-hex", "#105533");
            await Page.Locator("#pdf-accent-hex").BlurAsync();
            await Expect(Page.Locator("#pdf-accent")).ToHaveValueAsync("#105533");
            await Page.Locator("#pdf-decorations").UncheckAsync();
            await Page.Locator("#pdf-pages").UncheckAsync();
        }
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Settings have been saved successfully.")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(Page.Locator("#pdf-layout")).ToHaveValueAsync(layout);
        await Expect(paymentQr).ToBeCheckedAsync();
        if (layout == "Studio")
        {
            await Expect(Page.Locator("#pdf-accent")).ToHaveValueAsync("#105533");
            await Expect(Page.Locator("#pdf-decorations")).Not.ToBeCheckedAsync();
            await Expect(Page.Locator("#pdf-pages")).Not.ToBeCheckedAsync();
        }
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        var preview = Page.Locator("iframe[src^='blob:']");
        await Expect(preview).ToBeVisibleAsync();

        async Task<string> PreviewText()
        {
            var encoded = await preview.EvaluateAsync<string>(
                "async frame => (await (await fetch(frame.src)).bytes()).toBase64()");
            using var previewPdf = PdfDocument.Open(Convert.FromBase64String(encoded));
            return previewPdf.ExtractText();
        }

        var unpaid = await PreviewText();
        StringAssert.Contains(unpaid, heading);
        if (layout == "Studio") Assert.DoesNotContain("Page 1/", unpaid);
        StringAssert.Contains(unpaid, "DE71 1102 2033 0123 4567 89");
        StringAssert.Contains(unpaid, "BHBLDEHHXXX");
        StringAssert.Contains(unpaid, "Pay by QR code");
        var download = await Page.RunAndWaitForDownloadAsync(() => Button("Export").ClickAsync(), new() { Timeout = 60000 });
        Assert.EndsWith(".pdf", download.SuggestedFilename);
        var pdf = await File.ReadAllBytesAsync((await download.PathAsync())!);
        using var exportedPdf = PdfDocument.Open(pdf);
        StringAssert.Contains(exportedPdf.ExtractText(), heading);
        if (layout == "Studio") Assert.DoesNotContain("Page 1/", exportedPdf.ExtractText());
        StringAssert.Contains(exportedPdf.ExtractText(), "Pay by QR code");
        if (Environment.GetEnvironmentVariable("BEINX_PDF_OUTPUT") is { Length: > 0 } directory)
            await File.WriteAllBytesAsync(Path.Combine(directory, layout == "Studio" ? $"sample-{version}-studio.pdf" : $"sample-{version}.pdf"), pdf);
        await Page.GotoAsync(AppUrl + "import");
        await Page.Locator("input[type=file]").SetInputFilesAsync(new FilePayload
        {
            Name = "invoice.pdf", MimeType = "application/pdf", Buffer = pdf
        });
        await Expect(Button("Import")).ToHaveCountAsync(0);
        await Button($"ZUGFeRD {label} EN16931").ClickAsync();
        await Expect(Button("Import")).ToBeEnabledAsync(new() { Timeout = 45000 });
        await Expect(Page.Locator("#json-content")).ToContainTextAsync($"zugferd-{label}");
        await Expect(Page.Locator("#zugferd-tab")).ToBeEnabledAsync();

        await Page.GotoAsync(AppUrl + "invoices");
        await Button("Set Paid").ClickAsync();
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
        await Button("Edit").ClickAsync();
        await Expect(preview).ToBeVisibleAsync();
        var paid = await PreviewText();
        StringAssert.Contains(paid, heading);
        Assert.DoesNotContain("Pay by QR code", paid);
    }

    [TestMethod]
    public async Task PrepaidInvoiceStaysPaidAfterReferenceEdit()
    {
        ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        var xml = XDocument.Parse(await Page.Locator("#xmlText textarea").InputValueAsync());
        var due = xml.Descendants().Single(e => e.Name.LocalName == "PayableAmount");
        due.AddBeforeSelf(new XElement(due.Name.Namespace + "PrepaidAmount", due.Attributes(), due.Value));
        due.Value = "0.00";
        xml.Root!.Elements().Single(e => e.Name.LocalName == "ID").Value = "PREPAID";

        await Page.GotoAsync(AppUrl + "import");
        await Page.Locator("textarea").FillAsync(xml.ToString());
        await Page.Locator("textarea").BlurAsync();
        await Expect(Button("Import")).ToBeEnabledAsync(new() { Timeout = 45000 });
        await Expect(Page.Locator("#zugferd-tab")).ToBeDisabledAsync();
        await Button("Import").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl + "invoices");
        var row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "PREPAID" });
        await Expect(row).ToContainTextAsync("0.00 EUR");
        await row.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Expect(Page.Locator("#tax")).ToBeDisabledAsync();
        await Expect(Button("Export")).ToBeDisabledAsync();
        await Page.FillAsync("#invoiceReference", "NEW-REF");
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(Page.Locator("#invoiceReference")).ToHaveValueAsync("NEW-REF");
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        var saved = XDocument.Parse(await Page.Locator("#xmlText textarea").InputValueAsync());
        Assert.AreEqual(0m, (decimal)saved.Descendants().Single(e => e.Name.LocalName == "PayableAmount"));
    }

    [TestMethod]
    public async Task CanCreateInvoice()
    {
        await Page.GotoAsync(AppUrl);
        await Expect(Page).ToHaveTitleAsync(new Regex("Home"));
        await Page.ClickAsync("a[href='invoice']");
        await Expect(Page).ToHaveTitleAsync(new Regex("Invoice"));

        // prerequisites
        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Select or Create Seller", RegexOptions.IgnoreCase) }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Add New Seller", RegexOptions.IgnoreCase) }).ClickAsync();

        await Page.FillAsync("#bt28", "Test Seller");         // Name
        await Page.FillAsync("#bt27", "My Registration");     // Registration Name
        await Page.FillAsync("#bt35", "Main Street 1");       // Street Name
        await Page.FillAsync("#bt38", "12345");               // Postal Zone
        await Page.FillAsync("#bt37", "Test City");           // City Name
        await Page.FillAsync("#bt40", "DE");                  // Country
        await Page.FillAsync("#bt42", "0123456789");          // Telephone
        await Page.FillAsync("#bt43", "test@example.com");    // Email
        await Page.FillAsync("#btweb", "https://example.com");// Website
        await Page.FillAsync("#bt31", "DE999999999");         // Tax ID
        await Page.FillAsync("#bt32", "123/4567/8901");       // Local tax number

        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Edit Seller", RegexOptions.IgnoreCase) })).ToHaveCountAsync(1);

        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Select or Create Buyer", RegexOptions.IgnoreCase) }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Add New Buyer", RegexOptions.IgnoreCase) }).ClickAsync();

        await Page.FillAsync("#bt45", "Test Buyer");         // Name
        await Page.FillAsync("#bt44", "My Registration");     // Registration Name
        await Page.FillAsync("#bt50", "Main Street 1");       // Street Name
        await Page.FillAsync("#bt53", "12345");               // Postal Zone
        await Page.FillAsync("#bt52", "Test City");           // City Name
        await Page.FillAsync("#bt55", "DE");                  // Country
        await Page.FillAsync("#bt57", "0123456789");          // Telephone
        await Page.FillAsync("#bt58", "test@example.com");    // Email
        await Page.FillAsync("#bt10", "test@example.com");    // Buyer Reference

        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Edit Buyer", RegexOptions.IgnoreCase) })).ToHaveCountAsync(1);

        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Select or Create Payment Means", RegexOptions.IgnoreCase) }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Add New Payment Means", RegexOptions.IgnoreCase) }).ClickAsync();

        await Page.FillAsync("#name", "Test Seller");
        await Page.FillAsync("#bankName", "Example Bank");
        await Page.FillAsync("#iban", "DE12345678901234567890");
        await Page.FillAsync("#bic", "TESTDEFFXXX");
        await Page.SelectOptionAsync("#bt81", "30");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(Page.GetByText("Test Seller · Example Bank", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Edit Payment Means", RegexOptions.IgnoreCase) })).ToHaveCountAsync(1);
    }
}
