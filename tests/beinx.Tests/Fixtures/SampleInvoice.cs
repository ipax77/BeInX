using beinx.shared;

namespace beinx.Tests.Fixtures;

internal static class SampleInvoice
{
    // The mapping tests use a single seller name and date-only service periods for XML round trips.
    public static BlazorInvoiceDto CreateForMapping()
    {
        var invoice = Create();
        invoice.SellerParty.RegistrationName = invoice.SellerParty.Name;
        var line = invoice.InvoiceLines.Single();
        line.StartDate = line.StartDate?.Date;
        line.EndDate = line.EndDate?.Date;
        return invoice;
    }

    public static BlazorInvoiceDto CreateForQr()
    {
        var invoice = Create();
        // EPC069-12 example account for testing only.
        invoice.PaymentMeans.Iban = "DE71 1102 2033 0123 4567 89";
        invoice.PaymentMeans.Bic = "BHBLDEHHXXX";
        return invoice;
    }

    public static BlazorInvoiceDto Create()
    {
        return new()
        {
            GlobalTaxCategory = "S",
            GlobalTaxScheme = "VAT",
            GlobalTax = 19.0m,
            Id = "1",
            IssueDate = DateTime.UtcNow,
            // DueDate = DateTime.UtcNow.AddDays(14),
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
                RegistrationName = "IT-Dienstleistungen",
                TaxId = "DE123456789",
                PartyTaxSchemes = { new() { CompanyId = "000/000/0000 0", TaxScheme = new() { Id = new() { Content = "FC" } } } },
            },
            BuyerParty = new()
            {
                Name = "Buyer Name",
                StreetName = "Test Street",
                AdditionalStreetName = "c/o test",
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
                Iban = "DE12 1234 1234 1234 1234 12",
                Bic = "BICABCDE",
                Name = "Seller Account",
                PaymentMeansTypeCode = "30",
            },
            PaymentTermsNote = "Zahlbar innerhalb von 14 Tagen nach Erhalt der Rechnung.",
            // PaymentTermsNote = """
            //     Zahlbar innerhalb von 14 Tagen nach Erhalt der Rechnung.

            //     Mit freundlichen Grüßen
            //     Seller Name
            //     """,
            PayableAmount = 119.0m,
            InvoiceLines = [
                new()
                {
                    Id = "1",
                    StartDate = new(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day, 9, 0, 0),
                    EndDate = new(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day, 10, 0, 0),
                    Quantity = 1.0m,
                    QuantityCode = "HUR",
                    UnitPrice = 100.0m,
                    Name = "Test Job"
                }
            ]
        };
    }
}
