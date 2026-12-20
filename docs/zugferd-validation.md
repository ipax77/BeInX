# Invoice validation and conversion

## Releases and local validation

BeInX uses the semantic API from [pax.XRechnung.NET 0.5.0](https://www.nuget.org/packages/pax.XRechnung.NET/0.5.0). The PWA includes the validation rules, fonts and color profile for offline use.

| Operation | Default | Optional |
|---|---|---|
| XRechnung XML, plain PDF and ZIP | XRechnung 3.0.2 UBL | Configured KoSIT service for an additional UBL check |
| Hybrid PDF, CII editor preview and validation | ZUGFeRD 2.3.3 EN16931 | [ZUGFeRD 2.6 EN16931](https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-english) |
| XML or PDF import | Inspect the original XML | Select the sender’s release when its identifier is shared |

The two EN16931 releases use different local bundles (Factur-X 1.07.3 and 1.10.0). Their common identifier and [PDF metadata](https://fnfe-mpe.org/factur-x/factur-x_en/) cannot identify a release. Selecting a source does not change Settings. A failed conversion keeps the original and never retries a different version. Basic, Extended and XRechnung 4.0 are outside the editor’s scope.

- Import validates the source locally before mapping. BeInX stores the original XML text, source release and payload version with the editable form. Drafts, invoice JSON and backups may contain superseded values, including old attachments. JSON imports still validate the UBL projection. A blocked CII preview leaves a valid UBL invoice available.
- New invoices use `InvoiceForms.Calculate`. An explicit category E needs a zero rate and an exemption reason. The historical S/0 default still produces the small-business exemption. Imported amounts remain locked. On reload, edits are applied to the original snapshot with `Build`. If a form normalizes other fields, only lossless reference, note or document edits can be applied.
- The editor uses target metadata for feedback. Opening a preview does not run the full XML validator. Explicit validation and checked export run local checks on the final XML, including any embedded PDF. With `ExportValidate` enabled, a configured KoSIT URI also receives the UBL invoice. No remote URI is configured by default.
- Turning off `ExportValidate` retains unchecked serialization for UBL and ZUGFeRD 2.3.3. ZUGFeRD 2.6 export always validates locally. Arithmetic, declaration and conversion checks remain active. Records predating draft input checks can still be projected for XML validation.
- PDF and CII require a single VAT group and a single transfer (30 or 58). Prepayments, payable rounding, multiple VAT groups and adjusted lines or documents block conversion. PDF also requires EUR, hours and one unit price. The renderer uses the checked net, tax and gross amounts. Account holder (BT-85) and provider identifier (BT-86) remain separate.
- Hybrid PDFs carry the exact exported UTF-8 CII as `factur-x.xml` with an Alternative relationship and Factur-X EN 16931 XMP metadata. Older attachment names remain readable. Validate PDF/A-3b separately with veraPDF.
- The first finalization records the XML bytes and their SHA-1 hash. For new hybrid PDFs these are the embedded CII bytes. For XML, ZIP and plain PDF these are UBL bytes after optional PDF embedding. Re-export preserves existing archives, including older UBL archives for hybrid PDFs.

## Reviewing an import

Choose a file up to 5 MiB or paste XML or BeInX JSON. Supported XML includes XRechnung UBL and ZUGFeRD EN 16931. A PDF must contain a supported invoice attachment. A scan or ordinary PDF without invoice XML cannot supply invoice data.

The summary shows whether BeInX can import the invoice. Expand **Validation details** for the original messages, rule identifiers and XML paths. A valid invoice can still use fields that BeInX cannot edit. An unavailable ZUGFeRD preview alone does not block importing UBL.

For hybrid PDFs, BeInX compares the selected XML with searchable PDF text locally. Review any values the checker could not find, including the amount due and payment details. Formatting and missing text can cause warnings. A value found elsewhere on the page can pass the check, so a clean result cannot guarantee that the two versions agree.

If there are warnings or the comparison is unavailable, check the original invoice and confirm before importing the XML. Changing the file or source version clears confirmation. Invalid XML stays blocked. Standalone XML and JSON do not need PDF confirmation.

## Preserving imported UBL

The UBL mapper carries fields beyond the editor’s controls. Examples include preceding invoice references (BG-3, optional BT-26), parties and delivery (BG-10–15), additional payment instructions, cards and direct debit (BG-16–19), external documents (BG-24), line classifications (BT-158) and attributes (BG-32). BeInX does not offer authoring controls or guarantee cross-format conversion for these fields. Payment means text (BT-82) and remittance information (BT-83) have different meanings. Invoice and line object identifiers (BT-18 and BT-128) are separate from embedded supporting documents (BT-125).

Use the [README limitations](../README.md#limitations) to choose between editing a reference on an existing invoice and starting a new copy. Review legal IDs, local tax numbers, VAT IDs, electronic addresses and payment details when upgrading older records.

## Build and test

Run these commands from the BeInX root. NuGet restores the published package from nuget.org.

```powershell
dotnet restore src/src2.sln
dotnet build src/src2.sln -c Release --no-restore
dotnet test tests/beinx.Tests -c Release --no-build
node --test scripts/service-worker.test.cjs
```

To include the 32 standard UBL samples and nine expected CII previews, set `BEINX_UBL_SAMPLES` before running the tests. With a sibling checkout of pax.XRechnung.NET, use this PowerShell command.

```powershell
$env:BEINX_UBL_SAMPLES = (Resolve-Path ../pax.XRechnung.NET/src/pax.XRechnung.NET.tests/Resources/standard).Path
```

For [browser tests](../CONTRIBUTING.md#sqlite-and-browser-tests), point `BEINX_URL` at a running localhost site with a trailing slash. On a published PWA set `BEINX_OFFLINE=1` to disconnect after service worker installation in the hybrid export tests. Set `BEINX_PDF_OUTPUT` to an existing directory to retain both generated PDFs for independent checks. See [PDF verification](../src/beinx.pdf/README.md#behavior-and-verification) for the veraPDF CLI check.
