# beinx.pdf

This .NET 10 Razor class library uses [miPDFlib 1.11.0](https://www.nuget.org/packages/miPDFlib/1.11.0)
for invoice preview, PDF export and XML extraction. Only Blob
URL creation and revocation need JavaScript.

Choose **Settings → Export Options → PDF layout** and save to change
the layout for previews and exports. New installations and existing
settings without a layout use Classic.

All three layouts show the buyer reference (BT-10) when supplied. Classic
and Minimal place it below the invoice number. Studio places it below the
invoice date. If the reference is too wide for Studio's date column, it
gets a full-width row below the address so PDF readers can extract the
entire value. Blank values take no space. The payment reference (BT-83)
remains separate.

In the seller form, use **PDF subtitle (optional)** for a service description
such as *IT Dienstleistungen*. It appears below the seller's name in all
three layouts. If a distinct trading name is present, the legal name follows
the subtitle. The subtitle stays out of the structured invoice XML.

## Run locally

The official miPDFlib package supports embedded file checksums in Blazor WebAssembly.
To test a local miPDFlib checkout, pass
`-p:MiPdfProject=/absolute/path/to/MiPdf.csproj`.

From the BeInX repository root, run the app with

```powershell
dotnet run --project src/beinx.pwa
```

For tests and a local Release publish, use

```powershell
$env:BEINX_UBL_SAMPLES = (Resolve-Path ../pax.XRechnung.NET/src/pax.XRechnung.NET.tests/Resources/standard).Path
dotnet test tests/beinx.Tests -c Release
dotnet publish src/beinx.pwa -c Release -o artifacts/mipdf-pwa
```

## Generate a sample PDF

From the BeInX root, run the [console sample](../../tools/beinx.pdf.sample/Program.cs).
It references `beinx.pdf` directly and runs without a browser.

```powershell
dotnet run --project tools/beinx.pdf.sample
dotnet run --project tools/beinx.pdf.sample -- minimal
dotnet run --project tools/beinx.pdf.sample -- classic
dotnet run --project tools/beinx.pdf.sample -- studio
dotnet run --project tools/beinx.pdf.sample -- studio --qr
dotnet run --project tools/beinx.pdf.sample -- studio --no-pages --no-decorations --no-logo '--accent=#146349'
dotnet run --project tools/beinx.pdf.sample -- minimal --qr
dotnet run --project tools/beinx.pdf.sample -- classic --qr
dotnet run --project tools/beinx.pdf.sample -- artifacts/pdf/invoice-en.pdf en classic
```

The first command writes a German PDF to `artifacts/pdf/sample-invoice.pdf`.
Use a layout name alone to create `sample-invoice-<layout>.pdf` in the same directory.
The previous `layout1` and `layout2` shortcuts still work.

- `minimal` shows start, end and duration in separate columns.
- `classic` (default) puts the invoice number alongside the title. The five-column table
  shows service dates and times under each description and combines hours
  with quantity. Column widths use the localized headings and the widest
  formatted values across all pages. The description gets the remaining
  width, with at least a quarter of the table reserved for it. Very long
  position IDs wrap before numeric columns do.
  The sample uses an invoice number like `INV-2026-0001`,
  assumes receipt on the issue date and shows a due date 14 days later.
  The sample seller is the account holder.

- `studio` uses the five-column table with a full-width banner, a prominent
  amount due and a separate transfer section. The QR sample includes a bank name.

The last command shows how to set the output path, language (`de`, `en`, `fr`,
or `es`) and layout together. The tool creates missing directories and replaces
an existing output file. User-entered notes and payment terms are not translated.

In `classic`, the payment block groups the amount due, any supplied due date,
payment reference, account holder, optional bank name, IBAN and BIC. If supplied, `PaymentTermsNote`
appears directly below the block with its line breaks preserved. The renderer uses
`PaymentMeans.PaymentId` when supplied and otherwise shows the invoice number
as the reference. It reads the account holder from `PaymentMeans.Name` and
never calculates a due date from payment terms.

All layouts display `PaymentMeans.BankName` when supplied. Minimal places it
above the account holder in the footer. BeInX saves this field locally and
omits it from the structured invoice XML and SEPA QR code.

### Appearance options

```csharp
var options = new InvoiceOptions
{
    Layout = InvoiceLayout.Studio,
    AccentColor = "#3028AC",
    ShowPageNumbers = true,
    ShowDecorations = true
};
var pdf = InvoicePdf.Render(invoice, "de", options);
```

`InvoiceOptions` lives in `beinx.shared`. The default layout is Classic.
The layout-only overloads remain available. Replace `InvoiceLayout.Layout1`
with `InvoiceLayout.Minimal` and `InvoiceLayout.Layout2` with `InvoiceLayout.Classic`.
Saved selections keep the same numeric values.

Page numbers include single-page invoices. Studio accepts a `#RRGGBB` accent
color and defaults to `#3028AC` for invalid input. Turning off decorations
hides the curves while keeping the banner. The settings thumbnail is a static
sample. Save changes to see the selected appearance in the invoice preview.

### Optional SEPA payment QR code

Enable **Settings → Export Options → Show payment QR code** and save.
Minimal places the code beside the totals. Classic shows it inside the
payment block. Studio adds a third column to the transfer section when a QR
code is available. The editor and export service suppress it on paid invoices.
For a standalone PDF, set `ShowPaymentQrCode = true` on the options or use
`InvoicePdf.Render(invoice, "de", InvoiceLayout.Classic, showPaymentQrCode: true)`.

miPDFlib draws a vector EPC GiroCode locally using the account holder,
IBAN, BIC when supplied, EUR balance and the displayed payment reference.
The renderer skips the code for missing account holders, unsupported bank
details, invalid checksums, credit notes, nonpositive balances or fields
that exceed the EPC limits. Existing PDF conversion rules still apply.

The sample tool's `--qr` flag uses an EPC example account for scanning
tests. The layout shortcuts write `sample-invoice-minimal-qr.pdf` and
`sample-invoice-classic-qr.pdf`. Do not send payments to sample accounts.

To include a seller logo in the page header (left in Studio, right in Minimal and Classic), place a PNG
at `tools/beinx.pdf.sample/artifacts/pHlogo.png` before running the sample.
The file is local to your checkout and ignored by Git. Without it, the sample
renders the invoice without a logo.

The [test invoice](../../tests/beinx.Tests/Fixtures/SampleInvoice.cs) bills
one hour at €100 plus €19 VAT. The displayed duration comes from the billed
quantity.

## Behavior and verification

- The existing conversion rules apply, including EUR hourly lines with a
  single rate. The renderer uses the supplied net, tax, gross and exemption.
- The renderer caches each font weight on first use. Minimal uses Inter
  Light and Bold. Classic and Studio use Regular, Medium and Bold. The additional
  [Inter 4.1](https://github.com/rsms/inter/releases/tag/v4.1) weights are
  distributed under the [SIL Open Font License](Fonts/LICENSE.txt).
  Each PDF embeds its own glyph subsets and Unicode maps.
  The preview supports English, German, French and Spanish. Other locales
  fall back to English.
- Hybrid exports attach the supplied EN 16931 CII as UTF-8 `factur-x.xml`.
  miPDFlib preserves the supplied permanent PDF ID and generates the revision ID.
- Import checks the embedded file tree and catalog associated files, preferring
  `invoice.xml`, then `factur-x.xml`, then `zugferd-invoice.xml`. BeInX handles
  invoice validation and release selection after extraction.
- `InspectInvoice` checks that the selected CII payload matches the bytes returned
  by `FacturX.GetInvoiceXml` after UTF-8 decoding and optional BOM removal. It then
  calls `FacturX.CheckConsistency` on the same document. Findings identify XML
  values missing from searchable PDF text. An older PDF can flag the buyer
  reference if the XML includes it and the visible page omits it.
- If the checker selects another attachment, cannot read the selected XML or
  encounters UBL, the comparison is unavailable. The [import screen](../../docs/zugferd-validation.md#reviewing-an-import)
  requires confirmation for unavailable comparisons and findings. An absent
  attachment or invalid invoice cannot be accepted by checking the box.

For [browser tests](../../CONTRIBUTING.md#sqlite-and-browser-tests), serve the
published `wwwroot` with SPA fallback. Set `BEINX_URL` to that localhost URL
with a trailing slash, `BEINX_OFFLINE=1` and `BEINX_PDF_OUTPUT` to an existing
output directory. Then run

```powershell
dotnet test tests/beinx.PlaywrightTests -c Release --filter "FullyQualifiedName~LocalizedHelpAndPdf|FullyQualifiedName~ExportAndReopenHybridInvoice"
```

Check each saved PDF independently with `verapdf --flavour 3b`. The app
does not run veraPDF in the browser. The browser test covers the selectable
ZUGFeRD 2.3.3 and 2.6 EN 16931 releases.
