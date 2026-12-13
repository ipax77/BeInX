using beinx.shared;
using beinx.shared.Interfaces;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using static beinx.db.InvoiceStore;

namespace beinx.db.Services;

public sealed class InvoiceRepository(InvoiceStore store)
    : DraftRepository<InvoiceDtoInfo>(store, "Invoices"), IInvoiceRepository
{
    private static long Cents(decimal value) => decimal.ToInt64(decimal.Round(value * 100));
    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static async Task<int> Save(Session db, InvoiceEntity item, string? original = null)
    {
        var dto = item.Info.InvoiceDto;
        int id = item.Id!.Value;
        item.Year = dto.IssueDate.Year;
        string seller = dto.SellerParty?.DisplayName() ?? "";
        string buyer = dto.BuyerParty?.DisplayName() ?? "";
        var terms = new List<string?> { dto.Id, seller, buyer, dto.SellerParty?.RegistrationName, dto.BuyerParty?.RegistrationName, dto.BuyerParty?.BuyerReference };
        foreach (var reference in dto.AdditionalDocumentReferences ?? [])
            terms.AddRange([reference.Id, reference.DocumentDescription, reference.FileName]);
        foreach (var line in dto.InvoiceLines)
            terms.AddRange([line.Id, line.Name, line.Description, line.Note]);

        await db.Execute("""
            INSERT OR REPLACE INTO Invoices
            (Id,Payload,InvoiceId,IssueDate,Year,SellerName,BuyerName,Currency,Amount,Net,IsPaid,IsImported,IsFinalized,Gross)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13)
            """, id, original ?? JsonSerializer.Serialize(item, Json), dto.Id,
            Date(DateOnly.FromDateTime(dto.IssueDate)), item.Year, seller, buyer, dto.DocumentCurrencyCode ?? "",
            Cents(dto.PayableAmount),
            Cents(dto.LegalMonetaryTotal?.TaxExclusiveAmount.Value ?? dto.InvoiceLines.Sum(line => line.NetAmount)),
            item.IsPaid ? 1 : 0, item.IsImported ? 1 : 0, item.FinalizeResult is null ? 0 : 1,
            Cents(dto.LegalMonetaryTotal?.TaxInclusiveAmount.Value ?? dto.PayableAmount));

        await db.Execute("INSERT OR REPLACE INTO InvoiceSearch(rowid,Content) VALUES(@p0,@p1)",
            id, string.Join('\n', terms).Normalize().ToLowerInvariant());
        return id;
    }

    internal static async Task<bool> RefreshIndex(Session db)
    {
        const string key = "invoice-index-040";
        if (await db.Get<bool>("StorageMetadata", key)) return false;
        // Rebuild projections in bounded batches without rewriting legacy JSON.
        int last = 0;
        while (true)
        {
            var rows = await db.Query("SELECT Id,Payload FROM Invoices WHERE Id>@p0 ORDER BY Id LIMIT 25",
                r => (Id: r.GetInt32(0), Payload: r.GetString(1)), last);
            if (rows.Count == 0) break;
            foreach (var row in rows)
            {
                await Save(db, JsonSerializer.Deserialize<InvoiceEntity>(row.Payload, Json)!, row.Payload);
                last = row.Id;
            }
        }
        await db.Put("StorageMetadata", key, true);
        return true;
    }

    public Task<int> CreateAsync(InvoiceDtoInfo dto, bool isImported = false) => Store.Write(async db =>
        await Save(db, new InvoiceEntity
        {
            Id = await db.NextId("Invoices"), Info = dto, IsImported = isImported, UpdatedAt = DateTime.UtcNow
        }));

    private Task Change(int id, Action<InvoiceEntity> change) => Store.Write(async db =>
    {
        var invoice = await db.Get<InvoiceEntity>("Invoices", id) ?? throw new KeyNotFoundException();
        change(invoice);
        invoice.UpdatedAt = DateTime.UtcNow;
        return await Save(db, invoice);
    });

    public Task UpdateAsync(int id, InvoiceDtoInfo info) => Change(id, invoice => ReplaceInfo(invoice, info));

    private static void ReplaceInfo(InvoiceEntity invoice, InvoiceDtoInfo info)
    {
        if (!invoice.Info.InvoiceDto.CanReplaceWith(info.InvoiceDto))
            throw new InvalidOperationException("DeclaredAmountsLocked");
        if (info.InvoiceDto.HasDeclaredAmounts()) info.InvoiceDto.UpdateAmount();
        invoice.Info = info;
    }
    public Task SetPaidAsync(int id, bool paid) => Change(id, invoice => invoice.IsPaid = paid);
    // Re-exporting to a different target must leave an existing archive and hash intact.
    public Task FinalizeAsync(int id, FinalizeResult result) => Change(id, invoice => invoice.FinalizeResult ??= result);

    private protected override async Task<int> Persist(Session db, DraftState<InvoiceDtoInfo> draft)
    {
        var item = draft.IsNew
            ? new InvoiceEntity { Id = await db.NextId(Table), Info = draft.Data }
            : await db.Get<InvoiceEntity>(Table, draft.EntityId!.Value) ?? throw new KeyNotFoundException();
        if (!draft.IsNew) ReplaceInfo(item, draft.Data);
        item.UpdatedAt = DateTime.UtcNow;
        return await Save(db, item);
    }

    public Task ClearAsync() => Store.Write(async db =>
    {
        await db.Execute("DELETE FROM InvoiceSearch");
        return await db.Execute("DELETE FROM Invoices");
    });

    public Task<InvoiceEntity?> GetByIdAsync(int id) => Store.Read(db => db.Get<InvoiceEntity>("Invoices", id));
    public Task<List<InvoiceEntity>> GetAllAsync() => Store.Read(db => db.All<InvoiceEntity>("Invoices"));
    public Task<List<InvoiceEntity>> FindByYearAsync(int year) =>
        Store.Read(db => db.All<InvoiceEntity>("Invoices", "WHERE Year=@p0", year));
    public Task<int> GetCountAsync() => GetFilteredListCountAsync(new());
    public Task<int> GetCountByYearAsync(int year) => GetFilteredListCountAsync(new() { Year = year });
    public Task<int> GetCountByPaidStatusAsync(bool paid) => GetFilteredListCountAsync(new() { IsPaid = paid });

    public Task<List<InvoiceListItem>> GetListAsync(int limit = 50, int offset = 0) =>
        Store.Read(db => new Filter(new() { PageSize = limit }).List(db, offset));
    public Task<List<InvoiceListItem>> GetFilteredListAsync(InvoicesRequest request) =>
        Store.Read(db => new Filter(request).List(db));
    public Task<int> GetFilteredListCountAsync(InvoicesRequest request) =>
        Store.Read(db => new Filter(request).Count(db));
    public Task<InvoicePage> GetPageAsync(InvoicesRequest request) => Store.Read(async db =>
    {
        var filter = new Filter(request);
        var count = await filter.Count(db);
        return new InvoicePage(await filter.List(db), count);
    });

    private sealed class Filter
    {
        private readonly List<object> args = [];
        private readonly string where;
        private readonly InvoicesRequest request;

        public Filter(InvoicesRequest request)
        {
            this.request = request;
            List<string> clauses = [];
            string Bind(object value)
            {
                args.Add(value);
                return $"@p{args.Count - 1}";
            }
            if (request.Year is int year) clauses.Add("Year=" + Bind(year));
            if (request.From is DateOnly from) clauses.Add("IssueDate>=" + Bind(Date(from)));
            if (request.To is DateOnly to) clauses.Add("IssueDate<=" + Bind(Date(to)));
            if (request.Minimum is decimal min) clauses.Add("Amount>=" + Bind(Cents(min)));
            if (request.Maximum is decimal max) clauses.Add("Amount<=" + Bind(Cents(max)));
            if (!string.IsNullOrWhiteSpace(request.Currency))
                clauses.Add("Currency=" + Bind(request.Currency.Trim().ToUpperInvariant()));
            if (request.IsPaid is bool paid) clauses.Add("IsPaid=" + Bind(paid ? 1 : 0));
            if (request.IsImported is bool imported) clauses.Add("IsImported=" + Bind(imported ? 1 : 0));
            if (request.IsFinalized is bool finalized) clauses.Add("IsFinalized=" + Bind(finalized ? 1 : 0));
            if (!string.IsNullOrWhiteSpace(request.Search))
            {
                var text = request.Search.Trim().Normalize().ToLowerInvariant();
                // Treat the user's input literally, including FTS operators and quotes.
                var match = text.EnumerateRunes().Count() >= 3
                    ? "InvoiceSearch MATCH " + Bind("\"" + text.Replace("\"", "\"\"") + "\"")
                    : "instr(Content," + Bind(text) + ")>0";
                clauses.Add($"Id IN (SELECT rowid FROM InvoiceSearch WHERE {match})");
            }
            where = clauses.Count == 0 ? "" : " WHERE " + string.Join(" AND ", clauses);
        }

        public Task<int> Count(Session db) => db.Number("SELECT COUNT(*) FROM Invoices" + where, [.. args]);

        public Task<List<InvoiceListItem>> List(Session db, int? offset = null)
        {
            var sort = request.SortBy switch
            {
                "invoiceId" => "InvoiceId COLLATE NOCASE",
                "sellerName" => "SellerName COLLATE NOCASE",
                "buyerName" => "BuyerName COLLATE NOCASE",
                "isPaid" => "IsPaid",
                "year" => "Year",
                "amount" => "Amount",
                _ => "IssueDate"
            };
            var direction = request.SortAsc ? "ASC" : "DESC";
            var sql = "SELECT Id,InvoiceId,IssueDate,SellerName,BuyerName,Currency,Amount,Net,IsPaid,IsImported,IsFinalized,Gross " +
                $"FROM Invoices{where} ORDER BY {sort} {direction}, Id {direction}";
            if (request.PageSize is int size)
                sql += $" LIMIT {Math.Max(size, 0)} OFFSET {Math.Max(0, offset ?? (request.Page ?? 0) * size)}";
            return db.Query(sql, Map, [.. args]);
        }

        private static InvoiceListItem Map(DbDataReader row)
        {
            var issue = DateTime.ParseExact(row.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            return new InvoiceListItem
            {
                Id = Convert.ToInt32(row.GetValue(0)), InvoiceId = row.GetString(1), IssueDate = issue, Year = issue.Year,
                SellerName = row.GetString(3), BuyerName = row.GetString(4), Currency = row.GetString(5),
                PayableAmount = row.GetInt64(6) / 100m, TaxExclusiveAmount = row.GetInt64(7) / 100m,
                IsPaid = Convert.ToBoolean(row.GetValue(8)), IsImported = Convert.ToBoolean(row.GetValue(9)),
                IsFinalized = Convert.ToBoolean(row.GetValue(10)), GrossAmount = row.GetInt64(11) / 100m
            };
        }
    }
}
