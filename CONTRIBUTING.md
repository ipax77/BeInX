# Welcome to BeInX contributing guide

Thank you for investing your time in contributing to our project!

Read our [Code of Conduct](./CODE_OF_CONDUCT.md) to keep our community approachable and respectable.

In this guide you will get an overview of the contribution workflow from opening an issue, creating a PR, reviewing, and merging the PR.

## New contributor guide

To get an overview of the project, read the [README](README.md). Here are some resources to help you get started with open source contributions:

- [Set up Git](https://docs.github.com/en/get-started/quickstart/set-up-git)
- [GitHub flow](https://docs.github.com/en/get-started/quickstart/github-flow)
- [Collaborating with pull requests](https://docs.github.com/en/github/collaborating-with-pull-requests)
- [Contributing](https://gist.github.com/MarcDiethelm/7303312)

## Getting started

### Prerequisites
* Install the exact .NET SDK version specified in [global.json](global.json). Run `dotnet --version` from the repository root to verify it.

### Project Structure
* src with beinx.pwa as startup project
* src/BlazorInvoice.Pdf/Typescript (Handles PDF generation via TypeScript/Webpack)

### SQLite and browser tests

From the repository root, run `dotnet workload install wasm-tools` and then `dotnet run --project src/beinx.pwa --launch-profile http`. Use localhost or HTTPS for OPFS and WebAuthn.

`beinx.db` uses SqliteWasmBlazor and its Crypto package at 0.9.5-pre. Keep schema changes in EF migrations and use asynchronous SQL. Preserve the PRF salt and derivation context across releases. The worker shares a storage pool per origin, so use a dedicated origin for deployments. The only remaining IndexedDB code reads the old stores and handles user-confirmed deletion.

1. Run `dotnet test tests/beinx.Tests/beinx.Tests.csproj` and `node --test scripts/service-worker.test.cjs`.
2. Build `tests/beinx.PlaywrightTests/beinx.PlaywrightTests.csproj`, then install Chromium with the generated `bin/Debug/net10.0/playwright.ps1 install chromium` script in that project.
3. With the app running, run `dotnet test tests/beinx.PlaywrightTests/beinx.PlaywrightTests.csproj`. Set `BEINX_URL` to a different local test URL with a trailing slash if needed. The passkey test uses a virtual Chromium authenticator.
4. Verify a Release publish offline at both the root and the intended deployment path. Set the base href before publishing to preserve the service worker integrity hashes.

### PDF Generation Setup
#### Prerequisits
	* Node.js ( recommended: latest LTS)
	* npm
#### Setup
1. Navigate to the BlazorInvoice.Pdf/Typescript folder.
2. Install dependencies: `npm install`
3. Run tests: `npm test`
4. Build the PDF scripts: `npx webpack`

### Localization
Localization strings are maintained in a centralized CSV file:
* Location: `src/beinx.locbuilder/Resources/InvoiceLoc.csv`
* Format: `key;en;de;es;fr`
* Run the `beinx.locbuilder` project to regenerate the `.resx` files based on the updated CSV. 

## Pull requests (PR)

- Please file an issue before you start.
