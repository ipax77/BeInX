# BeInX v0.7.0 SQLite performance and production readiness

Assessment from 12 December 2026 comparing IndexedDB v0.6.1 (`840d5fe`) with
SQLite v0.7.0 (`0fb9567`) using SqliteWasmBlazor `0.9.5-pre`.

**Keep SQLite and run a limited pilot with verified backups.**
With 2,000 invoices, invoice-number searches were about 13 times faster and
page changes about 4.5 times faster. Reopening the invoice list took an extra
0.44 seconds. These measurements predate the readiness fixes below. The new
migration uses additional verification passes, so its startup time needs a
fresh benchmark. General rollout still depends on physical-device recovery and
larger archive tests.

## What users will notice

With 100 invoices, both versions felt responsive once open. The difference
became more noticeable with larger collections and attachments. SQLite also
lets users search parties, references and line items and filter by date,
amount, import status and finalization alongside year and payment status.
Only invoice-number searches were timed.

| Dataset | Operation | IndexedDB v0.6.1 | SQLite v0.7.0 |
| --- | --- | ---: | ---: |
| 100 invoices | Warm reload | 461 ms | 895 ms |
| 100 invoices | Search | 11.4 ms | 8.2 ms |
| 100 invoices | Change page | 31.5 ms | 27.7 ms |
| 2,000 invoices | Warm reload | 555 ms | 994 ms |
| 2,000 invoices | Search | 106.3 ms | 8.0 ms |
| 2,000 invoices | Change page | 125.9 ms | 28.2 ms |
| 250 invoices with attachments | Warm reload | 559 ms | 1,537 ms |
| 250 invoices with attachments | Search | 83.2 ms | 10.6 ms |
| 250 invoices with attachments | Change page | 103.3 ms | 26.9 ms |

### First launch with existing data

The first SQLite launch copies and verifies the old IndexedDB records. Each
time below is a single measurement from navigation to the first 50 visible
rows, including application startup and, for SQLite, migration.

| Existing invoices | IndexedDB v0.6.1 | SQLite v0.7.0 |
| --- | ---: | ---: |
| 100 | 0.66 s | 1.76 s |
| 2,000 | 0.77 s | 3.91 s |
| 250 with attachments | 0.76 s | 7.40 s |

The original IndexedDB copy remains unencrypted until the user separately
confirms deletion. BeInX displays a warning while it remains. New changes
go to SQLite, so the old copy becomes stale.

### Encryption after unlock

| Operation with 2,000 invoices | Plain SQLite | Encrypted SQLite |
| --- | ---: | ---: |
| Search | 8.0 ms | 8.5 ms |
| Change page | 28.2 ms | 31.5 ms |

The differences were small in this run. The test used a virtual passkey and
excluded registration, database conversion and unlock time. Users must unlock
again after reloading or after 30 minutes of inactivity. BeInX supports one
active database tab at a time.

## How the measurements were taken

- Both Release builds ran locally on the same machine in isolated headless
  Chromium 159.0.8154.6 sessions. Each started with the same synthetic IndexedDB
  records for its dataset, with two line items per invoice.
- Each simulated attachment contained 128 KiB of repetitive Base64 text.
  Real PDFs can have very different compression, storage and memory costs.
- Warm reloads are medians of three navigations after the service worker was
  ready. The timer stopped when 50 rows appeared and the loading spinner cleared.
- Search and pagination are medians of seven unique invoice-number searches
  and five alternating next/previous page changes after one warm-up per action.
  Timing ran from the button click to the updated results with the spinner gone.
- These figures describe one desktop environment. Mobile performance, mixed
  filters, large real-world archives and physical passkey prompts remain unmeasured.

## Production risks and release checks

The original assessment ran 46 .NET tests, 12 Chromium Playwright tests and
3 service-worker tests. A separate idle-lock reproduction identified the
focused-field loss. The following changes are included in v0.7.0.

After the fixes, all 49 .NET tests, 26 Chromium Playwright tests, six Firefox
storage tests and three service-worker tests passed. The published Release
build also passed offline invoice reading and virtual passkey unlock at both
`/` and `/BeInX/` on localhost. Four encrypted backup and recovery scenarios
passed separately against the published `/BeInX/` build.

### 1. Draft preservation

Manual and idle locks commit the focused field before disabling the form.
The [draft coordinator](../src/beinx.shared/DraftCoordinator.cs) orders writes
and clears. BeInX waits up to five seconds for writes and locking. If a write
fails or stalls, BeInX locks and warns after unlock that recent edits may be
missing. Only the warning flag goes into session storage.

The editor captures text during input, waits 500 ms after typing stops and
requests a write within three seconds during continuous typing. Hiding the
document triggers a best-effort flush. A sudden shutdown can still interrupt
a pending write. Backups flush before reading the database or closing worker
handles. A failed flush stops the backup.

Each editor uses the exact record key. Saving or deleting a record removes its
draft in the same transaction. Copy, sample and import operations leave unrelated
drafts alone. Optional line and seller logo data travel in the existing draft
payload. The dashboard lists recoverable work without redirecting the user.

The browser regression enters an IBAN and account name, leaves the cursor
in the name, locks and unlocks, then selects **Add New Payment Means** and
**Resume draft**. Both values must return. The invoice case uses an invoice
ID and note. A stalled worker must still lead to a locked screen.

### 2. Encrypted restore and rollback

After the safety download and confirmation, BeInX stages the encrypted file
and reloads. Before SQLite starts, the [recovery module](../src/beinx.db/wwwroot/js/recovery.js)
takes an exclusive Web Lock and copies the original OPFS pool, including the
write-ahead log and encryption metadata. It checks slot ownership and verifies
the copy against per-chunk SHA-256 hashes. A plain database has a plain
temporary copy. Encrypted bytes retain their encryption.

Select **Continue with passkey** to authorize replacement. BeInX checks the
credential binding, database ownership, migrations, initialization marker,
SQLite integrity, record payloads and search index before committing. An
interruption during replacement or validation triggers rollback at startup.
The verified copy survives interrupted rollback. If recovery cannot be verified,
normal startup is blocked. Keep the external backup and retry without clearing
site data.

### 3. Migration, storage and portable backups

Migration scans the source for size and record counts, then copies batches
of up to 128 rows, ending each batch once it reaches 1 MiB. A single large
record still needs to fit in memory. BeInX checks batch hashes, reads back the
inserted records and rechecks the source before committing one transaction.
The original IndexedDB database remains until the user confirms deletion.

The capacity estimate reserves three times the serialized data size plus
1 MiB for migration. Browser estimates can be inaccurate. A failed write
must leave the original intact. Settings shows the estimate and persistent
storage status. A pending permission prompt does not block opening or locking.
Portable backup files and expanded JSON each retain a 256 MiB limit.

The archive regression uses 140 invoices with zero to three copies of the
repository’s real PDF fixture per invoice. It interrupts migration after a
batch, retries and verifies unique keys, retained legacy data and PDF bytes.
This test does not establish a maximum supported archive size.

### 4. Passkeys, browser coverage and provider ownership

The **BeInX release maintainer** owns provider compatibility. Both
[SqliteWasmBlazor](https://github.com/b-straub/SqliteWasmBlazor#project-status)
packages remain pinned to `0.9.5-pre`. The project is in maintenance mode.
Before any upgrade, check the provider’s OPFS directory, slot header, WAL
and passkey manifest conventions against the recovery module. Rerun the
.NET, service-worker and browser suites, including interrupted restores
from the previous provider version and offline startup at both deployment
paths. Keep the current pins if the old pool cannot be recovered.

Automated tests cover virtual PRF registration and cancellation, existing and
incorrect passkeys, fresh-profile portable recovery, corrupted and authenticated
incompatible backups, interrupted replacement and interrupted rollback. Windows
Playwright WebKit 27.2 could not create an OPFS synchronous access handle in a
persistent profile. A private profile could not open OPFS. This leaves Safari
unverified.

## Manual pilot checklist

Use test data and record the browser, OS, credential provider, archive size,
available storage and result for each run. All physical-device rows are pending.

| Environment | Checks | Status |
| --- | --- | --- |
| Windows Hello in Edge and Chrome | Create, cancel, reuse, lock, unlock, reject wrong passkey and restore an encrypted backup | Pending |
| Android Chrome with a device passkey | Repeat the passkey checks, background the active editor for 31 minutes and verify the draft | Pending |
| Safari on macOS and iOS with Apple passkeys | Verify OPFS startup, repeat the passkey checks, test an installed PWA offline | Pending |
| Second device or fresh profile on the same relying-party domain | Restore `.eds` with the matching credential, then recover a portable copy in a separate profile without the key | Pending |
| Desktop and mobile with representative, varied PDFs | Record migration time and storage growth, interrupt and retry migration, exhaust space and verify source records and attachment bytes | Pending |

Keep the pilot limited until the hardware checks pass. Follow the
[backup and recovery instructions](../README.md) and verify a restore in a
separate profile before deleting the original copy. Store plaintext recovery
files securely because anyone with file access can read them.
