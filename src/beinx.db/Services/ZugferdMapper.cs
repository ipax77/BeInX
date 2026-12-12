using beinx.shared;
using pax.XRechnung.NET;
using pax.XRechnung.NET.AnnotatedDtos;
using s2industries.ZUGFeRD;
using pax.XRechnung.NET.BaseDtos;
using pax.XRechnung.NET.XmlModels;
using System.Text;
using System.Xml.Linq;

namespace beinx.db.Services;

public static class ZugferdMapper
{
    public static InvoiceValidationResult ValidateZugferdXml(string xmlText) => ZugferdXmlValidator.Validate(xmlText);

    public static string MapToZugferd(BlazorInvoiceDto invoice)
    {
        var amounts = InvoiceConversion.Require(invoice);
        if (!invoice.SellerParty.HasEndpoint() || !invoice.BuyerParty.HasEndpoint())
            throw new NotSupportedException("InvalidEndpoint");

        InvoiceDescriptor desc = InvoiceDescriptor.CreateInvoice(
            invoice.Id,
            invoice.IssueDate,
            GetEnum<CurrencyCodes>(invoice.DocumentCurrencyCode)
        );
        desc.BusinessProcess = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
        desc.Type = GetEnumFromAttributeValue<InvoiceType>(invoice.InvoiceTypeCode);

        desc.Name = "Invoice";
        desc.ReferenceOrderNo = invoice.BuyerParty.BuyerReference;
        if (!string.IsNullOrEmpty(invoice.Note)) desc.AddNote(invoice.Note);
        foreach (var note in invoice.AdditionalNotes) desc.AddNote(note);

        desc.SetBuyer(invoice.BuyerParty.RegistrationName,
            invoice.BuyerParty.PostCode,
            invoice.BuyerParty.City,
            invoice.BuyerParty.StreetName,
            GetEnum<CountryCodes>(invoice.BuyerParty.CountryCode),
            id: string.Empty
        );
        desc.Buyer.AddressLine3 = invoice.BuyerParty.AdditionalStreetName;
        desc.Buyer.SpecifiedLegalOrganization = Organization(invoice.BuyerParty);
        if (invoice.BuyerParty.LocalTaxNumber() is { } buyerNumber)
            desc.AddBuyerTaxRegistration(buyerNumber, TaxRegistrationSchemeID.FC);
        if (!string.IsNullOrWhiteSpace(invoice.BuyerParty.TaxId))
            desc.AddBuyerTaxRegistration(invoice.BuyerParty.TaxId, TaxRegistrationSchemeID.VA);
        desc.SetBuyerElectronicAddress(invoice.BuyerParty.EndpointId?.Content ?? invoice.BuyerParty.Email,
            EndpointScheme(invoice.BuyerParty));
        desc.SetBuyerContact(
            name: invoice.BuyerParty.ContactName ?? invoice.BuyerParty.Name,
            emailAddress: invoice.BuyerParty.Email,
            phoneno: invoice.BuyerParty.Telefone
        );

        desc.SetSeller(invoice.SellerParty.RegistrationName,
            invoice.SellerParty.PostCode,
            invoice.SellerParty.City,
            invoice.SellerParty.StreetName,
            GetEnum<CountryCodes>(invoice.SellerParty.CountryCode),
            id: string.Empty
        );
        desc.Seller.AddressLine3 = invoice.SellerParty.AdditionalStreetName;
        desc.Seller.SpecifiedLegalOrganization = Organization(invoice.SellerParty);
        if (invoice.SellerParty.LocalTaxNumber() is { } sellerNumber)
            desc.AddSellerTaxRegistration(sellerNumber, TaxRegistrationSchemeID.FC);
        if (!string.IsNullOrWhiteSpace(invoice.SellerParty.TaxId))
            desc.AddSellerTaxRegistration(invoice.SellerParty.TaxId, TaxRegistrationSchemeID.VA);
        desc.SetSellerContact(
            name: invoice.SellerParty.ContactName ?? invoice.SellerParty.Name,
            emailAddress: invoice.SellerParty.Email,
            phoneno: invoice.SellerParty.Telefone
        );
        desc.SetSellerElectronicAddress(invoice.SellerParty.EndpointId?.Content ?? invoice.SellerParty.Email,
            EndpointScheme(invoice.SellerParty));

        desc.AddApplicableTradeTax(
            basisAmount: amounts.Net,
            percent: (decimal)invoice.GlobalTax,
            taxAmount: amounts.Vat,
            typeCode: GetEnum<TaxTypes>(invoice.GlobalTaxScheme),
            categoryCode: GetEnum<TaxCategoryCodes>(amounts.Category),
            exemptionReason: amounts.Exemption
        );

        desc.AddTradePaymentTerms(
            description: invoice.PaymentTermsNote,
            dueDate: invoice.DueDate
        );
        desc.AddCreditorFinancialAccount(
            iban: invoice.PaymentMeans.Iban,
            bic: invoice.PaymentMeans.Bic,
            name: invoice.PaymentMeans.Name
        );

        desc.SetPaymentMeans(
            paymentCode: GetEnumFromAttributeValue<PaymentMeansTypeCodes>(invoice.PaymentMeans.PaymentMeansTypeCode)
        );

        foreach (var line in invoice.InvoiceLines)
        {
            AddLine(line, invoice, desc, amounts.Category);
        }

        desc.SetTotals(
            lineTotalAmount: amounts.Net,
            taxBasisAmount: amounts.Net,
            taxTotalAmount: amounts.Vat,
            grandTotalAmount: amounts.Gross,
            duePayableAmount: amounts.Gross
        );

        using var memoryStream = new MemoryStream();
        desc.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Comfort, ZUGFeRDFormats.CII);
        var xmlText = Encoding.UTF8.GetString(
            memoryStream.GetBuffer().AsSpan(0, checked((int)memoryStream.Length)));
        // Version23 suppresses empty containers, but the official profile requires this one.
        // An empty delivery container preserves the absence of optional delivery data.
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var xml = XDocument.Parse(xmlText);
        var settlement = xml.Root!.Elements().Single(e => e.Name.LocalName == "SupplyChainTradeTransaction")
            .Element(ram + "ApplicableHeaderTradeSettlement")!;
        if (settlement.Parent!.Element(ram + "ApplicableHeaderTradeDelivery") is null)
        {
            settlement.AddBeforeSelf(new XElement(ram + "ApplicableHeaderTradeDelivery"));
        }
        CheckAmounts(xml, invoice, amounts);
        return $"{xml.Declaration}{Environment.NewLine}{xml}";
    }

    private static void CheckAmounts(XDocument xml, BlazorInvoiceDto invoice, InvoiceConversion amounts)
    {
        var header = xml.Descendants().Single(e => e.Name.LocalName == "SpecifiedTradeSettlementHeaderMonetarySummation");
        decimal? Read(string name) => (decimal?)header.Element(header.Name.Namespace + name);
        var lines = xml.Descendants().Where(e => e.Name.LocalName == "SpecifiedTradeSettlementLineMonetarySummation")
            .Select(e => (decimal?)e.Element(e.Name.Namespace + "LineTotalAmount"));
        if (Read("DuePayableAmount") != amounts.Gross || Read("GrandTotalAmount") != amounts.Gross ||
            Read("TaxBasisTotalAmount") != amounts.Net || Read("LineTotalAmount") != amounts.Net ||
            Read("TaxTotalAmount") != amounts.Vat || !lines.SequenceEqual(invoice.InvoiceLines.Select(l => (decimal?)l.NetAmount)))
            throw new NotSupportedException("ConversionUnavailable");
    }

    private static LegalOrganization Organization(IPartyBaseDto party)
    {
        var scheme = ((PartyDetails)party).CompanyIdScheme;
        return new(string.IsNullOrEmpty(scheme) ? null : GetEnumFromAttributeValue<GlobalIDSchemeIdentifiers>(scheme),
            party.CompanyId, party.Name);
    }

    private static string? Scheme(GlobalIDSchemeIdentifiers? scheme) =>
        scheme == null ? null : GetEnumAttributeValue(scheme.Value);

    private static ElectronicAddressSchemeIdentifiers EndpointScheme(PartyDetails party) =>
        party.EndpointId == null ? ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp
            : GetEnumFromAttributeValue<ElectronicAddressSchemeIdentifiers>(party.EndpointId.SchemeId!);

    private static XmlEndpointId? Endpoint(ElectronicAddress? address) => address == null ? null :
        new() { Content = address.Address, SchemeId = GetEnumAttributeValue(address.ElectronicAddressSchemeID) };

    private static void AddLine(InvoiceLineAnnotationDto line, BlazorInvoiceDto invoice, InvoiceDescriptor desc, string category)
    {
        var tradeLine = desc.AddTradeLineItem(
            name: line.Name,
            unitCode: GetEnum<QuantityCodes>(line.QuantityCode),
            grossUnitPrice: line.ExactUnitPrice,
            netUnitPrice: line.ExactUnitPrice,
            description: line.Description,
            billedQuantity: line.ExactQuantity,
            billingPeriodStart: line.StartDate,
            billingPeriodEnd: line.EndDate,
            taxType: GetEnum<TaxTypes>(invoice.GlobalTaxScheme),
            categoryCode: GetEnum<TaxCategoryCodes>(category),
            taxPercent: (decimal)invoice.GlobalTax
        );
        tradeLine.LineTotalAmount = line.NetAmount;
    }

    private static T GetEnum<T>(string value) where T : struct, Enum
    {
        if (Enum.TryParse<T>(value, out var result))
        {
            return result;
        }
        throw new ArgumentException($"Invalid value '{value}' for enum type '{typeof(T).Name}'");
    }

    public static T GetEnumFromAttributeValue<T>(string code) where T : Enum
    {
        if (EnumStringValueCache<T>.ValuesByCode.TryGetValue(code, out var value))
        {
            return value;
        }

        throw new ArgumentException($"Invalid code '{code}' for enum type '{typeof(T).Name}'");
    }

    public static BlazorInvoiceDto MapFromZugferd(string xmlText)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xmlText));
        var desc = InvoiceDescriptor.Load(stream);

        var paymentTerm = desc.GetTradePaymentTerms().FirstOrDefault();
        var firstTradeLine = desc.TradeLineItems.FirstOrDefault();
        var creditorAccount = desc.GetCreditorFinancialAccounts().FirstOrDefault();
        var buyerTaxRegistrations = GetTaxRegistrationNumbers(desc.BuyerTaxRegistration);
        var sellerTaxRegistrations = GetTaxRegistrationNumbers(desc.SellerTaxRegistration);

        var dto = new BlazorInvoiceDto
        {
            Id = desc.InvoiceNo,
            IssueDate = desc.InvoiceDate ?? DateTime.Now,
            DocumentCurrencyCode = desc.Currency.ToString(),
            InvoiceTypeCode = GetEnumAttributeValue(desc.Type),
            Note = desc.Notes.FirstOrDefault()?.Content,
            PayableAmount = (double)(desc.DuePayableAmount ?? 0),
            BuyerParty = new BlazorBuyerAnnotationDto
            {
                RegistrationName = desc.Buyer?.Name ?? string.Empty,
                Name = desc.Buyer?.SpecifiedLegalOrganization?.TradingBusinessName ?? string.Empty,
                ContactName = desc.BuyerContact?.Name,
                EndpointId = Endpoint(desc.BuyerElectronicAddress),
                StreetName = desc.Buyer?.Street,
                AdditionalStreetName = desc.Buyer?.AddressLine3,
                PostCode = desc.Buyer?.Postcode ?? string.Empty,
                City = desc.Buyer?.City ?? string.Empty,
                CountryCode = desc.Buyer?.Country.ToString() ?? string.Empty,
                Email = desc.BuyerContact?.EmailAddress ?? string.Empty,
                Telefone = desc.BuyerContact?.PhoneNo ?? string.Empty,
                TaxId = buyerTaxRegistrations.TaxId,
                CompanyId = InvoiceMapperUtils.GetNullableString(desc.Buyer?.SpecifiedLegalOrganization?.ID?.ID),
                CompanyIdScheme = Scheme(desc.Buyer?.SpecifiedLegalOrganization?.ID?.SchemeID),
                BuyerReference = desc.ReferenceOrderNo ?? string.Empty
            },
            SellerParty = new SellerAnnotationDto
            {
                RegistrationName = desc.Seller?.Name ?? string.Empty,
                Name = desc.Seller?.SpecifiedLegalOrganization?.TradingBusinessName ?? string.Empty,
                ContactName = desc.SellerContact?.Name,
                EndpointId = Endpoint(desc.SellerElectronicAddress),
                StreetName = desc.Seller?.Street ?? string.Empty,
                AdditionalStreetName = desc.Seller?.AddressLine3,
                PostCode = desc.Seller?.Postcode ?? string.Empty,
                City = desc.Seller?.City ?? string.Empty,
                CountryCode = desc.Seller?.Country.ToString() ?? string.Empty,
                Email = desc.SellerContact?.EmailAddress ?? string.Empty,
                Telefone = desc.SellerContact?.PhoneNo ?? string.Empty,
                TaxId = sellerTaxRegistrations.TaxId,
                CompanyId = InvoiceMapperUtils.GetNullableString(desc.Seller?.SpecifiedLegalOrganization?.ID?.ID),
                CompanyIdScheme = Scheme(desc.Seller?.SpecifiedLegalOrganization?.ID?.SchemeID)
            },
            GlobalTax = (double)(firstTradeLine?.TaxPercent ?? 0),
            GlobalTaxScheme = firstTradeLine?.TaxType.ToString() ?? string.Empty,
            GlobalTaxCategory = firstTradeLine?.TaxCategoryCode.ToString() ?? string.Empty,
            PaymentMeans = new PaymentAnnotationDto
            {
                Iban = creditorAccount?.IBAN ?? string.Empty,
                Bic = creditorAccount?.BIC ?? string.Empty,
                Name = creditorAccount?.Name ?? string.Empty,
                PaymentMeansTypeCode = desc.PaymentMeans?.TypeCode == null ? "30" : GetEnumAttributeValue(desc.PaymentMeans.TypeCode.Value)
            },
            PaymentTermsNote = paymentTerm?.Description ?? string.Empty,
            DueDate = paymentTerm?.DueDate,
            InvoiceLines = desc.TradeLineItems.Select((line, index) => new InvoiceLineAnnotationDto
            {
                Id = (index + 1).ToString(),
                Name = line.Name,
                Description = line.Description,
                ExactQuantity = line.BilledQuantity,
                QuantityCode = line.UnitCode.ToString() ?? string.Empty,
                ExactUnitPrice = line.NetUnitPrice,
                StartDate = line.BillingPeriodStart,
                EndDate = line.BillingPeriodEnd
            }).ToList()
        };
        dto.SellerParty.SetLocalTaxNumber(sellerTaxRegistrations.LocalTaxNumber);
        dto.BuyerParty.SetLocalTaxNumber(buyerTaxRegistrations.LocalTaxNumber);
        dto.AdditionalNotes.AddRange(desc.Notes.Skip(1).Select(n => n.Content));
        var source = XDocument.Parse(xmlText);
        if (desc.Taxes.Count != 1 || desc.TradeLineItems.Any(l =>
                l.TaxCategoryCode != firstTradeLine?.TaxCategoryCode || l.TaxPercent != firstTradeLine?.TaxPercent) ||
            source.Descendants().Any(e => e.Name.LocalName == "SpecifiedTradeAllowanceCharge"))
            throw new NotSupportedException("ConversionUnavailable");
        CheckAmounts(source, dto, InvoiceConversion.Require(dto));
        return dto;
    }

    private static (string TaxId, string? LocalTaxNumber) GetTaxRegistrationNumbers(
        IEnumerable<TaxRegistration>? registrations) =>
        (registrations?.FirstOrDefault(t => t.SchemeID == TaxRegistrationSchemeID.VA)?.No ?? "",
         registrations?.FirstOrDefault(t => t.SchemeID == TaxRegistrationSchemeID.FC)?.No);

    private static string GetEnumAttributeValue<T>(T enumValue) where T : Enum
    {
        if (enumValue == null)
        {
            return string.Empty;
        }

        var name = enumValue.ToString();
        if (EnumStringValueCache<T>.CodesByName.TryGetValue(name, out var code))
        {
            return code;
        }

        return name;
    }

    private static class EnumStringValueCache<T> where T : Enum
    {
        internal static readonly IReadOnlyDictionary<string, T> ValuesByCode;
        internal static readonly IReadOnlyDictionary<string, string> CodesByName;

        static EnumStringValueCache()
        {
            var valuesByCode = new Dictionary<string, T>(StringComparer.Ordinal);
            var codesByName = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var field in typeof(T).GetFields())
            {
                var attribute = Attribute.GetCustomAttribute(
                    field,
                    typeof(EnumStringValueAttribute)) as EnumStringValueAttribute;

                if (attribute == null)
                {
                    continue;
                }

                valuesByCode.TryAdd(attribute.Value, (T)field.GetValue(null)!);
                codesByName.TryAdd(field.Name, attribute.Value);
            }

            ValuesByCode = valuesByCode;
            CodesByName = codesByName;
        }
    }
}
