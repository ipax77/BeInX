using beinx.db;
using beinx.db.Services;
using beinx.shared;
using beinx.web.Bases;
using Microsoft.Data.Sqlite;
using System.Text;

namespace beinx.Tests;

public sealed partial class StorageTests
{
    [TestMethod]
    public async Task EditorSaveAndDeleteConsumeOnlyMatchingSlotAndRollBackTogether()
    {
        var payments = new PaymentsRepository(store);
        var draft = new DraftState<BlazorPaymentAnnotationDto>(null, new() { Name = "new" });
        await payments.SaveDraftAsync(draft);
        int unrelated = await payments.CreateAsync(new() { Name = "other" });
        await payments.SaveDraftAsync(new(unrelated, new() { Name = "unrelated" }));
        Assert.AreEqual("new", (await payments.LoadDraftAsync(0))!.Data.Name);

        await store.Write(db => db.Execute("""
            CREATE TRIGGER reject_clear BEFORE DELETE ON Drafts
            BEGIN SELECT RAISE(ABORT,'clear failed'); END
            """));
        await Assert.ThrowsAsync<SqliteException>(() => payments.SaveEditorAsync(draft));
        Assert.HasCount(1, await payments.GetAllAsync());
        Assert.IsNotNull(await payments.LoadDraftAsync(null));
        await store.Write(db => db.Execute("DROP TRIGGER reject_clear"));

        int saved = await payments.SaveEditorAsync(draft);
        Assert.IsNull(await payments.LoadDraftAsync(null));
        Assert.AreEqual("unrelated", (await payments.LoadDraftAsync(unrelated))!.Data.Name);
        await payments.SaveDraftAsync(new(saved, new() { Name = "edited" }));
        await payments.DeleteAsync(saved);
        Assert.IsNull(await payments.LoadDraftAsync(saved));
        Assert.IsNotNull(await payments.LoadDraftAsync(unrelated));
    }

    [TestMethod]
    public async Task PendingLineAndLogoSurviveBackupAndOnlyCommitOnSave()
    {
        var sellers = new SellerRepository(store);
        await sellers.SaveDraftAsync(new(null, new() { Name = "new" })
        {
            LogoChange = new(new() { Content = "YWJjZA==" })
        });
        var invoice = new InvoiceDtoInfo { InvoiceDto = MapTests.GetInvoiceAnnDto() };
        await invoices.SaveDraftAsync(new(null, invoice)
        {
            InvalidTax = "",
            PendingLine = new(0, new() { Name = "working line" }) { InvalidQuantity = "", InvalidUnitPrice = "1e90" }
        });
        await invoices.CreateAsync(invoice, true);
        var backup = await store.Read(BackupData.Snapshot);
        using var file = new MemoryStream(Encoding.ASCII.GetBytes(await backup.Encode()));
        await store.Write((await BackupData.Decode(file)).Replace);
        var restored = (await invoices.LoadDraftAsync(null))!;
        Assert.AreEqual("working line", restored.PendingLine!.Line.Name);
        Assert.AreEqual("", restored.InvalidTax);
        Assert.AreEqual("", restored.PendingLine.InvalidQuantity);
        Assert.AreEqual("1e90", restored.PendingLine.InvalidUnitPrice);
        Assert.AreNotEqual("working line", restored.Data.InvoiceDto.InvoiceLines[0].Name);
        await Assert.ThrowsAsync<InvalidDataException>(() => invoices.SaveEditorAsync(restored));
        restored.PendingLine = null;
        await Assert.ThrowsAsync<InvalidDataException>(() => invoices.SaveEditorAsync(restored));
        Assert.IsNotNull(await invoices.LoadDraftAsync(null));

        int id = await sellers.SaveEditorAsync((await sellers.LoadDraftAsync(0))!);
        var saved = (await sellers.GetAllAsync()).Single();
        Assert.AreEqual("YWJjZA==", saved.Logo!.Content);
        await sellers.SaveEditorAsync(new(id, saved.Party));
        Assert.IsNotNull((await sellers.GetAllAsync()).Single().Logo);
        await sellers.SaveEditorAsync(new(id, saved.Party) { LogoChange = new(null) });
        Assert.IsNull((await sellers.GetAllAsync()).Single().Logo);
    }

    [TestMethod]
    public void ReplacingAndUnlinkingSellerOnlyRemovesOwnedLogo()
    {
        var dto = MapTests.GetInvoiceAnnDto();
        var docs = dto.AdditionalDocumentReferences;
        docs.Clear();
        docs.Add(new() { Id = null!, FileName = "notes.txt" });
        docs.Add(new() { Id = "other", FileName = "contract.pdf" });
        dto.EmbedSellerLogo(new() { Id = "first", FileName = "first.png" });
        dto.ReplaceSeller(new(), new() { Id = "other", FileName = "replacement.png" });
        Assert.HasCount(3, docs);
        Assert.AreEqual("replacement.png", docs.Single(d => d.Id == dto.SellerParty.LogoReferenceId).FileName);
        dto.ReplaceSeller(new(), null);
        Assert.IsNull(dto.SellerParty.LogoReferenceId);
        CollectionAssert.AreEqual(new[] { "notes.txt", "contract.pdf" }, docs.Select(d => d.FileName).ToArray());
    }

    [TestMethod]
    public async Task RevertingDecimalScaleClearsAutosaveAndPreservesResumedBaseline()
    {
        var info = new InvoiceDtoInfo { InvoiceDto = MapTests.GetInvoiceAnnDto() };
        info.InvoiceDto.GlobalTax = 19.0m;
        var queue = new DraftCoordinator();
        using var session = new DraftSession<InvoiceDtoInfo>(queue, invoices, new(null, info));
        session.Working.Data.InvoiceDto.GlobalTax = 7m;
        Assert.IsTrue(await session.Flush());
        var restored = await invoices.LoadDraftAsync(null);
        Assert.IsNotNull(restored);
        session.Working.Data.InvoiceDto.GlobalTax = 19.00m;
        Assert.IsFalse(session.Changed);
        Assert.IsTrue(await session.Flush());
        Assert.IsNull(await invoices.LoadDraftAsync(null));

        await invoices.SaveDraftAsync(restored);
        using var resumed = new DraftSession<InvoiceDtoInfo>(queue, invoices, new(null, info), restored);
        resumed.Working.Data.InvoiceDto.GlobalTax = 7.00m;
        Assert.IsFalse(resumed.Changed);
        Assert.IsTrue(await resumed.Flush());
        Assert.AreEqual(7m, (await invoices.LoadDraftAsync(null))!.Data.InvoiceDto.GlobalTax);
        resumed.Working.Data.InvoiceDto.GlobalTax = 7.000001m;
        Assert.IsTrue(resumed.Changed);
    }

    [TestMethod]
    public async Task FailedCommandsDoNotBlockBackupButUnwrittenEditsDo()
    {
        var queue = new DraftCoordinator();
        var repo = new DelayedDrafts();
        repo.Pending.SetResult();
        Assert.IsFalse(await queue.Enqueue("Buyers-1", () => throw new IOException()));
        Assert.IsTrue(await queue.Flush());
        using var session = new DraftSession<string>(queue, repo, new(null, "start"));
        session.Working.Data = "failure";
        Assert.IsFalse(await queue.Flush());
        Assert.IsFalse(await queue.Enqueue(session.Key, () => throw new IOException()));
        Assert.IsFalse(await queue.Flush());
        session.Working.Data = "safe";
        Assert.IsTrue(await queue.Flush());
        Assert.IsFalse(await queue.Enqueue("Invoices-draft", () => throw new IOException()));
        Assert.IsTrue(await queue.Flush());
    }

    private sealed class PaymentEditor : DraftAwareComponentBase<BlazorPaymentAnnotationDto, PaymentMeansEntity>
    {
        public void Open(PaymentsRepository payments)
        {
            Drafts = new();
            Session = new(Drafts, payments, new(null, new() { Iban = "DE123", PaymentMeansTypeCode = "30" }));
            CurrentDraft = Session.Working;
        }

        public Task Submit() => SaveItemAsync();
        public bool CanRetry => RetryAction != null;
        public Task RetrySave() => Retry();
        public void ClearIban()
        {
            CurrentDraft.Data.Iban = "";
            Changed(false);
        }

        protected override Task<List<PaymentMeansEntity>> GetAllAsync() => throw new NotSupportedException();
        protected override Task DeleteAsync(int id) => throw new NotSupportedException();
        protected override BlazorPaymentAnnotationDto CreateNewDto() => new();
        protected override BlazorPaymentAnnotationDto GetData(PaymentMeansEntity entity) => entity.Payment;
        protected override int GetEntityId(PaymentMeansEntity entity) => entity.Id!.Value;
    }

    [TestMethod]
    public async Task EditingAfterFailedSubmitInvalidatesRetryAndRetainsDraft()
    {
        var payments = new PaymentsRepository(store);
        using var editor = new PaymentEditor();
        editor.Open(payments);
        await store.Write(db => db.Execute("""
            CREATE TRIGGER reject_payment BEFORE INSERT ON PaymentMeans
            BEGIN SELECT RAISE(ABORT,'write failed'); END
            """));
        await editor.Submit();
        Assert.IsTrue(editor.CanRetry);
        await store.Write(db => db.Execute("DROP TRIGGER reject_payment"));
        editor.ClearIban();
        Assert.IsFalse(editor.CanRetry);
        await editor.RetrySave();
        Assert.IsEmpty(await payments.GetAllAsync());
        Assert.AreEqual("", (await payments.LoadDraftAsync(null))!.Data.Iban);
    }

    [TestMethod]
    public async Task CorruptAndOrphanedDraftsDoNotBlockRecovery()
    {
        await invoices.SaveDraftAsync(new(999, new() { InvoiceDto = new() { Id = "missing" } }));
        await invoices.SaveDraftAsync(new(0, new() { InvoiceDto = new() { Id = "first" } }));
        await store.Write(db => db.Execute("INSERT INTO Drafts VALUES('Buyers-draft','{')"));
        var summaries = await new DraftReader(store).GetAllDrafts();
        Assert.HasCount(3, summaries);
        Assert.AreEqual("first", summaries.Single(s => s.Available).Name);
        Assert.AreEqual("first", (await invoices.LoadDraftAsync(null))!.Data.InvoiceDto.Id);
    }

    [TestMethod]
    public async Task QueuedInvoiceSnapshotIsDetachedAndDiscardWins()
    {
        var queue = new DraftCoordinator();
        var blocked = new DelayedDrafts();
        _ = queue.Save(blocked, new(null, "delay"));
        var draft = new DraftState<InvoiceDtoInfo>(null, new() { InvoiceDto = MapTests.GetInvoiceAnnDto() });
        draft.Data.InvoiceDto.InvoiceLines[0].Name = "before";
        var write = queue.Save(invoices, draft);
        draft.Data.InvoiceDto.InvoiceLines[0].Name = "after";
        blocked.Pending.SetResult();
        Assert.IsTrue(await write);
        Assert.AreEqual("before", (await invoices.LoadDraftAsync(null))!.Data.InvoiceDto.InvoiceLines[0].Name);

        var delayed = new DelayedDrafts();
        using var session = new DraftSession<string>(queue, delayed, new(null, "first"));
        session.Working.Data = "second";
        session.Touch(true);
        var discard = queue.Discard(new DraftReader(store), [session]);
        Assert.IsFalse(discard.IsCompleted);
        delayed.Pending.SetResult();
        Assert.IsTrue(await discard);
        CollectionAssert.AreEqual(new[] { "second" }, delayed.Writes);
        Assert.IsEmpty(queue.Active);
    }

    [TestMethod]
    public async Task SessionDistinguishesRestoredAndOriginalValuesAndRetriesFailures()
    {
        var queue = new DraftCoordinator();
        var repo = new DelayedDrafts();
        repo.Pending.SetResult();
        using var session = new DraftSession<string>(queue, repo, new(null, "original"), new() { Data = "restored" });
        Assert.IsFalse(session.Changed);
        Assert.IsTrue(await queue.Flush());
        Assert.IsEmpty(repo.Writes);
        session.Working.Data = "failure";
        Assert.IsFalse(await session.Flush());
        Assert.AreEqual(DraftStatus.Failed, session.Status);
        Assert.IsTrue(session.Changed);
        session.Working.Data = "edited";
        Assert.IsTrue(await session.Flush());
        Assert.IsTrue(session.Changed);
        session.Working.Data = "restored";
        Assert.IsFalse(session.Changed);
        Assert.IsTrue(await session.Flush());
        session.Working.Data = "original";
        Assert.IsFalse(session.Changed);
        Assert.IsTrue(await session.Flush());
        CollectionAssert.AreEqual(new[] { "edited", "restored", "clear" }, repo.Writes);
    }

    [TestMethod]
    public async Task FailedCombinedDiscardLeavesBothEditorsIntactAndRetryable()
    {
        var queue = new DraftCoordinator();
        var reader = new DraftReader(store);
        var buyers = new BuyerRepository(store);
        using var parent = new DraftSession<InvoiceDtoInfo>(queue, invoices,
            new(null, new() { InvoiceDto = MapTests.GetInvoiceAnnDto() }));
        using var picker = new DraftSession<BlazorBuyerAnnotationDto>(queue, buyers, new(null, new()));
        parent.Working.Data.InvoiceDto.Id = "Changed";
        picker.Working.Data.Name = "Changed";
        Assert.IsTrue(await queue.Flush());
        await store.Write(db => db.Execute("""
            CREATE TRIGGER reject_buyer BEFORE DELETE ON Drafts WHEN OLD.Id = 'Buyers-draft'
            BEGIN SELECT RAISE(ABORT,'clear failed'); END
            """));
        Assert.IsFalse(await queue.Discard(reader, [parent, picker]));
        Assert.HasCount(2, await reader.Keys());
        Assert.IsTrue(parent.Changed && picker.Changed);
        Assert.IsFalse(parent.Busy || picker.Busy);
        await store.Write(db => db.Execute("DROP TRIGGER reject_buyer"));
        Assert.IsTrue(await queue.Discard(reader, [parent, picker]));
        Assert.IsTrue(await queue.Flush());
        Assert.IsEmpty(await reader.Keys());
    }

    [TestMethod]
    public async Task PendingWriteCannotRecreateDiscardedDraft()
    {
        var queue = new DraftCoordinator();
        var reader = new DraftReader(store);
        using var editing = new DraftSession<InvoiceDtoInfo>(queue, invoices,
            new(null, new() { InvoiceDto = MapTests.GetInvoiceAnnDto() }));
        var blocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = queue.Enqueue("Other", () => blocker.Task);
        editing.Working.Data.InvoiceDto.Id = "Changed";
        editing.Touch(true);
        var discard = queue.Discard(reader, [editing]);
        blocker.SetResult();
        Assert.IsTrue(await discard);
        Assert.IsTrue(await queue.Flush());
        Assert.IsEmpty(await reader.Keys());
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks;
        private readonly List<Timer> timers = [];
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => ticks;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(this, callback, state);
            timer.Change(dueTime, period);
            timers.Add(timer);
            return timer;
        }

        public void Advance(int milliseconds)
        {
            ticks += milliseconds;
            foreach (var timer in timers.ToArray()) timer.Fire();
        }

        private sealed class Timer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            private long due;
            public bool Change(TimeSpan delay, TimeSpan period)
            {
                due = clock.ticks + (long)delay.TotalMilliseconds;
                return true;
            }
            public void Fire()
            {
                if (due > clock.ticks) return;
                Dispose();
                callback(state);
            }
            public void Dispose() => clock.timers.Remove(this);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    [TestMethod]
    public void DebounceAlsoPersistsDuringContinuousTyping()
    {
        var clock = new ManualClock();
        var repo = new DelayedDrafts();
        repo.Pending.SetResult();
        using var session = new DraftSession<string>(new(), repo, new(null, ""), clock: clock);
        for (int i = 0; i < 200; i++)
        {
            session.Working.Data = i.ToString();
            session.Touch(false);
            clock.Advance(100);
        }
        CollectionAssert.AreEqual(new[] { "29", "59", "89", "119", "149", "179" }, repo.Writes);
        clock.Advance(399);
        Assert.HasCount(6, repo.Writes);
        clock.Advance(1);
        Assert.AreEqual("199", repo.Writes.Last());
    }
}
