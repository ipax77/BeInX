using System.Text.Json;
using pax.XRechnung.NET.AnnotatedDtos;
using pax.XRechnung.NET.BaseDtos;

namespace beinx.shared;

public class BlazorInvoiceDto : InvoiceAnnotationDto
{
    public BlazorInvoiceDto() => BuyerParty = new();

    public new BlazorBuyerAnnotationDto BuyerParty
    {
        get => (BlazorBuyerAnnotationDto)base.BuyerParty;
        set => base.BuyerParty = value;
    }
}

public class BlazorInvoiceMapper : InvoiceMapperBase<BlazorInvoiceDto, DocumentReferenceAnnotationDto,
    SellerAnnotationDto, BlazorBuyerAnnotationDto, PaymentAnnotationDto, InvoiceLineAnnotationDto>
{
    public BlazorInvoiceMapper()
    : base(
        new DocumentReferenceAnnotationMapper(),
        new InvoiceSellerPartyAnnotationMapper(),
        new BlazorInvoiceBuyerPartyAnnotationMapper(),
        new PaymentMeansAnnotationMapper(),
        new InvoiceLineAnnotationMapper()
    )
    {
    }
}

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

    public static void EmbedSellerLogo(this BlazorInvoiceDto invoice, DocumentReferenceAnnotationDto? doc)
    {
        var existingDoc = invoice.AdditionalDocumentReferences.FirstOrDefault(d => d.Id == doc?.Id);
        if (existingDoc != null)
        {
            invoice.AdditionalDocumentReferences.Remove(existingDoc);
        }
        if (doc != null)
        {
            invoice.AdditionalDocumentReferences.Add(doc);
            invoice.SellerParty.LogoReferenceId = doc.Id;
        }
        else
        {
            invoice.SellerParty.LogoReferenceId = null;
        }
    }

    public static bool HasDeclaredAmounts(this BlazorInvoiceDto invoice) =>
        invoice.LegalMonetaryTotal != null || invoice.TaxTotals.Count != 0;

    public static void UpdateAmount(this BlazorInvoiceDto invoice)
    {
        // ToXml checks declarations and calculates undeclared totals in decimal, per VAT category.
        var total = new BlazorInvoiceMapper().ToXml(invoice).LegalMonetaryTotal;
        if (!invoice.HasDeclaredAmounts())
            invoice.PayableAmount = total.PayableAmount.Value;
    }

    public static bool CanReplaceWith(this BlazorInvoiceDto invoice, BlazorInvoiceDto edited)
    {
        // Also protect against stale drafts and edits that leave the sum of lines unchanged.
        static JsonElement FinancialFields(BlazorInvoiceDto dto) => JsonSerializer.SerializeToElement(new
        {
            dto.InvoiceTypeCode, dto.DocumentCurrencyCode, dto.TaxCurrencyCode,
            dto.GlobalTax, dto.GlobalTaxScheme, dto.GlobalTaxCategory, dto.InvoiceLines,
            dto.AllowanceCharges, dto.LegalMonetaryTotal, dto.TaxTotals
        });
        return !invoice.HasDeclaredAmounts() || JsonElement.DeepEquals(FinancialFields(invoice), FinancialFields(edited));
    }

    public static InvoiceDtoInfo NewCopy(this InvoiceDtoInfo source)
    {
        var original = source.InvoiceDto;
        var seller = JsonSerializer.Deserialize<SellerAnnotationDto>(JsonSerializer.Serialize(original.SellerParty))!;
        var buyer = JsonSerializer.Deserialize<BlazorBuyerAnnotationDto>(JsonSerializer.Serialize(original.BuyerParty))!;
        seller.LogoReferenceId = null;
        buyer.LogoReferenceId = null;
        buyer.BuyerReference = "";
        return new()
        {
            SellerId = source.SellerId,
            BuyerId = source.BuyerId,
            InvoiceDto = new()
            {
                Id = original.Id + "_copy",
                IssueDate = DateTime.Today,
                DueDate = DateTime.Today.AddDays(14),
                InvoiceTypeCode = "380",
                DocumentCurrencyCode = original.DocumentCurrencyCode,
                SellerParty = seller,
                BuyerParty = buyer,
                GlobalTax = original.GlobalTax,
                GlobalTaxScheme = original.GlobalTaxScheme,
                GlobalTaxCategory = original.GlobalTaxCategory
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