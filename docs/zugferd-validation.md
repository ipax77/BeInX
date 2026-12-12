# Invoice validation and conversion

## Local checks and export

BeInX uses pax.XRechnung.NET 0.5.0 for XRechnung 3.0.2 and ZUGFeRD import, export and validation. CII validation uses the FeRD ZUGFeRD 2.3.3 / Factur-X 1.07.3 EN16931 schemas, compiled XSLT and code lists. The library records sources, hashes and attribution in `src/pax.XRechnung.NET/Resources/Zugferd/2.3.3/PROVENANCE.md`.

* UBL and CII imports validate the original XML locally, including XML extracted from a PDF. JSON import validates the mapped UBL locally. BeInX also checks a generated CII preview locally before displaying it on import. An unavailable preview does not prevent importing valid UBL. Generated UBL from CII is not independently validated during import.
* Editor validation runs locally for the chosen format. Reading a preview in the editor does not run the validator. Diagnostics include rule IDs, messages and locations when supplied.
* With `ExportValidate`, UBL export checks the schema and uses local Schematron rules unless a validator URI is configured. A configured URI can send invoice data to that service. PDF/A-3 export validates the exact generated CII locally before rendering. XML checks cannot certify the PDF/A carrier.
* Amount checks apply even with `ExportValidate` off. BeInX compares the net, VAT, gross, line amounts and amount due with the supported conversion. A mismatch prevents conversion and finalization. Prepayments, payable rounding, multiple VAT groups and adjusted lines or documents are outside this converter’s scope. Keep the original CII when BeInX cannot convert it.

`ZugferdXmlReader.Read` validates the original XML and maps it to the shared invoice model. BeInX requires one credit transfer or SEPA transfer and its own conversion checks before accepting a DTO. Legacy files with only a third street line after the main address display that line as the second address field. The library retains all three lines independently. The synthetic fixtures in `tests/beinx.Tests/Fixtures` were generated with the former 18.0.1 dependency.

`ZugferdXmlWriter` serializes the declared or calculated amounts from the same model used by UBL. The PDF renderer receives the decimal totals calculated or checked by the UBL mapper. The credit transfer account name (BT-85) maps to the account holder. The provider identifier (BT-86) is separate.

## Preserving imported UBL

The UBL mapper carries fields beyond the editor’s controls. Examples include preceding invoice references (BG-3, optional BT-26), parties and delivery (BG-10–15), additional payment instructions, cards and direct debit (BG-16–19), external documents (BG-24), line classifications (BT-158) and attributes (BG-32). BeInX does not offer authoring controls or guarantee cross-format conversion for these fields. Payment means text (BT-82) and remittance information (BT-83) have different meanings. Invoice and line object identifiers (BT-18 and BT-128) are separate from embedded supporting documents (BT-125).

Use the [README limitations](../README.md#limitations) to choose between editing a reference on an existing invoice and starting a new copy. Review legal IDs, local tax numbers, VAT IDs, electronic addresses and payment details when upgrading older records.

## Local development package

BeInX requires the build of `pax.XRechnung.NET.0.5.0.nupkg` with decimal DTO properties. Earlier local builds used the same version. If `beinx.shared` reports `decimal` and `double` type errors, run `dotnet nuget locals global-packages --list` to locate the cache. Move only the stale `pax.xrechnung.net/0.5.0` directory to a backup location outside the cache before restoring. Repacking alone leaves the cached copy in place.

Run these commands from the BeInX root to populate the same cache used by plain `dotnet build`.

```powershell
$feed = [IO.Path]::GetFullPath("../pax.XRechnung.NET/src/pax.XRechnung.NET/bin/Release", $PWD.Path)
dotnet pack ../pax.XRechnung.NET/src/pax.XRechnung.NET -c Release -o $feed
dotnet restore src/src2.sln --force "-p:RestoreAdditionalProjectSources=$feed"
dotnet build src/src2.sln
$env:BEINX_UBL_SAMPLES = (Resolve-Path ../pax.XRechnung.NET/src/pax.XRechnung.NET.tests/Resources/standard).Path
dotnet test tests/beinx.Tests
```

The optional sample directory enables the standard UBL round-trip and preview checks. Browser tests use the PWA address in `BEINX_URL`. The PDF test suite uses `VERAPDF_URL` for optional PDF/A-3b integration checks.
