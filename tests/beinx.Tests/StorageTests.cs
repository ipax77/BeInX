using beinx.db;
using beinx.db.Services;
using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.Json;

namespace beinx.Tests;

[TestClass]
public sealed class StorageTests
{
    private sealed class Factory(SqliteConnection connection) : IDbContextFactory<BeInXDbContext>
    {
        public BeInXDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<BeInXDbContext>().UseSqlite(connection).Options);
    }

    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private InvoiceStore store = null!;
    private InvoiceRepository invoices = null!;

    [TestInitialize]
    public async Task Initialize()
    {
        await connection.OpenAsync();
        var factory = new Factory(connection);
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        store = new InvoiceStore(factory);
        invoices = new InvoiceRepository(store);
    }

    [TestCleanup]
    public void Cleanup() => connection.Dispose();

    private sealed class DelayedDrafts : IDraftRepository<string>
    {
        internal readonly TaskCompletionSource Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<string> Writes = [];
        public Task<DraftState<string>?> LoadDraftAsync() => throw new NotSupportedException();
        public async Task SaveDraftAsync(DraftState<string> draft)
        {
            if (draft.Data == "failure") throw new IOException();
            await Pending.Task;
            Writes.Add(draft.Data);
        }
        public Task ClearDraftAsync(int? id)
        {
            Writes.Add("clear");
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public async Task DraftWritesAndClearsStayOrderedAndReportFailures()
    {
        var drafts = new DraftCoordinator();
        var repo = new DelayedDrafts();
        _ = drafts.Save(repo, new(null, "old"));
        _ = drafts.Save(repo, new(null, "latest"));
        _ = drafts.Clear(repo, 0);
        var pending = drafts.Flush();
        Assert.IsFalse(pending.IsCompleted);
        repo.Pending.SetResult();
        Assert.IsTrue(await pending);
        CollectionAssert.AreEqual(new[] { "old", "latest", "clear" }, repo.Writes);
        await drafts.Save(repo, new(7, "failure"));
        Assert.IsFalse(await drafts.Flush());
        await drafts.Save(repo, new(7, "recovered"));
        Assert.IsTrue(await drafts.Flush());
    }

    [TestMethod]
    public async Task PortableLimitsAndMigrationCapacity()
    {
        LegacyMigration.CheckCapacity(new BrowserStorage(null, null, null), 500000);
        Assert.Throws<IOException>(() => LegacyMigration.CheckCapacity(new BrowserStorage(500, 1000, false), 500000));
        BackupData.CheckFileSize(BackupData.MaxBytes);
        Assert.AreEqual("BackupFileLimit", Assert.Throws<BackupData.LimitException>(
            () => BackupData.CheckFileSize(BackupData.MaxBytes + 1L)).Message);
        var snapshot = await store.Read(BackupData.Snapshot);
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(await snapshot.Encode()));
        Assert.AreEqual("BackupJsonLimit", (await Assert.ThrowsAsync<BackupData.LimitException>(
            () => BackupData.Decode(file, expandedLimit: 16))).Message);
    }

    [TestMethod]
    public async Task RestoredDatabaseMustHaveValidRecordsMarkerAndSearchIndex()
    {
        var id = await invoices.CreateAsync(new() { InvoiceDto = ZugferdTests.GetInvoiceAnnDto() });
        await store.Write(db => db.Put("StorageMetadata", "initialized", true));
        await store.Read(async db => { await BackupData.ValidateRestored(db); return true; });
        foreach (var sql in new[]
        {
            "DELETE FROM StorageMetadata",
            "DELETE FROM InvoiceSearch",
            "UPDATE Invoices SET Payload='{}'"
        })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => store.Write(async db =>
            {
                await db.Execute(sql);
                await BackupData.ValidateRestored(db);
                return true;
            }));
        }
        Assert.IsNotNull(await invoices.GetByIdAsync(id));
    }

    [TestMethod]
    public async Task SearchAndLifecycle()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        dto.Id = "INV-26-01";
        dto.IssueDate = new(2026, 1, 1);
        dto.SellerParty.Name = "Müller";
        dto.InvoiceLines[0].Description = "Light \"blue\" paint";
        dto.AdditionalDocumentReferences.Add(new() { Id = "Attachment-842", Content = "SGVsbG8=" });
        var id = await invoices.CreateAsync(new() { InvoiceDto = dto }, true);
        await invoices.SetPaidAsync(id, true);
        await invoices.FinalizeAsync(id, new(DateTime.UtcNow, "hash", [42, 55]));
        var request = new InvoicesRequest
        {
            Minimum = 119, Maximum = 119, Currency = "eur", From = new(2026, 1, 1), To = new(2026, 1, 1),
            IsImported = true, IsFinalized = true, Year = 2026, IsPaid = true
        };
        foreach (var term in new[] { "V-26", "MÜL", "uy", "12345-34", "Job", "\"blue\"", "ment-84" })
        {
            request.Search = term;
            var page = await invoices.GetPageAsync(request);
            Assert.AreEqual(1, page.TotalCount, term);
            Assert.AreEqual(id, page.Items.Single().Id);
        }
        foreach (var term in new[] { "SGVsbG8", "%", "OR 1=1", "\"*" })
            Assert.AreEqual(0, await invoices.GetFilteredListCountAsync(new() { Search = term }));
        request.Minimum = 120;
        Assert.AreEqual(0, await invoices.GetFilteredListCountAsync(request));
        dto.IssueDate = new(2025, 12, 31);
        dto.SellerParty.Name = "New name";
        await invoices.UpdateAsync(id, new() { InvoiceDto = dto });
        Assert.AreEqual(0, await invoices.GetCountByYearAsync(2026));
        Assert.AreEqual(0, await invoices.GetFilteredListCountAsync(new() { Search = "Müller" }));
        Assert.IsTrue((await invoices.GetByIdAsync(id))!.IsPaid);
        await invoices.DeleteAsync(id);
        Assert.AreEqual(0, await store.Read(db => db.Number("SELECT COUNT(*) FROM InvoiceSearch")));
    }

    [TestMethod]
    public async Task BackupRoundTripAndRollback()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        var buyers = new BuyerRepository(store);
        var sellers = new SellerRepository(store);
        var payments = new PaymentsRepository(store);
        var config = new ConfigService(store);
        var info = new InvoiceDtoInfo
        {
            InvoiceDto = dto, BuyerId = await buyers.CreateAsync(dto.BuyerParty),
            SellerId = await sellers.CreateAsync(dto.SellerParty), PaymentId = await payments.CreateAsync(dto.PaymentMeans)
        };
        await sellers.SetPartyLogo(info.SellerId, new() { Id = "logo", Content = "YWJjZA==" });
        await config.UpdateConfig(new() { CultureName = "de" });
        var id = await invoices.CreateAsync(info);
        await invoices.SaveDraftAsync(new(id, info));
        await invoices.FinalizeAsync(id, new(DateTime.UtcNow, "hash", [1, 2, 3]));
        var snapshot = await store.Read(BackupData.Snapshot);
        var encoded = await snapshot.Encode();
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(encoded));
        var data = await BackupData.Decode(file);
        var truncated = Convert.FromBase64String(encoded)[..^4];
        using var incomplete = new MemoryStream(Encoding.ASCII.GetBytes(Convert.ToBase64String(truncated)));
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupData.Decode(incomplete));
        await invoices.ClearAsync();
        await sellers.Clear();
        await payments.Clear();
        await buyers.Clear();
        await invoices.ClearDraftAsync(id);
        await config.UpdateConfig(new());
        await store.Write(data.Replace);
        Assert.AreEqual("de", (await config.GetConfig()).CultureName);
        Assert.AreEqual("YWJjZA==", (await sellers.GetAllAsync()).Single().Logo!.Content);
        Assert.AreEqual(dto.PaymentMeans.Iban, (await payments.GetAllAsync()).Single().Payment.Iban);
        Assert.AreEqual(info.BuyerId, (await buyers.GetAllAsync()).Single().Id);
        Assert.AreEqual(info.SellerId, (await invoices.LoadDraftAsync())!.Data.SellerId);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, (await invoices.GetByIdAsync(id))!.FinalizeResult!.Blob);
        var second = await invoices.CreateAsync(info);
        Assert.IsGreaterThan(id, second);
        data.Stores["Buyers"].Add(data.Stores["Buyers"][0]);
        await Assert.ThrowsAsync<SqliteException>(() => store.Write(data.Replace));
        Assert.AreEqual(2, await invoices.GetFilteredListCountAsync(new() { Search = "Test Job" }));
    }

    [TestMethod]
    public async Task OriginalIndexedDbWireFormatRestoresKeysAndRebuildsSearch()
    {
        const string dump = """
            {"__meta":{"dbVersion":1,"date":"2026-03-01T10:00:00.000Z"},"stores":{
              "Buyers":[{"key":17,"value":{"id":17,"party":{"name":"Buyer"}}}],
              "Sellers":[{"key":9,"value":{"id":9,"party":{"name":"Seller"}}}],
              "PaymentMeans":[{"key":5,"value":{"id":5,"payment":{"name":"Bank"}}}],
              "AppConfig":[{"key":"app","value":{"cultureName":"es"}}],
              "Drafts":[{"key":"Buyers-draft","value":{"id":"Buyers-draft","entityType":"Buyers",
                 "entityId":0,"data":{"name":"Unfinished"},"updatedAt":"2026-02-11T00:00:00Z"}}],
              "Invoices":[{"key":123,"value":{"id":123,"isPaid":true,"isImported":true,"year":2024,
                "info":{"buyerId":17,"sellerId":9,"paymentId":5,"invoiceDto":{
                  "id":"BE-123","issueDate":"2025-12-20T00:00:00","documentCurrencyCode":"EUR",
                  "sellerParty":{"name":"Seller"},"buyerParty":{"name":"Buyer"},"paymentMeans":{},
                  "invoiceLines":[{"name":"Consulting","quantity":2,"unitPrice":25}],
                  "payableAmount":50,"additionalDocumentReferences":[{"id":"logo","content":"YWJjZA=="}]}}}}]}}
            """;
        using var compressed = new MemoryStream();
        await using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionLevel.Optimal, true))
            await gzip.WriteAsync(Encoding.UTF8.GetBytes(dump));
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(Convert.ToBase64String(compressed.ToArray())));
        var backup = await BackupData.Decode(file);
        await store.Write(backup.Replace);
        Assert.AreEqual("es", (await new ConfigService(store).GetConfig()).CultureName);
        Assert.AreEqual("Unfinished", (await new BuyerRepository(store).LoadDraftAsync())!.Data.Name);
        Assert.AreEqual(123, (await invoices.GetPageAsync(new() { Search = "sult", Year = 2025, IsPaid = true })).Items.Single().Id);
        var info = (await invoices.GetByIdAsync(123))!.Info;
        Assert.AreEqual("YWJjZA==", info.InvoiceDto.AdditionalDocumentReferences.Single().Content);
        Assert.AreEqual(17, info.BuyerId);
        Assert.AreEqual(124, await invoices.CreateAsync(info));
    }

    [TestMethod]
    public async Task LegacyDumpMustContainAllStores()
    {
        var legacy = JsonSerializer.SerializeToElement(new
        {
            Invoices = Array.Empty<int>(), Drafts = Array.Empty<int>(), Sellers = Array.Empty<int>(),
            Buyers = Array.Empty<int>(), PaymentMeans = new[] { new { id = 312, payment = new { name = "Legacy" } } },
            AppConfig = new[] { new { cultureName = "fr" } }
        });
        await store.Write(BackupData.Parse(legacy).Replace);
        Assert.AreEqual("fr", (await new ConfigService(store).GetConfig()).CultureName);
        Assert.AreEqual(313, await new PaymentsRepository(store).CreateAsync(new()));
        Assert.Throws<InvalidDataException>(() => BackupData.Parse(JsonSerializer.SerializeToElement(new { Invoices = new int[0] })));
    }

    [TestMethod]
    public async Task PagingAndDashboardBeyondTenThousand()
    {
        await store.Write(async db =>
        {
            await db.Execute("""
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<10001)
                INSERT INTO Invoices SELECT i,'{}','ABC','2026-01-15',2026,'A','B','EUR',100,90,1,0,0 FROM n
                """);
            return await db.Execute("INSERT INTO InvoiceSearch(rowid,Content) SELECT Id,'abc' FROM Invoices");
        });
        var page = await invoices.GetPageAsync(new() { Search = "ABC", Year = 2026, Page = 200, PageSize = 50 });
        Assert.AreEqual(10001, page.TotalCount);
        Assert.AreEqual(1, page.Items.Single().Id);
        var service = new InvoiceService(new ConfigService(store), invoices, null!, null!, null!, null!);
        Assert.AreEqual(10001, (await service.GetStats(2026)).TotalInvoices);
    }
}
