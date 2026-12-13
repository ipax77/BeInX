using System.Text.Json;
using System.Text.Json.Serialization;
using pax.XRechnung.NET.AnnotatedDtos;

namespace beinx.shared;

public sealed record PendingLine(int? Index, InvoiceLineAnnotationDto Line)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvalidQuantity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvalidUnitPrice { get; set; }
}
// Missing change preserves the stored logo. A change with a null logo removes it.
public sealed record LogoChange(DocumentReferenceAnnotationDto? Logo);

public class DraftState<T>
{
    public int? EntityId { get; set; }
    public T Data { get; set; } = default!;
    [JsonIgnore] public bool IsNew => EntityId is not > 0;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PendingLine? PendingLine { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LogoChange? LogoChange { get; set; }
    // InputNumber retains the last valid decimal when the user clears a field.
    // Null means the typed value is valid, an empty string is an unfinished edit.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InvalidTax { get; set; }

    public DraftState() { }
    public DraftState(int? entityId, T data) => (EntityId, Data) = (entityId, data);

    public string Snapshot() => JsonSerializer.Serialize(this, InvoiceJson.Options);
    public static DraftState<T> FromSnapshot(string json) =>
        JsonSerializer.Deserialize<DraftState<T>>(json, InvoiceJson.Options)!;

    // Preserve the serialized precision for storage, but compare numbers by value.
    internal static bool Equivalent(string? left, string? right) =>
        left == right || left != null && right != null &&
        JsonElement.DeepEquals(JsonElement.Parse(left), JsonElement.Parse(right));

    // Opening an existing line does not, by itself, change an invoice.
    public string EditingSnapshot()
    {
        if (Data is InvoiceDtoInfo info &&
            PendingLine is { Index: int index, InvalidQuantity: null, InvalidUnitPrice: null } line &&
            Equivalent(JsonSerializer.Serialize(line.Line, InvoiceJson.Options),
                JsonSerializer.Serialize(info.InvoiceDto.InvoiceLines[index], InvoiceJson.Options)))
            return new DraftState<T>(EntityId, Data) { InvalidTax = InvalidTax }.Snapshot();
        return Snapshot();
    }

    public bool IsValid() => Data != null && (Data is not InvoiceDtoInfo info ||
        info.InvoiceDto is { InvoiceLines: not null, SellerParty: not null, BuyerParty: not null, PaymentMeans: not null } && (PendingLine == null ||
            PendingLine.Line != null && (PendingLine.Index == null ||
                PendingLine.Index >= 0 && PendingLine.Index < info.InvoiceDto.InvoiceLines.Count)))
        && (PendingLine == null && InvalidTax == null || Data is InvoiceDtoInfo)
        && (LogoChange == null || Data is BlazorSellerAnnotationDto);
}

public interface IDraftRepository<T>
{
    string Table { get; }
    Task<Draft<T>?> LoadDraftAsync(int? entityId);
    Task SaveDraftAsync(DraftState<T> draft);
    Task ClearDraftAsync(int? entityId);
    Task<int> SaveEditorAsync(DraftState<T> draft);
}
