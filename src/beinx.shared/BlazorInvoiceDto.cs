using System.Text.Json;
using System.Text.Json.Serialization;
using pax.XRechnung.NET;
using pax.XRechnung.NET.AnnotatedDtos;
using pax.XRechnung.NET.BaseDtos;

namespace beinx.shared;

public class BlazorInvoiceDto : InvoiceAnnotationDto
{
    public BlazorInvoiceDto()
    {
        SellerParty = new();
        BuyerParty = new();
        PaymentMeans = new();
    }

    public new BlazorPaymentAnnotationDto PaymentMeans
    {
        get => (BlazorPaymentAnnotationDto)base.PaymentMeans;
        set => base.PaymentMeans = value;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InvoiceSource? Source { get; set; }
    internal (InvoiceSource Source, InvoiceForm<BlazorInvoiceDto> Form)? OriginalForm { get; set; }

    public new BlazorSellerAnnotationDto SellerParty
    {
        get => (BlazorSellerAnnotationDto)base.SellerParty;
        set => base.SellerParty = value;
    }

    public new BlazorBuyerAnnotationDto BuyerParty
    {
        get => (BlazorBuyerAnnotationDto)base.BuyerParty;
        set => base.BuyerParty = value;
    }
}

public class BlazorInvoiceMapper : InvoiceMapperBase<BlazorInvoiceDto, DocumentReferenceAnnotationDto,
    BlazorSellerAnnotationDto, BlazorBuyerAnnotationDto, BlazorPaymentAnnotationDto, InvoiceLineAnnotationDto>
{
    public BlazorInvoiceMapper()
    : base(
        new DocumentReferenceAnnotationMapper(),
        new BlazorInvoiceSellerPartyAnnotationMapper(),
        new BlazorInvoiceBuyerPartyAnnotationMapper(),
        new BlazorPaymentMeansMapper(),
        new InvoiceLineAnnotationMapper()
    )
    {
    }
}

public class BlazorPaymentAnnotationDto : PaymentAnnotationDto
{
    // Local display information only. The inherited Name identifies the account holder.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankName
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

public class BlazorPaymentMeansMapper : PaymentMeansMapperBase<BlazorPaymentAnnotationDto> { }

public class BlazorSellerAnnotationDto : SellerAnnotationDto
{
    // Local PDF branding, independent of the legal and trading names.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PdfSubtitle
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim().ReplaceLineEndings(" ");
    }
}

public class BlazorInvoiceSellerPartyAnnotationMapper : InvoiceSellerPartyMapperBase<BlazorSellerAnnotationDto> { }

public class BlazorBuyerAnnotationDto : BuyerAnnotationDto { }

public class BlazorInvoiceBuyerPartyAnnotationMapper : InvoiceBuyerPartyMapperBase<BlazorBuyerAnnotationDto> { }

public static class BlazorInvoiceDtoExtensions
{
    public static void EmbedPdf(this BlazorInvoiceDto invoice, DocumentReferenceAnnotationDto? doc)
    {
        var existingDoc = invoice.AdditionalDocumentReferences.FirstOrDefault(d => d.FileName == "Invoice.pdf" && d.ExternalReference == null);
        if (existingDoc != null)
        {
            invoice.AdditionalDocumentReferences.Remove(existingDoc);
        }
        if (doc != null)
        {
            invoice.AdditionalDocumentReferences.Add(doc);
        }
    }

    public static void EmbedSellerLogo(this BlazorInvoiceDto invoice, DocumentReferenceAnnotationDto? logo) =>
        invoice.ReplaceSeller(invoice.SellerParty, logo);

    public static void ReplaceSeller(this BlazorInvoiceDto invoice, BlazorSellerAnnotationDto seller,
        DocumentReferenceAnnotationDto? logo)
    {
        // Only the outgoing seller's explicit link identifies an attachment we own.
        var previousId = invoice.SellerParty.LogoReferenceId;
        var documents = invoice.AdditionalDocumentReferences;
        if (!string.IsNullOrWhiteSpace(previousId) &&
            documents.FirstOrDefault(d => d.Id == previousId) is { } previous)
            documents.Remove(previous);

        invoice.SellerParty = seller;
        if (logo != null)
        {
            if (string.IsNullOrWhiteSpace(logo.Id) || documents.Any(d => d.Id == logo.Id))
                logo.Id = Guid.NewGuid().ToString();
            documents.Add(logo);
        }
        seller.LogoReferenceId = logo?.Id;
    }

    public static bool HasDeclaredAmounts(this BlazorInvoiceDto invoice) =>
        invoice.Source != null || invoice.LegalMonetaryTotal != null || invoice.TaxTotals.Count != 0 ||
        invoice.InvoiceLines.Any(l => l.LineExtensionAmount != null);

    public static void UpdateAmount(this BlazorInvoiceDto invoice)
    {
        var snapshot = invoice.Snapshot();
        if (!invoice.HasDeclaredAmounts()) invoice.PayableAmount = snapshot.Totals.PayableAmount.Value;
        else if (snapshot.Totals.PayableAmount.Value != invoice.PayableAmount)
            throw new InvalidOperationException("BalanceMismatch");
    }

    public static bool CanReplaceWith(this BlazorInvoiceDto invoice, BlazorInvoiceDto edited) =>
        invoice.Source == edited.Source && (!invoice.HasDeclaredAmounts() || invoice.SameFinancialFields(edited));

    internal static bool SameFinancialFields(this BlazorInvoiceDto invoice, BlazorInvoiceDto edited)
    {
        // Also protect against stale drafts and edits that leave the sum of lines unchanged.
        static JsonElement FinancialFields(BlazorInvoiceDto dto) => JsonSerializer.SerializeToElement(new
        {
            dto.InvoiceTypeCode, dto.DocumentCurrencyCode, dto.TaxCurrencyCode,
            dto.GlobalTax, dto.GlobalTaxScheme, dto.GlobalTaxCategory, dto.InvoiceLines,
            dto.AllowanceCharges, dto.LegalMonetaryTotal, dto.TaxTotals, dto.AdvancePayments, dto.ExemptionReason
        });
        return JsonElement.DeepEquals(FinancialFields(invoice), FinancialFields(edited));
    }

    public static InvoiceDtoInfo NewCopy(this InvoiceDtoInfo source)
    {
        var original = source.InvoiceDto;
        var seller = JsonSerializer.Deserialize<BlazorSellerAnnotationDto>(JsonSerializer.Serialize(original.SellerParty))!;
        var buyer = JsonSerializer.Deserialize<BlazorBuyerAnnotationDto>(JsonSerializer.Serialize(original.BuyerParty))!;
        seller.LogoReferenceId = null;
        buyer.LogoReferenceId = null;
        buyer.BuyerReference = "";
        // Keep the selected transfer account, but never reuse remittance text or mandates.
        var payment = original.PaymentMeans;
        var keepAccount = source.PaymentId > 0 && original.AdditionalPaymentMeans.Count == 0 &&
            payment.PaymentMeansTypeCode is "30" or "58" && !string.IsNullOrWhiteSpace(payment.Iban);
        return new()
        {
            SellerId = source.SellerId,
            BuyerId = source.BuyerId,
            PaymentId = keepAccount ? source.PaymentId : 0,
            InvoiceDto = new()
            {
                Id = original.Id + "_copy",
                IssueDate = DateTime.Today,
                DueDate = DateTime.Today.AddDays(14),
                InvoiceTypeCode = "380",
                DocumentCurrencyCode = original.DocumentCurrencyCode,
                SellerParty = seller,
                BuyerParty = buyer,
                PaymentMeans = keepAccount ? new()
                {
                    PaymentMeansTypeCode = payment.PaymentMeansTypeCode,
                    Iban = payment.Iban,
                    IsProprietary = payment.IsProprietary,
                    Bic = payment.Bic,
                    Name = payment.Name,
                    BankName = payment.BankName
                } : new(),
                GlobalTax = original.GlobalTax,
                GlobalTaxScheme = original.GlobalTaxScheme,
                GlobalTaxCategory = original.GlobalTaxCategory,
                ExemptionReason = original.ExemptionReason ?? original.TaxTotals.SelectMany(t => t.TaxSubTotal)
                    .FirstOrDefault(t => t.TaxCategory.Id.Content == "E")?.TaxCategory.ExemptionReason
            }
        };
    }

    public static void SetLineIds(this BlazorInvoiceDto invoice)
    {
        for (int i = 0; i < invoice.InvoiceLines.Count; i++)
        {
            invoice.InvoiceLines[i].Id = (i + 1).ToString();
        }
    }
}
