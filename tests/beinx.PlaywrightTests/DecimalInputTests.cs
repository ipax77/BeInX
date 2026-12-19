using Microsoft.Playwright;
using System.Xml.Linq;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class DecimalInputTests : BeInXPageTest
{
    private ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private async Task OpenSample()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Expect(Page.Locator("#tax")).ToBeVisibleAsync();
    }

    [TestMethod]
    [DataRow("en", "7,5", "7.5", "Save", "Invoice saved successfully.")]
    [DataRow("de", "7,5", "7,5", "Speichern", "Rechnung erfolgreich gespeichert.")]
    [DataRow("es", "7.5", "7,5", "Guardar", "Factura guardada con éxito.")]
    [DataRow("fr", "7,5", "7,5", "Enregistrer", "Facture enregistrée avec succès.")]
    public async Task FractionalVatSurvivesTypingAndSave(string language, string input, string display, string save, string saved)
    {
        await OpenSample();
        var tax = Page.Locator("#tax");
        if (language != "en") await Page.Locator("nav select").SelectOptionAsync(language);
        var wholeRate = language == "en" ? "19.0" : "19,0";
        await Expect(tax).ToHaveValueAsync(wholeRate);
        await tax.ClearAsync();
        await tax.PressSequentiallyAsync(wholeRate);
        await tax.BlurAsync();
        await Expect(tax).ToHaveValueAsync(wholeRate);

        await tax.ClearAsync();
        await tax.PressSequentiallyAsync(input);
        await Expect(tax).ToHaveValueAsync(input);
        await tax.BlurAsync();
        await Expect(tax).ToHaveValueAsync(display);
        await Button(save).ClickAsync();
        await Expect(Page.GetByText(saved)).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(tax).ToHaveValueAsync(display);
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        var xml = XDocument.Parse(await Page.Locator("#xmlText textarea").InputValueAsync());
        var lineVat = xml.Descendants().Single(e => e.Name.LocalName == "ClassifiedTaxCategory");
        Assert.AreEqual(7.5m, (decimal)lineVat.Elements().Single(e => e.Name.LocalName == "Percent"));
        Assert.AreEqual(107.5m, (decimal)xml.Descendants().Single(e => e.Name.LocalName == "PayableAmount"));
    }

    [TestMethod]
    public async Task InvalidVatBlocksSaveAndExportUntilCorrected()
    {
        await OpenSample();
        var tax = Page.Locator("#tax");
        var save = Button("Save");
        var export = Button("Export");
        foreach (var invalid in new[] { "7,5.2", "100,01", "-1" })
        {
            await tax.FillAsync(invalid);
            await Expect(tax).ToHaveAttributeAsync("aria-invalid", "true");
            await Expect(save).ToBeDisabledAsync();
            await Expect(export).ToBeDisabledAsync();
        }
        await tax.FillAsync("19,0");
        await Expect(save).ToBeEnabledAsync();
        await Expect(export).ToBeEnabledAsync();
    }

    [TestMethod]
    [DataRow("en", "Save", "2.75", "10.25")]
    [DataRow("de", "Speichern", "2,75", "10,25")]
    [DataRow("fr", "Enregistrer", "2,75", "10,25")]
    [DataRow("es", "Guardar", "2,75", "10,25")]
    public async Task LineQuantityAndPriceUseLocalDecimals(string language, string save, string quantity, string price)
    {
        await OpenSample();
        await Button("Edit").First.ClickAsync();
        var qty = Page.Locator("#bt129");
        var unitPrice = Page.Locator("#bt146");
        await Expect(qty).ToBeVisibleAsync();
        if (language != "en") await Page.Locator("nav select").SelectOptionAsync(language);
        await qty.FillAsync("-1");
        await Expect(qty).ToHaveAttributeAsync("aria-invalid", "true");
        await qty.ClearAsync();
        await qty.PressSequentiallyAsync(language == "fr" ? "2.75" : "2,75");
        await unitPrice.FillAsync("10.255");
        await Expect(unitPrice).ToHaveAttributeAsync("aria-invalid", "true");
        await unitPrice.ClearAsync();
        await unitPrice.PressSequentiallyAsync(language == "es" ? "10.25" : "10,25");
        await unitPrice.BlurAsync();
        await Expect(qty).ToHaveValueAsync(quantity);
        await Expect(unitPrice).ToHaveValueAsync(price);
        await Page.Locator("form").Filter(new() { Has = qty }).GetByRole(AriaRole.Button, new() { Name = save }).ClickAsync();
        await Expect(qty).ToHaveCountAsync(0);
        await Page.Locator("button[aria-controls=xmlText]").ClickAsync();
        var xml = XDocument.Parse(await Page.Locator("#xmlText textarea").InputValueAsync());
        Assert.AreEqual(2.75m, (decimal)xml.Descendants().Single(e => e.Name.LocalName == "InvoicedQuantity"));
        Assert.AreEqual(10.25m, (decimal)xml.Descendants().Single(e => e.Name.LocalName == "PriceAmount"));
    }

    [TestMethod]
    [DataRow("en", "Apply Filters", "Reset", "118.99")]
    [DataRow("de", "Filter anwenden", "Zurücksetzen", "118,99")]
    [DataRow("fr", "Appliquer les filtres", "Réinitialiser", "118,99")]
    [DataRow("es", "Aplicar filtros", "Restablecer", "118,99")]
    public async Task AmountFiltersParseCentsAndReset(string language, string apply, string reset, string display)
    {
        await OpenSample();
        if (language != "en") await Page.Locator("nav select").SelectOptionAsync(language);
        await Page.Locator("a[href=invoices]").ClickAsync();
        await Page.Locator("summary").ClickAsync();
        var amounts = Page.Locator("details input[inputmode=decimal]");
        var min = amounts.First;
        var max = amounts.Last;
        var invoice = Page.Locator("main tbody tr").Filter(new() { HasText = "Seller Name" });
        await Expect(invoice).ToHaveCountAsync(1);
        await min.PressSequentiallyAsync("118,99");
        await max.PressSequentiallyAsync("119.00");
        await Button(apply).ClickAsync();
        await Expect(min).ToHaveValueAsync(display);
        await Expect(invoice).ToHaveCountAsync(1);
        await max.FillAsync("118,99");
        await Button(apply).ClickAsync();
        await Expect(invoice).ToHaveCountAsync(0);
        await max.ClearAsync();
        await Button(apply).ClickAsync();
        await Expect(invoice).ToHaveCountAsync(1);
        await min.FillAsync("119,01");
        await Button(apply).ClickAsync();
        await Expect(invoice).ToHaveCountAsync(0);
        await min.FillAsync("1,2.3");
        await Expect(Button(apply)).ToBeDisabledAsync();
        await Button(reset).ClickAsync();
        await Expect(min).ToHaveValueAsync("");
        await Expect(max).ToHaveValueAsync("");
        await Expect(invoice).ToHaveCountAsync(1);
    }
}
