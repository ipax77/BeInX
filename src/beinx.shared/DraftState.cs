using System.Text.Json;
using System.Text.Json.Serialization;
using pax.XRechnung.NET.AnnotatedDtos;

namespace beinx.shared;

public sealed record PendingLine(int? Index, InvoiceLineAnnotationDto Line);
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

    public DraftState() { }
    public DraftState(int? entityId, T data) => (EntityId, Data) = (entityId, data);

    public string Snapshot() => JsonSerializer.Serialize(this, InvoiceJson.Options);
    public static DraftState<T> FromSnapshot(string json) =>
        JsonSerializer.Deserialize<DraftState<T>>(json, InvoiceJson.Options)!;

    // Opening an existing line does not, by itself, change an invoice.
    public string EditingSnapshot()
    {
        if (Data is InvoiceDtoInfo info && PendingLine is { Index: int index } line &&
            JsonSerializer.Serialize(line.Line, InvoiceJson.Options) ==
            JsonSerializer.Serialize(info.InvoiceDto.InvoiceLines[index], InvoiceJson.Options))
            return new DraftState<T>(EntityId, Data).Snapshot();
        return Snapshot();
    }

    public bool IsValid() => Data != null && (Data is not InvoiceDtoInfo info ||
        info.InvoiceDto is { InvoiceLines: not null, SellerParty: not null, BuyerParty: not null, PaymentMeans: not null } && (PendingLine == null ||
            PendingLine.Line != null && (PendingLine.Index == null ||
                PendingLine.Index >= 0 && PendingLine.Index < info.InvoiceDto.InvoiceLines.Count)))
        && (PendingLine == null || Data is InvoiceDtoInfo)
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
