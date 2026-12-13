using beinx.shared;
using beinx.shared.Interfaces;

namespace beinx.db.Services;

internal sealed class DraftReader(InvoiceStore store) : IDraftReader
{
    public Task<List<Draft<object>>> GetAllDrafts() => store.Read(db => db.All<Draft<object>>("Drafts"));
}

public abstract class DraftRepository<T>(InvoiceStore store, string type) : IDraftRepository<T>
{
    protected InvoiceStore Store { get; } = store;
    protected string Table { get; } = type;
    private string Key(int? id) => id is > 0 ? $"{Table}-{id}" : $"{Table}-draft";

    public async Task<DraftState<T>?> LoadDraftAsync()
    {
        var draft = (await Store.Read(db => db.All<Draft<T>>("Drafts", "WHERE Id LIKE @p0", Table + "-%")))
            .MaxBy(item => item.UpdatedAt);
        return draft is null ? null : new DraftState<T>(draft.EntityId, draft.Data);
    }

    public Task SaveDraftAsync(DraftState<T> draft)
    {
        var item = new Draft<T>
        {
            Id = Key(draft.EntityId), EntityType = Table, EntityId = draft.EntityId,
            Data = draft.Data, UpdatedAt = DateTime.UtcNow
        };
        return Store.Write(db => db.Put("Drafts", item.Id, item));
    }

    public Task ClearDraftAsync(int? entityId) =>
        Store.Write(db => db.Delete("Drafts", Key(entityId)));
}
