# Storage and recovery

BeInX stores your data in your browser. Use one BeInX tab at a time.
Clearing site data can delete your invoices and drafts.

## Back up your data

Select **Settings → Backup** and save the file outside your browser.
BeInX waits for pending drafts to finish saving. If a draft cannot be
saved, resolve the error and try the backup again.

| Database | Backup file | What you need to restore it |
| --- | --- | --- |
| Unencrypted | Portable `.json.gz.txt` | The backup file |
| Encrypted | Encrypted `.eds` | The backup file and the matching passkey on the same relying-party domain |

If you use encryption, **Settings → Download plaintext backup** creates
a portable recovery copy. Anyone with the file can read it. Store it
securely and refresh it regularly.

## Protect your database with a passkey

1. Save a portable backup before enabling encryption.
2. Select **Encrypt** in the header and follow the prompts. Your passkey
   must support the WebAuthn PRF extension.
3. Select **Lock** to lock immediately. BeInX also locks on reload and
   after 30 minutes of inactivity.

You can disable encryption in **Settings** after unlocking. Encryption
does not cover earlier downloads, exported invoices or the original
IndexedDB database from an older version.

**Lost your passkey?** BeInX cannot reset it. Open BeInX in a fresh
browser profile and restore your most recent portable backup.

## Restore a backup

Restoring replaces your current data. Save a backup first.

### Portable backup

1. Open **Settings → Restore** and select a complete BeInX backup.
   Older IndexedDB backups also work.
2. Review the record counts and confirm replacement. BeInX keeps your
   current encryption setting.

The 256 MiB limit applies separately to the portable file and the expanded JSON.

### Encrypted backup

1. Make sure you have space for the incoming file and a temporary copy
   of your current database.
2. Open **Settings → Restore**, select the `.eds` file and save the
   safety copy BeInX offers.
3. After the page reloads, select **Continue with passkey** and use the
   backup’s passkey. This replaces the database and links it to that passkey.

If the restore fails or stops midway, reopen BeInX to recover the original
database. If recovery is blocked, keep the safety copy, close other BeInX
tabs and retry. **Do not clear site data.**

## Resume or discard a draft

Open **Unfinished drafts** on the dashboard or edit the same record.
Choose **Resume draft** or **Discard draft**. BeInX keeps a separate
draft for each record and one new draft per record type. Opening an
editor never redirects you to a draft.

When leaving an editor, choose **Keep draft**, **Discard draft** or
**Stay**. Keeping the draft leaves the saved record unchanged. Finish
or cancel an open invoice line before saving or exporting. If the save
succeeds but the export fails, retry the export.

BeInX saves after a half-second pause or every three seconds while you
type continuously. A sudden shutdown can lose the latest edits. Manual
and idle locks allow up to five seconds to save and lock. If you see a
warning after unlocking, check your most recent edits.

## Check browser storage

Open **Settings → Browser storage** to check estimated usage and see
whether your browser granted persistent storage. You can request it
again. If space is low, free up storage without clearing BeInX site data.
Keep an external backup even if the browser grants persistence.

## Upgrade from IndexedDB to SQLite

1. Close other BeInX tabs. Leave BeInX open while it copies and verifies
   records in batches. If interrupted, reopen the app to retry.
2. Check the migrated records and save a backup. BeInX marks an older
   invoice as finalized only if the stored record includes finalization data.
3. Select **Delete old copy** when you have verified the migration.
   The original IndexedDB copy remains unencrypted until you confirm deletion.
