# ERP

An inventory and equipment management application with a React 18 interface and an ASP.NET Core API. It tracks material stock and individual equipment assets across sites, with employee registration, role permissions, purchases, receiving, issues, borrowing, returns, transfers, maintenance, minimum-stock notifications, and reports.

## Requirements

- .NET **8 SDK**, version **8.0.428** (pinned in `global.json`, with patch roll-forward within the 8.0.4xx feature band). ASP.NET Core, EF Core and the local EF tool use **8.0.34**.
- Node.js **22.24.0** and npm **10.9.9** (bundled with this Node release). `nvm use` selects the exact version in `.nvmrc`; client engines enforce both versions with `engine-strict=true`.
- A local **PostgreSQL server** and a dedicated development database/role permitted to apply migrations. PostgreSQL **18.7** is verified on macOS arm64 with Npgsql EF **8.0.11**, Npgsql **8.0.9**, and EF **8.0.34**. No Docker or external account is needed. PostgreSQL is an external prerequisite, not embedded in the application; offline build/test/runtime now pass in a prepared Ubuntu24.04.3 ARM64 VM; assigned-desktop matching and final-candidate replay remain pending.
- Git, Make, and a POSIX shell (macOS, Linux, or WSL). OpenSSL is used below to generate a signing key.

## Repository structure

```text
ERP.sln                     API and backend test solution
ERP/
  Controllers/              HTTP endpoints
  Services/                 Inventory and transaction business logic
  Models/                   Entity Framework database entities
  DTOs/                     Request and report payloads
  Context/                  Shared model and provider-specific contexts
  Migrations/               Preserved legacy SQL Server migration history
    PostgreSql/             Distinct PostgreSQL baseline and snapshot
  Configuration/            Environment configuration validation
  Security/                 Password hashing compatibility helpers
  UploadedFiles/            Blank form templates; runtime uploads are ignored
  client/
    src/api/                API client and endpoint wrappers
    src/auth/               Session restoration and expiry
    src/components/         Forms, reports, layouts, and help guides
    src/contexts/           React context providers
    src/models/             Client form models
    src/utils/              Spreadsheet import validation
    public/                 Static browser assets
scripts/                    Root environment loader and secret scanner
tests/ERP.Tests/            Backend unit and in-process API tests
tests/ERP.SqlServer.Tests/  Real SQL Server integration tests
tests/scripts/             Session-export security tests
docs/                       Offline setup and dependency license documentation
```

## Install and configure

Run all commands from the repository root:

```sh
nvm use                     # optional if Node 22.24.0 is already on PATH
node --version              # v22.24.0
npm --version               # 10.9.9
make install                # locked restores and strict npm ci
cp .env.example .env
openssl rand -hex 64
```

Provision a dedicated local PostgreSQL development role/database (`erp_development` in the example). Edit `.env` locally: replace `CHANGE_ME_DATABASE_PASSWORD` inside `ConnectionStrings__DefaultConnection` with that role's password, and replace `AppSettings__Token` with the generated random key. Do not commit `.env`. Keep the connection string single-quoted so its semicolons and spaces are preserved by the shell.

The required application settings are `ConnectionStrings__DefaultConnection` (host and database required), `AppSettings__Token` (at least 64 UTF-8 bytes), and `Cors__AllowedOrigins` (comma-separated browser origins without trailing slashes). `Database__Provider` defaults to `PostgreSql`; `SqlServer` requires the explicit legacy build; selecting it in the ordinary build fails with legacy-command instructions. `ASPNETCORE_URLS` controls the API listener; `VITE_API_URL` is the public API URL compiled into the browser bundle. Never store secrets in `VITE_*` settings.

For an existing Node installation, select Node 22.24.0 and, if needed, run `npm install --global npm@10.9.9` in that isolated Node installation. The `packageManager` field documents the selected npm; the engines and `.npmrc` enforce it. Do not bypass engine checks. When intentionally changing dependencies, use this npm to regenerate `ERP/client/package-lock.json`, then verify `make install` from a clean dependency folder.

Root Make commands load `.env` through `scripts/with-env.sh`. ASP.NET Core reads exported environment variables natively; it does not load `.env` when `dotnet run` is invoked directly. Vite also reads the root `.env` and only exposes variables prefixed with `VITE_` to the browser.

Create/update your **development** database using the checked-in migrations:

```sh
make db-update
```

`db-update` selects `PostgreSqlDataContext` and its distinct baseline. It initializes new PostgreSQL databases from the current model; it does not upgrade or convert a real SQL Server database. All 169 legacy SQL Server migration/designer/snapshot files remain unchanged. Existing local/unspecified `DateTime` values map to `timestamp without time zone`, preserving wall-clock semantics; no UTC conversion is introduced. Schema constraints and report query shapes are verified locally with synthetic PostgreSQL fixtures. Provider limitations are described under the relational test commands below.

Optional legacy SQL Server support requires `Database__Provider=SqlServer`, a SQL Server connection string, and the separately restored legacy project (`make install-legacy build-legacy`, then `make db-update-legacy` and `make run-api-legacy`). That context uses only the original migration chain. A reachable SQL Server 2019+ instance is required only for this legacy path; on Apple Silicon use a supported x64 host. Review migrations and back up development data before applying any chain to a database with existing records. Never mix the providers' migration histories.

The local EF factories read exported environment configuration, not `.env` or launch profiles. Use the root Make command to load your development `.env`; direct EF invocations must export the provider, connection, signing key and CORS settings for application discovery.

## Run

Use two terminals at the repository root:

```sh
# Terminal 1: API at http://localhost:5067; Swagger at /swagger
make run-api              # make run is an alias
```

```sh
# Terminal 2: client at http://localhost:5173
make run-client
```

On an empty database the login screen offers **Initialize Admin**. Choose your own password of at least eight characters; the initial username is `admin`. There is no default password. After initialization, log in and create sites and roles before registering employees. Restrict first-run setup to your trusted local environment. The application rejects a second initialization once an employee exists.

Development uses HTTP on loopback to avoid requiring a local HTTPS certificate. Configure HTTPS at your deployment boundary; production enables HTTPS redirection. CORS permits only the origins you configure.

## Test, lint, and build

```sh
make test                 # backend xUnit + in-process API tests, client Vitest
make PG_BIN=/path/to/postgresql/bin test-relational # disposable PostgreSQL + public API restart proof
make lint                 # dotnet format verification + ESLint + Prettier
make build                # compile API and build client into ERP/client/dist
make check                # build, test, lint, credential and license checks
make format               # apply C# and client formatting
python3 scripts/check-secrets.py
make licenses             # refresh dependency license inventory
make install-legacy build-legacy lint-legacy # optional SQL Server tooling
```

The default tests use synthetic records and isolated in-memory databases; no `.env`, live credentials, or database server is required for tests. They cover password hashing and serialization, provider/configuration validation and migration isolation, admin initialization/login, authorization and CORS, inventory thresholds, asset numbering, safe file access, browser session expiry, API authorization headers, and spreadsheet input validation. In-memory tests do not verify relational query translation or apply migrations to a real server.

After `make install` and `make build`, `make PG_BIN=/path/to/postgresql/bin test-relational` uses explicit public `postgres`, `initdb`, `pg_ctl` and `psql` binaries. It never loads `.env`, user PostgreSQL settings or an existing cluster. It creates a private temporary cluster with a socket-only listener (TCP disabled), local trust restricted by directory permissions and host authentication rejected. It migrates an empty synthetic database with the local EF tool, verifies idempotent migration application, initializes a synthetic account through the public API, creates a site, and reads it after a full API process restart/new login. It then stops the API/server and deletes the cluster. The runner also compares migrated schema metadata to the EF model, tests constraints/stock/rollback/decimal sums/date precision, and exercises all report grouping constants with empty and populated fixtures. A separate disposable source copy adds a synthetic nullable column with the local EF tool, verifies upgrade, drift, full two-migration application from empty and downgrade, then is deleted. The application migration history is unchanged. UTC DateTime values are rejected for wall-clock timestamp columns; sub-microsecond ticks are truncated. PostgreSQL text comparisons follow the cluster collation (the local fixture uses C), without SQL Server collation equivalence. These checks do not prove business workflow atomicity or concurrency. No Docker is used.

The separate SQL Server suite applies the full migration chain to a new `erp_test_<random ID>` database, verifies persisted stock, foreign-key enforcement, transaction rollback, and nullable-date report queries, then drops only that test database. On an x64 Docker host run:

```sh
make test-sql
```

The runner starts and removes its own SQL Server 2022 container and generates an ephemeral password without logging it. It never reads `.env` or uses your application database. On Apple Silicon, use the GitHub Actions `sql-server` job or supply `ERP_SQL_TEST_CONNECTION` for an accessible disposable x64 SQL Server; never print or commit that value. The account needs permission to create/drop test databases. The script intentionally refuses unsupported ARM SQL Server containers.

Individual commands:

```sh
dotnet test ERP.sln
npm --prefix ERP/client test
npm --prefix ERP/client run test:watch
npm --prefix ERP/client run lint
dotnet format ERP.sln --verify-no-changes
```

For CLI configuration overrides, use `make DOTNET=/path/to/dotnet install` or `make NPM=/path/to/npm test`. No Visual Studio, IIS Express, or global `dotnet-ef` installation is required. `dotnet restore ERP.sln --force-evaluate` refreshes NuGet lockfiles after intentional dependency changes. `dotnet tool restore` installs the repository-pinned EF tool.

## Offline Docker-free setup

See [package preparation and fresh-cache replay](docs/offline-setup.md) for verified archive staging, isolated local NuGet/EF/npm restores, Linux native and supplied-browser prerequisites, and network-disabled validation. Root install/build/test/lint/format/check use the PostgreSQL path; legacy SQL Server compilation and formatting have explicit `*-legacy` targets. The license inventory retains all four project lockfiles, with default versus legacy delivery scopes. CI provisions PostgreSQL 18 online and is not offline proof. A fresh-cache offline Ubuntu24.04.3 ARM64 replay and real Chromium runtime checks pass. This does not establish x64 or assigned-desktop compatibility. The source-only export excludes package archives, SDKs, caches and compiled output; it requires a separately supplied offline payload. The reviewed default PostgreSQL bundle contains 520 archives (91 NuGet packages, one EF tool and 428 npm tarballs); it does not include the full system/browser payload or establish final upload size.

## GitHub preparation

Review source snapshots/hashes and `git status` before committing; ordinary `git diff` does not show edits in an all-untracked export. Keep `.env`, uploaded business files, local databases, and Git bundles private. Run `python3 scripts/check-secrets.py` on the candidate. Scan history only when necessary and explicitly authorized for that candidate repository; an empty source-export history says nothing about canonical history. If a real credential was ever shared or committed, rotate it with its provider; rewriting Git history alone does not revoke it.

The original history backups were moved outside this repository to `~/ERP-private-recovery/2026-11-25/`, with private file permissions and verified SHA-256 checksums. They are local recovery material. Push the reviewed `main` branch, never a mirror containing internal or backup refs. Historical remote merge labels have been normalized to local wording. Before publication or submission, verify the intended remote, branch, public visibility and published revision. Publish only reviewed source and permitted assets.

## Source-only coding workspace

For a session that must not have access to old Git objects, private local settings, or installed dependencies, create a new source-only copy outside this repository:

```sh
python3 scripts/prepare-session.py --output /path/to/new/erp-session
cd /path/to/new/erp-session
make install
```

The destination must not exist. The export checks candidate files for credential patterns, excludes local secrets/data and non-template documents, rejects symlinks, and initializes an empty Git repository. Editor settings under `.vscode/` and `.idea/` are excluded before scanning or copying, even when tracked. It copies current source changes without copying Git history or recovery bundles. Review the exported file list and contents before use; ignore rules alone do not exclude tracked files. Following the user-authorized integration on 2026-12-19, `/Users/matiowsshimelis/Documents/Projects/KonsttrakERP` is authoritative and retains its original Git history. The reviewed STEP2A source at `/Users/matiowsshimelis/Documents/Projects/KonsttrakERP-Alignerr-Recovered-20261219/source` remains an unchanged backup; integration evidence is in that recovery folder's `review/integration-20261219/` directory. A candidate export is a review artifact, not a completed submission. Tool-specific access settings depend on the coding tool you are actually assigned; no unsupported ignore file is presented as a security boundary.

## Third-party licenses

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [the locked dependency inventory](docs/dependency-licenses.json). Dependencies keep their own licenses. The checker compares exact names against an internal comparison list; no supplied Schedule 1 or separate agreement supports that list. A strict failure is not an Alignerr rejection. MIT-0 and BlueOak components retain their actual licenses; the full Blue Oak notice is included for offline use. Legacy SQL Server dependencies remain inventoried but are excluded from the default PostgreSQL closure. See [current disposition](docs/step2a-disposition.md).

The user accepted retaining React Query 3.39.3 with residual advisory disclosure for this candidate. The 2026-12-19 STEP2 audit reports four moderate entries, no low/high/critical, through react-query → broadcast-channel → rimraf → glob (GHSA-c6wh-w8c3-cv3g). The audit is not clean. No application import of experimental broadcasting was found; that is not proof of zero risk. Node/SSR/broadcast use requires reassessment. Client manifests and lock are unchanged; that recent audit is reused.

## License

MIT. See [LICENSE](LICENSE). Copyright 2026 Amanuel Getaneh.

## Resettable synthetic browser smoke

After `make install` and `make build`, use an already provisioned Python Playwright
installation and matching Chromium assets. No application dependency is added.
Run as a normal user with public PostgreSQL binaries (never root):

```sh
make DOTNET=/path/to/pinned/dotnet PG_BIN=/path/to/postgresql/bin \
  BROWSER_PYTHON=/path/to/playwright/python BROWSER_PATH=/path/to/browser/assets \
  BROWSER_OUTPUT=/tmp/erp-browser-run-01 test-browser
# Repeat with a new output path to prove the full reset again.
make DOTNET=/path/to/pinned/dotnet PG_BIN=/path/to/postgresql/bin \
  BROWSER_PYTHON=/path/to/playwright/python BROWSER_PATH=/path/to/browser/assets \
  BROWSER_OUTPUT=/tmp/erp-browser-run-02 test-browser
```

Ports 5067/5173 must be free; the built client must target `http://localhost:5067`.
The runner serves only the built client, initializes an admin through Chromium,
and invokes builders in the **test assembly** to seed visibly `SYNTHETIC ONLY`
sites, roles, employees, materials, equipment, categories, models, stock, assets,
notifications and illustrative transaction records. It verifies protected
navigation, anonymous denial, session restoration and logout/session clearing.
The current anonymous protected route shows the application's existing denial
page; its API returns 401. Logout clears browser credentials; this smoke does not
claim server-side revocation of an already issued JWT.

Reset replaces a newly generated socket-only PostgreSQL cluster and random
`erp_ui_test_*` database on each invocation. There is no existing database/reset
connection argument and no production startup seed hook. A test-only ownership
marker/socket/name check gates seeding; a nonempty fixture refuses reseed. Signing
material and the admin password are random and never printed. The API content
root/uploads, database, browser profile and test home are disposable and cleaned
on success or failure. An occupied port is refused without stopping its owner.
The output must be a new directory outside source; only safe counts, database
identifier and synthetic screenshots are retained. No traces, tokens, passwords,
headers or authentication response bodies are saved. These fixtures do not prove
transaction workflow correctness. Business-logic development and additional
workflow tests are outside acceptance preparation.
