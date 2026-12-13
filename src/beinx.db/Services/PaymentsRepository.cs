using beinx.shared;
using beinx.shared.Interfaces;

namespace beinx.db.Services;

public sealed class PaymentsRepository(InvoiceStore store)
    : DraftRepository<BlazorPaymentAnnotationDto>(store, "PaymentMeans"), IPaymentsRepository
{
    public Task<int> CreateAsync(BlazorPaymentAnnotationDto dto) => Store.Write(async db =>
    {
        var id = await db.NextId("PaymentMeans");
        await db.Put("PaymentMeans", id, new PaymentMeansEntity { Id = id, Payment = dto });
        return id;
    });

    public Task UpdateAsync(PaymentMeansEntity payment) => Store.Write(async db =>
    {
        var id = payment.Id ?? throw new ArgumentException(nameof(payment));
        if (await db.Get<PaymentMeansEntity>("PaymentMeans", id) == null) throw new KeyNotFoundException();
        return await db.Put("PaymentMeans", id, payment);
    });

    private protected override async Task<int> Persist(InvoiceStore.Session db, DraftState<BlazorPaymentAnnotationDto> draft)
    {
        int id = draft.IsNew ? await db.NextId(Table) : draft.EntityId!.Value;
        if (!draft.IsNew && await db.Get<PaymentMeansEntity>(Table, id) == null) throw new KeyNotFoundException();
        await db.Put(Table, id, new PaymentMeansEntity { Id = id, Payment = draft.Data });
        return id;
    }
    public Task<List<PaymentMeansEntity>> GetAllAsync() => Store.Read(db => db.All<PaymentMeansEntity>("PaymentMeans"));
    public Task Clear() => Store.Write(db => db.Execute("DELETE FROM PaymentMeans"));
}
