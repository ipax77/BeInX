using beinx.db;
using beinx.db.Services;
using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using pax.XRechnung.NET;
using System.Text;
using System.Text.Json;

namespace beinx.Tests;

[TestClass]
public sealed partial class StorageTests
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
        public string Table => "Test";
        public Task<int> SaveEditorAsync(DraftState<string> draft) => throw new NotSupportedException();
        public Task<Draft<string>?> LoadDraftAsync(int? id) => throw new NotSupportedException();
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
    [DataRow(1, InvoiceLayout.Minimal)]
    [DataRow(2, InvoiceLayout.Classic)]
    public void ExistingPdfLayoutNumbersKeepTheirAppearance(int value, InvoiceLayout expected)
    {
        var config = JsonSerializer.Deserialize<AppConfigDto>(
            $"{{\"pdfLayout\":{value}}}", InvoiceJson.Options)!;
        Assert.AreEqual(new InvoiceOptions { Layout = expected }, config.ToInvoiceOptions());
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
    public async Task LargeInvoiceKeepsEveryCentFromCalculationThroughDashboard()
    {
        const decimal amount = 1000000000000000.01m;
        var dto = ZugferdTests.GetInvoiceAnnDto();
        dto.InvoiceLines.Single().UnitPrice = amount;
        dto.GlobalTax = 0m;
        dto.UpdateAmount();
        Assert.AreEqual(amount, dto.PayableAmount);

        var id = await invoices.CreateAsync(new() { InvoiceDto = dto });
        await invoices.SetPaidAsync(id, true);
        var rows = await invoices.GetListAsync();
        var row = rows.Single();
        Assert.AreEqual(amount, row.PayableAmount);
        Assert.AreEqual(amount, row.GrossAmount);
        Assert.AreEqual(amount, row.TaxExclusiveAmount);
        var stats = InvoiceService.AggregateStats(rows, row.Year, 1, 1);
        Assert.AreEqual(amount, stats.Steps.Sum(step => step.TotalAmountWithVat));
        Assert.AreEqual(amount, stats.Steps.Sum(step => step.TotalAmountWithoutVat));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task PreserveDeclarationsAcrossEditsAndRestores(bool prepaid)
    {
        var mapper = new BlazorInvoiceMapper();
        var xml = mapper.ToXml(ZugferdTests.GetInvoiceAnnDto());
        var total = xml.LegalMonetaryTotal;
        if (prepaid) total.PrepaidAmount = new() { CurrencyID = "EUR", Value = 119m };
        else total.PayableRoundingAmount = new() { CurrencyID = "EUR", Value = 0.01m };
        total.PayableAmount.Value = prepaid ? 0m : 119.01m;
        var dto = mapper.FromXml(xml);
        dto.SellerParty.Name = "";
        dto.AdditionalNotes.Add("Keep me");
        var info = new InvoiceDtoInfo { InvoiceDto = dto };
        int id = await invoices.CreateAsync(info, true);
        var reopened = (await invoices.GetByIdAsync(id))!.Info;
        Assert.AreEqual((false, false), InvoiceConversion.PreviewOptions(reopened.InvoiceDto));
        reopened.InvoiceDto.BuyerParty.BuyerReference = "New reference";
        reopened.InvoiceDto.GlobalTax = 19.00m; // Same rate with a different decimal scale.
        reopened.InvoiceDto.UpdateAmount();
        await invoices.UpdateAsync(id, reopened);
        await invoices.SaveDraftAsync(new(id, reopened));
        var backup = await store.Read(BackupData.Snapshot);
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(await backup.Encode()));
        await invoices.ClearAsync();
        await invoices.ClearDraftAsync(id);
        await store.Write((await BackupData.Decode(file)).Replace);
        Assert.AreEqual("c/o test", (await invoices.LoadDraftAsync(id))!.Data.InvoiceDto.BuyerParty.AdditionalStreetName);
        var saved = (await invoices.GetByIdAsync(id))!.Info;
        Assert.AreEqual("New reference", saved.InvoiceDto.BuyerParty.BuyerReference);
        Assert.AreEqual("Keep me", saved.InvoiceDto.AdditionalNotes.Single());
        Assert.AreEqual(total.PayableAmount.Value, mapper.ToXml(saved.InvoiceDto).LegalMonetaryTotal.PayableAmount.Value);
        Assert.AreEqual(JsonSerializer.Serialize(dto.TaxTotals), JsonSerializer.Serialize(saved.InvoiceDto.TaxTotals));
        Assert.IsFalse(InvoiceConversion.TryGet(saved.InvoiceDto, true, out _));
        Assert.Throws<NotSupportedException>(() => ZugferdMapper.MapToZugferd(saved.InvoiceDto));
        await store.Write(db => db.Execute("UPDATE Invoices SET Net=1, Gross=1"));
        Assert.IsTrue(await store.Write(InvoiceRepository.RefreshIndex));
        Assert.IsFalse(await store.Write(InvoiceRepository.RefreshIndex));
        var row = (await invoices.GetFilteredListAsync(new()
        {
            Minimum = total.PayableAmount.Value, Maximum = total.PayableAmount.Value, Search = "Seller Name"
        })).Single();
        Assert.AreEqual(119m, row.GrossAmount);
        Assert.AreEqual(100m, row.TaxExclusiveAmount);
        Assert.AreEqual(total.PayableAmount.Value, row.PayableAmount);
        Assert.AreEqual("Seller Name", row.SellerName);
        saved.InvoiceDto.GlobalTax = 7;
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.UpdateAsync(id, saved));
        Assert.AreEqual(19m, (await invoices.GetByIdAsync(id))!.Info.InvoiceDto.GlobalTax);
        saved.InvoiceDto.InvoiceLines[0].Quantity = 2;
        Assert.Throws<InvalidOperationException>(saved.InvoiceDto.UpdateAmount);
    }

    [TestMethod]
    public async Task ReexportPreservesArchivedBytesAndHash()
    {
        var id = await invoices.CreateAsync(new() { InvoiceDto = MapTests.GetInvoiceAnnDto() });
        var original = new FinalizeResult(DateTime.UtcNow, "old-hash", [1, 2, 3]);
        await invoices.FinalizeAsync(id, original);
        await invoices.FinalizeAsync(id, new(DateTime.UtcNow, "new-hash", [4, 5, 6]));
        var archived = (await invoices.GetByIdAsync(id))!.FinalizeResult!;
        Assert.AreEqual(original.Sha1Hash, archived.Sha1Hash);
        CollectionAssert.AreEqual(original.Blob, archived.Blob);
        Assert.AreEqual(original.Created, archived.Created);
    }

    [TestMethod]
    public async Task UnfinishedAutosaveAndNewInvoiceHaveIndependentLifecycles()
    {
        var dto = new BlazorInvoiceDto { Id = "Draft" };
        var info = new InvoiceDtoInfo { InvoiceDto = dto };
        await invoices.SaveDraftAsync(new(0, info));
        var draft = (await invoices.LoadDraftAsync(0))!.Data.InvoiceDto;
        Assert.AreEqual(default, draft.IssueDate);
        Assert.IsEmpty(draft.InvoiceLines);
        Assert.Throws<InvoiceDataException>(draft.UpdateAmount);
        Assert.AreEqual("Draft", (await invoices.LoadDraftAsync(0))!.Data.InvoiceDto.Id);
        info.InvoiceDto = MapTests.GetInvoiceAnnDto();
        info.InvoiceDto.UpdateAmount();
        var id = await invoices.CreateAsync(info);
        var saved = (await invoices.GetByIdAsync(id))!.Info;
        Assert.IsFalse(saved.InvoiceDto.HasDeclaredAmounts());
        saved.InvoiceDto.InvoiceLines[0].Quantity = 1.25m;
        saved.InvoiceDto.UpdateAmount();
        await invoices.UpdateAsync(id, saved);
        var row = (await invoices.GetListAsync()).Single();
        Assert.AreEqual(125m, row.TaxExclusiveAmount);
        Assert.AreEqual(148.75m, row.GrossAmount);
        Assert.AreEqual(row.GrossAmount, row.PayableAmount);
    }

    [TestMethod]
    public async Task OriginalXmlSurvivesEditsDraftAndBackupRecovery()
    {
        var dto = MapTests.GetInvoiceAnnDto();
        var xml = new BlazorInvoiceMapper().ToXml(dto);
        xml.LegalMonetaryTotal.PrepaidAmount = new() { CurrencyID = "EUR", Value = 119m };
        xml.LegalMonetaryTotal.PayableAmount.Value = 0;
        var text = XmlInvoiceWriter.Serialize(xml);
        var read = InvoiceReader.ReadModel(text);
        Assert.IsNotNull(read.Model, string.Join("\n", read.Diagnostics));
        var imported = InvoiceSnapshots.OpenSource(text, read);
        int id = await invoices.CreateAsync(new() { InvoiceDto = imported }, true);
        var info = (await invoices.GetByIdAsync(id))!.Info;
        info.InvoiceDto.Note = "First note changed";
        info.InvoiceDto.BuyerParty.BuyerReference = "Changed reference";
        info.InvoiceDto.AdditionalDocumentReferences.Add(new()
        {
            Id = "Attachment", FileName = "notes.pdf", MimeCode = "application/pdf", Content = "AQID"
        });
        await invoices.SaveDraftAsync(new(id, info));
        await invoices.UpdateAsync(id, (await invoices.LoadDraftAsync(id))!.Data);
        var backup = await store.Read(BackupData.Snapshot);
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(await backup.Encode()));
        await invoices.ClearAsync();
        await store.Write((await BackupData.Decode(file)).Replace);
        var restored = (await invoices.GetByIdAsync(id))!.Info;
        Assert.AreEqual(text, restored.InvoiceDto.Source!.Xml);
        var snapshot = restored.InvoiceDto.Snapshot();
        Assert.AreEqual(read.Model.Totals, snapshot.Totals);
        Assert.AreEqual(read.Model.TaxTotals, snapshot.TaxTotals);
        Assert.AreEqual(read.Model.Lines, snapshot.Lines);
        Assert.AreEqual("First note changed", snapshot.Notes[0]);
        Assert.AreEqual("Changed reference", snapshot.BuyerReferences.Single().Value);
        Assert.AreEqual("AQID", snapshot.Documents.Single().Attachment!.EmbeddedFile!.Content);
        restored.InvoiceDto.Source = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.UpdateAsync(id, restored));
    }

    [TestMethod]
    public async Task ImportsDoNotMergeConflictingRegistrationsOrBlankAccounts()
    {
        var service = new InvoiceService(new ConfigService(store), invoices, null!,
            new SellerRepository(store), new BuyerRepository(store), new PaymentsRepository(store));
        var first = ZugferdTests.GetInvoiceAnnDto();
        var second = ZugferdTests.GetInvoiceAnnDto();
        first.SellerParty.CompanyId = "REG-1";
        second.SellerParty.CompanyId = "REG-2";
        first.BuyerParty.Name = second.BuyerParty.Name = "";
        first.PaymentMeans = new() { PaymentMeansTypeCode = "10" };
        second.PaymentMeans = new() { PaymentMeansTypeCode = "10" };
        var a = await service.ImportInvoice(first);
        var b = await service.ImportInvoice(second);
        Assert.IsNotNull(a.Info, a.Error);
        Assert.IsNotNull(b.Info, b.Error);
        Assert.AreNotEqual(a.Info.PaymentId, b.Info.PaymentId);
        Assert.AreNotEqual(a.Info.SellerId, b.Info.SellerId);
        Assert.AreEqual(a.Info.BuyerId, b.Info.BuyerId);
    }

    [TestMethod]
    public async Task AdjustmentsChangeIndexedNetBeforeVat()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        var mapper = new BlazorInvoiceMapper();
        dto.AllowanceCharges.Add(new()
        {
            ChargeIndicator = false,
            AllowanceAmount = new() { CurrencyID = "EUR", Value = 10m },
            TaxCategory = mapper.ToXml(dto).InvoiceLines[0].Item.ClassifiedTaxCategory
        });
        var declared = mapper.FromXml(mapper.ToXml(dto));
        await invoices.CreateAsync(new() { InvoiceDto = declared }, true);
        var item = (await invoices.GetListAsync()).Single();
        Assert.AreEqual(90m, item.TaxExclusiveAmount);
        Assert.AreEqual(107.10m, item.GrossAmount);
        Assert.IsFalse(InvoiceConversion.TryGet(declared, false, out _));
    }

    [TestMethod]
    public async Task BackupRoundTripAndRollback()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        var buyers = new BuyerRepository(store);
        var sellers = new SellerRepository(store);
        var payments = new PaymentsRepository(store);
        dto.PaymentMeans.BankName = "  Example Bank  ";
        dto.SellerParty.PdfSubtitle = "IT Dienstleistungen";
        var config = new ConfigService(store);
        var info = new InvoiceDtoInfo
        {
            InvoiceDto = dto, BuyerId = await buyers.CreateAsync(dto.BuyerParty),
            SellerId = await sellers.CreateAsync(dto.SellerParty), PaymentId = await payments.CreateAsync(dto.PaymentMeans)
        };
        await payments.SaveDraftAsync(new(info.PaymentId, dto.PaymentMeans));
        await sellers.SetPartyLogo(info.SellerId, new() { Id = "logo", Content = "YWJjZA==" });
        await config.UpdateConfig(new()
        {
            CultureName = "de", PdfLayout = InvoiceLayout.Studio, ShowPaymentQrCode = true,
            AccentColor = "#AF45CE", ShowDecorations = false, ShowPageNumbers = false
        });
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
        await payments.ClearDraftAsync(info.PaymentId);
        await config.UpdateConfig(new());
        await store.Write(data.Replace);
        var restoredConfig = await config.GetConfig();
        Assert.AreEqual("de", restoredConfig.CultureName);
        Assert.AreEqual(InvoiceLayout.Studio, restoredConfig.PdfLayout);
        Assert.AreEqual("#AF45CE", restoredConfig.AccentColor);
        Assert.IsFalse(restoredConfig.ShowDecorations);
        Assert.IsFalse(restoredConfig.ShowPageNumbers);
        Assert.IsTrue(restoredConfig.ShowPaymentQrCode);
        Assert.AreEqual("YWJjZA==", (await sellers.GetAllAsync()).Single().Logo!.Content);
        Assert.AreEqual("IT Dienstleistungen", (await sellers.GetAllAsync()).Single().Party.PdfSubtitle);
        Assert.AreEqual("IT Dienstleistungen", (await invoices.LoadDraftAsync(id))!.Data.InvoiceDto.SellerParty.PdfSubtitle);
        Assert.AreEqual("IT Dienstleistungen", (await invoices.GetByIdAsync(id))!.Info.InvoiceDto.SellerParty.PdfSubtitle);
        var payment = (await payments.GetAllAsync()).Single().Payment;
        Assert.AreEqual(dto.PaymentMeans.Iban, payment.Iban);
        Assert.AreEqual("Example Bank", payment.BankName);
        Assert.AreEqual("Example Bank", (await payments.LoadDraftAsync(info.PaymentId))!.Data.BankName);
        Assert.AreEqual("Example Bank", (await invoices.LoadDraftAsync(id))!.Data.InvoiceDto.PaymentMeans.BankName);
        payment.BankName = null;
        await payments.UpdateAsync(new() { Id = info.PaymentId, Payment = payment });
        Assert.IsNull((await payments.GetAllAsync()).Single().Payment.BankName);
        Assert.AreEqual("Example Bank", (await invoices.GetByIdAsync(id))!.Info.InvoiceDto.PaymentMeans.BankName);
        Assert.AreEqual(info.BuyerId, (await buyers.GetAllAsync()).Single().Id);
        Assert.AreEqual(info.SellerId, (await invoices.LoadDraftAsync(id))!.Data.SellerId);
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
                 "entityId":0,"data":{"name":"Unfinished","additionalStreetName":"Floor 3"},"updatedAt":"2026-02-11T00:00:00Z"}}],
              "Invoices":[{"key":123,"value":{"id":123,"isPaid":true,"isImported":true,"year":2024,
                "info":{"buyerId":17,"sellerId":9,"paymentId":5,"invoiceDto":{
                  "id":"BE-123","issueDate":"2025-12-20T00:00:00","documentCurrencyCode":"EUR",
                  "sellerParty":{"name":"Seller","companyId":"123/456"},"buyerParty":{"name":"Buyer","additionalStreetName":"Suite 12"},"paymentMeans":{},
                  "invoiceLines":[{"name":"Consulting","quantity":2,"unitPrice":25}],
                  "payableAmount":50,"additionalDocumentReferences":[{"id":"logo","content":"YWJjZA=="}]}}}}]}}
            """;
        using var compressed = new MemoryStream();
        await using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionLevel.Optimal, true))
            await gzip.WriteAsync(Encoding.UTF8.GetBytes(dump));
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(Convert.ToBase64String(compressed.ToArray())));
        var backup = await BackupData.Decode(file);
        await store.Write(backup.Replace);
        var restoredConfig = await new ConfigService(store).GetConfig();
        Assert.AreEqual("es", restoredConfig.CultureName);
        Assert.AreEqual(new InvoiceOptions(), restoredConfig.ToInvoiceOptions());
        Assert.IsFalse(restoredConfig.ShowPaymentQrCode);
        Assert.AreEqual("Unfinished", (await new BuyerRepository(store).LoadDraftAsync(null))!.Data.Name);
        Assert.AreEqual(123, (await invoices.GetPageAsync(new() { Search = "sult", Year = 2025, IsPaid = true })).Items.Single().Id);
        var info = (await invoices.GetByIdAsync(123))!.Info;
        Assert.AreEqual("YWJjZA==", info.InvoiceDto.AdditionalDocumentReferences.Single().Content);
        Assert.AreEqual("123/456", info.InvoiceDto.SellerParty.LocalTaxNumber());
        Assert.IsNull(info.InvoiceDto.SellerParty.CompanyId);
        Assert.IsNull(info.InvoiceDto.PaymentMeans.BankName);
        Assert.IsNull((await new PaymentsRepository(store).GetAllAsync()).Single().Payment.BankName);
        Assert.AreEqual("Suite 12", info.InvoiceDto.BuyerParty.AdditionalStreetName);
        Assert.AreEqual("Floor 3", (await new BuyerRepository(store).LoadDraftAsync(null))!.Data.AdditionalStreetName);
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
                INSERT INTO Invoices SELECT i,'{}','ABC','2026-01-15',2026,'A','B','EUR',100,90,1,0,0,100 FROM n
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
