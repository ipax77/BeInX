using beinx.db.Services;
using beinx.shared;
using pax.XRechnung.NET.AnnotatedDtos;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using static beinx.db.InvoiceStore;

namespace beinx.db;

// The portable format is the original IndexedDB v1 dump. No SQL or browser
// storage settings (including encryption state) are accepted from the file.
internal sealed class BackupData
{
    internal static readonly string[] Tables = ["Invoices", "Buyers", "Sellers", "PaymentMeans", "Drafts", "AppConfig"];
    internal const int MaxBytes = 256 * 1024 * 1024;
    internal sealed record Row(object Key, JsonElement Value);
    internal Dictionary<string, List<Row>> Stores { get; } = [];
    internal DateTime? Date { get; private set; }

    internal static BackupData Parse(JsonElement root)
    {
        var backup = new BackupData();
        if (root.TryGetProperty("__meta", out var meta))
        {
            if (meta.GetProperty("dbVersion").GetInt32() is not (0 or 1)) throw new InvalidDataException();
            backup.Date = meta.GetProperty("date").GetDateTime();
            root = root.GetProperty("stores");
        }
        if (root.EnumerateObject().Count() != Tables.Length) throw new InvalidDataException();
        foreach (string table in Tables)
        {
            var rows = backup.Stores[table] = [];
            HashSet<object> keys = [];
            foreach (var item in root.GetProperty(table).EnumerateArray())
            {
                bool wrapped = item.TryGetProperty("key", out var key) && item.TryGetProperty("value", out _);
                var value = wrapped ? item.GetProperty("value") : item;
                if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
                object id;
                if (table == "AppConfig")
                {
                    id = wrapped ? key.GetString()! : "app";
                    if ((string)id == "app") _ = value.Deserialize<AppConfigDto>(Json);
                }
                else
                {
                    var inline = value.GetProperty("id");
                    id = table == "Drafts" ? inline.GetString()! : inline.GetInt32();
                    if (wrapped && (key.ValueKind != inline.ValueKind || key.ToString() != inline.ToString()))
                        throw new InvalidDataException();
                    Validate(table, value);
                }
                if (id is null or "" or <= 0 || !keys.Add(id)) throw new InvalidDataException();
                rows.Add(new(id, value));
            }
        }
        return backup;
    }

    private static void Validate(string table, JsonElement value)
    {
        bool valid = table switch
        {
            "Invoices" => value.Deserialize<InvoiceEntity>(Json)?.Info?.InvoiceDto is
                { Id: not null, IssueDate.Year: > 1, InvoiceLines: not null, BuyerParty: not null, SellerParty: not null },
            "PaymentMeans" => value.Deserialize<PaymentMeansEntity>(Json)?.Payment != null,
            "Buyers" => value.Deserialize<PartyEntity<BlazorBuyerAnnotationDto>>(Json)?.Party != null,
            "Sellers" => value.Deserialize<PartyEntity<SellerAnnotationDto>>(Json)?.Party != null,
            "Drafts" => value.GetProperty("data").ValueKind == JsonValueKind.Object &&
                value.GetProperty("entityType").GetString() switch
                {
                    "Invoices" => value.Deserialize<Draft<InvoiceDtoInfo>>(Json)?.Data?.InvoiceDto != null,
                    "PaymentMeans" => value.Deserialize<Draft<PaymentAnnotationDto>>(Json)?.Data != null,
                    "Sellers" => value.Deserialize<Draft<SellerAnnotationDto>>(Json)?.Data != null,
                    "Buyers" => value.Deserialize<Draft<BlazorBuyerAnnotationDto>>(Json)?.Data != null,
                    _ => false
                },
            _ => false
        };
        if (!valid) throw new InvalidDataException();
    }

    internal static async Task<BackupData> Snapshot(Session db)
    {
        var backup = new BackupData { Date = DateTime.UtcNow };
        foreach (var table in Tables)
            backup.Stores[table] = await db.Query($"SELECT Id,Payload FROM {table} ORDER BY Id",
                row => new Row(table is "AppConfig" or "Drafts" ? row.GetString(0) : Convert.ToInt32(row.GetValue(0)),
                    JsonSerializer.Deserialize<JsonElement>(row.GetString(1))));
        return backup;
    }

    internal async Task<bool> Replace(Session db)
    {
        await db.Execute("DELETE FROM InvoiceSearch");
        foreach (string table in Tables)
        {
            await db.Execute($"DELETE FROM {table}");
            foreach (var row in Stores[table])
            {
                var payload = row.Value.GetRawText();
                if (table == "Invoices")
                    await InvoiceRepository.Save(db, row.Value.Deserialize<InvoiceEntity>(Json)!, payload);
                else
                    await db.Execute($"INSERT INTO {table}(Id,Payload) VALUES(@p0,@p1)", row.Key, payload);
            }
            var expected = Stores[table].ToDictionary(row => row.Key, row => row.Value);
            var verified = await db.Query($"SELECT Id,Payload FROM {table}", row =>
            {
                object id = table is "AppConfig" or "Drafts" ? row.GetString(0) : Convert.ToInt32(row.GetValue(0));
                return expected.Remove(id, out var value) && row.GetString(1) == value.GetRawText();
            });
            if (expected.Count != 0 || verified.Contains(false)) throw new InvalidDataException();
        }
        if (await db.Number("SELECT COUNT(*) FROM InvoiceSearch") != Stores["Invoices"].Count)
            throw new InvalidDataException();
        await db.Put("StorageMetadata", "initialized", true);
        return true;
    }

    internal async Task<string> Encode()
    {
        using var buffer = new MemoryStream();
        await using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            await JsonSerializer.SerializeAsync(gzip, new { __meta = new { dbVersion = 1, date = Date }, stores = Stores }, Json);
        // The last four gzip bytes contain the original size. Never offer a
        // portable download that exceeds our own restore limits.
        int size = checked((int)buffer.Length);
        if (BinaryPrimitives.ReadUInt32LittleEndian(buffer.GetBuffer().AsSpan(size - 4, 4)) > MaxBytes ||
            (size + 2L) / 3 * 4 > MaxBytes) throw new InvalidDataException();
        return Convert.ToBase64String(buffer.GetBuffer(), 0, size);
    }

    internal static async Task<BackupData> Decode(Stream file)
    {
        using var reader = new StreamReader(file, Encoding.UTF8);
        var compressed = Convert.FromBase64String(await reader.ReadToEndAsync());
        if (compressed.Length < 18) throw new InvalidDataException();
        var expectedSize = BinaryPrimitives.ReadUInt32LittleEndian(compressed.AsSpan(^4));
        if (expectedSize > MaxBytes) throw new InvalidDataException();
        using var bytes = new MemoryStream(compressed);
        await using var gzip = new GZipStream(bytes, CompressionMode.Decompress);
        using var json = new MemoryStream();
        byte[] chunk = new byte[65536];
        int n;
        while ((n = await gzip.ReadAsync(chunk)) > 0)
        {
            if (json.Length + n > MaxBytes) throw new InvalidDataException();
            json.Write(chunk, 0, n);
        }
        if (json.Length != expectedSize) throw new InvalidDataException();
        return Parse(JsonSerializer.Deserialize<JsonElement>(json.GetBuffer().AsSpan(0, (int)json.Length)));
    }
}
