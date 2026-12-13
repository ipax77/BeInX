using beinx.shared.Interfaces;
using Microsoft.JSInterop;
using System.Text.Json;

namespace beinx.db.Services;

internal sealed class LegacyMigration(IJSObjectReference browser, InvoiceStore store)
{
    internal sealed record Scan(Dictionary<string, int> Counts, long Bytes, string[] Tables);

    internal static void CheckCapacity(BrowserStorage? capacity, long bytes)
    {
        // Allow for projections, indexes and the WAL alongside the database.
        if (capacity is { Quota: long quota, Usage: long usage } && quota - usage < checked(3 * bytes + 1048576))
            throw new IOException("StorageFull");
    }

    private ValueTask<Scan> ScanLegacy() => browser.InvokeAsync<Scan>("scanLegacy", (object)BackupData.Tables);

    public async Task Copy(BrowserStorage? capacity, Action<string, int, int> progress)
    {
        try
        {
            var scan = await ScanLegacy();
            CheckCapacity(capacity, scan.Bytes);
            int total = scan.Counts.Values.Sum(), done = 0;
            await store.Write(async db =>
            {
                await BackupData.BeginReplacement(db);
                for (int i = 0; i < scan.Tables.Length; i++)
                {
                    var table = scan.Tables[i];
                    await using var reference = await browser.InvokeAsync<IJSStreamReference>("readBatch", i);
                    await using var stream = await reference.OpenReadStreamAsync(reference.Length);
                    using var document = await JsonDocument.ParseAsync(stream);
                    var rows = BackupData.ParseRows(table, document.RootElement);
                    await BackupData.InsertBatch(db, table, rows);
                    done += rows.Count;
                    progress(table, done, total);
                }
                // Compare all batch hashes again, including earlier batches
                // which an old IndexedDB tab might have edited while copying.
                await ScanLegacy();
                return await BackupData.CompleteReplacement(db, scan.Counts);
            });
        }
        finally { await browser.InvokeVoidAsync("endMigration"); }
    }
}
