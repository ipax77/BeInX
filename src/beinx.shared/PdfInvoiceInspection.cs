namespace beinx.shared;

public enum PdfComparison
{
    MissingInvoice,
    Unavailable,
    Completed
}

public sealed record PdfInvoiceFinding(string BusinessTerm, string Name, string Value);

public sealed record PdfInvoiceInspection(
    string? Xml, PdfComparison Comparison, IReadOnlyList<PdfInvoiceFinding> Findings)
{
    public bool RequiresConfirmation => Comparison == PdfComparison.Unavailable || Findings.Count != 0;
}
