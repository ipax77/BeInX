using Microsoft.AspNetCore.Components.Forms;

namespace beinx.shared.Interfaces;

public interface IStorageSession
{
    event Action? Changed;
    bool Encrypted { get; }
    bool LegacyExists { get; }
    Task Encrypt(bool register);
    Task DisableEncryption();
    Task Lock();
    Task RemoveLegacy();
    Task DownloadBackup(bool plaintext = false);
    Task RestoreBackup(IBrowserFile file);
}
