# Migrate BeInX to the semantic invoice API

**Status** — Implemented and verified on 12 December 2026. The unchanged BeInX suite passed 70/70 against local `pax.XRechnung.NET` 0.6.0-beinx.2 with the 32 standard UBL fixtures enabled, including the nine expected CII previews. No package has been published.

Keep [BlazorInvoiceDto](src/beinx.shared/BlazorInvoiceDto.cs) as the Blazor form and saved JSON contract. Use `InvoiceForms.Calculate(dto)` to build an `InvoiceDraft` internally for new invoices. Use an immutable `InvoiceModel` to carry calculated or imported facts through editing, conversion and export. BeInX continues to own autosave, SQLite, PDF rendering and finalization.

Preserve the [editor and PDF limits](README.md#limitations) and [validation behavior](docs/zugferd-validation.md) throughout the migration. Keep XRechnung 3.0.2 UBL and ZUGFeRD 2.3.3 EN16931 as the defaults. Production XRechnung 4.0 and additional ZUGFeRD profiles are outside this plan.

## 1. Support exempt VAT in pax.XRechnung.NET

The current mapper treats a new invoice with the default category `S` and 0% VAT as a Kleinunternehmer invoice. It emits category `E` with an exemption reason. The initial draft calculator rejected this case with `INV-UNSUPPORTED-VAT`. The prerelease now preserves the exemption when [UpdateAmount](src/beinx.shared/BlazorInvoiceDto.cs) runs.

- [x] In the library, carry explicit exempt VAT and its reason through draft input, form mapping, calculation, VAT breakdown and both XML writers. Preserve the existing `InvoiceInput` contract.
- [x] Keep the legacy BeInX default mapping at the form boundary. Distinguish exempt VAT from zero-rated VAT and other categories. Never infer an exemption from the rate alone or rewrite imported declarations.
- [x] Test standard VAT, exemption, missing exemption details and unsupported combinations. Compare amounts, category and reason after UBL and CII round trips.
- [x] Pack a uniquely versioned prerelease and pin it in [beinx.shared.csproj](src/beinx.shared/beinx.shared.csproj) for integration testing. Record the version and fixture results before changing application behavior.

**Done when** the library tests and unchanged BeInX tests pass against the same package, including [CanMapNoTaxDto](tests/beinx.Tests/Zugferd.Tests.cs) and the [large invoice storage test](tests/beinx.Tests/StorageTests.cs). The new form calculation also passes both cases directly.

## 2. Calculate new invoices through the annotated form

- [x] Route new and copied invoices through `InvoiceForms.Calculate(dto)` on save. Exclude invoices with declared totals, VAT breakdowns or line amounts. Include line-only declarations in the guard, which currently checks only header totals and taxes.
- [x] Copy the calculated amount due into `PayableAmount`. Keep derived declarations out of the editable DTO so reopening a saved invoice does not lock its lines. Reuse the snapshot within the operation and discard it after input changes.
- [x] Keep [autosave](src/beinx.shared/DraftCoordinator.cs) independent of calculation. Empty lines, unfinished parties and missing dates must survive reload. Show actionable diagnostics on save without clearing pending edits.
- [x] Compare both calculation paths in tests. Cover €100 at 19%, €0.50 at 1% rounded to €0.51, exempt VAT, fractional hours, payment codes 30 and 58, and a missing buyer reference. Check target-specific requirements separately.

**Done when** new invoices remain editable through save, reload and copy. [Invoice list and dashboard projections](src/beinx.db/Services/InvoicesRepository.cs) retain exact cents for amount due, net and gross. Existing JSON, dates and local time inputs survive round trips.

## 3. Preserve imported invoices through edits

- [x] Use `InvoiceReader.ReadModel` on original UBL and CII, including XML extracted from PDFs, in [InvoiceImportComponent](src/beinx.web/InvoiceImportComponent.razor.cs). Keep local source validation, distinguish mapping errors from invalid XML and retain the existing JSON import checks. Use the current explicit 2.3.3 EN16931 source for the legacy ZUGFeRD workflow when the legacy API explicitly identifies its source. The UI now follows step 5.
- [x] Open the snapshot with `InvoiceForms.Open(original, mapper.FromXml, mapper.ToXml)` using `BlazorInvoiceMapper`. Apply edits with `Build()`. Keep the original and pending edits on failure. Never recalculate imports through a draft.
- [x] Prove the saved DTO can reconstruct the accepted snapshot after reload and backup restore. Where it cannot, retain the original facts and source target in a backward-compatible, versioned payload before enabling that import. Block lossy saves. Keep older records readable without a bulk rewrite.
- [x] Retain repository checks against stale drafts and changes to locked fields, even when the total is unchanged. Test reference, first-note and attachment edits, hidden fields, repeated notes, prepayments, rounding and a fully paid invoice with zero due.

**Done when** all 32 standard UBL fixtures retain their declarations and the same nine [CII previews](tests/beinx.Tests/InvoiceImportValidationTests.cs) succeed. An unavailable preview leaves a valid UBL import usable. Reopening an edited invoice preserves every untouched field.

## 4. Migrate validation, conversion and export

- [x] Move [InvoiceConversion](src/beinx.shared/InvoiceConversion.cs) checks to `InvoiceModel`. Preserve the existing single VAT group, payment, adjustment and balance restrictions. Keep the EUR, HUR and single hourly rate checks for PDF output.
- [x] Use `InvoiceMetadata.For(target)` for editor feedback. Map diagnostics to fields with localized messages, rule IDs and paths. Keep previews responsive and run full XML validation on explicit validation and semantic export.
- [x] Use `InvoiceWriter.Export` in [InvoiceService](src/beinx.db/Services/InvoiceService.cs) and [ZugferdMapper](src/beinx.db/Services/ZugferdMapper.cs) with `InvoiceTargets.XRechnung.V302.Ubl` and `InvoiceTargets.Zugferd.V233.En16931`. Validate the final XML after attachment changes and embed the exact checked CII in PDF/A-3.
- [x] Keep the unchecked serialization path for 3.0.2 UBL and 2.3.3 CII when `ExportValidate` is disabled. Require local validation for 2.6. Test both settings and the optional remote UBL validator. Never send data remotely by default.
- [x] Exercise XML, PDF, ZIP and PDF/A-3 with finalization on and off. Compare persisted amounts and currency before finalizing. Preserve the existing finalized UBL bytes and hash for historical records. Verify which bytes are archived for each new export.

**Done when** failed conversion, validation or balance checks cannot finalize an invoice. PDF totals agree with XML and stored values. All supported workflows run offline with local settings.

## 5. Offer ZUGFeRD 2.6 EN16931 as an opt-in target

- [x] Add a release selector for export. Keep existing settings on 2.3.3. Recheck the same snapshot when switching targets and retain incompatible values.
- [x] Handle shared identifiers on import. When `ReadModel` returns `INV-AMBIGUOUS`, show the candidate releases and request explicit selection unless the source release is already known. Record the choice separately from the export target.
- [x] Test both releases with matching XML and PDF fixtures, unsupported fields, blocked downgrades and switching back after a failed export. Verify PDF/A-3 metadata and attachment conventions before enabling 2.6 PDF output.
- [x] Update the README, validation guide, localized settings and release notes with supported operations and remaining limits.

**Done when** both releases work independently offline, existing installations retain their defaults and no failed conversion silently changes the selected release.

## Verification

Run the following from the BeInX root with the pinned package restored. Use the [local package instructions](docs/zugferd-validation.md#local-development-package) with the chosen prerelease version. Keep the standard fixture directory enabled so the preview test runs.

```powershell
$env:BEINX_UBL_SAMPLES = (Resolve-Path ../pax.XRechnung.NET/src/pax.XRechnung.NET.tests/Resources/standard).Path
dotnet build src/src2.sln -c Release
dotnet test tests/beinx.Tests/beinx.Tests.csproj -c Release
node --test scripts/service-worker.test.cjs
```

Follow the [browser and PDF test setup](CONTRIBUTING.md#sqlite-and-browser-tests) for Playwright, the PDF renderer and offline Release publishing. Exercise draft recovery after locking, backup restore, import, editing, export and finalization. Record fixture names, package version, failures and skipped checks for each milestone.

## Verification record · 12 December 2026

All steps used the local `0.6.0-beinx.2` package for BeInX and the corresponding library source. See [build instructions and export behavior](docs/zugferd-validation.md).

| Step | Evidence |
|---|---|
| 1 | Release tests passed for the core library (385) and MCP (24). All 70 existing BeInX tests passed before the application migration. NuGet reported NU5123 on long vendor schema paths. Packing and restore succeeded. |
| 2 | [Calculation tests](tests/beinx.Tests/SemanticInvoiceTests.cs) and [storage tests](tests/beinx.Tests/StorageTests.cs) cover fractional hours, rounding, 30 and 58, exemption, large cent amounts, independent autosave and editable saved invoices. |
| 3 | [Import tests](tests/beinx.Tests/InvoiceImportValidationTests.cs) compared complete snapshots for all 32 standard UBL invoices after JSON reload. The same nine CII previews succeeded. A prepaid invoice retained a zero balance, edits and its original XML after SQLite backup restore. |
| 4 | Release build passed with no warnings. All 92 BeInX tests passed, including every export mode with finalization on and off, archive preservation and a local simulation of remote validator failure. All 54 PDF tests passed with the local veraPDF CLI. All three service worker tests passed. |
| 5 | All 34 Chromium tests passed against the root Release publish. Both offline PDF export and reimport tests also passed at `/BeInX/`. Extracted XML from all four PDFs validated against the chosen release with €119.00 due. veraPDF 1.30.4 passed all four files as PDF/A-3b. A standalone BT-83 fixture blocked downgrade and remained exportable in 2.6. |

The standard fixture filenames use the suffix `-INVOICE_ubl.xml`. The tested IDs were 01.01a through 01.15a, 01.17a through 01.21a, 02.01a through 02.06a and 03.01a through 03.06a. CII previews succeeded for 01.01a, 01.02a, 01.03a, 01.06a, 01.07a, 01.13a, 01.14a, 01.15a and 02.06a.

During verification, the numeric loopback URL failed 11 WebAuthn tests. Use `localhost` for the virtual passkey suite. The incompatible-backup test now verifies rejection of an unset date and seeds the historical invalid payload at the isolated test storage boundary. The final suites had no skipped or failed tests.
