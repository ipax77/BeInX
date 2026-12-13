# Copilot Instructions for BeInX

## Build, Test, and Lint Commands

### .NET (Blazor PWA)
- **Build:**
  - `dotnet build` (run in `src` directory)
- **Test:**
  - `dotnet test` (run in `src` directory)
  - To run a single test, use: `dotnet test --filter FullyQualifiedName~<TestName>`
- **Restore:**
  - `dotnet restore` (run in `src` directory)

## High-Level Architecture
- **Blazor WebAssembly PWA**: Main app in `src/beinx.pwa` (entry: `Program.cs`).
- **PDF Generation**: Handled by `src/beinx.pdf` using miPDFlib.
- **Localization**: Centralized in `src/beinx.locbuilder/Resources/InvoiceLoc.csv`. Run the `beinx.locbuilder` project to regenerate `.resx` files after updates.
- **Data Storage**: Uses IndexedDB in browser for offline support.
- **Multi-language**: English, German, Spanish, French supported.
- **Project References**: `beinx.pwa` references `beinx.db`, `beinx.web`, `beinx.shared`, and `beinx.pdf`.

## Key Conventions
- **Localization**: All translation keys and values are managed in a single CSV. Update this file and regenerate resources as needed.
- **PDF tests**: Run `dotnet test tests/beinx.Tests --filter FullyQualifiedName~MiPdfTests` from the repository root.
- **.NET Version**: Project targets .NET 10.0 or higher.
- **PWA**: App is installable and works offline after first load.
- **Legal**: See `DISCLAIMER.md` and `LICENSE.md` for usage terms.

---

This file summarizes build/test commands, architecture, and conventions for Copilot and future contributors. Would you like to adjust anything or add coverage for other areas?