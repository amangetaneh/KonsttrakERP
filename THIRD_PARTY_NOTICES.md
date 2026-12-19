# Third-party dependencies

The ERP source changes are licensed under MIT. Dependencies retain their own licenses and copyright notices; the root LICENSE does not relicense them.

The versioned inventory is [docs/dependency-licenses.json](docs/dependency-licenses.json). It covers npm lockfile entries and the application, unit-test, legacy application and SQL-test NuGet lockfiles, including transitive dependencies. Each record identifies the version, declared/resolved license, application or development scope, and package/license source. `make licenses` regenerates it after intentional dependency changes; `make lint` checks that it is current.

The unused JsonModelBinder dependency was removed. MimeTypeMapOfficial was replaced with ASP.NET Core's built-in MIME provider. Both previously required a manual license metadata review. The legacy xunit.abstractions metadata is resolved to Apache-2.0 using its upstream license URL, with evidence recorded in `docs/license-overrides.json`.

The SQL client dependency tree includes Microsoft native components under Microsoft Software License Terms. Their supplied texts are retained in [docs/third-party-license-texts](docs/third-party-license-texts). These are not labeled MIT. Retain dependency-supplied license/notice files when redistributing packages or application bundles; the inventory is not a substitute for those notices or any applicable source-availability obligations.

## Submission-specific review

The inventory compares license names with an internal comparison list. Its earlier Schedule 1 provenance claim was unsupported: no separate agreement was received or assumed. `requires-clarification` means the exact name is not explicitly listed; it does not mean that a component is automatically prohibited or approved. The outstanding names include development-tool licenses (BlueOak-1.0.0 and MIT-0) and Microsoft native-component terms. An internal strict-check failure is not an Alignerr rejection or a general permissiveness test.

Run `python3 scripts/check-licenses.py --strict-policy` to turn any such declaration into a failing check. Normal build checks disclose and track these declarations without claiming contractual eligibility.

## Historical Slice22 inventory review

Regeneration on 2026-12-18 preserved all 545 records and existing license texts/overrides byte-for-byte. Normal inventory validation passes; strict policy fails on five declarations: `@csstools/color-helpers@6.1.3` and `@csstools/css-syntax-patches-for-csstree@1.1.17` (MIT-0), `@isaacs/nonrecursive-glob-match@1.1.0` and `minimatch@11.0.13` (BlueOak-1.0.0), and `Microsoft.Data.SqlClient.SNI.runtime@5.1.2` (Microsoft terms, recorded as `LicenseRef-microsoft-data-sqlclient-sni-runtime`). No program approval or relicense is implied.

The 545-record inventory covers the locked application/test package graph. Separately supplied SDK, Node/npm, EF tool, PostgreSQL, OS libraries, browser/automation assets and fonts require their own delivery/license records. Source-only exports contain no such package payload. Preserve upstream notices in any separately assembled offline bundle. Review the complete offline package's contents, redistribution terms and compressed size before delivery.

## STEP2A delivery scopes

The four project locks remain inventoried. `deliveryScopes` distinguishes `default-postgresql` and `legacy`; legacy-only NuGet packages are omitted from the default offline feed. Existing Microsoft license texts remain intact for explicit legacy support, without asserting redistribution conditions are satisfied. The historical 546-archive bundle is an input, not the revised default payload.

Both MIT-0 packages and both BlueOak packages are retained with their supplied licenses. The full [Blue Oak Model License 1.0.0](docs/third-party-license-texts/blueoak-1.0.0.md) is included for offline notice delivery; preserve package-supplied notices too. No license names were added to the comparison list to make strict checks pass.
