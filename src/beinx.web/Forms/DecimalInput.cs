using System.Globalization;

namespace beinx.web.Forms;

internal static class DecimalInput
{
    // A single comma or point is always decimal. Never interpret it as a thousands separator.
    public static bool TryParse(string? text, out decimal result, int? decimalPlaces = null) =>
        decimal.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out result)
        && (decimalPlaces is null || decimal.Round(result, decimalPlaces.Value) == result);
}
