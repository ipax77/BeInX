namespace beinx.shared;

// All Blazor callbacks run on the browser dispatcher. Order clears with writes
// even when the editor has already been disposed by a route change.
public sealed class DraftCoordinator
{
    private Task tail = Task.CompletedTask;
    private readonly HashSet<(Type, int)> failed = [];

    public Task Save<T>(IDraftRepository<T> repository, DraftState<T> draft)
    {
        var snapshot = new DraftState<T>(draft.EntityId, draft.Data);
        return Enqueue<T>(draft.EntityId, () => repository.SaveDraftAsync(snapshot));
    }

    public Task Clear<T>(IDraftRepository<T> repository, int? id) =>
        Enqueue<T>(id, () => repository.ClearDraftAsync(id));

    private Task Enqueue<T>(int? id, Func<Task> write)
    {
        var previous = tail;
        return tail = Run();

        async Task Run()
        {
            await previous;
            var key = (typeof(T), id ?? 0);
            try
            {
                await write();
                failed.Remove(key);
            }
            catch (Exception ex)
            {
                failed.Add(key);
                Console.Error.WriteLine($"Draft write failed: {ex.GetType().Name}");
            }
        }
    }

    public async Task<bool> Flush()
    {
        Task pending;
        do
        {
            pending = tail;
            await pending;
        } while (pending != tail);
        return failed.Count == 0;
    }
}
