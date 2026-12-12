using Microsoft.Playwright;
using Microsoft.Playwright.MSTest;
using System.Text.RegularExpressions;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class BuyersTest : BeInXPageTest
{
    [TestMethod]
    public async Task HasTitle()
    {
        await Page.GotoAsync(AppUrl);
        await Expect(Page).ToHaveTitleAsync(new Regex("Home"));
        await Page.GetByRole(AriaRole.Button, new() { Name = "Parties" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Buyers" }).ClickAsync();
        await Expect(Page).ToHaveTitleAsync(new Regex("Buyers"));
    }

    [TestMethod]
    public async Task CanCreateNewBuyer()
    {
        // 1️⃣ Navigate to Buyers
        await Page.GotoAsync(AppUrl);
        await Page.GetByRole(AriaRole.Button, new() { Name = "Parties" }).ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Buyers" }).ClickAsync();
        await Expect(Page).ToHaveTitleAsync(new Regex("Buyers"));

        // 2️⃣ Click "Add New Seller"
        await Page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("Add New Buyer", RegexOptions.IgnoreCase) }).ClickAsync();

        // 3️⃣ Fill out the form using label associations
        await Page.FillAsync("#bt45", "Test Buyer");         // Name
        await Page.FillAsync("#bt44", "My Registration");     // Registration Name
        await Page.FillAsync("#bt50", "Main Street 1");       // Street Name
        await Page.FillAsync("#bt53", "12345");               // Postal Zone
        await Page.FillAsync("#bt52", "Test City");           // City Name
        await Page.FillAsync("#bt55", "DE");                  // Country
        await Page.FillAsync("#bt57", "0123456789");          // Telephone
        await Page.FillAsync("#bt58", "test@example.com");    // Email
        await Page.FillAsync("#bt10", "test@example.com");    // Buyer Reference

        // 4️⃣ Save
        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        // 5️⃣ Wait until table reappears
        await Expect(Page.GetByRole(AriaRole.Table)).ToBeVisibleAsync();

        // 6️⃣ Verify entry exists (first table again)
        await Expect(Page.Locator("table").First).ToContainTextAsync("Test Buyer");
    }
}
