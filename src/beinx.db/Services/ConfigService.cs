using beinx.loc;
using beinx.shared;
using beinx.shared.Interfaces;
using System.Globalization;

namespace beinx.db.Services;

public sealed class ConfigService(InvoiceStore store) : IConfigService
{
    public event Action<AppConfigDto>? OnUpdate;

    public async Task<AppConfigDto> GetConfig()
    {
        var config = await store.Read(db => db.Get<AppConfigDto>("AppConfig", "app")) ?? new();
        // A restored preference takes precedence over the browser's startup language.
        config.CultureName = (AppCulture.Find(config.CultureName)
            ?? AppCulture.Find(CultureInfo.CurrentUICulture.Name) ?? CultureInfo.GetCultureInfo("en")).Name;
        config.AccentColor = InvoiceOptions.NormalizeAccentColor(config.AccentColor);
        return config;
    }

    public List<CultureInfo> GetSupportedCultures() => [.. AppCulture.Supported];
    public async Task<bool> IsBackupNeeded() => (DateTime.UtcNow - (await GetConfig()).LastBackup).TotalDays > 7;
    public async Task Reload() => OnUpdate?.Invoke(await GetConfig());

    public async Task UpdateConfig(AppConfigDto configDto)
    {
        await store.Write(db => db.Put("AppConfig", "app", configDto));
        OnUpdate?.Invoke(configDto);
    }
}
