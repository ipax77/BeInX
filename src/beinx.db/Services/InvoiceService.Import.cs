using beinx.shared;
using pax.XRechnung.NET.AnnotatedDtos;
using pax.XRechnung.NET.BaseDtos;

namespace beinx.db.Services;

public partial class InvoiceService
{
    public async Task<ImportResult> ImportInvoice(BlazorInvoiceDto invoiceDto)
    {
        try
        {
            InvoiceDtoInfo info = new()
            {
                InvoiceDto = invoiceDto,
                SellerId = await GetSellerId(invoiceDto.SellerParty),
                BuyerId = await GetBuyerId(invoiceDto.BuyerParty),
                PaymentId = await GetPaymentId(invoiceDto.PaymentMeans)
            };

            var id = await invoiceRepository.CreateAsync(info, true);
            return new(info, id, null);
        }
        catch (Exception ex)
        {
            return new(null, 0, ex.Message);
        }
    }

    private async Task<int> GetSellerId(SellerAnnotationDto seller)
    {
        var sellers = await sellerRepository.GetAllAsync();

        var duplicate = sellers.FirstOrDefault(s =>
            IsSameParty(s.Party, seller));

        if (duplicate?.Id != null)
        {
            return duplicate.Id.Value;
        }

        return await sellerRepository.CreateAsync(seller);
    }

    private async Task<int> GetBuyerId(BlazorBuyerAnnotationDto buyer)
    {
        var buyers = await buyerRepository.GetAllAsync();

        var duplicate = buyers.FirstOrDefault(b =>
            IsSameParty(b.Party, buyer));

        if (duplicate?.Id != null)
        {
            return duplicate.Id.Value;
        }

        return await buyerRepository.CreateAsync(buyer);
    }

    private static bool IsSameParty(IPartyBaseDto existing, IPartyBaseDto incoming)
    {
        static bool Present(string? id) => !string.IsNullOrWhiteSpace(id);
        bool match = false;
        foreach (var (left, right) in new[]
        {
            (existing.TaxId, incoming.TaxId),
            (existing.CompanyId, incoming.CompanyId),
            (((PartyDetails)existing).LocalTaxNumber(), ((PartyDetails)incoming).LocalTaxNumber())
        })
        {
            if (!Present(left) || !Present(right)) continue;
            if (!string.Equals(left, right, StringComparison.OrdinalIgnoreCase)) return false;
            match = true;
        }

        return match || (Present(existing.Email) && Present(existing.DisplayName())
            && string.Equals(existing.DisplayName(), incoming.DisplayName(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(existing.Email, incoming.Email, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<int> GetPaymentId(BlazorPaymentAnnotationDto payment)
    {
        var payments = await paymentsRepository.GetAllAsync();

        var duplicate = payments.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(payment.Iban) &&
            p.Payment.PaymentMeansTypeCode == payment.PaymentMeansTypeCode &&
            string.Equals(p.Payment.Iban, payment.Iban, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.Payment.Bic, payment.Bic, StringComparison.OrdinalIgnoreCase));

        if (duplicate?.Id != null)
        {
            return duplicate.Id.Value;
        }

        return await paymentsRepository.CreateAsync(payment);
    }

    public BlazorInvoiceDto? GetDtoFromZugferdXmlString(string xml)
    {
        return ZugferdMapper.MapFromZugferd(xml);
    }

    public BlazorInvoiceDto GetDtoFromZugferd(pax.XRechnung.NET.ZugferdReadResult result) =>
        ZugferdMapper.MapFromZugferd(result);

    public string GetZugferdXmlString(BlazorInvoiceDto dto)
    {
        return ZugferdMapper.MapToZugferd(dto);
    }

    public string GetZugferdXmlString(BlazorInvoiceDto dto, ZugferdRelease release) =>
        ZugferdMapper.Preview(dto, dto.OutputSnapshot(), release.Target());

    public async Task<ImportResult> ImportSampleDto()
    {
        var invoiceDto = GetSampleDto();
        try
        {
            InvoiceDtoInfo info = new()
            {
                InvoiceDto = invoiceDto,
                SellerId = await GetSellerId(invoiceDto.SellerParty),
                BuyerId = await GetBuyerId(invoiceDto.BuyerParty),
                PaymentId = await GetPaymentId(invoiceDto.PaymentMeans)
            };

            var id = await invoiceRepository.CreateAsync(info);
            return new(info, id, null);
        }
        catch (Exception ex)
        {
            return new(null, 0, ex.Message);
        }
    }

    private static BlazorInvoiceDto GetSampleDto()
    {
        return new()
        {
            GlobalTaxCategory = "S",
            GlobalTaxScheme = "VAT",
            GlobalTax = 19.0m,
            Id = "1",
            IssueDate = DateTime.UtcNow,
            InvoiceTypeCode = "380",
            DocumentCurrencyCode = "EUR",
            Note = "Test Note",
            SellerParty = new()
            {
                Name = "Seller Name",
                StreetName = "Test Street",
                City = "Test City",
                PostCode = "123456",
                CountryCode = "DE",
                Telefone = "1234/54321",
                Email = "seller@example.com",
                RegistrationName = "Seller Name",
                TaxId = "DE123456789",
                PartyTaxSchemes = { new() { CompanyId = "000/000/0000 0", TaxScheme = new() { Id = new() { Content = "FC" } } } },
            },
            BuyerParty = new()
            {
                Name = "Buyer Name",
                StreetName = "Test Street",
                City = "Test City",
                PostCode = "123456",
                CountryCode = "DE",
                Telefone = "1234/54321",
                Email = "buyer@example.com",
                RegistrationName = "Buyer Name",
                BuyerReference = "04011000-12345-34",
            },
            PaymentMeans = new()
            {
                // EPC069-12 example account for testing payment QR codes.
                Iban = "DE71110220330123456789",
                Bic = "BHBLDEHHXXX",
                Name = "Seller Account",
                PaymentMeansTypeCode = "30",
            },
            PaymentTermsNote = "Zahlbar innerhalb von 14 Tagen nach Erhalt der Rechnung.",
            PayableAmount = 119.0m,
            InvoiceLines = [
                new()
                {
                    Id = "1",
                    StartDate = new(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day, 8, 0, 0),
                    EndDate = new(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day, 9, 0, 0),
                    Quantity = 1.0m,
                    QuantityCode = "HUR",
                    UnitPrice = 100.0m,
                    Name = "Test Job"
                }
            ]
        };
    }
}
