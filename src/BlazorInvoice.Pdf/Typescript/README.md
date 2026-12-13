# PDF generation tests

Run from this directory:

```powershell
npm ci
npm test -- --run
npm run build
```

The tests check saved PDF content, font mappings, exact invoice XML attachment
round-trips, XMP text and document information, font-aware text/measurement caching,
and ICC/font source caching and retries.
XML parsing checks well-formedness and recovered text; invoice schema and business
rule validation belong to the caller.

The Inter font files are loaded once per module session, sharing in-flight
requests across invoices. Failed loads are retried without reloading successful
files. Each PDF still embeds its own fonts and subsets. Text and measurement
caches use font object identity and Unicode code points; unsupported characters
continue to be replaced with `?`.

Each generator reuses its number and date/time formatters. Invoice lines are
sorted for rendering using a copy, preserving the caller's array and objects.
Tests cover the existing English, German, French, and Spanish formatting.

Generated PDFs attach the supplied UTF-8 XML as `factur-x.xml` with Factur-X EN 16931 metadata and an
`Alternative` relationship. Import extraction recognizes `invoice.xml`,
`factur-x.xml`, and `zugferd-invoice.xml` case-insensitively, preferring
`invoice.xml` if several recognized attachments exist. It reads flat or nested
attachment name trees and associated files (`/AF`), and decodes the stream's PDF
filters, including uncompressed streams. Unrelated XML attachments are ignored.
No matching attachment returns `null`; PDF parsing errors, unsupported stream
filters, and invalid UTF-8 propagate to the caller.

Set `VERAPDF_CLI_JAR` to the absolute path of the local veraPDF CLI jar to run all
three PDF/A-3b checks offline using Java. With neither variable set these checks
are skipped. To use the local veraPDF REST container instead, run

```powershell
$env:VERAPDF_URL = 'http://localhost:8080'
npm test -- --run
Remove-Item Env:VERAPDF_URL
```

Configured integration tests fail on service errors, invalid reports, or
non-compliant PDFs. Each request has a 30-second timeout.

The generation tests refresh `testinvoice.pdf` and `testinvoiceA3.pdf`. The webpack
build emits `../wwwroot/dist/pdf-generator.v<package-version>.js` and updates
`../JsModule.g.cs` with its import path. Commit both generated files when bumping
the package version. The db webpack build uses the same convention.
