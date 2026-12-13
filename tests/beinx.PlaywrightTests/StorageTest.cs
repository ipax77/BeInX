using Microsoft.Playwright;
using System.IO.Compression;
using System.Text.Json;

namespace beinx.PlaywrightTests;

[TestClass]
public sealed class StorageTest : BeInXPageTest
{
    private async Task OpenBlankOrigin()
    {
        var url = AppUrl + "seed.html";
        await Page.RouteAsync(url, route => route.FulfillAsync(new() { ContentType = "text/html", Body = "<!doctype html>" }));
        await Page.GotoAsync(url);
    }

    private async Task SeedLegacyDatabase(bool invalid = false, bool expectFailure = false)
    {
        await OpenBlankOrigin();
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
        if (invalid || expectFailure) return;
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
    public async Task QuotaAndPersistenceAreReportedAndRetryable()
    {
        await Page.AddInitScriptAsync("""
            navigator.storage.persisted = async () => false;
            navigator.storage.persist = async () => !!sessionStorage.getItem('grant');
            navigator.storage.estimate = async () => ({usage: 500, quota: sessionStorage.getItem('space') ? 1e8 : 600});
            """);
        await SeedLegacyDatabase(expectFailure: true);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Not enough browser storage");
        await Page.EvaluateAsync("sessionStorage.setItem('space', 'yes')");
        await Button("Reload and retry").ClickAsync();
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
        await Page.ClickAsync("a[href='config']");
        await Expect(Page.GetByText("Estimated usage", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(Button("Request persistent storage")).ToBeVisibleAsync();
        await Page.EvaluateAsync("sessionStorage.setItem('grant', 'yes')");
        await Button("Request persistent storage").ClickAsync();
        await Expect(Page.GetByText("Persistent storage granted.", new() { Exact = false })).ToBeVisibleAsync();
        await Page.AddInitScriptAsync("navigator.storage.persisted = undefined");
        await Page.ReloadAsync();
        await Expect(Page.GetByText("Persistent storage status unavailable.")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task InterruptedPdfMigrationRestartsWithoutDuplicates()
    {
        var pdf = Convert.ToBase64String(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "testinvoiceA3.pdf")));
        await OpenBlankOrigin();
        await Page.EvaluateAsync("""
            pdf => new Promise((resolve, reject) => {
                const request = indexedDB.open('BeInXDB', 1);
                request.onupgradeneeded = () => {
                    for (const name of ['Sellers','Buyers','PaymentMeans','Drafts','Invoices','AppConfig']) {
                        const store = request.result.createObjectStore(name, name === 'AppConfig' ? {} : { keyPath:'id' });
                        if (name !== 'Invoices') continue;
                        for (let id=1; id<=140; id++) store.put({
                            id, info:{invoiceDto:{ id:'Archive-'+id, issueDate:'2026-03-16T00:00:00',
                                sellerParty:{}, buyerParty:{}, paymentMeans:{}, documentCurrencyCode:'EUR',
                                invoiceLines:[], additionalDocumentReferences:Array.from({length: id % 4},
                                    (_,i) => ({id:'pdf-'+i,content:pdf, mimeCode:'application/pdf',fileName:'invoice.pdf'}))
                            }}
                        });
                    }
                };
                request.onsuccess = () => { request.result.close(); resolve(); };
                request.onerror = () => reject(request.error);
            })
            """, pdf);
        await Page.AddInitScriptAsync("""
            if (!sessionStorage.getItem('interrupted')) {
                const observer = new MutationObserver(() => {
                    if (/Invoices \(\d+ \/ 140\)/.test(document.querySelector('[role=status]')?.innerText)) {
                        observer.disconnect();
                        sessionStorage.setItem('interrupted','1');
                        location.reload();
                    }
                });
                observer.observe(document, {subtree:true, childList:true, characterData:true});
            }
            """);
        await Page.GotoAsync(AppUrl + "invoices");
        await Expect(Page.GetByText("Archive-140", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 60000 });
        Assert.AreEqual("1", await Page.EvaluateAsync<string>("sessionStorage.getItem('interrupted')"));
        await Expect(Button("Delete old copy")).ToBeVisibleAsync();
        await Page.ClickAsync("a[href='config']");
        var download = await Page.RunAndWaitForDownloadAsync(() => Button("Backup").ClickAsync());
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(
            await File.ReadAllTextAsync((await download.PathAsync())!))), CompressionMode.Decompress);
        using var dump = await JsonDocument.ParseAsync(gzip);
        var invoices = dump.RootElement.GetProperty("stores").GetProperty("Invoices");
        Assert.AreEqual(140, invoices.GetArrayLength());
        Assert.AreEqual(140, invoices.EnumerateArray().Select(i => i.GetProperty("key").GetInt32()).Distinct().Count());
        Assert.AreEqual(pdf, invoices[138].GetProperty("value").GetProperty("info").GetProperty("invoiceDto")
            .GetProperty("additionalDocumentReferences")[2].GetProperty("content").GetString());
    }

    [TestMethod]
    public async Task StalledDraftCannotPreventIdleLock()
    {
        await UsePasskey();
        await Page.GotoAsync(AppUrl + "payments");
        await Encrypt();
        await Button("Add New Payment Means").ClickAsync();
        await Page.FillAsync("#name", "Pending");
        await Page.EvaluateAsync("""
            () => {
                Worker.prototype.postMessage = () => {};
                const now = Date.now;
                Date.now = () => now() + 31*60000;
            }
            """);
        await Button("Unlock with passkey").ClickAsync(new() { Timeout = 20000 });
        await Expect(Button("Lock")).ToBeVisibleAsync();
        Assert.IsTrue(messages.Any(m => m.Contains("latest changes may be missing")));
    }

    private async Task<FilePayload> EncryptedBackup()
    {
        var download = await Page.RunAndWaitForDownloadAsync(() => Button("Backup").ClickAsync());
        return new FilePayload
        {
            Name = download.SuggestedFilename, MimeType = "application/octet-stream",
            Buffer = await File.ReadAllBytesAsync((await download.PathAsync())!)
        };
    }

    [TestMethod]
    [DataRow("corrupt")]
    [DataRow("interrupted")]
    [DataRow("wrong-key")]
    public async Task FailedReplacementRestoresOriginalPoolAndPasskey(string scenario)
    {
        await UsePasskey();
        await SeedLegacyDatabase();
        await Encrypt();
        await Page.ClickAsync("a[href='config']");
        var backup = await EncryptedBackup();
        await Page.ClickAsync("a[href='invoices']");
        await Button("Set Paid").ClickAsync();
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
        await Page.ClickAsync("a[href='config']");
        await Button("Disable encryption").ClickAsync();
        await Encrypt();
        // Capture the original credential ID for comparison after rollback.
        await Page.AddInitScriptAsync("""
            const get = navigator.credentials.get.bind(navigator.credentials);
            navigator.credentials.get = async options => {
                const result = await get(options);
                sessionStorage.setItem("credential",result.id);
                return result;
            };
            """);
        await Button("Lock").ClickAsync();
        await Button("Unlock with passkey").ClickAsync();
        await Expect(Button("Lock")).ToBeVisibleAsync();
        var original = await Page.EvaluateAsync<string>("sessionStorage.getItem('credential')");
        Assert.IsFalse(string.IsNullOrEmpty(original));

        if (scenario == "interrupted")
        {
            // Simulate process loss after authenticated replacement, then
            // again after the first slot is removed during rollback.
            await Page.AddInitScriptAsync("""
                const writable = FileSystemFileHandle.prototype.createWritable;
                FileSystemFileHandle.prototype.createWritable = async function(...args) {
                    const stream = await writable.apply(this,args);
                    if (this.name === "phase") {
                        const write = stream.write.bind(stream), close = stream.close.bind(stream);
                        let phase;
                        stream.write = data => { phase = data; return write(data); };
                        stream.close = async () => {
                            await close();
                            if (phase === "validating") {
                                sessionStorage.setItem("interruption","import");
                                location.reload();
                                await new Promise(() => {});
                            }
                        };
                    }
                    return stream;
                };
                const remove = FileSystemDirectoryHandle.prototype.removeEntry;
                FileSystemDirectoryHandle.prototype.removeEntry = async function(...args) {
                    await remove.apply(this,args);
                    if (this.name === ".opaque" && sessionStorage.getItem("interruption") === "import") {
                        sessionStorage.setItem("interruption","rollback");
                        location.reload();
                        await new Promise(() => {});
                    }
                };
                """);
        }
        else if (scenario == "corrupt") backup.Buffer![^1] ^= 1;
        await Page.Locator("#restoreBackup").SetInputFilesAsync(backup);
        await Expect(Button("Continue with passkey")).ToBeVisibleAsync();
        if (scenario == "wrong-key")
        {
            // Supply the current database's passkey for a backup made
            // under the previous credential on this same test origin.
            await Page.EvaluateAsync("""
                () => {
                    const get = navigator.credentials.get.bind(navigator.credentials);
                    navigator.credentials.get = options => {
                        const raw = sessionStorage.getItem('credential').replaceAll('-','+').replaceAll('_','/');
                        const id = Uint8Array.from(atob(raw), c => c.charCodeAt(0));
                        options.publicKey.allowCredentials = [{type:'public-key',id}];
                        return get(options);
                    };
                }
                """);
        }
        await Button("Continue with passkey").ClickAsync();
        await Button("Unlock with passkey").ClickAsync(new() { Timeout = 30000 });
        await Expect(Button("Lock")).ToBeVisibleAsync();
        Assert.IsTrue(messages.Any(m => m.Contains(scenario == "wrong-key" ? "Restore failed" : "recovered your original data")),
            string.Join("\n", messages));
        Assert.AreEqual(original, await Page.EvaluateAsync<string>("sessionStorage.getItem('credential')"));
        if (scenario == "interrupted") Assert.AreEqual("rollback", await Page.EvaluateAsync<string>("sessionStorage.getItem('interruption')"));
        await Page.ClickAsync("a[href='invoices']");
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task AuthenticatedIncompatibleBackupIsRejected()
    {
        await UsePasskey();
        await Page.GotoAsync(AppUrl + "invoice");
        await Encrypt();
        await Button("Create Sample Invoice").ClickAsync();
        // The draft calculator now rejects incomplete saves. Reproduce the older
        // invalid record at the storage boundary in this isolated browser context.
        await Page.FillAsync("#bt2", "0001-01-01");
        await Page.FillAsync("#bt1", "INVALID-DATE");
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("INV-REQUIRED", new() { Exact = false }).First).ToBeVisibleAsync();
        await Page.FillAsync("#bt2", "2026-03-16");
        await Page.EvaluateAsync("""
            () => {
                const post = Worker.prototype.postMessage;
                Worker.prototype.postMessage = function(message, ...args) {
                    if (!message.binaryPayload) {
                        const json = JSON.stringify(message);
                        if (json.includes('INVALID-DATE') && json.includes('2026-03-16') && json.includes('Invoices')) {
                            message = JSON.parse(json.replaceAll('2026-03-16','0001-01-01'));
                            window.seededOldInvoice = true;
                        }
                    }
                    return post.call(this, message, ...args);
                };
            }
            """);
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        Assert.IsTrue(await Page.EvaluateAsync<bool>("window.seededOldInvoice === true"));
        await Page.ClickAsync("a[href='config']");
        var backup = await EncryptedBackup();
        await Page.ClickAsync("a[href='invoice']");
        await Button("Create Sample Invoice").ClickAsync();
        await Page.FillAsync("#bt1", "ORIGINAL-DATA");
        await Button("Save").ClickAsync();
        await Expect(Page.GetByText("Invoice saved successfully.")).ToBeVisibleAsync();
        await Page.ClickAsync("a[href='config']");
        await Page.Locator("#restoreBackup").SetInputFilesAsync(backup);
        await Button("Continue with passkey").ClickAsync();
        await Button("Unlock with passkey").ClickAsync();
        await Expect(Button("Lock")).ToBeVisibleAsync();
        Assert.IsTrue(messages.Any(m => m.Contains("recovered your original data")), string.Join("\n", messages));
        await Page.ClickAsync("a[href='invoices']");
        await Expect(Page.GetByText("ORIGINAL-DATA")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task RegistrationCancellationExistingPasskeyAndPortableRecovery()
    {
        await UsePasskey();
        await SeedLegacyDatabase();
        await Page.EvaluateAsync("""
            () => {
                const create = navigator.credentials.create.bind(navigator.credentials);
                navigator.credentials.create = () => {
                    navigator.credentials.create = create;
                    return Promise.reject(new DOMException("Cancelled","NotAllowedError"));
                };
            }
            """);
        await Button("Encrypt").ClickAsync();
        await Button("Create passkey and encrypt").ClickAsync();
        await Expect(Button("Encrypt")).ToBeEnabledAsync();
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
        await Encrypt();
        await Page.ClickAsync("a[href='config']");
        await Button("Disable encryption").ClickAsync();
        await Button("Encrypt").ClickAsync();
        await Button("Encrypt with existing passkey").ClickAsync();
        await Expect(Button("Lock")).ToBeVisibleAsync();
        var plain = await Page.RunAndWaitForDownloadAsync(() => Button("Download plaintext backup").ClickAsync());

        await using var fresh = await Browser.NewContextAsync(ContextOptions());
        var recovery = await fresh.NewPageAsync();
        recovery.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await recovery.GotoAsync(AppUrl + "config");
        var restored = new TaskCompletionSource();
        recovery.Load += (_, _) => restored.TrySetResult();
        await recovery.Locator("#restoreBackup").SetInputFilesAsync(new FilePayload
        {
            Name = plain.SuggestedFilename, MimeType = "text/plain",
            Buffer = await File.ReadAllBytesAsync((await plain.PathAsync())!)
        });
        await restored.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await recovery.ClickAsync("a[href='invoices']");
        await Expect(recovery.GetByText("ABC-2026")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task FailedRestoreWithPlainOriginalAndInsufficientSpace()
    {
        await UsePasskey();
        await SeedLegacyDatabase();
        await Encrypt();
        await Page.ClickAsync("a[href='config']");
        var backup = await EncryptedBackup();
        await Button("Disable encryption").ClickAsync();
        await Expect(Button("Encrypt")).ToBeVisibleAsync();
        await Page.EvaluateAsync("""
            () => {
                const write = FileSystemFileHandle.prototype.createWritable;
                FileSystemFileHandle.prototype.createWritable = function(...args) {
                    if (this.name === "incoming") throw new DOMException("QuotaExceededError","QuotaExceededError");
                    return write.apply(this,args);
                };
            }
            """);
        await Page.Locator("#restoreBackup").SetInputFilesAsync(backup);
        await Page.WaitForFunctionAsync("() => !document.querySelector('[role=status]') && !document.querySelector('#restoreBackup').files.length");
        Assert.IsTrue(messages.Any(m => m.Contains("Not enough browser storage")), string.Join("\n", messages));
        await Page.ReloadAsync();
        await Page.Locator("#restoreBackup").SetInputFilesAsync(backup);
        await Button("Cancel").ClickAsync();
        await Expect(Button("Encrypt")).ToBeVisibleAsync();
        await Page.Locator("#restoreBackup").SetInputFilesAsync(backup);
        await Button("Continue with passkey").ClickAsync();
        await Expect(Button("Unlock with passkey")).ToBeVisibleAsync();
        await Button("Unlock with passkey").ClickAsync();
        await Expect(Button("Lock")).ToBeVisibleAsync();
        await Page.ClickAsync("a[href='invoices']");
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
    }

    [TestMethod]
    public async Task MissingJournalBlocksStartupAndRetainsRecoveryFiles()
    {
        await OpenBlankOrigin();
        await Page.EvaluateAsync("""
            async () => {
                const root = await navigator.storage.getDirectory();
                const dir = await root.getDirectoryHandle('beinx-restore-v1', {create:true});
                await dir.getDirectoryHandle('original', {create:true});
            }
            """);
        await Page.GotoAsync(AppUrl);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("could not verify local recovery files");
        Assert.IsTrue(await Page.EvaluateAsync<bool>("""
            async () => {
                const root = await navigator.storage.getDirectory();
                const dir = await root.getDirectoryHandle('beinx-restore-v1');
                return !!await dir.getDirectoryHandle('original');
            }
            """));
    }

    [TestMethod]
    public async Task ChangedLegacySourceRollsBackMigration()
    {
        await Page.AddInitScriptAsync("""
            // Change the old record between the preflight and copy passes.
            const digest = crypto.subtle.digest.bind(crypto.subtle);
            crypto.subtle.digest = async (algorithm, bytes) => {
                if (!sessionStorage.getItem('changed') && new TextDecoder().decode(bytes).includes('ABC-2026')) {
                    await new Promise((resolve,reject) => {
                        const open = indexedDB.open('BeInXDB');
                        open.onsuccess = () => {
                            const db = open.result;
                            const tx = db.transaction('Invoices','readwrite');
                            const store = tx.objectStore('Invoices'), read = store.get(42);
                            read.onsuccess = () => store.put({...read.result,isPaid:true});
                            tx.oncomplete = () => { db.close(); resolve(); };
                            tx.onabort = () => reject(tx.error);
                        };
                    });
                    sessionStorage.setItem('changed','yes');
                }
                return digest(algorithm,bytes);
            };
            """);
        await SeedLegacyDatabase(expectFailure: true);
        await Button("Reload and retry").ClickAsync();
        await Expect(Button("Set Unpaid")).ToBeVisibleAsync();
        await Expect(Page.GetByText("ABC-2026")).ToHaveCountAsync(1);
    }

    private readonly List<string> messages = [];

    private async Task UsePasskey()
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
        Page.Dialog += async (_, dialog) =>
        {
            messages.Add(dialog.Message);
            if (dialog.Message.Contains("IndexedDB")) await dialog.DismissAsync();
            else await dialog.AcceptAsync();
        };
    }

    private async Task Encrypt()
    {
        await Button("Encrypt").ClickAsync();
        await Button("Create passkey and encrypt").ClickAsync();
        await Expect(Button("Lock")).ToBeVisibleAsync();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task LockSavesFocusedDraft(bool invoice, bool manual)
    {
        await UsePasskey();
        await Page.GotoAsync(AppUrl + (invoice ? "invoice" : "payments"));
        await Encrypt();
        await Button(invoice ? "Create Sample Invoice" : "Add New Payment Means").ClickAsync();
        var first = Page.Locator(invoice ? "#bt1" : "#iban");
        var focused = Page.Locator(invoice ? "#bg1" : "#name");
        string value = invoice ? "INV-DRAFT" : "DE12345678901234567890";
        await first.FillAsync(value);
        await focused.FillAsync("Uncommitted edit");
        await Expect(focused).ToBeFocusedAsync();
        if (manual) await Button("Lock").ClickAsync();
        else await Page.EvaluateAsync("() => { const now = Date.now; Date.now = () => now() + 31*60000; }");
        await Button("Unlock with passkey").ClickAsync();
        if (!invoice) await Button("Add New Payment Means").ClickAsync();
        await Button("Resume draft").ClickAsync();
        Assert.IsFalse(messages.Any(m => m.Contains("A draft was found")));
        await Expect(first).ToHaveValueAsync(value);
        await Expect(focused).ToHaveValueAsync("Uncommitted edit");
    }

    [TestMethod]
    public async Task IdleLockWhileLeaveDecisionIsOpen()
    {
        await UsePasskey();
        await Page.GotoAsync(AppUrl + "payments");
        await Encrypt();
        await Button("Add New Payment Means").ClickAsync();
        await Page.FillAsync("#name", "Pending decision");
        await Button("Cancel").ClickAsync();
        await Expect(Page.Locator("dialog[open]")).ToBeVisibleAsync();
        await Page.EvaluateAsync("() => { const now = Date.now; Date.now = () => now() + 31*60000; }");
        await Button("Unlock with passkey").ClickAsync();
        await Button("Add New Payment Means").ClickAsync();
        await Button("Resume draft").ClickAsync();
        await Expect(Page.Locator("#name")).ToHaveValueAsync("Pending decision");
    }

    [TestMethod]
    public async Task BackupFlushesFocusedDraftBeforeReadingStorage()
    {
        await Page.GotoAsync(AppUrl + "payments");
        await Button("Add New Payment Means").ClickAsync();
        await Page.FillAsync("#name", "Backup pending");
        var download = await Page.RunAndWaitForDownloadAsync(() =>
            Page.GetByText("Your backup is older", new() { Exact = false }).ClickAsync());
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(
            await File.ReadAllTextAsync((await download.PathAsync())!))), CompressionMode.Decompress);
        using var dump = await JsonDocument.ParseAsync(gzip);
        var draft = dump.RootElement.GetProperty("stores").GetProperty("Drafts")[0].GetProperty("value");
        Assert.AreEqual("Backup pending", draft.GetProperty("data").GetProperty("name").GetString());
        await Expect(Page.Locator("#name")).ToHaveValueAsync("Backup pending");
    }

    [TestMethod]
    public async Task PasskeyLockBackupAndRestore()
    {
        await UsePasskey();
        await SeedLegacyDatabase();
        await Encrypt();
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
            if (backup == encrypted) await Button("Continue with passkey").ClickAsync();
            await Button("Unlock with passkey").ClickAsync(new() { Timeout = 15000 });
            await Expect(Button("Lock")).ToBeVisibleAsync();
        }
        Assert.AreEqual(2, messages.Count(m => m.Contains("Your data has been restored")), string.Join("\n", messages));
        await Button("Disable encryption").ClickAsync();
        await Expect(Button("Encrypt")).ToBeVisibleAsync();
        await Page.GotoAsync(AppUrl + "invoices");
        await Expect(Page.GetByText("ABC-2026")).ToBeVisibleAsync();
    }
}
