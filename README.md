[![.NET](https://github.com/ipax77/BeInX/actions/workflows/dotnet.yml/badge.svg)](https://github.com/ipax77/BeInX/actions/workflows/dotnet.yml)

# BeInX
**Blazor eInvoice XRechnung App**

BeInX is a lightweight, open-source application designed to create, manage, and export simplified e-invoices for freelancers in compliance with the XRechnung and ZUGFeRD standards. It runs locally and completely offline as Progressive Web App (PWA).

<img src="images/beinx_inv.png" alt="BeInX invoice editor with the Classic PDF preview beside the invoice fields" />

[View the full one-page Classic invoice](#classic-invoice-example)

## BeInX on GitHub Pages (Installable PWA)

BeInX is available as a fully **functional Progressive Web App (PWA)** hosted on GitHub Pages:

👉 [https://ipax77.github.io/BeInX/](https://ipax77.github.io/BeInX/)

BeInX can be used directly in your browser or installed as a PWA on Windows, macOS, Linux, Android, or iOS.
After installation, BeInX works offline. It keeps your data in a local [SQLite](https://github.com/b-straub/SqliteWasmBlazor) database in the browser's Origin Private File System (OPFS). Use one BeInX tab at a time. Clearing site data can remove your database.

## Finding and protecting invoices

- Search by invoice number, buyer, seller, buyer reference, document reference or line item. Combine the text search with payment status, year and **Advanced filters** for dates, amount, currency, origin and finalization. Amounts use the invoice currency without conversion.
- On first launch, close older tabs and leave BeInX open while it copies and verifies IndexedDB records in batches. If interrupted, reopen BeInX to retry. Check the migrated records and save a backup before selecting **Delete old copy**. The original stays unencrypted until you confirm deletion. An old invoice is marked finalized only if the stored record contains finalization data.
- Under **Settings → Browser storage**, check estimated usage and whether the browser granted persistent storage. You can request persistence again. If storage is low, free space without clearing BeInX site data. Keep an external backup even when persistence is granted.
- Select **Encrypt** in the header to protect the local database with a WebAuthn PRF-compatible passkey. Save a recovery backup first. Use **Lock** to lock immediately. BeInX also locks on reload and after 30 minutes of inactivity. You can disable encryption in Settings after unlocking.
- BeInX saves drafts locally as you type. Open **Unfinished drafts** on the dashboard or edit the same record and choose **Resume draft** or **Discard draft**. Opening a page never redirects you to a draft. Each record has its own draft, plus one slot for a new record of each type.
- When cancelling or leaving an editor with changes, choose **Keep draft**, **Discard draft** or **Stay**. Keeping a draft leaves the saved invoice or contact unchanged. Finish or cancel an open invoice line before saving or exporting. If export fails after a successful save, you can retry the export.
- Autosave runs after a half-second pause or every three seconds during continuous typing. A sudden shutdown may lose changes that have not reached storage. Manual and idle locks allow up to five seconds to finish saving and locking. If BeInX warns after unlocking, check the most recent edits. Backups wait for pending drafts and stop if a draft cannot be saved.
- Under **Settings**, **Backup** downloads a portable `.json.gz.txt` file for a plain database or an encrypted `.eds` file for an encrypted database. Keep backups outside browser storage. The encrypted file requires the matching passkey on the same relying-party domain. BeInX cannot reset your passkey.
- **Download plaintext backup** creates a recovery copy anyone can read. Keep it somewhere secure. If you lose your passkey, restore that file in a fresh browser profile. Encryption does not cover previously downloaded files, the old IndexedDB copy or exported invoices.
- **Restore** accepts complete BeInX backups, including older IndexedDB dumps. For portable backups, review the counts and confirm replacement. This keeps the current encryption mode. Both the portable file and expanded JSON must fit within 256 MiB each.
- For an encrypted restore, save the offered safety copy first. BeInX needs extra local space for the incoming file and a temporary copy of your current database. After the page reloads, select **Continue with passkey** and use the backup’s passkey. A successful restore replaces both the database and passkey binding. If replacement fails or is interrupted, reopen BeInX to recover the original. If recovery is blocked, keep your safety copy, close other tabs and retry without clearing site data.

## Supported Languages
* English
* German
* Spanish
* French

## Limitations
* New invoices support **one VAT category** and **credit transfer** (30 or 58). Enter the account identifier and use the account name field for the account holder. Review older entries previously labelled “Bank Name”.
* For exempt invoices choose category `E`, enter 0% and supply the exemption reason. The existing `S` and 0% combination retains the German small-business default. Incomplete invoices can be recovered through autosave. Saving checks the date, parties, lines and amounts.
* **Settings → Export Options** defaults to ZUGFeRD 2.3.3 EN16931. Select 2.6 to use its rules for ZUGFeRD PDF export, editor preview and validation. When importing XML or PDF, choose the sender’s release if prompted. Both versions use the same XML identifier.
* Imported XML is retained inside invoice JSON and backups to preserve fields outside the editor. These files can contain the original values and attachments even after edits. Share the intended export instead of the working JSON.
* PDF output is designed for **time-based services** in EUR with one hourly rate (HUR). BeInX disables unsupported PDF and ZUGFeRD conversions, including multiple VAT groups, adjustments, prepayments and rounding. Select XML in Settings to export supported UBL data without a PDF.
* When an invoice includes declared totals, the editor locks its lines, type, currency and tax settings. You can change the buyer reference or first note and keep the declared breakdown, other notes and balance. Copying keeps the parties, VAT defaults and a single selected bank transfer account. The new draft starts without references or lines. You can preview an empty EUR draft with zero totals. Check the account, enter a new buyer reference and add lines before exporting.
* The invoice list, sorting and amount filters use the amount due (BT-115). Dashboard totals use net after adjustments (BT-109) or gross including VAT (BT-112). Marking an invoice paid changes its status separately.
* UBL contains dates only for line periods. Times in the editor help calculate hours locally. Keep the original file if you need to retain data outside the supported mapping.
* A legal name is required. Trading names are optional. Without an explicit electronic address, BeInX uses a valid contact email with scheme EM. Changing contact email leaves a separately entered address unchanged. For a seller without a trading name, specify a contact point.
* Review older tax numbers before exporting. In legacy BeInX JSON without `PartyTaxSchemes`, the old `CompanyId` is read as a local tax number. Enter a legal registration ID separately if applicable. VAT registration has its own field.

See [mapping and validation limits](docs/zugferd-validation.md) for the distinction between preserving imported fields and editing them.

## ⚠️ Important Legal Disclaimer

This application, "Blazor eInvoice XRechung App," is provided as open-source code for informational and demonstration purposes only.

**By using this software, you agree to the terms outlined in our [DISCLAIMER.md](./DISCLAIMER.md) and [LICENSE](./LICENSE) files.**

**We accept no liability for financial losses or compliance issues related to the use of invoices generated by this application.**

# Contributing

We welcome contributions! If you're interested in helping improve BeInX, please read the [contributing guidelines](./CONTRIBUTING.md) before getting started.

# Privacy Policy
BeInX does not collect or transmit any personal data. See our full [privacy policy](./PRIVACY_POLICY.md) for more information.

# Invoice PDF layouts

BeInX uses [beinx.pdf](src/beinx.pdf/README.md) for previews, exports and
invoice extraction. **Classic** (default) shows service times below each
description. **Minimal** has separate start, end and duration columns.
**Studio** adds a customizable color banner and an optional wave pattern.
All three layouts support toggling page numbers. Choose a layout
under **Settings → Export Options → PDF layout**. Expand **Preview selected
layout** to see a sample invoice before selecting **Save**.
The selection applies to previews, PDF downloads, PDFs included in ZIP
files or embedded in XML, and ZUGFeRD invoices.

Enable **Show payment QR code** in the same settings to add a SEPA transfer
code to any layout. It is off by default. BeInX generates the code offline
for unpaid EUR invoices with a positive balance, an account holder and
valid bank details. It uses the payment reference or, if blank, the invoice
number. Check the recipient and amount in your banking app before paying.

To try it, save the setting and select **Create Sample Invoice**.

## Classic invoice example

The invoice shown in the editor above uses the **Classic** layout with
page numbers and the optional SEPA QR code enabled. Both this invoice
and the app’s sample use an EPC example account for scanning only.
**Do not send a payment.**

<a href="images/beinx_classic.png"><img src="images/beinx_classic.png" width="760" alt="Full Classic invoice with three time-based services, VAT, a total of €1,190, payment details, a sample QR code and the seller’s contact information" /></a>

# Change Log

<details open="open"><summary>v0.7.1</summary>

>- Choose **Classic** (default), **Minimal** or **Studio** in Settings. Preview each PDF layout, toggle page numbers and customize Studio’s banner color and wave pattern.
>- Add an optional seller subtitle and bank name to invoice PDFs. Enter the bank name separately from the account holder.
>- Add optional SEPA payment QR codes to all three layouts for unpaid EUR invoices. New sample invoices use EPC example bank details so you can test scanning.
>- Hide start and end times in PDFs when both are midnight. Keep the service dates and billed duration visible.
>- Use miPDFlib for offline PDF previews, exports and embedded invoice extraction.
>- Keep the selected bank transfer account when copying an invoice. The copy starts without references, payment instructions or line items. Empty EUR drafts now show zero totals in the PDF preview.
>- Autosave separate drafts for invoices, buyers, sellers and payment details. Resume or discard them from **Unfinished drafts** on the dashboard.
>- Recover unfinished invoice lines, incomplete numbers and changes to buyers and sellers after a reload. Backups wait for pending draft saves.
>- Fix language switching and restore the saved language on startup.

</details>

<details><summary>v0.7.0</summary>

>- **Breaking change** — Invoice quantities, prices, VAT rates, balances, invoice list amounts and dashboard totals now use `decimal` instead of `double`. Use decimal literals such as `19.0m` in custom code. SQLite stores amounts in cents.
>- Use the semantic invoice API from [pax.XRechnung.NET 0.5.0](https://www.nuget.org/packages/pax.XRechnung.NET/0.5.0) for XRechnung 3.0.2 and ZUGFeRD. Calculate new invoices from drafts and preserve the original XML and declared amounts when editing or restoring imported invoices.
>- Add optional ZUGFeRD 2.6 EN16931 support with local validation. If an imported invoice could match multiple releases, BeInX asks which one to use.
>- Embed `factur-x.xml` and Factur-X metadata in new hybrid PDFs. Archive the embedded CII when finalizing a hybrid invoice. Existing archives remain unchanged.
>- Distinguish legal and tax identifiers, check conversion totals before export, and update the localized form help and PDF renderer.
>- Move local storage to SQLite with [SqliteWasmBlazor v0.9.5-pre](https://github.com/b-straub/SqliteWasmBlazor). BeInX copies and verifies IndexedDB data on first launch and keeps the original unencrypted copy until you confirm deletion.
>- Search invoice numbers, parties, references and line items. Filter by issue date, amount, currency, origin and finalization status, and sort by amount.
>- Add optional passkey encryption with manual locking and automatic locking on reload or after 30 minutes of inactivity.
>- Add encrypted `.eds` backups and optional plaintext recovery copies. Preview record counts before replacing data from a complete IndexedDB backup.
>- Preserve active draft fields on lock, recover interrupted encrypted restores and show migration progress and browser storage status. See the [SQLite pilot checks](docs/sqlite-readiness-v0.7.0.md).
>- Save the XML and hash when finalizing invoices and include all invoices in dashboard statistics, even for years with more than 10,000 invoices.
>- Fix offline loading on GitHub Pages and update MessagePack to v3.1.9.

</details>

<details><summary>v0.6.1</summary>

>- Update pax.XRechnung.NET to v0.3.4 and pax.BlazorChartJs to v0.9.2
>- Update bundled Chart.js to v4.6.2 while preserving offline chart loading
>- Update ZUGFeRD-csharp, CsvHelper, MSTest, and Playwright; adapt localization generation and chart configuration to the updated APIs
>- Keep .NET 10 and use the MSTest 4-compatible Playwright integration

</details>

<details><summary>v0.6.0</summary>

>- Add a tax-exclusive toggle for dashboard statistics
>- Version db and PDF JavaScript bundles from their npm packages and preserve offline loading of versioned scripts
>- Improve PDF preview and generation performance, font caching, and PDF/A-3 attachments
>- Add local ZUGFeRD XML validation before PDF/A-3 export when validation is enabled
>- Improve ZUGFeRD XML structure and rounded invoice totals
>- Limit PWA language resources to the supported English, German, Spanish, and French cultures
>- Update npm dependencies for the db and PDF projects; bump beinx.db to v1.0.3 and blazor-invoice-pdf to v1.3.1

</details>

<details><summary>v0.5.5</summary>

>- Update ZUGFeRD-csharp to v18.0.0
>- Use the ZUGFeRD 2.3 Comfort/EN16931 profile for PDF/A-3 exports and preserve the seller CompanyId
>- Improve ZUGFeRD mapping memory and CPU efficiency

</details>

<details><summary>v0.5.4</summary>

>- Add c/o address line

</details>

<details><summary>v0.5.3</summary>

>- Update ZUGFeRD-csharp v18.0.0-beta2
>- Using basic ZUGFeRD-csharp format (ZUGFeRDVersion.Version23, Profile.Basic, ZUGFeRDFormats.CII)

</details>

<details><summary>v0.5.2</summary>

>- Improved mobile responsiveness.
>- Refined collapsed navigation menu behavior.

</details>

<details><summary>v0.5.1</summary>

>- Add Sample Invoice

</details>

<details><summary>v0.5.0</summary>

>- Rewrite as Progressive Web App using local IndexedDb

</details>

