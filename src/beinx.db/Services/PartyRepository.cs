using beinx.shared;
using beinx.shared.Interfaces;
using pax.XRechnung.NET.AnnotatedDtos;
using pax.XRechnung.NET.BaseDtos;

namespace beinx.db.Services;

public abstract class BasePartyRepository<T>(InvoiceStore store, string table)
    : DraftRepository<T>(store, table), IBasePartyRepository<T> where T : IPartyBaseDto
{
    public Task<int> CreateAsync(T dto) => Store.Write(async db =>
    {
        var id = await db.NextId(Table);
        await db.Put(Table, id, new PartyEntity<T> { Id = id, Party = dto });
        return id;
    });

    private Task Change(int id, Action<PartyEntity<T>> update) => Store.Write(async db =>
    {
        var entity = await db.Get<PartyEntity<T>>(Table, id) ?? throw new KeyNotFoundException();
        update(entity);
        return await db.Put(Table, id, entity);
    });

    public Task UpdateAsync(int id, T dto) => Change(id, party => party.Party = dto);
    public Task SetPartyLogo(int id, DocumentReferenceAnnotationDto? logo) => Change(id, party => party.Logo = logo);
    private protected override async Task<int> Persist(InvoiceStore.Session db, DraftState<T> draft)
    {
        var item = draft.IsNew
            ? new PartyEntity<T> { Id = await db.NextId(Table) }
            : await db.Get<PartyEntity<T>>(Table, draft.EntityId!.Value) ?? throw new KeyNotFoundException();
        item.Party = draft.Data;
        if (draft.LogoChange != null) item.Logo = draft.LogoChange.Logo;
        await db.Put(Table, item.Id!.Value, item);
        return item.Id.Value;
    }
    public Task<List<PartyEntity<T>>> GetAllAsync() => Store.Read(db => db.All<PartyEntity<T>>(Table));
    public Task Clear() => Store.Write(db => db.Execute($"DELETE FROM {Table}"));
}

public sealed class SellerRepository(InvoiceStore store)
    : BasePartyRepository<BlazorSellerAnnotationDto>(store, "Sellers"), ISellerRepository;

public sealed class BuyerRepository(InvoiceStore store)
    : BasePartyRepository<BlazorBuyerAnnotationDto>(store, "Buyers"), IBuyerRepository;
