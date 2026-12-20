using Microsoft.Playwright;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class ElectronicAddressTests : BeInXPageTest
{
    [TestMethod]
    [DataRow("sellers", "Add New Seller", "bt34")]
    [DataRow("buyers", "Add New Buyer", "bt49")]
    public async Task ResponsiveFieldsAndSchemeFirst(string route, string add, string id)
    {
        await Page.GotoAsync(AppUrl + route);
        await Page.GetByRole(AriaRole.Button, new() { Name = add }).ClickAsync();
        var address = Page.Locator("#" + id);
        var scheme = Page.Locator("#" + id + "scheme");
        await Expect(address).ToBeVisibleAsync();
        await Expect(address).ToHaveAttributeAsync("aria-describedby", id + "desc");
        await Expect(scheme).ToHaveAttributeAsync("aria-describedby", id + "desc");
        Assert.AreEqual((await address.BoundingBoxAsync())!.Y, (await scheme.BoundingBoxAsync())!.Y, 1f);

        await Page.SetViewportSizeAsync(390, 844);
        var addressBox = (await address.BoundingBoxAsync())!;
        Assert.IsTrue((await scheme.BoundingBoxAsync())!.Y >= addressBox.Y + addressBox.Height);

        await Choose.ClickAsync();
        await Picker.Locator(".modal-footer button").ClickAsync();
        await Expect(Picker).ToBeHiddenAsync();
        await Expect(scheme).ToHaveValueAsync("");
        await ChooseLocationCode(useKeyboard: true);
        await address.FillAsync("1234567890128");
        await Expect(scheme).ToHaveValueAsync("0088");
        await address.ClearAsync();
        await Expect(scheme).ToHaveValueAsync("");
        await address.FillAsync("routing@example.com");
        await Expect(scheme).ToHaveValueAsync("EM");
    }

    [TestMethod]
    [DataRow("Seller", "bt34")]
    [DataRow("Buyer", "bt49")]
    public async Task ChooseSchemeInInvoiceAndReopen(string party, string id)
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Create Sample Invoice" }).ClickAsync();
        var edit = Page.GetByRole(AriaRole.Button, new() { Name = "Edit " + party });
        await edit.ClickAsync();
        var address = Page.Locator("#" + id);
        var scheme = Page.Locator("#" + id + "scheme");
        await address.FillAsync("1234567890128");
        await ChooseLocationCode();
        await Expect(scheme).ToHaveValueAsync("0088");
        await Expect(address).ToHaveValueAsync("1234567890128");
        await Page.Locator(".modal.show").GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(address).ToBeHiddenAsync();
        await edit.ClickAsync();
        await Expect(address).ToHaveValueAsync("1234567890128");
        await Expect(scheme).ToHaveValueAsync("0088");
    }

    private ILocator Choose => Page.GetByRole(AriaRole.Button, new() { Name = "Choose Address scheme" });
    private ILocator Picker => Page.Locator("#codeListModal");

    private async Task ChooseLocationCode(bool useKeyboard = false)
    {
        await Choose.ClickAsync();
        await Expect(Picker.Locator("h1")).ToContainTextAsync("EAS");
        await Picker.GetByPlaceholder("Search").FillAsync("0088");
        await Expect(Picker.Locator("tbody tr")).ToHaveCountAsync(1);
        var code = Picker.GetByRole(AriaRole.Button, new() { Name = "0088" });
        if (useKeyboard) await code.PressAsync("Enter");
        else await code.ClickAsync();
        await Expect(Picker).ToBeHiddenAsync();
    }
}
