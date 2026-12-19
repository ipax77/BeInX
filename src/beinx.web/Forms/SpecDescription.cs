using Microsoft.Extensions.Localization;

namespace beinx.web.Forms;

internal static class SpecDescription
{
    // The resource key is the term or group ID, independent of the UI language.
    public static string WithSpecId(this LocalizedString description) =>
        $"{description.Value} ({description.Name})";
}
