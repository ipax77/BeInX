namespace beinx.shared;

// All operations run on the browser dispatcher. A session owns its timers and
// revisions, while the queue survives route changes and orders terminal writes.
public sealed class DraftCoordinator
{
    private Task tail = Task.CompletedTask;
    private readonly HashSet<string> failed = [];
    private readonly Dictionary<string, IDraftSession> sessions = [];
    public static string Key(string table, int? id) => id is > 0 ? $"{table}-{id}" : $"{table}-draft";

    public IEnumerable<IDraftSession> Active => sessions.Values;
    internal void Register(IDraftSession session)
    {
        if (sessions.TryGetValue(session.Key, out var previous)) previous.Dispose();
        sessions.Add(session.Key, session);
    }
    internal void Remove(IDraftSession session)
    {
        if (sessions.GetValueOrDefault(session.Key) == session) sessions.Remove(session.Key);
    }

    public Task<bool> Save<T>(IDraftRepository<T> repository, DraftState<T> draft)
    {
        string snapshot = draft.Snapshot();
        return Enqueue(Key(repository.Table, draft.EntityId),
            () => repository.SaveDraftAsync(DraftState<T>.FromSnapshot(snapshot)));
    }

    public Task<bool> Clear<T>(IDraftRepository<T> repository, int? id) =>
        Enqueue(Key(repository.Table, id), () => repository.ClearDraftAsync(id));

    public async Task<bool> Discard(Interfaces.IDraftReader reader, IDraftSession[] editors)
    {
        // Freeze both the picker and its parent before enqueueing one transaction.
        if (editors.Any(s => s.Busy)) return false;
        var keys = editors.Select(s => s.Key).ToArray();
        foreach (var session in editors) session.BeginDiscard();
        var ok = await Enqueue(keys, () => reader.RemoveAsync(keys));
        foreach (var session in editors) session.EndDiscard(ok);
        return ok;
    }

    public Task<bool> Enqueue(string key, Func<Task> write) => Enqueue([key], write);

    private Task<bool> Enqueue(string[] keys, Func<Task> write)
    {
        var previous = tail;
        var operation = Run();
        tail = operation;
        return operation;

        async Task<bool> Run()
        {
            await previous;
            try
            {
                await write();
                failed.ExceptWith(keys);
                return true;
            }
            catch (Exception ex)
            {
                failed.UnionWith(keys);
                Console.Error.WriteLine($"Draft operation failed: {ex.GetType().Name}");
                return false;
            }
        }
    }

    public async Task<bool> Flush()
    {
        await Task.WhenAll(Active.ToArray().Select(s => s.Flush()));
        Task pending;
        do
        {
            pending = tail;
            await pending;
        } while (pending != tail);
        return failed.Count == 0;
    }

    // One-shot intent for dashboard Resume. Never persist it in a URL or across reloads.
    public string? ResumeKey { get; set; }
}

public enum DraftStatus { None, Saving, Saved, Failed }

public interface IDraftSession : IDisposable
{
    string Key { get; }
    string Table { get; }
    bool Changed { get; }
    bool Busy { get; }
    Task<bool> Pending { get; }
    Task<bool> Flush();
    internal void BeginDiscard();
    internal void EndDiscard(bool ok);
}

public sealed class DraftSession<T> : IDraftSession
{
    private readonly DraftCoordinator coordinator;
    private readonly IDraftRepository<T> repository;
    private readonly TimeProvider clock;
    private readonly string original;
    private readonly string baseline;
    private readonly bool resumed;
    private string? persisted;
    private long revision;
    private long? firstInput;
    private CancellationTokenSource? delay;
    private Task<bool> pending = Task.FromResult(true);
    private bool disposed;

    public DraftSession(DraftCoordinator coordinator, IDraftRepository<T> repository,
        DraftState<T> initial, Draft<T>? restored = null, TimeProvider? clock = null)
    {
        this.coordinator = coordinator;
        this.repository = repository;
        this.clock = clock ?? TimeProvider.System;
        original = initial.Snapshot();
        resumed = restored != null;
        persisted = restored?.EditingSnapshot();
        baseline = persisted ?? original;
        Working = DraftState<T>.FromSnapshot(baseline);
        Key = DraftCoordinator.Key(Table, Working.EntityId);
        if (restored != null)
        {
            SavedAt = restored.UpdatedAt;
            Status = DraftStatus.Saved;
        }
        coordinator.Register(this);
    }

    public string Key { get; }
    public string Table => repository.Table;
    public DraftState<T> Working { get; }
    public DraftStatus Status { get; private set; }
    public DateTime SavedAt { get; private set; }
    public bool Busy { get; private set; }
    public Task<bool> Pending => pending;
    public event Action? Updated;

    public bool Changed
    {
        get
        {
            var value = Working.EditingSnapshot();
            return value != baseline && value != original;
        }
    }

    public void Touch(bool immediate)
    {
        if (disposed || Busy) return;
        revision++;
        CancelDelay();
        Status = DraftStatus.Saving;
        Updated?.Invoke();
        if (immediate) _ = Flush();
        else
        {
            firstInput ??= clock.GetTimestamp();
            var remaining = TimeSpan.FromSeconds(3) - clock.GetElapsedTime(firstInput.Value);
            if (remaining <= TimeSpan.Zero) _ = Flush();
            else
            {
                delay = new();
                _ = Wait(TimeSpan.FromMilliseconds(Math.Min(500, remaining.TotalMilliseconds)), delay.Token);
            }
        }
    }

    private async Task Wait(TimeSpan interval, CancellationToken token)
    {
        try
        {
            await Task.Delay(interval, clock, token);
            if (!token.IsCancellationRequested) await Flush();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void CancelDelay()
    {
        delay?.Cancel();
        delay?.Dispose();
        delay = null;
    }

    private void Invalidate()
    {
        revision++;
        CancelDelay();
        firstInput = null;
    }

    public Task<bool> Flush()
    {
        if (disposed || Busy) return pending;
        CancelDelay();
        firstInput = null;
        string value = Working.EditingSnapshot();
        // Reverting to saved values clears a stale autosave. A resumed session
        // that has not changed must preserve its original recovery timestamp.
        string? target = value == original && !(resumed && baseline == original) ? null : value;
        if (target == persisted && pending.IsCompletedSuccessfully && pending.Result && Status != DraftStatus.Failed)
        {
            SetStatus(revision, true, target);
            return pending;
        }
        long current = ++revision;
        return pending = Write();

        async Task<bool> Write()
        {
            bool ok = await coordinator.Enqueue(Key, () => target == null
                ? repository.ClearDraftAsync(Working.EntityId)
                : repository.SaveDraftAsync(DraftState<T>.FromSnapshot(target)));
            if (ok)
            {
                persisted = target;
                SavedAt = clock.GetUtcNow().UtcDateTime;
            }
            SetStatus(current, ok, target);
            return ok;
        }
    }

    private void SetStatus(long current, bool ok, string? target)
    {
        if (disposed || current != revision) return;
        Status = !ok ? DraftStatus.Failed : target == null ? DraftStatus.None : DraftStatus.Saved;
        Updated?.Invoke();
    }

    void IDraftSession.BeginDiscard()
    {
        Busy = true;
        Invalidate();
    }

    void IDraftSession.EndDiscard(bool ok)
    {
        Busy = false;
        if (ok) Dispose();
        else SetStatus(revision, false, null);
    }

    public async Task<int?> Commit()
    {
        int id = 0;
        var copy = DraftState<T>.FromSnapshot(Working.Snapshot());
        if (disposed || Busy) return null;
        Busy = true;
        Invalidate();
        bool ok = await (pending = coordinator.Enqueue(Key, async () => id = await repository.SaveEditorAsync(copy)));
        Busy = false;
        if (ok)
        {
            Dispose();
            return id;
        }
        // A failed editor transaction must not lose input still awaiting debounce.
        await Flush();
        return null;
    }

    public void Dispose()
    {
        disposed = true;
        Invalidate();
        coordinator.Remove(this);
        Updated = null;
    }
}
