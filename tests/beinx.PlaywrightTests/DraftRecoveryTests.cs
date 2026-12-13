using Microsoft.Playwright;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class DraftRecoveryTests : BeInXPageTest
{
    private ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    private ILocator Saved => Page.Locator("[data-draft=Saved]");
    private ILocator Dialog => Page.Locator("dialog[open]");
    private readonly List<string> prompts = [];

    [TestInitialize]
    public void ObserveDialogs()
    {
        Page.Dialog += async (_, d) => { prompts.Add(d.Message); await d.DismissAsync(); };
        Page.PageError += (_, error) => Console.WriteLine(error);
        Page.Console += (_, message) => { if (message.Type == "error") Console.WriteLine(message.Text); };
    }

    [TestCleanup]
    public void NoNativePrompts() => Assert.IsEmpty(prompts);

    [TestMethod]
    [DataRow(1600, 950)]
    [DataRow(390, 844)]
    public async Task CancelKeepResumeAndDiscard(int width, int height)
    {
        await Page.SetViewportSizeAsync(width, height);
        await Page.GotoAsync(AppUrl + "payments");
        await Button("Add New Payment Means").ClickAsync();
        await Button("Cancel").ClickAsync();
        await Button("Add New Payment Means").ClickAsync();
        await Page.FillAsync("#name", "My unfinished account");
        await Button("Cancel").ClickAsync();
        await Expect(Dialog).ToHaveCountAsync(1);
        await Button("Stay").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveValueAsync("My unfinished account");
        await Button("Cancel").ClickAsync();
        await Button("Keep draft").ClickAsync();
        await Expect(Button("Add New Payment Means")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl);
        await Expect(Page.GetByText("Unfinished drafts")).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl);
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveValueAsync("My unfinished account");
        await Button("Cancel").ClickAsync();
        await Button("Add New Payment Means").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveCountAsync(0);
        await Button("Resume draft").ClickAsync();
        await Page.FillAsync("#name", "Discard this too");
        await Button("Cancel").ClickAsync();
        await Button("Discard draft").ClickAsync();
        await Expect(Button("Add New Payment Means")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl);
        await Expect(Button("Create New Invoice")).ToBeVisibleAsync();
        await Expect(Button("Resume draft")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task FocusedFieldSurvivesReloadWithoutOpeningHiddenPickers()
    {
        await Page.GotoAsync(AppUrl + "payments");
        await Button("Add New Payment Means").ClickAsync();
        if (Environment.GetEnvironmentVariable("BEINX_OFFLINE") == "1")
        {
            await Page.EvaluateAsync("async () => { await navigator.serviceWorker.ready; }");
            await Context.SetOfflineAsync(true);
        }
        await Page.FillAsync("#name", "Still typing");
        await Expect(Saved).ToBeVisibleAsync();
        await Expect(Page.Locator("#name")).ToBeFocusedAsync();
        await Page.GotoAsync(AppUrl + "invoice");
        await Expect(Button("Create Sample Invoice")).ToBeVisibleAsync();
        await Expect(Button("Resume draft")).ToHaveCountAsync(0);
        await Page.GotoAsync(AppUrl + "payments");
        await Button("Add New Payment Means").ClickAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveValueAsync("Still typing");
    }

    [TestMethod]
    public async Task InvoiceLineRecoveryAndNavigation()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/invoice/[0-9]+$"));
        await Button("+ Add New Line").ClickAsync();
        await Page.FillAsync("#bt153", "My interrupted line");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("#bt153")).ToHaveValueAsync("My interrupted line");
        await Button("Back to Lines").ClickAsync();
        await Expect(Page.GetByText("My interrupted line")).ToHaveCountAsync(0);
        await Page.FillAsync("#bg1", "Changed note");
        await Page.ClickAsync("a[href='invoices']");
        await Expect(Dialog).ToHaveCountAsync(1);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Dialog).ToHaveCountAsync(0);
        await Expect(Page.Locator("#bg1")).ToHaveValueAsync("Changed note");
        await Button("Cancel").ClickAsync();
        await Button("Keep draft").ClickAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl + "invoices");
        await Expect(Page.GetByText("Draft", new() { Exact = true })).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task PickerCancellationIsScopedAndPageExitCoversBothEditors()
    {
        await Page.GotoAsync(AppUrl);
        await Page.ClickAsync("a[href='invoice']");
        await Button("Create Sample Invoice").ClickAsync();
        await Page.FillAsync("#bg1", "Keep invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Edit Buyer" }).ClickAsync();
        var buyer = Page.Locator("#buyerSelectModal");
        var name = buyer.Locator("#bt45");
        var original = await name.InputValueAsync();
        await name.FillAsync("Unsaved buyer");
        await Page.Keyboard.PressAsync("Escape");
        await Button("Discard draft").ClickAsync();
        await Expect(buyer).ToBeHiddenAsync();
        await Expect(Page.Locator("#bg1")).ToHaveValueAsync("Keep invoice");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Edit Buyer" }).ClickAsync();
        await Expect(name).ToHaveValueAsync(original);
        await name.FillAsync("Draft buyer");
        await Page.EvaluateAsync("history.back()");
        await Expect(Dialog).ToHaveCountAsync(1);
        await Button("Keep both drafts").ClickAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl);
        await Expect(Button("Resume draft")).ToHaveCountAsync(2);
        await Page.Locator("li.list-group-item").Filter(new() { HasText = "Draft buyer" })
            .GetByRole(AriaRole.Button, new() { Name = "Discard draft" }).ClickAsync();
        await Expect(Button("Resume draft")).ToHaveCountAsync(1);
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("#bg1")).ToHaveValueAsync("Keep invoice");
    }

    [TestMethod]
    public async Task CurrentPageLinkKeepsTheEditorActive()
    {
        await Page.GotoAsync(AppUrl + "payments");
        await Button("Add New Payment Means").ClickAsync();
        await Page.FillAsync("#name", "First");
        await Page.ClickAsync("a[href='payments']");
        await Expect(Dialog).ToHaveCountAsync(0);
        await Page.FillAsync("#name", "Second");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Button("Add New Payment Means").ClickAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveValueAsync("Second");
    }

    [TestMethod]
    public async Task RevertingInputRemovesRecoveryWithoutPrompt()
    {
        await Page.GotoAsync(AppUrl + "payments");
        await Button("Add New Payment Means").ClickAsync();
        await Page.FillAsync("#name", "Temporary");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.FillAsync("#name", "");
        await Button("Cancel").ClickAsync();
        await Expect(Button("Add New Payment Means")).ToBeVisibleAsync();
        await Button("Add New Payment Means").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveValueAsync("");
    }

    [TestMethod]
    public async Task ExistingLineCancellationPreservesOriginal()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Button("Edit").First.ClickAsync();
        var field = Page.Locator("#bt153");
        var name = await field.InputValueAsync();
        await field.FillAsync("Undo me");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.Locator("form").Filter(new() { Has = field })
            .GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await Button("Edit").First.ClickAsync();
        await Expect(field).ToHaveValueAsync(name);
        await Button("Back to Lines").ClickAsync();
        await Button("Cancel").ClickAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl + "invoices");
    }

    [TestMethod]
    public async Task InvoiceDraftDoesNotReplaceNewInvoiceOrAnotherRecord()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Page.FillAsync("#bt1", "SAVED-ONE");
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.FillAsync("#bt1", "UNSAVED-ONE");
        await Button("Cancel").ClickAsync();
        await Button("Keep draft").ClickAsync();
        await Button("Add New Invoice").ClickAsync();
        await Button("Create Sample Invoice").ClickAsync();
        await Expect(Page.Locator("#bt1")).Not.ToHaveValueAsync("UNSAVED-ONE");
        await Button("Cancel").ClickAsync();
        var row = Page.GetByRole(AriaRole.Row).Filter(new() { HasText = "SAVED-ONE" });
        await row.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Button("Discard draft").ClickAsync();
        await Expect(Page.Locator("#bt1")).ToHaveValueAsync("SAVED-ONE");
    }

    [TestMethod]
    public async Task ClearedTaxSurvivesRecoveryAndBlocksInvoiceSaveAndExport()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        var tax = Page.Locator("#tax");
        var original = await tax.InputValueAsync();
        await tax.FillAsync("");
        await Expect(Button("Save")).ToBeDisabledAsync();
        await Expect(Button("Export")).ToBeDisabledAsync();
        await Button("Cancel").ClickAsync();
        await Button("Keep draft").ClickAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl + "invoices");
        await Page.GotoAsync(AppUrl);
        await Button("Resume draft").ClickAsync();
        await Expect(tax).ToHaveValueAsync("");
        await Expect(tax).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(Button("Save")).ToBeDisabledAsync();
        await Expect(Button("Export")).ToBeDisabledAsync();
        await tax.FillAsync(original);
        await Expect(Button("Save")).ToBeEnabledAsync();
        await Button("Cancel").ClickAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl + "invoices");
        await Expect(Page.GetByText("Draft", new() { Exact = true })).ToHaveCountAsync(0);
    }

    [TestMethod]
    [DataRow("#bt129")]
    [DataRow("#bt146")]
    public async Task ClearingLineNumberAloneSurvivesReloadUntilCorrected(string selector)
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Button("Edit").First.ClickAsync();
        var field = Page.Locator(selector);
        var original = await field.InputValueAsync();
        await field.FillAsync("");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(field).ToHaveValueAsync("");
        var saveLine = Page.Locator("form").Filter(new() { Has = field })
            .GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
        await saveLine.ClickAsync();
        await Expect(field).ToBeVisibleAsync();
        await Expect(field).ToHaveAttributeAsync("aria-invalid", "true");
        await field.FillAsync(original);
        await saveLine.ClickAsync();
        await Expect(field).ToHaveCountAsync(0);
        await Button("Cancel").ClickAsync();
        await Expect(Page).ToHaveURLAsync(AppUrl + "invoices");
    }

    [TestMethod]
    public async Task RevertingLinePriceWithExtraZeroDoesNotPrompt()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        await Button("Edit").First.ClickAsync();
        await Page.FillAsync("#bt146", "4.25");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.FillAsync("#bt146", "100.00");
        await Page.ClickAsync("a[href='invoices']");
        await Expect(Page).ToHaveURLAsync(AppUrl + "invoices");
        await Expect(Page.GetByText("Draft", new() { Exact = true })).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task BuyerEditPreservesInvoiceReferenceAcrossRecovery()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        var reference = Page.Locator("#invoiceReference");
        await reference.FillAsync("Only for this invoice");
        await Button("Edit Buyer").ClickAsync();
        var buyer = Page.Locator("#buyerSelectModal");
        await buyer.Locator("#bt45").FillAsync("Renamed buyer");
        await buyer.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(buyer).ToBeHiddenAsync();
        await Expect(reference).ToHaveValueAsync("Only for this invoice");
        await Expect(Saved).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(reference).ToHaveValueAsync("Only for this invoice");
        await Button("Edit Buyer").ClickAsync();
        await Expect(buyer.Locator("#bt45")).ToHaveValueAsync("Renamed buyer");
        await Expect(buyer.Locator("#bt10")).Not.ToHaveValueAsync("Only for this invoice");
    }

    private static FilePayload Logo() => new()
    {
        Name = "logo.png", MimeType = "image/png",
        Buffer = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
    };

    [TestMethod]
    public async Task RemovedLogoIsAbsentFromRecoveredAndSavedInvoiceXml()
    {
        await Page.GotoAsync(AppUrl + "invoice");
        await Button("Create Sample Invoice").ClickAsync();
        var seller = Page.Locator("#sellerSelectModal");
        var saveSeller = seller.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
        await Button("Edit Seller").ClickAsync();
        await seller.Locator("input[type=file]").SetInputFilesAsync(Logo());
        await Expect(seller.Locator("img")).ToBeVisibleAsync();
        await saveSeller.ClickAsync();
        await Expect(seller).ToBeHiddenAsync();
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        var xmlToggle = Page.Locator("button[aria-controls=xmlText]");
        var xml = Page.Locator("#xmlText textarea");
        var content = Convert.ToBase64String(Logo().Buffer);
        await xmlToggle.ClickAsync();
        await Expect(xml).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(content)));
        await Button("Edit Seller").ClickAsync();
        await seller.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync();
        await saveSeller.ClickAsync();
        await Expect(seller).ToBeHiddenAsync();
        await Expect(Saved).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Button("Resume draft").ClickAsync();
        await CheckXml();
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await CheckXml();

        async Task CheckXml()
        {
            await xmlToggle.ClickAsync();
            var value = await xml.InputValueAsync();
            StringAssert.Contains(value, "Invoice");
            Assert.IsFalse(value.Contains("logo.png") || value.Contains(content));
        }
    }

    [TestMethod]
    public async Task NewSellerLogoSurvivesReload()
    {
        await Page.GotoAsync(AppUrl + "sellers");
        await Button("Add New Seller").ClickAsync();
        await Page.Locator("input[type=file]").SetInputFilesAsync(Logo());
        await Expect(Saved).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Button("Add New Seller").ClickAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("form img[src^='data:image/png']")).ToBeVisibleAsync();
    }
}
