using beinx.shared;
using beinx.shared.Interfaces;
using System.Text.Json;
using static beinx.db.InvoiceStore;

namespace beinx.db.Services;

internal sealed class DraftReader(InvoiceStore store) : IDraftReader
{
    public async Task<HashSet<string>> Keys() =>
        (await store.Read(db => db.Query("SELECT Id FROM Drafts", r => r.GetString(0)))).ToHashSet();

    public Task RemoveAsync(params string[] keys) => store.Write(async db =>
    {
        foreach (var key in keys) await db.Delete("Drafts", key);
        return true;
    });

    public Task<List<DraftSummary>> GetAllDrafts() => store.Read(async db =>
    {
        var rows = await db.Query("SELECT Id, Payload FROM Drafts", row =>
        {
            var key = row.GetString(0);
            var type = key.Split('-')[0];
            var json = row.GetString(1);
            DraftSummary Read<T>(Func<T, string?> label)
            {
                var item = JsonSerializer.Deserialize<Draft<T>>(json, Json);
                if (item == null || !DraftRepository<T>.Matches(item, type, key)) throw new JsonException();
                return new(key, type, item.EntityId, label(item.Data), item.UpdatedAt, true);
            }
            try
            {
                return type switch
                {
                    "Invoices" => Read<InvoiceDtoInfo>(i => i.InvoiceDto.Id),
                    "PaymentMeans" => Read<BlazorPaymentAnnotationDto>(p => p.Name ?? p.BankName),
                    "Buyers" => Read<BlazorBuyerAnnotationDto>(p => p.DisplayName()),
                    "Sellers" => Read<BlazorSellerAnnotationDto>(p => p.DisplayName()),
                    _ => throw new JsonException()
                };
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException)
            {
                return new DraftSummary(key, type, null, null, default, false);
            }
        });
        // Only the four validated table names above reach the query.
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Available && row.EntityId is > 0 &&
                await db.Number($"SELECT EXISTS(SELECT 1 FROM {row.Table} WHERE Id=@p0)", row.EntityId.Value) == 0)
                rows[i] = row with { Available = false };
        }
        return rows.OrderByDescending(r => r.UpdatedAt).ToList();
    });
}

public abstract class DraftRepository<T>(InvoiceStore store, string type) : IDraftRepository<T>
{
    protected InvoiceStore Store { get; } = store;
    public string Table { get; } = type;
    protected string Key(int? id) => DraftCoordinator.Key(Table, id);

    internal static bool Matches(Draft<T> item, string table, string key) =>
        item.Id == key && item.EntityType == table && DraftCoordinator.Key(table, item.EntityId) == key && item.IsValid();

    public Task<Draft<T>?> LoadDraftAsync(int? entityId) => Store.Read(async db =>
    {
        string key = Key(entityId);
        var item = await db.Get<Draft<T>>("Drafts", key);
        if (item != null && !Matches(item, Table, key)) throw new InvalidDataException();
        return item;
    });

    public Task SaveDraftAsync(DraftState<T> draft)
    {
        var item = new Draft<T>
        {
            Id = Key(draft.EntityId), EntityType = Table, EntityId = draft.EntityId,
            Data = draft.Data, UpdatedAt = DateTime.UtcNow,
            LogoChange = draft.LogoChange, PendingLine = draft.PendingLine, InvalidTax = draft.InvalidTax
        };
        return Store.Write(db => db.Put("Drafts", item.Id, item));
    }

    public Task ClearDraftAsync(int? entityId) =>
        Store.Write(db => db.Delete("Drafts", Key(entityId)));

    // Imports and copies use ordinary CreateAsync, which never consumes an editor slot.
    public Task<int> SaveEditorAsync(DraftState<T> draft) => Store.Write(async db =>
    {
        if (draft.PendingLine != null || draft.InvalidTax != null || !draft.IsValid()) throw new InvalidDataException();
        int id = await Persist(db, draft);
        await db.Delete("Drafts", Key(draft.EntityId));
        return id;
    });

    private protected abstract Task<int> Persist(Session db, DraftState<T> draft);

    public Task DeleteAsync(int id) => Store.Write(async db =>
    {
        if (Table == "Invoices") await db.Execute("DELETE FROM InvoiceSearch WHERE rowid=@p0", id);
        await db.Delete("Drafts", Key(id));
        return await db.Delete(Table, id);
    });
}
