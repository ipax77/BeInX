using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Data.Common;
using System.Text.Json;

namespace beinx.db;

public sealed class BeInXDbContext(DbContextOptions<BeInXDbContext> options) : DbContext(options)
{
    internal const string FileName = "BeInX.db";
}

// Keep the JSON wire format independent of the SQL projections and FTS virtual table.
[DbContext(typeof(BeInXDbContext))]
[Migration("20261212000000_InitialStorage")]
public sealed class InitialStorage : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        foreach (var table in new[] { "Buyers", "Sellers", "PaymentMeans" })
            migration.Sql($"CREATE TABLE {table} (Id INTEGER PRIMARY KEY AUTOINCREMENT, Payload TEXT NOT NULL)");
        foreach (var table in new[] { "Drafts", "AppConfig", "StorageMetadata" })
            migration.Sql($"CREATE TABLE {table} (Id TEXT PRIMARY KEY NOT NULL, Payload TEXT NOT NULL)");

        migration.Sql("""
            CREATE TABLE Invoices (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, Payload TEXT NOT NULL,
                InvoiceId TEXT NOT NULL, IssueDate TEXT NOT NULL, Year INTEGER NOT NULL,
                SellerName TEXT NOT NULL, BuyerName TEXT NOT NULL, Currency TEXT NOT NULL,
                Amount INTEGER NOT NULL, Net INTEGER NOT NULL, IsPaid INTEGER NOT NULL,
                IsImported INTEGER NOT NULL, IsFinalized INTEGER NOT NULL)
            """);
        foreach (var column in new[] { "IssueDate", "Year", "IsPaid", "IsImported", "IsFinalized", "Amount", "Currency" })
            migration.Sql($"CREATE INDEX IX_Invoices_{column} ON Invoices({column}, Id)");

        migration.Sql("CREATE VIRTUAL TABLE InvoiceSearch USING fts5(Content, tokenize='trigram')");
    }

    protected override void Down(MigrationBuilder migration)
    {
        foreach (var table in BackupData.Tables.Append("InvoiceSearch").Append("StorageMetadata"))
            migration.Sql($"DROP TABLE {table}");
    }
}

[DbContext(typeof(BeInXDbContext))]
[Migration("20261212010000_InvoiceGross")]
public sealed class InvoiceGross : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.Sql("ALTER TABLE Invoices ADD COLUMN Gross INTEGER NOT NULL DEFAULT 0");
        migration.Sql("UPDATE Invoices SET Gross=Amount");
    }

    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("ALTER TABLE Invoices DROP COLUMN Gross");
}

// One worker owns the browser database. Serialize operations, including draft writes
// and lifecycle transitions, so no unrelated command can join another transaction.
public sealed class InvoiceStore(IDbContextFactory<BeInXDbContext> factory)
{
    internal static readonly JsonSerializerOptions Json = shared.InvoiceJson.Options;
    private readonly SemaphoreSlim gate = new(1, 1);
    internal bool Locked { get; set; }
    internal async Task<T> Exclusive<T>(Func<Task<T>> work)
    {
        await gate.WaitAsync();
        try { return await work(); }
        finally { gate.Release(); }
    }

    internal Task<T> Read<T>(Func<Session, Task<T>> work) => Exclusive(() => Open(work, false));
    internal Task<T> Write<T>(Func<Session, Task<T>> work) => Exclusive(() => Open(work, true));

    internal async Task<T> Open<T>(Func<Session, Task<T>> work, bool write)
    {
        if (Locked) throw new InvalidOperationException("Storage locked");
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.OpenConnectionAsync();
        var connection = db.Database.GetDbConnection();
        try
        {
            await using var transaction = write ? await connection.BeginTransactionAsync() : null;
            var result = await work(new Session(connection, transaction));
            if (transaction != null) await transaction.CommitAsync();
            return result;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    internal sealed class Session(DbConnection connection, DbTransaction? transaction)
    {
        private DbCommand Command(string sql, object[] parameters)
        {
            var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = sql;
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = cmd.CreateParameter();
                parameter.ParameterName = $"@p{i}";
                parameter.Value = parameters[i];
                cmd.Parameters.Add(parameter);
            }
            return cmd;
        }

        public async Task<int> Execute(string sql, params object[] args)
        {
            await using var cmd = Command(sql, args);
            return await cmd.ExecuteNonQueryAsync();
        }

        public async Task<List<T>> Query<T>(string sql, Func<DbDataReader, T> map, params object[] args)
        {
            await using var cmd = Command(sql, args);
            await using var rows = await cmd.ExecuteReaderAsync();
            List<T> results = [];
            while (await rows.ReadAsync()) results.Add(map(rows));
            return results;
        }

        public async Task<int> Number(string sql, params object[] args) =>
            (await Query(sql, r => Convert.ToInt32(r.GetValue(0)), args)).Single();

        public Task<int> NextId(string table) =>
            Number("SELECT coalesce((SELECT seq FROM sqlite_sequence WHERE name=@p0),0)+1", table);

        public async Task<T?> Get<T>(string table, object id) =>
            (await Query($"SELECT Payload FROM {table} WHERE Id=@p0", r => Decode<T>(r.GetString(0)), id)).SingleOrDefault();

        public Task<List<T>> All<T>(string table, string where = "", params object[] args) =>
            Query($"SELECT Payload FROM {table} {where} ORDER BY Id", r => Decode<T>(r.GetString(0)), args);

        public Task<int> Put<T>(string table, object id, T value) =>
            Execute($"INSERT OR REPLACE INTO {table}(Id,Payload) VALUES(@p0,@p1)", id, JsonSerializer.Serialize(value, Json));

        public Task<int> Delete(string table, object id) => Execute($"DELETE FROM {table} WHERE Id=@p0", id);
        private static T Decode<T>(string json) => JsonSerializer.Deserialize<T>(json, Json) ?? throw new JsonException();
    }
}
