using beinx.shared;
using beinx.shared.Interfaces;
using System.Globalization;

namespace beinx.db.Services;

public sealed class ConfigService(InvoiceStore store) : IConfigService
{
    public event Action<AppConfigDto>? OnUpdate;

    public async Task<AppConfigDto> GetConfig() =>
        await store.Read(db => db.Get<AppConfigDto>("AppConfig", "app")) ?? new();

    public List<CultureInfo> GetSupportedCultures() => [new("en"), new("es"), new("de"), new("fr")];
    public async Task<bool> IsBackupNeeded() => (DateTime.UtcNow - (await GetConfig()).LastBackup).TotalDays > 7;
    public async Task Reload() => OnUpdate?.Invoke(await GetConfig());

    public async Task UpdateConfig(AppConfigDto configDto)
    {
        await store.Write(db => db.Put("AppConfig", "app", configDto));
        OnUpdate?.Invoke(configDto);
    }
}
