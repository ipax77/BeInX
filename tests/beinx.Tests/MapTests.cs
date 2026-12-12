using beinx.shared;
using beinx.db.Services;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace beinx.Tests;

[TestClass]
public sealed class MapTests
{
    public static BlazorInvoiceDto GetInvoiceAnnDto()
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
            PayableAmount = 119.0m,
            InvoiceLines = [
                new()
                {
                    Id = "1",
                    StartDate = new(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day, 0, 0, 0),
                    EndDate = new(DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day, 0, 0, 0),
                    Quantity = 1.0m,
                    QuantityCode = "HUR",
                    UnitPrice = 100.0m,
                    Name = "Test Job"
                }
            ]
        };
    }

    [TestMethod]
    public void CanMapDto()
    {
        var invoice = GetInvoiceAnnDto();
        var mapper = new BlazorInvoiceMapper();
        var xmlInvoice = mapper.ToXml(invoice);
        Assert.AreEqual(invoice.BuyerParty.AdditionalStreetName, xmlInvoice.BuyerParty.Party.PostalAddress.AdditionalStreetName);
        var invoiceDto = mapper.FromXml(xmlInvoice);
        Assert.AreEqual(invoice.BuyerParty.AdditionalStreetName, invoiceDto.BuyerParty.AdditionalStreetName);
    }

    [TestMethod]
    public void LocalTaxNumbersStaySeparate()
    {
        var legacy = JsonSerializer.Deserialize<BlazorInvoiceDto>("""
            {"sellerParty":{"companyId":"123/456","taxId":"DE123456789"},
             "buyerParty":{"additionalStreetName":"Floor 2"}}
            """, InvoiceJson.Options)!;
        Assert.AreEqual("Floor 2", legacy.BuyerParty.AdditionalStreetName);
        Assert.AreEqual("123/456", legacy.SellerParty.LocalTaxNumber());
        Assert.IsNull(legacy.SellerParty.CompanyId);
        Assert.AreEqual("DE123456789", legacy.SellerParty.TaxId);

        var dto = GetInvoiceAnnDto();
        dto.SellerParty.CompanyId = "HRB 123";
        dto.BuyerParty.CompanyId = "BR 45";
        dto.SellerParty.ContactName = "Accounts";
        dto.SellerParty.Name = "Trading";
        dto.BuyerParty.EndpointId = new() { SchemeId = "0088", Content = "1234567890128" };
        dto.BuyerParty.Email = "other@example.com";
        var mapper = new BlazorInvoiceMapper();
        var ubl = mapper.FromXml(mapper.ToXml(dto));
        var cii = ZugferdMapper.MapFromZugferd(ZugferdMapper.MapToZugferd(dto));
        foreach (var result in new[] { ubl, cii })
        {
            Assert.AreEqual("HRB 123", result.SellerParty.CompanyId);
            Assert.AreEqual("BR 45", result.BuyerParty.CompanyId);
            Assert.AreEqual(dto.SellerParty.LocalTaxNumber(), result.SellerParty.LocalTaxNumber());
            Assert.AreEqual(dto.SellerParty.TaxId, result.SellerParty.TaxId);
            Assert.AreEqual("Seller Name", result.SellerParty.RegistrationName);
            Assert.AreEqual("Trading", result.SellerParty.Name);
            Assert.AreEqual("Accounts", result.SellerParty.ContactName);
            Assert.AreEqual("other@example.com", result.BuyerParty.Email);
            Assert.AreEqual("0088", result.BuyerParty.EndpointId!.SchemeId);
            Assert.AreEqual("1234567890128", result.BuyerParty.EndpointId.Content);
        }
    }

    [TestMethod]
    public void LegalNamesWorkWithoutTradingNames()
    {
        var dto = GetInvoiceAnnDto();
        dto.SellerParty.Name = "";
        dto.SellerParty.ContactName = "Accounts";
        dto.BuyerParty.Name = "";
        dto.BuyerParty.Email = "";
        dto.BuyerParty.EndpointId = new() { SchemeId = "EM", Content = "routing@example.com" };
        var text = ZugferdMapper.MapToZugferd(dto);
        var validation = ZugferdMapper.ValidateZugferdXml(text);
        Assert.IsTrue(validation.IsValid, string.Join(" ", validation.Validations.Select(v => v.Message)));
        var result = ZugferdMapper.MapFromZugferd(text);
        Assert.AreEqual("Seller Name", result.SellerParty.DisplayName());
        Assert.AreEqual("Buyer Name", result.BuyerParty.DisplayName());
        Assert.AreEqual("Accounts", result.SellerParty.ContactName);
        Assert.AreEqual("routing@example.com", result.BuyerParty.EndpointId!.Content);
        Assert.IsEmpty(result.BuyerParty.Email);
    }

    [TestMethod]
    public void CopyStartsWithNoDeclarationsOrPaymentReferences()
    {
        var mapper = new BlazorInvoiceMapper();
        var dto = mapper.FromXml(mapper.ToXml(GetInvoiceAnnDto()));
        dto.PaymentMeans.PaymentId = "Old payment";
        dto.SellerParty.LogoReferenceId = "old-logo";
        dto.AdditionalDocumentReferences.Add(new() { Id = "old-logo" });
        dto.AllowanceCharges.Add(new());
        dto.OrderReference = new();
        dto.AdditionalPaymentMeans.Add(new());
        var copy = new InvoiceDtoInfo { InvoiceDto = dto, SellerId = 1, BuyerId = 2, PaymentId = 3 }.NewCopy();
        var draft = copy.InvoiceDto;
        Assert.AreEqual(0, copy.PaymentId);
        Assert.IsTrue(string.IsNullOrEmpty(draft.PaymentMeans.Iban));
        Assert.IsNull(draft.PaymentMeans.PaymentId);
        Assert.IsEmpty(draft.AdditionalPaymentMeans);
        Assert.IsEmpty(draft.BuyerParty.BuyerReference);
        Assert.IsNull(draft.OrderReference);
        Assert.IsNull(draft.SellerParty.LogoReferenceId);
        Assert.IsEmpty(draft.AdditionalDocumentReferences);
        Assert.IsEmpty(draft.InvoiceLines);
        Assert.IsEmpty(draft.AllowanceCharges);
        Assert.IsFalse(draft.HasDeclaredAmounts());
        Assert.AreEqual(0m, draft.PayableAmount);
        Assert.AreEqual("old-logo", dto.SellerParty.LogoReferenceId);
        Assert.AreEqual(119m, dto.PayableAmount);
    }

    [TestMethod]
    public void NewInvoiceUsesDecimalVatAndEndpointFallback()
    {
        var dto = GetInvoiceAnnDto();
        dto.InvoiceLines[0].UnitPrice = 0.50m;
        dto.GlobalTax = 1;
        dto.UpdateAmount();
        Assert.AreEqual(0.51m, dto.PayableAmount);
        Assert.IsFalse(dto.HasDeclaredAmounts());
        var xml = new BlazorInvoiceMapper().ToXml(dto);
        Assert.AreEqual("EM", xml.BuyerParty.Party.EndpointId.SchemeId);
        Assert.AreEqual(dto.BuyerParty.Email, xml.BuyerParty.Party.EndpointId.Content);
        dto.BuyerParty.Email = "";
        Assert.IsFalse(dto.BuyerParty.HasEndpoint());
    }

    [TestMethod]
    public void AllFormResourcesAreTranslated()
    {
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src"));
        var keys = Directory.GetFiles(Path.Combine(src, "beinx.web/Forms"), "*.razor")
            .Append(Path.Combine(src, "beinx.web/ValidationResultComponent.razor"))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), """Loc\["([^"]+)"\]"""))
            .Select(m => m.Groups[1].Value).Distinct().ToList();
        CollectionAssert.Contains(keys, "BT-130");
        foreach (var suffix in new[] { "", ".en", ".de", ".es", ".fr" })
        {
            var entries = XDocument.Load(Path.Combine(src, $"beinx.loc/InvoiceLoc{suffix}.resx"))
                .Descendants("data").ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")?.Value);
            foreach (var key in keys)
                Assert.IsFalse(string.IsNullOrWhiteSpace(entries.GetValueOrDefault(key)), $"{key} in {suffix}");
        }
    }
}
