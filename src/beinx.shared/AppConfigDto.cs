namespace beinx.shared;

public record AppConfigDto
{
    public string CultureName { get; set; } = string.Empty;
    public string BackupFolder { get; set; } = string.Empty;
    public BackupInterval BackupInterval { get; set; }
    public DateTime LastBackup { get; set; }
    public string SchematronValidationUri { get; set; } = string.Empty;
    public bool ShowFormDescriptions { get; set; } = true;
    public bool ShowValidationWarnings { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public bool ExportEmbedPdf { get; set; } = true;
    public bool ExportValidate { get; set; } = true;
    public bool ExportFinalize { get; set; } = true;
    public bool ShowPaymentQrCode { get; set; }
    public InvoiceLayout PdfLayout { get; set; } = InvoiceLayout.Classic;
    public string AccentColor { get; set; } = InvoiceOptions.DefaultAccentColor;
    public bool ShowPageNumbers { get; set; } = true;
    public bool ShowDecorations { get; set; } = true;

    public ExportType ExportType { get; set; } = ExportType.PdfA3;
    public ZugferdRelease ZugferdRelease { get; set; } = ZugferdRelease.V233;
    public int StatsMonthEndDay { get; set; } = 10;
    public bool StatsIsMonthNotQuater { get; set; }

    public InvoiceOptions ToInvoiceOptions(bool isPaid = false) => new()
    {
        Layout = PdfLayout,
        AccentColor = AccentColor,
        ShowPageNumbers = ShowPageNumbers,
        ShowDecorations = ShowDecorations,
        ShowPaymentQrCode = ShowPaymentQrCode && !isPaid
    };
}
