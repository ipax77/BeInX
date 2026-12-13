# BeInx Privacy Policy

**Effective Date**: 2025-11-15

BeInX respects your privacy. This policy explains what data is (and is not) collected when you use the application.

## Data Collection and Storage

BeInX stores invoices, contacts, payment information, drafts and settings locally in your browser’s SQLite database (OPFS). Storage, search and backup operations run on your device. Your language preference is also saved in local storage.

On upgrade, BeInX copies data from IndexedDB. The original unencrypted copy remains until you confirm deletion. Optional passkey encryption protects the SQLite database at rest. It does not protect data visible in an unlocked session, the old IndexedDB copy, exported invoices or plaintext backups. An encrypted database uses a local passkey identifier to request the correct credential.

Your browser or credential provider manages passkeys and may sync them according to its settings. BeInX has no account server or passkey recovery service.

BeInX requests persistent browser storage and displays the browser’s estimated usage and quota. A failed draft save can leave a warning flag in the tab’s session storage until the next unlock. The flag contains no draft content.

During encrypted restore, BeInX temporarily stores the selected encrypted file, recovery metadata and a verified copy of the current database in local browser storage. The copy keeps the original encryption state. A previously unencrypted database therefore has a temporary unencrypted copy. BeInX removes these files after successful validation, cancellation or recovery. If interrupted, reopen BeInX to finish recovery and cleanup.

## Internet Access

The application does not require an internet connection to function.
You may see network activity when:

* loading the application from GitHub Pages

* updating to a new version

* downloading static assets (images, styles, fonts, etc.)

None of this activity involves the transfer of personal data.

## Third-party Services

BeInX does not use any form of analytics, telemetry, tracking, advertising networks, or third-party APIs.

## Permissions

BeInX uses browser-managed site storage, the files you select for import and browser downloads. If you enable encryption, your browser will request passkey verification. BeInX does not receive your biometric data.

## Changes to This Policy

If this privacy policy changes in the future, we will update this document.
When appropriate, users may be notified within the application.
