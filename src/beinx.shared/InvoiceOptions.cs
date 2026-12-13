namespace beinx.shared;

/// <summary>Visual settings for previews, standalone PDFs and hybrid invoices.</summary>
public sealed record InvoiceOptions
{
    public const string DefaultAccentColor = "#3028AC";

    public InvoiceLayout Layout { get; init; } = InvoiceLayout.Classic;
    public string AccentColor { get; init; } = DefaultAccentColor;
    public bool ShowPageNumbers { get; init; } = true;
    public bool ShowDecorations { get; init; } = true;
    public bool ShowPaymentQrCode { get; init; }

    public static string NormalizeAccentColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit)
            ? color.ToUpperInvariant() : DefaultAccentColor;
}
