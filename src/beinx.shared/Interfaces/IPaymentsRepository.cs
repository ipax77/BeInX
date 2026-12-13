namespace beinx.shared.Interfaces;

public interface IPaymentsRepository
{
    Task Clear();
    Task<int> CreateAsync(BlazorPaymentAnnotationDto dto);
    Task DeleteAsync(int id);
    Task<List<PaymentMeansEntity>> GetAllAsync();
    Task UpdateAsync(PaymentMeansEntity payment);
}
