# BeInX draft recovery redesign

## Goal and scope

Protect unfinished work after an unexpected shutdown. Stay on the requested page until the user chooses to resume a draft. Keep all data local to BeInX, using the existing SQLite database, encryption, backup formats and draft keys. No schema migration, expiration, version history, cloud synchronization or changes to dependent libraries.

## Recovery and navigation

- Replace automatic redirects and native recovery confirmations with a dashboard section showing the five newest drafts, local times, fallback names, Resume, Discard and Show all. Mark matching rows on the four lists.
- Match on record type and ID, with one new-record slot per type. Block editing an occupied slot until Resume or Discard. Leaving the notice preserves the draft. Hidden pickers never initiate recovery. Isolate corrupt or orphaned records and offer explicit discard.
- Use one page guard for internal navigation, Back, Forward and Cancel. Ask once about affected edits, including an open picker. Keep draft flushes changes, Discard removes them, Stay or dismissal continues editing. Block departure on failure and allow retry. Cancel in a picker affects only the picker. Invoice Cancel returns to the invoice list.
- Prevent overlapping actions and duplicate dialogs. Track route changes between invoices and replace the current history entry with the saved ID after creation, including sample invoices.

## Editing and persistence

- Track original values, session baseline, detached working copy, persisted snapshot and pending changes. Autosave alone never resolves an intentional exit. No prompt for untouched forms or unchanged resumed drafts. Reverting to the business record removes obsolete drafts. Reset the baseline on successful save.
- Buffer invoice line edits separately. Save line commits, Cancel or Back abandons, recovery restores unfinished work. Resolve the line before saving or exporting the invoice. Stage seller logo replacements and removals, including for new sellers. Keep optional metadata backward compatible with existing backups.
- Save the record, associated data and matching draft deletion in one transaction. Delete records and their drafts atomically. Ordinary create, copy, sample and import operations must preserve unrelated drafts. Preserve imported XML, attachments and declared amounts.
- Serialize immutable snapshots through the coordinator. Track session and revision per key, cancel superseded timers, ignore stale completions and order dashboard discard behind pending writes. Return explicit results. Preserve drafts on validation or persistence failure. A later export failure leaves the successful save intact.
- Capture focused input. Debounce 500 ms with a 3 second maximum during continuous typing. Immediately persist selections, code lists, line operations and logos. Flush on document hide, Keep, backup and lock. Abort a failed backup flush. Preserve the five-second lock limit and warning even with a dialog open. Abrupt termination can lose uncommitted input.
- Display saving, draft saved time or persistent failure with Retry. Independently refresh previews and cached eligibility after one second of inactivity. Run full validation only on request or when required for save or export.

## Delivery and verification

1. Implement exact storage keys, transactional operations and compatible payloads. Test rollback, imports, copies and old backups.
2. Implement coordinator revisions, immutable snapshots, timing and failures. Test mutable queued data, continuous typing, discard races and interrupted writes with a controllable clock.
3. Implement editing sessions and nested buffers. Test reverts, resumed sessions, line cancellation, logo replacement and removal.
4. Implement dashboard, inline notices and navigation guard. Test unrelated records, duplicate clicks, navigation failures, picker isolation and route identity.
5. Separate previews, regenerate English, German, Spanish and French resources and update the README and storage guide.
6. Run MSTest, service worker checks and Playwright at desktop and mobile sizes. Check focused input, backup, encrypted lock and recovery, offline use, corrupted drafts and imported invoice integrity. Fail unexpected native recovery prompts. Wait for observable persistence status in browser tests.
