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
        await Expect(Page.Locator("#bt130desc")).ToContainTextAsync("(BT-130) - UN/ECE");
        await Expect(Page.Locator("#liddesc")).ToContainTextAsync("(BT-126)");
        await Expect(Page.Locator("#bg1desc")).ToContainTextAsync("(BT-21)");
        await Expect(Page.Locator("#bg1desc")).ToContainTextAsync("(BT-22)");
        await Expect(Page.Locator("#gtaxdesc")).ToContainTextAsync("(BT-151) - UNTDID 5305");
        await Expect(Page.Locator("#taxdesc")).ToContainTextAsync("(BT-152)");
        await Expect(Page.Locator("#taxschemedesc")).Not.ToContainTextAsync("BT-");
        await Expect(Page.Locator("legend")).ToContainTextAsync(new[] { "(BG-1)", "(BG-30)", "(BG-25)", "(BG-29)", "(BG-26)", "(BG-31)" });
    }

    [TestMethod]
    public async Task ExemptionHasItsOwnDescriptionAndGroup()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Sample Invoice" }).ClickAsync();
        await Page.FillAsync("#gtax", "E");
        var breakdown = Page.GetByRole(AriaRole.Group, new() { Name = "VAT breakdown (BG-23)" });
        await Expect(breakdown.Locator("#bt120")).ToHaveAttributeAsync("aria-describedby", "bt120desc");
        await Expect(breakdown.Locator("#bt120desc")).ToContainTextAsync("(BT-120)");
        await Expect(breakdown.Locator("label")).Not.ToContainTextAsync("BT-");
        await Page.FillAsync("#gtax", "S");
        await Expect(breakdown).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task HidingDescriptionsKeepsFieldsInTheEditorAndDialog()
    {
        await Page.GotoAsync(AppUrl + "config");
        await Page.Locator("#desc").UncheckAsync();
        await Page.Locator("button[type=submit]").ClickAsync();
        await Expect(Page.GetByText("Settings have been saved successfully.")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl + "invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Sample Invoice" }).ClickAsync();
        await Expect(Page.Locator("#gtax")).ToBeVisibleAsync();
        await Expect(Page.Locator("#gtaxdesc")).ToBeHiddenAsync();
        await Expect(Page.Locator("form legend")).ToHaveCountAsync(0);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Edit Seller" }).ClickAsync();
        var seller = Page.Locator("#sellerSelectModal");
        await Expect(seller.Locator("#bt41")).ToBeVisibleAsync();
        await Expect(seller.Locator("#bt41desc")).ToBeHiddenAsync();
        await Expect(seller.Locator("legend")).ToHaveCountAsync(0);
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
        StringAssert.Contains(unpaid, "04011000-12345-34");
        var download = await Page.RunAndWaitForDownloadAsync(() => Button("Export").ClickAsync(), new() { Timeout = 60000 });
        Assert.EndsWith(".pdf", download.SuggestedFilename);
        var pdf = await File.ReadAllBytesAsync((await download.PathAsync())!);
        using var exportedPdf = PdfDocument.Open(pdf);
        StringAssert.Contains(exportedPdf.ExtractText(), heading);
        StringAssert.Contains(exportedPdf.ExtractText(), "04011000-12345-34");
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
        await Expect(Page.Locator("#import-status")).ToHaveTextAsync("Ready to import", new() { Timeout = 45000 });
        await Expect(Page.Locator("#confirm-pdf")).ToHaveCountAsync(0);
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
    public async Task ReviewHybridBeforeSavingAndReopenOriginalValues()
    {
        ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        await Button("ZUGFeRD 2.3.3 XML").ClickAsync();
        var xml = XDocument.Parse(await Page.Locator("#xmlText textarea").InputValueAsync());
        var document = xml.Descendants().Single(e => e.Name.LocalName == "ExchangedDocument");
        document.Elements().Single(e => e.Name.LocalName == "ID").Value = "HYBRID-REVIEW";
        var settlement = xml.Descendants().Single(e => e.Name.LocalName == "ApplicableHeaderTradeSettlement");
        var ram = settlement.Name.Namespace;
        settlement.Element(ram + "PaymentReference")?.Remove();
        settlement.Element(ram + "InvoiceCurrencyCode")!.AddBeforeSelf(new XElement(ram + "PaymentReference", "REF-9342"));

        await Page.GotoAsync(AppUrl + "import");
        var confirm = Page.Locator("#confirm-pdf");
        var import = Button("Import");
        async Task Upload(string attachment)
        {
            using var pdf = PdfDocument.Create();
            pdf.AddPage();
            pdf.AddAttachment(attachment, System.Text.Encoding.UTF8.GetBytes(xml.ToString()));
            await Page.Locator("#invoice-file").SetInputFilesAsync(new FilePayload
            {
                Name = attachment + ".pdf", MimeType = "application/pdf", Buffer = pdf.ToArray()
            });
            await Button("ZUGFeRD 2.3.3 EN16931").ClickAsync();
            await Expect(confirm).Not.ToBeCheckedAsync();
            await Expect(import).ToBeDisabledAsync();
        }

        await Upload("factur-x.xml");
        await Expect(Page.Locator("#pdf-findings")).ToContainTextAsync("REF-9342");
        await Expect(Page.Locator("#import-details code").First).ToBeHiddenAsync();
        await confirm.CheckAsync();
        await Page.Locator("#import-details summary").PressAsync("Enter");
        await Expect(Page.Locator("#import-details")).ToContainTextAsync("BT-83");
        await Expect(confirm).ToBeCheckedAsync();
        await Expect(import).ToBeEnabledAsync();
        await Button("ZUGFeRD 2.6 EN16931").ClickAsync();
        await Expect(confirm).Not.ToBeCheckedAsync();
        await Expect(Page.Locator("#pdf-findings")).ToContainTextAsync("REF-9342");
        await confirm.CheckAsync();
        await Upload("invoice.xml");
        await Expect(Page.Locator("#import-status")).ToHaveTextAsync("PDF comparison unavailable");
        await confirm.CheckAsync();
        await confirm.UncheckAsync();
        await Expect(import).ToBeDisabledAsync();
        await confirm.CheckAsync();
        await import.ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl + "invoices");
        var row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "HYBRID-REVIEW" });
        await Expect(row).ToContainTextAsync("119.00 EUR");
        await row.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Page.Locator("button[aria-controls=chatgpt]").ClickAsync();
        using var dto = System.Text.Json.JsonDocument.Parse(await Page.Locator("#chatgpt textarea").InputValueAsync());
        Assert.AreEqual("zugferd-2.3.3", dto.RootElement.GetProperty("Source").GetProperty("Format").GetString());
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        var saved = XDocument.Parse(await Page.Locator("#xmlText textarea").InputValueAsync());
        Assert.AreEqual("REF-9342", saved.Descendants().Single(e => e.Name.LocalName == "PaymentID").Value);
        Assert.AreEqual(119m, (decimal)saved.Descendants().Single(e => e.Name.LocalName == "PayableAmount"));
    }

    [TestMethod]
    [DataRow("en", "Import blocked", "XML or BeInX JSON")]
    [DataRow("de", "Import gesperrt", "XML oder BeInX-JSON")]
    [DataRow("es", "Importación bloqueada", "XML o JSON de BeInX")]
    [DataRow("fr", "Importation bloquée", "XML ou du JSON BeInX")]
    public async Task ImportExplainsUnsupportedPdfOnMobile(string culture, string blocked, string paste)
    {
        await Page.SetViewportSizeAsync(375, 812);
        await Page.AddInitScriptAsync($"localStorage.setItem('BlazorCulture', '{culture}')");
        await Page.GotoAsync(AppUrl + "import");
        await Expect(Page.Locator("#invoice-formats")).ToContainTextAsync("Factur-X");
        await Expect(Page.Locator("label[for=invoice-text]")).ToContainTextAsync(paste);
        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        await Page.Locator("#invoice-file").SetInputFilesAsync(new FilePayload
        {
            Name = "ordinary.pdf", MimeType = "application/pdf", Buffer = pdf.ToArray()
        });
        await Expect(Page.Locator("#import-status")).ToHaveTextAsync(blocked);
        await Expect(Page.Locator("section[aria-labelledby=import-status]")).ToContainTextAsync("XML");
        await Expect(Page.Locator("#confirm-pdf")).ToHaveCountAsync(0);
        Assert.IsTrue(await Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
    }

    [TestMethod]
    public async Task ReplacingInputDiscardsPreviousApprovalAndExplainsFileErrors()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Sample Invoice" }).ClickAsync();
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        var xml = await Page.Locator("#xmlText textarea").InputValueAsync();
        await Page.GotoAsync(AppUrl + "import");
        var input = Page.Locator("#invoice-text");
        var status = Page.Locator("#import-status");
        var picker = Page.Locator("#invoice-file");
        var import = Page.GetByRole(AriaRole.Button, new() { Name = "Import", Exact = true });
        var confirm = Page.Locator("#confirm-pdf");
        Task Upload(string name, byte[] bytes) => picker.SetInputFilesAsync(new FilePayload
        {
            Name = name, Buffer = bytes, MimeType = "application/octet-stream"
        });

        using var pdf = PdfDocument.Create();
        pdf.AddPage();
        pdf.AddAttachment("invoice.xml", System.Text.Encoding.UTF8.GetBytes(xml));
        await Upload("legacy.pdf", pdf.ToArray());
        await Expect(status).ToHaveTextAsync("PDF comparison unavailable");
        await confirm.CheckAsync();
        await Expect(import).ToBeEnabledAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Reset", Exact = true }).ClickAsync();
        await Expect(status).ToHaveCountAsync(0);
        await Expect(picker).ToHaveValueAsync("");
        await Upload("legacy.pdf", pdf.ToArray());
        await Expect(confirm).Not.ToBeCheckedAsync();
        await Expect(import).ToBeDisabledAsync();

        await input.FillAsync(xml);
        await Expect(status).ToHaveTextAsync("Ready to import");
        await Expect(confirm).ToHaveCountAsync(0);
        var json = await Page.Locator("#json-content").TextContentAsync();
        await Upload("invoice.JSON", System.Text.Encoding.UTF8.GetBytes(json!));
        await Expect(input).ToHaveValueAsync("");
        await Expect(import).ToBeEnabledAsync();
        await Expect(confirm).ToHaveCountAsync(0);

        await Upload("corrupt.pdf", "not a pdf"u8.ToArray());
        await Expect(status).ToHaveTextAsync("Import blocked");
        await Expect(Page.GetByText("Unable to read this PDF", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(import).ToHaveCountAsync(0);
        await Upload("text.txt", "invoice"u8.ToArray());
        await Expect(Page.GetByText("Choose an XML, PDF or BeInX JSON file.")).ToBeVisibleAsync();
        await Upload("large.pdf", new byte[5 * 1024 * 1024 + 1]);
        await Expect(Page.GetByText("This file exceeds 5 MiB.")).ToBeVisibleAsync();
        await input.FillAsync(json!);
        await Expect(status).ToHaveTextAsync("Ready to import");
        await input.FillAsync("<unknown/>");
        await Expect(status).ToHaveTextAsync("Import blocked");
        await Expect(import).ToHaveCountAsync(0);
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

        var contact = Page.GetByRole(AriaRole.Group, new() { Name = "Seller contact (BG-6)" });
        await Expect(contact.Locator("small")).ToContainTextAsync(new[] { "(BT-41)", "(BT-42)", "(BT-43)" });
        await Expect(Page.Locator("#bt34scheme")).ToHaveAttributeAsync("aria-describedby", "bt34desc");
        await Expect(Page.Locator("#bt34desc")).ToContainTextAsync("(BT-34)");
        await Expect(Page.Locator("#pdfSubtitleDesc")).Not.ToContainTextAsync("BT-");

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

        await Expect(Page.Locator("#bt49scheme")).ToHaveAttributeAsync("aria-describedby", "bt49desc");
        await Expect(Page.Locator("#bt49desc")).ToContainTextAsync("(BT-49)");
        await Expect(Page.Locator("#buyerSelectModal legend")).ToContainTextAsync(new[] { "(BG-7)", "(BG-8)", "(BG-9)" });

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

        await Expect(Page.Locator("#paymentsSelectModal legend")).ToContainTextAsync(new[] { "(BG-16)", "(BG-17)" });
        await Expect(Page.Locator("#ibandesc")).ToContainTextAsync("(BT-84)");
        await Expect(Page.Locator("#bankNameDesc")).Not.ToContainTextAsync("BT-");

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
