using beinx.shared;
using beinx.shared.Interfaces;
using pax.XRechnung.NET.AnnotatedDtos;

namespace beinx.db.Services;

public sealed class PaymentsRepository(InvoiceStore store)
    : DraftRepository<PaymentAnnotationDto>(store, "PaymentMeans"), IPaymentsRepository
{
    public Task<int> CreateAsync(PaymentAnnotationDto dto) => Store.Write(async db =>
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

    public Task DeleteAsync(int id) => Store.Write(db => db.Delete("PaymentMeans", id));
    public Task<List<PaymentMeansEntity>> GetAllAsync() => Store.Read(db => db.All<PaymentMeansEntity>("PaymentMeans"));
    public Task Clear() => Store.Write(db => db.Execute("DELETE FROM PaymentMeans"));
}
