# beinx.pdf

This experimental .NET 10 Razor class library uses the local WebAssembly
fork of miPDFlib. It keeps the `BlazorInvoice.Pdf` namespace and implements
`IPdfJsInterop` so the editor, import screen and export service can use
either implementation. The preview component, DI registration and Inter
fonts are shared with the existing project. Only Blob URL creation and
revocation need JavaScript.

## Try it locally

Use the [local BeInX development package](../../docs/zugferd-validation.md#local-development-package)
and a checkout of the fork containing commit `f59a4dd`. The default path is
`../../git/miPDFlib/src/MiPdf/MiPdf.csproj` relative to the BeInX repository
root. To use another location, pass `-p:MiPdfProject=/absolute/path/to/MiPdf.csproj`
alongside the opt-in flag. The published miPDFlib 1.9.0 package lacks the
fork's browser checksum changes.

From the BeInX repository root, run the app with

```powershell
dotnet run --project src/beinx.pwa -p:UseMiPdf=true
```

For tests and a local Release publish, use

```powershell
$env:BEINX_UBL_SAMPLES = (Resolve-Path ../pax.XRechnung.NET/src/pax.XRechnung.NET.tests/Resources/standard).Path
dotnet test tests/beinx.Tests -c Release -p:UseMiPdf=true
dotnet publish src/beinx.pwa -c Release -p:UseMiPdf=true -o artifacts/mipdf-pwa
```

Leave restore enabled when switching renderers. The flag selects project
references at build time. Omitting it selects the existing pdf-lib renderer
without requiring the fork. The alternative project builds through these
references and can also be opened directly.

## Generate a sample PDF

From the BeInX root, run the [console sample](../../tools/beinx.pdf.sample/Program.cs)
with the local miPDFlib checkout described above. It references `beinx.pdf`
directly and needs no browser or `UseMiPdf` flag.

```powershell
dotnet run --project tools/beinx.pdf.sample
dotnet run --project tools/beinx.pdf.sample -- layout1
dotnet run --project tools/beinx.pdf.sample -- layout2
dotnet run --project tools/beinx.pdf.sample -- artifacts/pdf/invoice-en.pdf en layout2
```

The first command writes a German PDF to `artifacts/pdf/sample-invoice.pdf`.
Use a layout name alone to create `sample-invoice-layout1.pdf` or
`sample-invoice-layout2.pdf` in the same directory.

- `layout1` (default) shows start, end and duration in separate columns.
- `layout2` puts the invoice number alongside the title. The five-column table
  shows service dates and times under each description and combines hours
  with quantity. Column widths use the localized headings and the widest
  formatted values across all pages. The description gets the remaining
  width, with at least a quarter of the table reserved for it. Very long
  position IDs wrap before numeric columns do.
  The sample uses an invoice number like `INV-2026-0001`,
  assumes receipt on the issue date and shows a due date 14 days later.
  The sample seller is the account holder.

The last command shows how to set the output path, language (`de`, `en`, `fr`,
or `es`) and layout together. The tool creates missing directories and replaces
an existing output file. User-entered notes and payment terms are not translated.

In `layout2`, the payment block groups the amount due, any supplied due date,
payment reference, account holder, IBAN and BIC. If supplied, `PaymentTermsNote`
appears directly below the block with its line breaks preserved. The renderer uses
`PaymentMeans.PaymentId` when supplied and otherwise shows the invoice number
as the reference. It reads the account holder from `PaymentMeans.Name` and
never calculates a due date from payment terms.

In C#, use `InvoicePdf.Render(invoice, "de", InvoiceLayout.Layout2)` for a plain
PDF. For preview and hybrid exports, set `Layout = InvoiceLayout.Layout2` when
constructing `PdfJsInterop`. Both APIs default to `InvoiceLayout.Layout1`.

To include a seller logo in the upper-right corner of each page, place a PNG
at `tools/beinx.pdf.sample/artifacts/pHlogo.png` before running the sample.
The file is local to your checkout and ignored by Git. Without it, the sample
renders the invoice without a logo.

The [test invoice](../../tests/beinx.Tests/Fixtures/SampleInvoice.cs) bills
one hour at €100 plus €19 VAT. The displayed duration comes from the billed
quantity.

## Behavior and verification

- The existing conversion rules apply, including EUR hourly lines with a
  single rate. The renderer uses the supplied net, tax, gross and exemption.
- The renderer caches each font weight on first use. Layout 1 uses Inter
  Light and Bold. Layout 2 uses Regular, Medium and Bold. The additional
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
