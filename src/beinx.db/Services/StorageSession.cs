using beinx.loc;
using beinx.shared.Interfaces;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using SqliteWasmBlazor;
using SqliteWasmBlazor.Crypto.Services;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace beinx.db.Services;

[SupportedOSPlatform("browser")]
public sealed class StorageSession(InvoiceStore store, ISqliteWasmInitializer initializer,
    IDbInitializationStatus status, ISqliteWasmDatabaseService databases,
    IEncryptedSqliteWasmDatabaseService pool, IPrfService prf, ISecureKeyCache keys,
    IDbContextFactory<BeInXDbContext> factory, IJSRuntime js, IConfigService config,
    IStringLocalizer<InvoiceLoc> loc) : IStorageSession, IAsyncDisposable
{
    private IJSObjectReference browser = null!;
    private DotNetObjectReference<StorageSession>? callback;
    private bool busy;
    public bool Encrypted { get; private set; }
    public bool LegacyExists { get; private set; }
    public bool Ready { get; private set; }
    public bool Locked { get; private set; }
    public string? Progress { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    private void Report(string? message)
    {
        Progress = message;
        Changed?.Invoke();
    }

    private ValueTask<bool> Confirm(string key) => js.InvokeAsync<bool>("confirm", loc[key].Value);

    private async Task Run(string message, Func<Task> action, string error = "StorageError")
    {
        if (busy) return;
        busy = true;
        Error = null;
        Report(message);
        try { await action(); }
        catch (Exception ex)
        {
            // Provider exception messages may contain customer data.
            Console.Error.WriteLine($"BeInX {message}: {ex.GetType().Name}");
            if (!Ready || !Encrypted) prf.ClearKeys();
            Error = error;
            if (Ready) await js.InvokeVoidAsync("alert", loc[error].Value);
        }
        finally
        {
            busy = false;
            Report(null);
        }
    }

    public Task Start() => Run("OpeningStorage", async () =>
    {
        browser ??= await js.InvokeAsync<IJSObjectReference>("import", "./_content/beinx.db/js/storage.js");
        await initializer.InitializeAsync();
        if (status.State == DbInitState.TAB_LOCKED) { Error = "TabLocked"; return; }
        if (status.State != DbInitState.READY && status.State != DbInitState.ENCRYPTED_LOCKED)
            throw new InvalidOperationException();
        var state = await pool.GetStateAsync();
        Encrypted = state.Encrypted;
        Locked = store.Locked = Encrypted && !state.Unlocked;
        if (!Locked) await Prepare();
    });

    private async Task Prepare()
    {
        store.Locked = false;
        LegacyExists = await browser.InvokeAsync<bool>("legacyExists");
        if (!await store.Read(db => db.Get<bool>("StorageMetadata", "initialized")))
        {
            if (LegacyExists)
            {
                Report("MigratingData");
                await using var reference = await browser.InvokeAsync<IJSStreamReference>("snapshot");
                await using var stream = await reference.OpenReadStreamAsync(reference.Length);
                var backup = BackupData.Parse(await JsonSerializer.DeserializeAsync<JsonElement>(stream));
                await store.Write(backup.Replace);
            }
            else await store.Write(db => db.Put("StorageMetadata", "initialized", true));
        }
        await Watch();
        Ready = true;
        Locked = false;
    }

    private async Task Watch()
    {
        if (Encrypted)
            await browser.InvokeVoidAsync("watchIdle", callback ??= DotNetObjectReference.Create(this));
        else await browser.InvokeVoidAsync("stopIdle");
    }

    public Task RemoveLegacy() => Run("OpeningStorage", async () =>
    {
        if (!await Confirm("DeleteLegacyConfirm")) return;
        await browser.InvokeVoidAsync("removeLegacy");
        LegacyExists = await browser.InvokeAsync<bool>("legacyExists");
    }, "LegacyBlocked");

    private async Task CheckOwnership()
    {
        var names = await databases.ListDatabasesAsync();
        // Encryption and encrypted restore affect every DB in this origin's pool.
        if (names.Count != 1 || names.Single() != BeInXDbContext.FileName) throw new InvalidDataException();
    }

    private async Task WithKey(string credential, Func<byte[], Task> action, bool alreadyDerived = false)
    {
        if (!alreadyDerived)
        {
            var identity = await prf.DeriveKeysAsync(credential);
            if (!identity.Success) throw new InvalidOperationException();
        }
        var handle = await prf.DeriveDomainKeyAsync("vfs", "sqlite-vfs:globalKey:v1");
        if (!handle.Success || handle.Value is null) throw new InvalidOperationException();
        var key = keys.TryGet(handle.Value) ?? throw new InvalidOperationException();
        try { await action(key); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private Task EncryptDatabase(bool register) => Run("Encrypting", async () =>
    {
        if (Encrypted || !Ready) return;
        if (!await prf.IsPrfSupportedAsync()) { await js.InvokeVoidAsync("alert", loc["NoPrf"].Value); return; }
        await store.Exclusive(async () =>
        {
            await CheckOwnership();
            string credential;
            if (register)
            {
                var result = await prf.RegisterAsync("BeInX", []);
                credential = result.Success && result.Value != null ? result.Value.RawId : throw new InvalidOperationException();
            }
            else
            {
                var result = await prf.DeriveKeysDiscoverableAsync();
                credential = result.Success ? result.Value.CredentialId : throw new InvalidOperationException();
            }
            await WithKey(credential, async key =>
            {
                var before = await Fingerprint();
                await pool.EnterEncryptedAsync(key, credential);
                Encrypted = true;
                try
                {
                    await pool.LockAsync();
                    await pool.UnlockAsync(key);
                    if (await Fingerprint() != before) throw new InvalidDataException();
                }
                catch
                {
                    Ready = false;
                    store.Locked = Locked = true;
                    await pool.LockAsync();
                    prf.ClearKeys();
                    throw;
                }
            }, alreadyDerived: !register);
            return true;
        });
        await Watch();
    }, "PasskeyError");

    public async Task Encrypt(bool register)
    {
        if (Encrypted || busy) return;
        await EncryptDatabase(register);
        if (Ready && Encrypted && LegacyExists && Error == null) await RemoveLegacy();
    }

    private Task<string> Fingerprint() => store.Open(async db =>
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var table in BackupData.Tables.Append("StorageMetadata"))
            await db.Query($"SELECT Id,Payload FROM {table} ORDER BY Id", row =>
            {
                hash.AppendData(Encoding.UTF8.GetBytes($"{table}/{row.GetValue(0)}/{row.GetString(1)}\n"));
                return true;
            });
        return Convert.ToHexString(hash.GetHashAndReset());
    }, false);

    public Task Unlock() => Run("OpeningStorage", async () =>
    {
        var state = await pool.GetStateAsync();
        if (state.Hint == null) throw new InvalidOperationException();
        try
        {
            await WithKey(state.Hint, async key => await pool.UnlockAsync(key));
            if (status.State != DbInitState.READY) throw new InvalidOperationException();
            await Prepare();
        }
        catch
        {
            store.Locked = true;
            await pool.LockAsync();
            throw;
        }
    }, "PasskeyError");

    [JSInvokable]
    public async Task IdleLock()
    {
        while (busy) await Task.Delay(250);
        await Lock();
    }

    public Task Lock() => Run("OpeningStorage", async () =>
    {
        if (!Encrypted) return;
        await store.Exclusive(async () =>
        {
            store.Locked = Locked = true;
            Ready = false;
            try { await pool.LockAsync(); }
            finally
            {
                prf.ClearKeys();
                await js.InvokeVoidAsync("location.reload");
            }
            return true;
        });
    });

    public Task DisableEncryption() => Run("OpeningStorage", async () =>
    {
        if (!Encrypted || !await Confirm("DisableConfirm")) return;
        await store.Exclusive(async () =>
        {
            await CheckOwnership();
            await pool.LeaveEncryptedAsync();
            Encrypted = false;
            prf.ClearKeys();
            return true;
        });
        await Watch();
    });

    private async Task Download(bool plaintext)
    {
        string filename = $"BeInX-Backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        if (Encrypted && !plaintext)
        {
            await store.Exclusive(async () =>
            {
                await CheckOwnership();
                var state = await pool.GetStateAsync();
                // Export closes worker handles. Close via the bridge first so its
                // open-database cache cannot make the next query skip reopening.
                await databases.CloseDatabaseAsync(BeInXDbContext.FileName);
                await pool.ExportPoolToPubkeyAndDownloadAsync(filename + ".eds",
                    prf.GetCachedPublicKey() ?? throw new InvalidOperationException(),
                    state.Hint ?? throw new InvalidOperationException());
                return true;
            });
        }
        else
        {
            var data = await store.Read(BackupData.Snapshot);
            var text = await data.Encode();
            using var stream = new DotNetStreamReference(new MemoryStream(Encoding.ASCII.GetBytes(text)));
            await browser.InvokeVoidAsync("download", filename + ".json.gz.txt", stream);
        }
    }

    private async Task MarkBackup()
    {
        var settings = await config.GetConfig();
        settings.LastBackup = DateTime.UtcNow;
        await config.UpdateConfig(settings);
    }

    public Task DownloadBackup(bool plaintext = false) => Run("PreparingBackup", async () =>
    {
        if (plaintext && Encrypted && !await Confirm("PlainWarning")) return;
        await Download(plaintext);
        await MarkBackup();
    });

    public Task RestoreBackup(IBrowserFile file) => Run("RestoringData", async () =>
    {
        if (file.Name.EndsWith(".eds", StringComparison.OrdinalIgnoreCase))
        {
            if (!await ImportEncrypted(file)) return;
        }
        else
        {
            await using var stream = file.OpenReadStream(BackupData.MaxBytes);
            var data = await BackupData.Decode(stream);
            string preview = string.Join("\n", data.Stores.Select(pair => $"{loc[pair.Key]}  {pair.Value.Count}"));
            if (!await js.InvokeAsync<bool>("confirm", $"{data.Date:g}\n{preview}\n\n{loc["BackupWarning"]}")) return;
            await store.Write(data.Replace);
        }
        await MarkBackup();
        await js.InvokeVoidAsync("alert", loc["Your data has been restored."].Value);
        await js.InvokeVoidAsync("location.reload");
    }, "RestoreError");

    private async Task<bool> ImportEncrypted(IBrowserFile file)
    {
        await CheckOwnership();
        byte[] header = new byte[Math.Min(4096, file.Size)];
        await using (var peek = file.OpenReadStream(file.Size)) await peek.ReadExactlyAsync(header);
        var credential = await pool.ReadEnvelopeCredentialIdHintAsync(header);
        if (string.IsNullOrEmpty(credential)) throw new InvalidDataException();
        if (!await Confirm("EncryptedRestore")) return false;
        if (await store.Read(async db =>
        {
            foreach (var table in BackupData.Tables)
                if (await db.Number($"SELECT EXISTS(SELECT 1 FROM {table})") != 0) return true;
            return false;
        }))
        {
            await Download(false);
            if (!await Confirm("SafetyBackup")) return false;
        }
        return await store.Exclusive(async () =>
        {
            Ready = false;
            try
            {
                if (Encrypted) await pool.LockAsync();
                prf.ClearKeys();
                await WithKey(credential, async key =>
                {
                    await using var stream = file.OpenReadStream(file.Size);
                    var result = await pool.ImportPoolGuidedFromStreamAsync(stream, file.Size, key, credential);
                    if (result != PoolImportResult.OK) throw new InvalidDataException();
                    // Guided import enters encrypted mode on an empty pool. In 0.9.5-pre
                    // the first state probe after DB creation persists the passkey hint.
                    var restored = await pool.GetStateAsync();
                    if (!restored.Encrypted || !restored.Unlocked || restored.Hint != credential)
                        throw new InvalidDataException();
                    await pool.LockAsync();
                    await pool.UnlockAsync(key);
                });
                Encrypted = true;
                await CheckOwnership();
                await using var db = await factory.CreateDbContextAsync();
                await db.Database.MigrateAsync();
                if (!await store.Open(s => s.Get<bool>("StorageMetadata", "initialized"), false))
                    throw new InvalidDataException();
                Ready = true;
                return true;
            }
            catch
            {
                await pool.LockAsync();
                prf.ClearKeys();
                store.Locked = true;
                throw;
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        callback?.Dispose();
        if (browser != null) await browser.DisposeAsync();
    }
}
