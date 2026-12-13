using MiPdf;
using MiPdf.Text;
using Microsoft.Playwright;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class LanguageTest : BeInXPageTest
{
    private ILocator Language => Page.Locator("nav select");

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DetectsGermanOnFirstVisit(bool legacyDefault)
    {
        var options = ContextOptions();
        options.Locale = "de-AT";
        await using var context = await Browser.NewContextAsync(options);
        var page = await context.NewPageAsync();
        if (legacyDefault)
            await page.AddInitScriptAsync("localStorage.setItem('BlazorCulture', 'en-US')");

        await page.GotoAsync(AppUrl);
        await Expect(page.GetByRole(AriaRole.Combobox, new() { Name = "Sprache" })).ToHaveValueAsync("de");
        await Expect(page.GetByText("Neue Rechnung erstellen")).ToBeVisibleAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "de");

        await page.Locator("#amountsIncludeTax").UncheckAsync();
        await page.Locator("nav select").SelectOptionAsync("en");
        await Expect(page.GetByText("Create New Invoice")).ToBeVisibleAsync();
        await Expect(page.Locator("#amountsIncludeTax")).Not.ToBeCheckedAsync();
        await Expect(page.Locator("main canvas")).ToBeVisibleAsync();
        await Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
    }

    [TestMethod]
    public async Task SavedGermanOverridesStaleEnglishAndSurvivesSettingsSave()
    {
        await Page.GotoAsync(AppUrl + "config");
        await Page.Locator("#desc").UncheckAsync();
        await Language.SelectOptionAsync("de");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Einstellungen" })).ToBeVisibleAsync();
        await Expect(Page.Locator("#desc")).Not.ToBeCheckedAsync();
        await Page.Locator("button[type=submit]").ClickAsync();
        await Expect(Page.GetByText("Settings have been saved successfully.")).ToBeVisibleAsync();

        await Page.EvaluateAsync("localStorage.setItem('BlazorCulture', 'en')");
        await Page.ReloadAsync();
        await Expect(Language).ToHaveValueAsync("de");
        await Expect(Page.Locator("a[href=invoices]")).ToHaveTextAsync("Rechnungen");
        await Expect(Page.Locator("#desc")).Not.ToBeCheckedAsync();
        Assert.AreEqual("de", await Page.EvaluateAsync<string>("localStorage.getItem('BlazorCulture')"));
    }

    [TestMethod]
    public async Task SwitchingLanguageRefreshesPreviewAndSavesTheSameInvoice()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Sample Invoice" }).ClickAsync();
        await Page.Locator("#invoiceReference").FillAsync("REF-42");
        await Page.Locator("#invoiceReference").BlurAsync();
        var preview = Page.Locator("iframe[src^='blob:']");
        await Expect(preview).ToBeVisibleAsync();
        var original = await preview.GetAttributeAsync("src");
        await Language.SelectOptionAsync("de");
        await Expect(Page.Locator("main h2")).ToHaveTextAsync("Rechnung bearbeiten");
        await Expect(Page.Locator("#invoiceReference")).ToHaveValueAsync("REF-42");
        await Expect(preview).Not.ToHaveAttributeAsync("src", original!);
        var encoded = await preview.EvaluateAsync<string>(
            "async frame => (await (await fetch(frame.src)).bytes()).toBase64()");
        using var pdf = PdfDocument.Open(Convert.FromBase64String(encoded));
        StringAssert.Contains(pdf.ExtractText(), "Bezeichnung");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Speichern", Exact = true }).ClickAsync();
        await Expect(Page.GetByText("Rechnung erfolgreich gespeichert.")).ToBeVisibleAsync();
        await Page.Locator("a[href=invoices]").ClickAsync();
        await Expect(Page.Locator("main tbody tr").Filter(new() { HasText = "Seller Name" })).ToHaveCountAsync(1);
    }

    [TestMethod]
    public async Task SwitchesLanguagesWithoutLosingAnOpenBuyer()
    {
        await Page.GotoAsync(AppUrl + "buyers");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Add New Buyer" }).ClickAsync();
        await Page.Locator("#bt45").FillAsync("Müller");
        foreach (var (language, label) in new[]
        {
            ("de", "Handelsname (optional)"), ("fr", "Nom commercial (facultatif)"),
            ("es", "Nombre comercial (opcional)"), ("en", "Trading name (optional)")
        })
        {
            await Language.SelectOptionAsync(language);
            await Expect(Page.Locator("label[for=bt45]")).ToHaveTextAsync(label);
            await Expect(Page.Locator("#bt45")).ToHaveValueAsync("Müller");
            await Expect(Page).ToHaveURLAsync(AppUrl + "buyers");
        }
    }
}
