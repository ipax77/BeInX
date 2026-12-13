using System.Globalization;

namespace beinx.loc;

public static class AppCulture
{
    public static IReadOnlyList<CultureInfo> Supported { get; } =
        new[] { "en", "es", "de", "fr" }.Select(CultureInfo.GetCultureInfo).ToArray();

    public static CultureInfo? Find(string? name)
    {
        var language = name?.Trim().Split('-', '_')[0];
        return Supported.FirstOrDefault(c => c.Name.Equals(language, StringComparison.OrdinalIgnoreCase));
    }

    public static void Apply(CultureInfo culture)
    {
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}
