using Microsoft.AspNetCore.Components.Forms;

namespace beinx.shared.Interfaces;

public sealed record BrowserStorage(long? Usage, long? Quota, bool? Persistent);

public interface IStorageSession
{
    event Action? Changed;
    bool Encrypted { get; }
    bool LegacyExists { get; }
    BrowserStorage? Capacity { get; }
    Task RequestPersistence();
    Task Encrypt(bool register);
    Task DisableEncryption();
    Task Lock();
    Task RemoveLegacy();
    Task DownloadBackup(bool plaintext = false);
    Task RestoreBackup(IBrowserFile file);
}
