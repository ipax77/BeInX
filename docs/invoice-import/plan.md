# BeInX invoice import

People importing an invoice should know which XML and PDF files BeInX accepts before they choose a file. After selection, they should see whether they can import the invoice and what needs attention.

## In scope

- Show supported formats beside the file picker, including hybrid PDFs such as ZUGFeRD and Factur-X.
- **Only import PDFs with supported embedded invoice XML.** If the PDF has no invoice XML, explain what is missing and suggest selecting the invoice XML or a hybrid PDF.
- Use miPDFlib 1.11.0 to check whether key values from the XML being imported appear in the visible PDF text.
- Show the import decision and validation messages together. Keep XML validation errors separate from PDF comparison findings.
- **Show a plain-language summary with expandable technical details.** Keep errors, warnings and the next action visible even when the details are closed.
- **Require explicit confirmation for PDF consistency warnings.** Show the affected fields and expected XML values. Keep Import disabled until the user acknowledges the warnings for this invoice.
- **Require explicit confirmation when PDF comparison is unavailable.** Explain that BeInX could read the XML but could not compare it with the visible invoice. This keeps older invoices usable.

## When import is available

| Result | Import action |
| --- | --- |
| The XML fails validation or BeInX cannot open the invoice for editing. | Block import and explain why. Confirmation cannot bypass this check. |
| The invoice is importable and the PDF check found all the values it looked for. | Allow import without confirmation. |
| The invoice is importable and the PDF check could not find one or more values. | Require confirmation before importing the embedded XML. |
| The invoice is importable but the PDF check could not run on the selected XML. | Show “PDF comparison unavailable” and require confirmation before importing the embedded XML. |

Confirmation applies only to the current invoice and its comparison result. Resetting the form or replacing the input clears it. Verify both confirmation cases, including switching directly from one PDF to another. Standalone XML and BeInX JSON have no PDF comparison step.

## Import screen

[Try the interactive mockup](./review.html). Use the example selector to simulate a file selection. The mockup uses sample data and never saves an invoice.

1. List XRechnung UBL XML, ZUGFeRD EN 16931 XML, hybrid PDFs and BeInX JSON beside the file picker. Include the 5 MiB limit and keep the option to paste XML or JSON.
2. Show whether the invoice is ready, needs review or is blocked. Explain the reason and what to do next. For example, “We could not find the amount due (€109.00) in the PDF text. Check the original invoice.”
3. Keep [validation details](../../src/beinx.web/ValidationResultComponent.razor) collapsed by default. Expanding them reveals severity, rule codes, original messages, XML paths and any exception details. Opening or closing the details must leave the warnings and confirmation state unchanged.
4. Put the confirmation checkbox and Import button near the summary. Keep the existing JSON and XML previews below the decision. The mockup uses a single excerpt to illustrate placement.

## What BeInX can check

The [import screen](../../src/beinx.web/InvoiceImportComponent.razor) already accepts XML, BeInX JSON and PDF files. The [import logic](../../src/beinx.web/InvoiceImportComponent.razor.cs) validates the extracted XML before allowing import.

`FacturX.CheckConsistency` looks for values anywhere in the PDF text. A missing value can indicate a difference, unusual formatting or a scan without readable text. Finding every value does not guarantee that each appears in the right field.

| Example | What the user can be told |
| --- | --- |
| The PDF has no embedded invoice XML. | This PDF cannot be imported. Choose a hybrid PDF or the invoice XML. |
| The XML amount due is €109 and the check cannot find it. | We could not find €109 in the PDF text. Review the amount due. |
| BeInX can read the XML but miPDFlib selects another attachment or none. | PDF comparison is unavailable for the selected XML. |

The [attachment reader](../../src/beinx.pdf/InvoiceAttachment.cs) supports legacy `invoice.xml` files and associated files. miPDFlib can select a different attachment. Only show comparison results for the same XML BeInX will import. The [existing PDF tests](../../tests/beinx.Tests/MiPdfTests.cs) cover these legacy cases.

## Implementation order

The [PDF project](../../src/beinx.pdf/beinx.pdf.csproj) and [browser tests](../../tests/beinx.PlaywrightTests/beinx.PlaywrightTests.csproj) already reference miPDFlib 1.11.0. Keep inspection and validation local so the import flow still works offline.

### 1. Verify that BeInX checks the XML it will import

Start in [InvoiceAttachment.cs](../../src/beinx.pdf/InvoiceAttachment.cs) and [MiPdfTests.cs](../../tests/beinx.Tests/MiPdfTests.cs). Open the PDF once. Keep the current attachment search, including catalog associated files, strict UTF-8 decoding and the priority of `invoice.xml`, `factur-x.xml`, then `zugferd-invoice.xml`.

Compare the selected payload with `FacturX.GetInvoiceXml(pdf)` before using `FacturX.CheckConsistency(pdf)`. Account for the optional UTF-8 byte order mark. If the checker selects different XML, finds none or fails after extraction, report comparison unavailable. Never substitute another attachment. A missing or unreadable invoice remains an import error.

**Verify** with a matching hybrid PDF, a PDF missing a unique payment reference, the [legacy fixture](../../tests/beinx.Tests/Fixtures/legacy-invoice.pdf), a catalog-only attachment and two conflicting attachments. Check the selected XML and comparison result independently.

### 2. Carry the inspection result through validation

Add a structured inspection method to [IPdfJsInterop](../../src/beinx.shared/Interfaces/IPdfJsInterop.cs) and [PdfJsInterop](../../src/beinx.pdf/PdfJsInterop.cs). Keep `GetXmlString` for existing callers. Update the test doubles in [PdfPreviewTests](../../tests/beinx.Tests/PdfPreviewTests.cs) and [ZugferdValidationTests](../../tests/beinx.Tests/ZugferdValidationTests.cs).

Return the selected XML, extraction status, comparison status and findings. Copy each finding’s business term, name and XML value into a shared type. Keep miPDFlib types inside the PDF project. An empty list alone cannot distinguish a completed check from an unavailable one.

In [InvoiceImportComponent.razor.cs](../../src/beinx.web/InvoiceImportComponent.razor.cs), associate the inspection with the active input. Separate clearing the previous input from starting XML validation. Preserve findings through `ValidateXml`, `SelectSource` and `AcceptSource`. Ignore late results from replaced inputs.

**Verify** in [InvoiceImportValidationTests](../../tests/beinx.Tests/InvoiceImportValidationTests.cs) that choosing ZUGFeRD 2.3.3 or 2.6 preserves the warning and selected release. Confirm that replacing the PDF with pasted XML discards the old findings.

### 3. Enforce the import decision before saving

Use one eligibility check in both the button and `Import()`. Require completed validation, a supported editable invoice, a resolved source and any required confirmation. Block submission while loading or saving. Clear confirmation on reset, replacement or a changed review result.

Check eligibility before calling [ImportInvoice](../../src/beinx.db/Services/InvoiceService.Import.cs), which can create party and payment records before saving the invoice. Preserve the existing XML and JSON validation paths. A missing alternate preview alone must leave a valid invoice importable.

**Verify** by calling the handler directly with a recording invoice service. Assert zero calls while blocked, one call after confirmation and zero additional calls when another invoice replaces it without fresh confirmation.

### 4. Present the decision and localize the messages

Update [InvoiceImportComponent.razor](../../src/beinx.web/InvoiceImportComponent.razor) using the layout above. Show persistent guidance for unsupported files, unreadable PDFs, missing XML and validation failures. Keep the source chooser when needed. Wrap the existing validation component in an expandable section on this screen so other pages keep their layout.

Add English, German, Spanish and French strings to [InvoiceLoc.csv](../../src/beinx.locbuilder/Resources/InvoiceLoc.csv). Use the business term to label each finding and preserve the expected XML value. Render messages as text. Regenerate the resources with the [localization generator](../../src/beinx.locbuilder/Program.cs).

**Verify** that each language shows the decision, reason and required action without opening details. Check keyboard navigation, long values and narrow screens. Expanding technical details must preserve confirmation.

### 5. Exercise the full browser flow

Extend [InvoiceTest.cs](../../tests/beinx.PlaywrightTests/InvoiceTest.cs). Keep the existing Classic, Minimal and Studio export and reopen cases. Use deterministic examples for a clean comparison and for warnings. Assert the expected outcome for each fixture before clicking Import. Test the actual save and reopen the saved invoice to verify its source release, amount and payment reference.

**Verify** the following cases in the component or browser, with PDF extraction tests from step 1. Repeat the hybrid flow in the published PWA offline. Update the [validation guide](../zugferd-validation.md) and [PDF documentation](../../src/beinx.pdf/README.md) to describe the confirmation rules.

## Acceptance tests

| Input or action | Expected result |
| --- | --- |
| Open Import before choosing a file | Supported formats, the PDF requirement, the 5 MiB limit and paste options are visible. |
| Select an ordinary PDF, corrupt file, unsupported extension or file over 5 MiB | Show the specific problem and next action. No previous invoice remains importable. |
| Select a hybrid PDF with invalid XML or a valid but unsupported invoice | Explain validation or editing limitations. Confirmation cannot enable import. |
| Select valid XML shared by two ZUGFeRD releases | Wait for a source choice. Preserve the selected release and original XML without changing settings. |
| Import a supported hybrid PDF with no findings | No confirmation is needed. The saved invoice uses the embedded XML. |
| Omit a payment reference from visible text or use a PDF without searchable text | Show the missing values as warnings. Checking the box enables import and unchecking it disables import again. |
| Load valid legacy XML the checker cannot read, or a PDF where the checker selects a different attachment | Show comparison unavailable. Require confirmation and import only the XML selected by BeInX. |
| Reset after confirming, replace a confirmed file or switch files during a check | Clear confirmation. Late results cannot change the new invoice or enable Import. |
| Upload or paste supported XML and BeInX JSON | Keep existing validation and preview behavior without a PDF prompt. Run the 32 standard UBL samples and retain the nine expected CII previews. |
| Expand and collapse diagnostics | Summary, warnings and confirmation stay visible. Rule codes, paths and original messages are available on demand. |

## Verification commands

Run from the BeInX root after implementation. The sample path assumes the sibling checkout of pax.XRechnung.NET. Run the generator from its own directory because it resolves output paths from there.

```powershell
Push-Location src/beinx.locbuilder
try { dotnet run } finally { Pop-Location }
git diff -- src/beinx.locbuilder/Resources/InvoiceLoc.csv src/beinx.loc

$env:BEINX_UBL_SAMPLES = (Resolve-Path ../pax.XRechnung.NET/src/pax.XRechnung.NET.tests/Resources/standard).Path
dotnet build src/src2.sln -c Release
dotnet test tests/beinx.Tests/beinx.Tests.csproj -c Release --no-build
dotnet build tests/beinx.PlaywrightTests/beinx.PlaywrightTests.csproj
dotnet run --project src/beinx.pwa --launch-profile http
```

With the app running, use a second terminal at the BeInX root. Follow the [browser setup](../../CONTRIBUTING.md#sqlite-and-browser-tests) if Chromium is missing.

```powershell
$env:BEINX_URL = 'http://localhost:5150/'
dotnet test tests/beinx.PlaywrightTests/beinx.PlaywrightTests.csproj --no-build
```

For the offline check, follow the [published PWA instructions](../../src/beinx.pdf/README.md#behavior-and-verification) with `BEINX_OFFLINE=1`. Record the fixture, language, release, actual comparison outcome and any skipped checks.

## Implementation verification

The Release build and PWA publish succeeded with miPDFlib 1.11.0. All 188 BeInX tests passed with the UBL sample directory enabled. Both service worker tests and all 10 targeted Chromium cases passed. Browser testing focused on the invoice import flow, including offline export and reopen.

| Fixture | Observed result |
| --- | --- |
| Classic (ZUGFeRD 2.3.3), Minimal and Studio (ZUGFeRD 2.6), English | The preview and exported PDF showed the buyer reference without adding it to the invoice note. All three offline imports were ready without confirmation. |
| Classic, Minimal and Studio, 110-character buyer reference (BT-10) | The entire reference wrapped within the page margins. miPDFlib reported no findings. |
| Classic, Minimal and Studio, empty buyer reference | The layouts omitted the label and preserved the original spacing. The hybrid files passed the consistency check. |
| Blank PDF page with valid CII and payment reference REF-9342 | The warning survived switching releases. Replacing the attachment with legacy invoice.xml required fresh confirmation for an unavailable check. The saved invoice retained release 2.3.3, €119.00 and REF-9342. |
| UBL named factur-x.xml | The checker can return zero findings without checking UBL. BeInX checks the CII root before comparison and reports this case as unavailable. |
| Ordinary PDF on a 375 px screen | English, German, Spanish and French showed a blocking explanation without horizontal overflow. |
