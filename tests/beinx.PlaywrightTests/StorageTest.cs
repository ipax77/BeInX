using Microsoft.Playwright;
using System.IO.Compression;
using System.Text.Json;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class StorageTest : BeInXPageTest
{
    private async Task SeedLegacyDatabase(bool invalid = false)
    {
        await Page.GotoAsync(AppUrl + "manifest.webmanifest");
        await Page.EvaluateAsync("""
            invalid => new Promise((resolve, reject) => {
                const request = indexedDB.open('BeInXDB', 1);
                request.onupgradeneeded = () => {
                    for (const name of ['Sellers','Buyers','PaymentMeans','Drafts','Invoices','AppConfig']) {
                        const store = request.result.createObjectStore(name, name === 'AppConfig' ? {} : { keyPath:'id' });
                        if (name === 'Invoices') store.put({
                            id:invalid ? -1 : 42, isPaid:false, isImported:true, year:2026,
                            info:{invoiceDto:{ id:'ABC-2026', issueDate:'2026-03-16T00:00:00',
                                sellerParty:{name:'Müller'}, buyerParty:{name:'Yale',buyerReference:'Ref548'},
                                paymentMeans:{}, documentCurrencyCode:'EUR', payableAmount:29.95,
                                invoiceLines:[{id:'4',name:'Brown rabbit',unitPrice:29.95,quantity:1}]
                            }}
                        });
                    }
                };
                request.onsuccess = () => { request.result.close(); resolve(); };
                request.onerror = () => reject(request.error);
            })
            """, invalid);
        await Page.GotoAsync(AppUrl + "invoices");
        if (invalid) return;
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
    }

    private ILocator Button(string label) => Page.GetByRole(AriaRole.Button, new() { Name = label, Exact = true });

    [TestMethod]
    public async Task FailedMigrationPreservesLegacyDataAndRetries()
    {
        await SeedLegacyDatabase(invalid: true);
        await Expect(Button("Reload and retry")).ToBeVisibleAsync();
        await Page.EvaluateAsync("""
            () => new Promise((resolve, reject) => {
                const request = indexedDB.open('BeInXDB');
                request.onsuccess = () => {
                    const db = request.result;
                    const tx = db.transaction('Invoices','readwrite');
                    const store = tx.objectStore('Invoices');
                    const read = store.get(-1);
                    read.onsuccess = () => {
                        if (read.result?.info.invoiceDto.id !== 'ABC-2026') return reject('Missing legacy data');
                        store.delete(-1);
                        store.add({...read.result,id:42});
                    };
                    tx.oncomplete = () => { db.close(); resolve(); };
                    tx.onabort = () => reject(tx.error);
                };
            })
            """);
        await Button("Reload and retry").ClickAsync();
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task MigrationSearchAndSecondTab()
    {
        await SeedLegacyDatabase();
        await Page.Locator("input[placeholder]").First.FillAsync("rabbit");
        await Page.Locator("summary").ClickAsync();
        await Page.GetByLabel("Minimum amount").FillAsync("29.95");
        await Page.GetByLabel("Issued through").FillAsync("2026-03-16");
        await Page.GetByLabel("Origin").SelectOptionAsync("true");
        await Button("Apply Filters").ClickAsync();
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
        await Page.GetByLabel("Origin").SelectOptionAsync("false");
        await Button("Apply Filters").ClickAsync();
        await Expect(Page.GetByText("No invoices found")).ToBeVisibleAsync();
        await Button("Reset").ClickAsync();
        await Button("Set Paid").ClickAsync();
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
        await Expect(Button("Delete old copy")).ToBeVisibleAsync();

        var other = await Context.NewPageAsync();
        await other.GotoAsync(AppUrl);
        await Expect(other.GetByText("BeInX is open in another tab.", new() { Exact = false })).ToBeVisibleAsync();
        await other.CloseAsync();
        Page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await Button("Delete old copy").ClickAsync();
        await Expect(Button("Delete old copy")).ToHaveCountAsync(0);
        await Page.ReloadAsync();
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task PasskeyLockBackupAndRestore()
    {
        if (BrowserName != "chromium") Assert.Inconclusive("Virtual PRF authenticator requires Chromium.");
        var cdp = await Context.NewCDPSessionAsync(Page);
        await cdp.SendAsync("WebAuthn.enable");
        await cdp.SendAsync("WebAuthn.addVirtualAuthenticator", new Dictionary<string, object>
        {
            ["options"] = new { protocol = "ctap2", ctap2Version = "ctap2_1", transport = "internal",
                hasResidentKey = true, hasUserVerification = true, isUserVerified = true,
                hasPrf = true, automaticPresenceSimulation = true }
        });
        await SeedLegacyDatabase();
        Page.Dialog += async (_, dialog) =>
        {
            if (dialog.Message.Contains("IndexedDB")) await dialog.DismissAsync();
            else await dialog.AcceptAsync();
        };
        await Button("Encrypt").ClickAsync();
        await Button("Create passkey and encrypt").ClickAsync();
        // Reject one WebAuthn request. An unsuccessful ceremony must leave storage locked.
        await Page.AddInitScriptAsync("""
            if (!sessionStorage.getItem('cancelled')) {
                navigator.credentials.get = () => {
                    sessionStorage.setItem('cancelled','1');
                    return Promise.reject(new DOMException('Cancel', 'NotAllowedError'));
                };
            }
            """);
        await Button("Lock").ClickAsync();
        await Expect(Button("Unlock with passkey")).ToBeVisibleAsync();
        await Expect(Page.GetByText("ABC-2026")).ToHaveCountAsync(0);
        await Button("Unlock with passkey").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Passkey operation");
        await Expect(Page.GetByText("ABC-2026")).ToHaveCountAsync(0);
        await Page.ReloadAsync();
        await Button("Unlock with passkey").ClickAsync();
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
        await Page.GetByText("Settings", new() { Exact = true }).First.ClickAsync();

        var encrypted = await Page.RunAndWaitForDownloadAsync(() => Button("Backup").ClickAsync());
        Assert.EndsWith(".eds", encrypted.SuggestedFilename);
        var plain = await Page.RunAndWaitForDownloadAsync(() => Button("Download plaintext backup").ClickAsync());
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(
            await File.ReadAllTextAsync((await plain.PathAsync())!))), CompressionMode.Decompress);
        using var dump = await JsonDocument.ParseAsync(gzip);
        Assert.AreEqual(42, dump.RootElement.GetProperty("stores").GetProperty("Invoices")[0].GetProperty("key").GetInt32());

        foreach (var backup in new[] { plain, encrypted })
        {
            await Page.Locator("#restoreBackup").SetInputFilesAsync(new FilePayload
            {
                Name = backup.SuggestedFilename, MimeType = "application/octet-stream",
                Buffer = await File.ReadAllBytesAsync((await backup.PathAsync())!)
            });
            await Button("Unlock with passkey").ClickAsync(new() { Timeout = 15000 });
            await Expect(Button("Lock")).ToBeVisibleAsync();
        }
        await Button("Disable encryption").ClickAsync();
        await Expect(Button("Encrypt")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl + "invoices");
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
    }
}
