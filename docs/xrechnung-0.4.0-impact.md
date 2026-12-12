# BeInX impact of pax.XRechnung.NET 0.4.0

Reviewed 12 December 2026 against BeInX `36210c8` on `sqlitewasm`. The [shared project](../src/beinx.shared/beinx.shared.csproj) pins 0.3.4 (package commit `7e94743`). The candidate was packed locally from `a0ad1ab` on `specupdate`. Both target .NET 10. This review leaves the dependency, application and translations unchanged.

**Adopt 0.4.0 after fixing the save and export paths and separating tax identifiers.** The new mapper preserved the balance of all 32 standard UBL invoices tested. Saving the same data in BeInX can still change the balance, even without a financial edit. Update the form help and documentation in the same release. The package improves support for XRechnung 3.0.2. It does not introduce a new invoice profile.

For the text changes, see the [localization checklist](#localization-checklist) and [documentation updates](#documentation-and-supported-scope). The highest priority is to correct the seller and buyer help, add the missing BT-130 translation and explain which imported values BeInX can safely edit.

## What changed in practice

| Check | 0.3.4 | 0.4.0 |
|---|---:|---:|
| Existing BeInX unit tests passed | 49/49 | 47/49 |
| Original UBL accepted by the import component | 32/32 | 32/32 |
| Reconstructed UBL passed local validation after DTO and JSON round trip | 6/32 | 32/32 |
| Reconstructed UBL changed the amount due (BT-115) before editor save | 8/32 | 0/32 |
| Calling the editor's `UpdateAmount()` changed the DTO balance | 8/32 | 7/32 |
| ZUGFeRD previews passing a separate local CII validation | 11/32 | 11/32 |
| ZUGFeRD previews with a different amount due from the source UBL | 8/32 | 7/32 |

**Example from sample `02.03a`.** The gross total and prepayment are both EUR 12,829.69, leaving EUR 0 due. With 0.4.0, an untouched UBL round trip keeps EUR 0. The editor's save calculation sets EUR 12,829.69 due. The next `ToXml()` rejects the inconsistent totals. Separately, the ZUGFeRD preview generated during import shows EUR 12,829.69 due and passes CII validation.

All seven changed DTO balances caused `ToXml()` to throw in 0.4.0. The same seven previews differed from the originals. Four of those previews passed CII validation.

| Standard sample | Original BT-115 | After save calculation and in CII preview | CII passed |
|---|---:|---:|---|
| 01.17a | 336.91 | 336.90 | No |
| 01.21a | 233.00 | 208.00 | No |
| 02.03a | 0.00 | 12,829.69 | Yes |
| 02.05a | 2,576.41 | 1,775.75 | Yes |
| 03.01a | −225.14 | 817.86 | Yes |
| 03.04a | 1,997.62 | 41,836.62 | Yes |
| 03.06a | 1,804.00 | 1,785.00 | No |

## Changes needed before release

### 1. Preserve declared amounts when saving, copying and exporting

- [InvoiceEditComponent.Save](../src/beinx.web/InvoiceEditComponent.razor) always calls [UpdateAmount](../src/beinx.shared/BlazorInvoiceDto.cs). Export while editing also calls Save. The calculation applies one VAT rate to summed line totals. In 0.4.0, assigning `PayableAmount` also mutates `LegalMonetaryTotal.PayableAmount`. A changed balance can reach storage before the mapper rejects it. [InvoiceService](../src/beinx.db/Services/InvoiceService.cs) calls `ToXml()` for every export type, even with export validation disabled.
- Preserve `LegalMonetaryTotal` (BG-22) and `TaxTotals` (including BG-23) on non-financial edits. For financial changes, recalculate lines, document allowances and charges (BG-20/21), VAT, prepayment (BT-113), rounding (BT-114) and amount due together, or block the edit with a localized explanation. Check for declared totals directly. [Import](../src/beinx.web/InvoiceImportComponent.razor.cs) also maps JSON and CII through an XML invoice. Do not clear declared totals just to bypass the consistency check.
- For new simple invoices, leave declared totals unset and VAT totals empty. Align the UI with the mapper’s decimal rounding. The line net (BT-131) can now include a price base (BT-149/150) and repeated allowances or charges (BG-27/28). Changing quantity or price clears the declared line net only. Imported line VAT (BG-30) overrides global defaults.
- [Dashboard](../src/beinx.web/Dashboard.razor) and [InvoicesComponent](../src/beinx.web/InvoicesComponent.razor) copy the invoice, clear lines and documents, then set the balance to zero. Build a fresh draft from selected reusable fields so old totals, references, payment instructions and adjustments cannot follow the copy.
- [InvoiceRepository](../src/beinx.db/Services/InvoicesRepository.cs) indexes the sum of lines (BT-106) as net and BT-115 as the amount shown with tax. For declared invoices distinguish net after adjustments (BT-109), gross (BT-112) and outstanding balance (BT-115). Align filters, statistics, labels and existing indexed rows with the chosen meaning.
- [ZugferdMapper](../src/beinx.db/Services/ZugferdMapper.cs) and the [PDF renderer](../src/BlazorInvoice.Pdf/Typescript/pdf-generator.ts) still calculate totals independently with one rate. Compare amounts to the source before offering conversion or finalization. Disable unsupported conversions and explain why. Passing validation alone cannot establish that two invoices agree.

### 2. Separate party identifiers and contact details

**The existing seller “Steuernummer” field changes meaning on UBL export.** [SellerForm](../src/beinx.web/Forms/SellerForm.razor) binds BT-32 to `CompanyId`. With the BeInX test fixture, 0.3.4 omitted that value from UBL. Version 0.4.0 emitted it under `PartyLegalEntity/CompanyID` (BT-30). CII still uses `CompanyId` for fiscal registration `FC`, and the PDF prints it as a tax number.

Keep legal registration (`CompanyId`, BT-30/47), VAT (`TaxId`, BT-31/48) and local tax registration (a separate non-VAT entry in `PartyTaxSchemes`, BT-32 for the seller) distinct. Update both mapping directions, PDF labels, sample data and [party matching](../src/beinx.db/Services/InvoiceService.Import.cs). Review legacy values before migrating them. A value entered as a tax number must not silently become a legal registration ID.

The annotated DTOs now allow blank trading names and streets, buyer contact email and seller VAT ID. Legal names remain required. Use legal names for CII party identity and as fallback in lists, search, filenames and PDF metadata that read `Name`. CII import currently fills `Name` without `RegistrationName`. Keep the seller contact point (BT-41) available independently of the optional trading name. The mapper falls back to the seller's `Name` when `ContactName` is absent.

Preserve explicit electronic addresses and schemes (BT-34/49). For a new DTO without one, 0.4.0 uses contact email with scheme `EM` where 0.3.4 used the party's registration name. Require a usable email for that fallback, particularly for buyers. Changing contact email alone does not replace an imported endpoint.

### 3. Resolve the build warning and test failures

- `BlazorBuyerAnnotationDto.AdditionalStreetName` hides the new inherited property (CS0108). Remove the duplicate property and redundant copy logic in [BlazorInvoiceDto.cs](../src/beinx.shared/BlazorInvoiceDto.cs). Keep one value for BT-51. Test old JSON, drafts, backups, UBL and CII, where the existing mapper writes `AddressLine3`.
- Both rows of [ImportAndEditReportSameXRechnungFindings](../tests/beinx.Tests/InvoiceImportValidationTests.cs) fail at line 34. BG-26 now writes dates only (BT-134/135), including a single supplied boundary. Assert that generated XML omits times and warnings `UBL-CR-520` and `UBL-CR-521`. Keep the import/editor comparison. Use explicit input XML with times to exercise those warnings.
- The valid `VAT` fixture produced no findings. The invalid `VAT2` fixture still returned `BR-S-02`, `BR-47`, `BR-48`, `BR-CO-17` and `BR-CO-04`. Its old `BR-CO-26` expectation also needs review because the fixture now emits a legal identifier. Test missing identifiers separately after fixing BT-32.

## Localization checklist

BeInX uses literal resource keys in [Razor forms](../src/beinx.web/Forms), so changes to the library’s `SpecificationId` attributes do not update help automatically. **Of 29 distinct BT/BG keys requested by the forms, only BT-130 is missing** from the [source CSV](../src/beinx.locbuilder/Resources/InvoiceLoc.csv) and all five RESX files. The 41 existing BT/BG entries match the CSV across English, German, Spanish and French. The neutral file matches English. Several existing keys point to the wrong field.

| Form or field | Current help | Required change |
|---|---|---|
| Seller legal and trading names | `Name` → BT-27, `RegistrationName` → BT-28 | Swap the bindings to the help keys. Use BT-27 for `RegistrationName` and BT-28 for optional `Name`. Keep the existing definitions. |
| Buyer legal and trading names | Seller BT-28 and BT-27 respectively | Add BT-44 for `RegistrationName` and BT-45 for `Name`. |
| Buyer street, second line, city, postcode, country | BT-35, 36, 37, 38, 40 | Add BT-50, 51, 52, 53, 55 respectively. Keep the seller keys for seller fields. |
| Buyer telephone and email | BT-42, 43 | Add BT-57 and 58. Keep BT-10 for buyer reference. Explain BT-49 separately from contact email. |
| Seller identifiers and contact | BT-31, BT-32, BT-42, BT-43 | Keep the meanings. Add BT-30 for legal registration if exposed, reuse BT-41 for the contact point and add BT-34 for the endpoint. |
| Quantity unit | BT-130 missing | Add “Unit of measure for the invoiced quantity, for example HUR for hours.” Keep the existing Recommendation 20 picker guidance. BT-150 is the price base unit. |
| Line dates and price | BT-134, BT-135, BT-146 | Keep these IDs. Explain that times help calculate hours locally and UBL carries only dates. Describe BT-146 as the net item price after item price discount. Distinguish it from the line net BT-131. |
| Invoice note | BG-1 | Suitable for the group. The editor displays only the first raw note. Explain optional subject BT-21 and text BT-22, preserving additional notes. |
| Tax category and rate | `BT-118-global`, `GlobalTax`, `GlobalTaxScheme` | Describe defaults for new lines. Remove the blanket “0% means small business” claim. The UBL shortcut applies to new undeclared invoices with category S and zero rate. The unused BT-118/119 texts describe items but belong to the VAT breakdown. Use BT-151/152 for line VAT. |
| Payment | BT-81 and hard-coded “Bank Name” | Keep BT-81 and UNTDID 4461. For transfers, label BT-84 account identifier, BT-85 account name and BT-86 provider identifier. UBL maps `Payment.Name` to account name while CII uses it as bank name. Separate these meanings. |
| Due date and payment terms | BT-9 and BT-20 | Cross-reference both. For a positive BT-115 provide a due date or payment terms (BR-CO-25). |

Update hard-coded labels, matching `for`, `id` and `aria-describedby` attributes alongside help keys. Localize [validation result](../src/beinx.web/ValidationResultComponent.razor) headings and guidance. Broaden `ValFailed` beyond XML structure. Keep rule IDs, paths and original diagnostics visible. Explain `INV-EMAIL` for malformed EM endpoints and `BR-DE-12` for symbol-only delivery postcodes (BT-78).

The following suggested CSV row follows the existing English, German, Spanish and French column order.

```csv
BT-130;Unit of measure for the invoiced quantity, for example HUR for hours.;Maßeinheit der abgerechneten Menge, zum Beispiel HUR für Stunden.;Unidad de medida de la cantidad facturada, por ejemplo HUR para horas.;Unité de mesure de la quantité facturée, par exemple HUR pour les heures.
```

Edit the CSV in all four languages. From the BeInX root run the [generator](../src/beinx.locbuilder/Program.cs) in its own directory because it resolves the output relative to the working directory.

```powershell
Push-Location src/beinx.locbuilder
try { dotnet run } finally { Pop-Location }
git diff -- src/beinx.locbuilder/Resources/InvoiceLoc.csv src/beinx.loc
```

Check the four cultures and English fallback with descriptions enabled. Add a test comparing active form keys with every generated resource. No bulk rename is needed for corrected monetary annotations such as BG-115 → BT-115. BeInX has no such BG keys. For future help, use BG-22 for the totals group, BT-106–109 and BT-112–115 for its individual amounts, BT-110 for invoice-currency VAT and BG-23 for the VAT breakdown. BT-158 identifies an item classification and BT-128 a line object. Neither describes a line period (BG-26).

## Documentation and supported scope

- **[README limitations](../README.md#limitations)**. Keep the single VAT category, credit transfer and time-based PDF limits. Replace “Imported invoices are treated the same as newly created invoices” with guidance about preserved values, unsupported edits and conversion limits. Document the date-only UBL output and email fallback. Record the package bump in the next release notes and keep historical entries intact.
- **[ZUGFeRD validation](zugferd-validation.md)**. The page references 0.3.3 and ZUGFeRD-csharp 18.0.0. Update the local package instructions for the adopted version and the actual CII dependency 18.0.1. Correct “imports do not trigger validation”. UBL and CII imports validate the original XML locally. JSON import validates mapped UBL. The generated alternate preview has no independent validation in that flow. Editor checks are local. With `ExportValidate`, UBL export can use the configured validator URI and PDF/A-3 checks generated CII locally. The package's embedded validation resources did not change between the compared commits.
- **Scope of new fields**. Distinguish preservation from authoring. References (including BG-3 with optional BT-26), parties and delivery (BG-10–15), extra payment instructions, cards and direct debit (BG-16–19), external documents (BG-24), line classifications (BT-158) and attributes (BG-32) do not all need new translations now. Add help when these controls are exposed. BT-82 is payment means text and BT-83 is remittance information. Keep invoiced objects (BT-18/128) separate from embedded supporting documents (BT-125).
- **Form validation**. IBAN and BIC no longer carry unconditional required annotations. Keep a transfer-specific account check, constrain the payment picker to supported codes and avoid matching unrelated payments on blank IBAN/BIC. Embedded content, filename and MIME type also lost unconditional requirements. Check them for actual uploads while allowing external references.

## Verification and release checks

The comparison used isolated copies of BeInX, the cached 0.3.4 package and a local 0.4.0 pack. Run `dotnet test tests/beinx.Tests` against each pin. For the sample checks, use the adjacent library’s `src/pax.XRechnung.NET.tests/Resources/standard` and the mapping guide in its README. The field index in `docs/xrechnung-3.0.2-coverage.md` records the earlier baseline.

1. Deserialize each UBL with `XmlSerializer`, map with `BlazorInvoiceMapper.FromXml`, serialize and deserialize `BlazorInvoiceDto` with `JsonSerializerDefaults.Web`, then call `ToXml`. Compare BT-115 with the original and validate the serialized output locally. Call `UpdateAmount()` without edits and repeat the balance and mapping checks.
2. Separately invoke `InvoiceImportComponent.ValidateXml` using the existing import test setup. Compare `ZXmlText`’s `DuePayableAmount` with the imported balance and run `ZugferdXmlValidator.Validate` on that preview. The probes were temporary. A 0.3.4 JSON fixture also loaded under 0.4.0 with the buyer’s second street line, seller IDs, quantity, unit price and balance intact.
3. Before release, add regressions for a fully prepaid invoice, a one-cent rounding difference, a financial edit, a reference-only edit, copying and legacy tax IDs. Exercise SQLite save/reopen, backup restore, PDF output and the four localized PWA views. These browser and storage workflows were outside the probes. The sample counts cover standard UBL Invoice only and measure validity and balances, not every field or arbitrary extensions.
