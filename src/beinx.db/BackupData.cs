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
            backup.Stores[table] = ParseRows(table, root.GetProperty(table));
        return backup;
    }

    internal static List<Row> ParseRows(string table, JsonElement array)
    {
        if (!Tables.Contains(table)) throw new InvalidDataException();
        List<Row> rows = [];
        HashSet<object> keys = [];
        foreach (var item in array.EnumerateArray())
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
        return rows;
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
                    "PaymentMeans" => value.Deserialize<Draft<BlazorPaymentAnnotationDto>>(Json)?.Data != null,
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
        await BeginReplacement(db);
        foreach (string table in Tables)
            foreach (var batch in Stores[table].Chunk(128))
                await InsertBatch(db, table, batch);
        return await CompleteReplacement(db, Stores.ToDictionary(pair => pair.Key, pair => pair.Value.Count));
    }

    internal static async Task BeginReplacement(Session db)
    {
        await db.Execute("DELETE FROM InvoiceSearch");
        foreach (string table in Tables) await db.Execute($"DELETE FROM {table}");
    }

    internal static async Task InsertBatch(Session db, string table, IReadOnlyList<Row> rows)
    {
        if (!Tables.Contains(table) || rows.Count == 0) throw new InvalidDataException();
        foreach (var row in rows)
        {
            var payload = row.Value.GetRawText();
            if (table == "Invoices")
                await InvoiceRepository.Save(db, row.Value.Deserialize<InvoiceEntity>(Json)!, payload);
            else
                await db.Execute($"INSERT INTO {table}(Id,Payload) VALUES(@p0,@p1)", row.Key, payload);
        }

        var expected = rows.ToDictionary(row => row.Key, row => row.Value);
        var parameters = string.Join(",", rows.Select((_, i) => $"@p{i}"));
        await db.Query($"SELECT Id,Payload FROM {table} WHERE Id IN ({parameters})", row =>
        {
            object id = table is "AppConfig" or "Drafts" ? row.GetString(0) : Convert.ToInt32(row.GetValue(0));
            if (!expected.Remove(id, out var value) || row.GetString(1) != value.GetRawText())
                throw new InvalidDataException();
            return true;
        }, rows.Select(row => row.Key).ToArray());
        if (expected.Count != 0) throw new InvalidDataException();
    }

    internal static async Task<bool> CompleteReplacement(Session db, Dictionary<string, int> counts)
    {
        foreach (string table in Tables)
            if (await db.Number($"SELECT COUNT(*) FROM {table}") != counts[table]) throw new InvalidDataException();
        if (await db.Number("SELECT COUNT(*) FROM InvoiceSearch") != counts["Invoices"])
            throw new InvalidDataException();
        await db.Put("StorageMetadata", "initialized", true);
        return true;
    }

    internal static async Task ValidateRestored(Session db)
    {
        if (!await db.Get<bool>("StorageMetadata", "initialized") ||
            (await db.Query("PRAGMA integrity_check", row => row.GetString(0))).Single() != "ok")
            throw new InvalidDataException();
        foreach (string table in Tables)
        {
            object after = table is "AppConfig" or "Drafts" ? "" : 0;
            int count = 0;
            while (true)
            {
                var ids = await db.Query($"SELECT Id,Payload FROM {table} WHERE Id>@p0 ORDER BY Id LIMIT 32", row =>
                {
                    object key = table is "AppConfig" or "Drafts" ? row.GetString(0) : Convert.ToInt32(row.GetValue(0));
                    using var doc = JsonDocument.Parse(row.GetString(1));
                    var value = doc.RootElement;
                    if (table == "AppConfig")
                    {
                        if ((string)key == "app" && value.Deserialize<AppConfigDto>(Json) == null)
                            throw new InvalidDataException();
                    }
                    else
                    {
                        Validate(table, value);
                        if (value.GetProperty("id").ToString() != key.ToString()) throw new InvalidDataException();
                    }
                    return key;
                }, after);
                if (ids.Count == 0) break;
                count += ids.Count;
                after = ids[^1];
            }
            if (count != await db.Number($"SELECT COUNT(*) FROM {table}")) throw new InvalidDataException();
        }
        // EF migrations use hand-written SQL. The history table alone cannot
        // establish that the invoice projection and FTS index are usable.
        await db.Query("""
            SELECT InvoiceId,IssueDate,Year,SellerName,BuyerName,Currency,Amount,Net,IsPaid,IsImported,IsFinalized
            FROM Invoices LIMIT 0
            """, _ => true);
        await db.Number("SELECT EXISTS(SELECT Content FROM InvoiceSearch WHERE InvoiceSearch MATCH 'beinx')");
        if (await db.Number("SELECT COUNT(*) FROM InvoiceSearch") != await db.Number("SELECT COUNT(*) FROM Invoices") ||
            await db.Number("SELECT EXISTS(SELECT Id FROM Invoices EXCEPT SELECT rowid FROM InvoiceSearch)") != 0)
            throw new InvalidDataException();
    }

    internal sealed class LimitException(string message) : IOException(message);

    internal static void CheckFileSize(long size)
    {
        if (size > MaxBytes) throw new LimitException("BackupFileLimit");
    }

    internal async Task<string> Encode()
    {
        using var buffer = new MemoryStream();
        await using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            await JsonSerializer.SerializeAsync(gzip, new { __meta = new { dbVersion = 1, date = Date }, stores = Stores }, Json);
        // The last four gzip bytes contain the original size. Never offer a
        // portable download that exceeds our own restore limits.
        int size = checked((int)buffer.Length);
        if (BinaryPrimitives.ReadUInt32LittleEndian(buffer.GetBuffer().AsSpan(size - 4, 4)) > MaxBytes)
            throw new LimitException("BackupJsonLimit");
        CheckFileSize((size + 2L) / 3 * 4);
        return Convert.ToBase64String(buffer.GetBuffer(), 0, size);
    }

    internal static async Task<BackupData> Decode(Stream file, int expandedLimit = MaxBytes)
    {
        if (file.CanSeek) CheckFileSize(file.Length);
        using var reader = new StreamReader(file, Encoding.UTF8);
        var compressed = Convert.FromBase64String(await reader.ReadToEndAsync());
        if (compressed.Length < 18) throw new InvalidDataException();
        var expectedSize = BinaryPrimitives.ReadUInt32LittleEndian(compressed.AsSpan(^4));
        // A truncated gzip can have arbitrary bytes where its trailer should
        // be. Measure the actual output before reporting a size violation.
        using var bytes = new MemoryStream(compressed);
        await using var gzip = new GZipStream(bytes, CompressionMode.Decompress);
        using var json = new MemoryStream();
        byte[] chunk = new byte[65536];
        int n;
        while ((n = await gzip.ReadAsync(chunk)) > 0)
        {
            if (json.Length + n > Math.Min(expandedLimit, MaxBytes)) throw new LimitException("BackupJsonLimit");
            json.Write(chunk, 0, n);
        }
        if (json.Length != expectedSize) throw new InvalidDataException();
        return Parse(JsonSerializer.Deserialize<JsonElement>(json.GetBuffer().AsSpan(0, (int)json.Length)));
    }
}
