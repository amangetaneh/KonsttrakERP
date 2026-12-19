# Docker-free package preparation and replay

This procedure stages **public packages only** outside source. It is not proof of program approval, a complete Linux image, or a network-disabled runtime. Verify the actual target environment, redistribution terms and complete extracted package before relying on it. No private settings, caches, credentials, production data or existing database clusters are inputs.

## Delivery policy and target inventory

The user-supplied *Realistic Coding Sessions — Submitting your project (EVAL)* PDF, pages 7 and 23, describes a Linux desktop with .NET 8, Node 22/npm, PostgreSQL, Chrome and Playwright; no internet, Docker, apt-get or NuGet service. It explicitly permits packing missing requirements in the upload and describes an approximately 1 GB zip limit. Use a local NuGet folder feed, not online NuGet. npm mirrors may lack these exact pins, so stage all locked tarballs. This is documentary support for delivery, not evidence of actual desktop availability, license approval or permission to modify its system packages. Do not run CI apt commands on the desktop.

Before choosing Linux binaries, record distro/version, architecture, libc, .NET SDK/runtime packs, Node/npm, PostgreSQL version and explicit binary directory. Read only public OS/tool metadata. Do not inspect existing databases, VM disks or private user config. Exact pins are SDK 8.0.428, ASP.NET/EF/tool 8.0.34, Node 22.24.0/npm 10.9.9, Npgsql EF 8.0.11/driver 8.0.9. .NET 8 is end-of-support and remains the requested compatibility target. macOS PostgreSQL 18.7 is verified; CI provisions current PostgreSQL 18 packages and prints the exact version. Target compatibility must be measured.

## Prepare on an approved online machine

Install locked dependencies with root `make install` and explicitly isolated public NuGet/npm configuration first. Never supply a user's ordinary package cache. Then run from this authoritative source:

```sh
python3 scripts/offline-dependencies.py prepare \
  --nuget-cache /path/to/isolated-public-nuget-cache \
  --npm-cache /path/to/isolated-public-npm-cache \
  --output /path/outside/source/new-package-bundle
python3 scripts/offline-dependencies.py verify --bundle /path/outside/source/new-package-bundle
```

Preparation copies every NuGet package in the two default PostgreSQL lockfiles, verifies archive SHA-512 against the isolated cache sidecar and checks cached NuGet content hashes against lockfiles. Signed NuGet archive hashes differ from signature-independent lock content hashes; fresh `--locked-mode` restore performs NuGet's content verification. The pinned EF tool archive is downloaded and checked against the official NuGet catalog SHA-512. Every distinct npm locked tarball is read from the optional explicitly isolated public npm content cache, or downloaded if missing, and checked against lock integrity, including **all** optional OS/CPU/libc variants (not just the preparing Mac's selection). TLS remains enabled; only public NuGet/npm hosts are accepted. Manifest records archive SHA-256, integrity and input pin hashes. Preserve the manifest checksum through your approved delivery workflow; a manifest is not a signature or license approval.

If the preparing Python installation lacks the public OS trust store, pass `--ca-bundle /path/to/public-os-ca-bundle.pem`; never disable TLS verification.

Preparation has no resume/overwrite mode: a failed output is retained for diagnosis. Choose another new output path after correcting a failure. Never commit bundles/caches or transfer `node_modules`, `bin`, `obj`, databases or old Git history. Source exports must come from the authoritative workspace; never regenerate from a stale canonical copy. Review notices and measure the complete zip, including any tool archives, against the upload limit.

## System, native and browser closure

Package tarballs alone are insufficient. On an approved compatible Linux staging host, supply the full matching official SDK (including framework/reference/runtime packs), Node distribution/npm and PostgreSQL server/client binaries, or verify the supplied versions. Verify official archive checksums before extraction. Record their URLs, hashes, licenses and versions separately from the package manifest. Do not transfer Mac binaries to Linux. Determine ELF shared-library requirements with `ldd` on these trusted public executables and the selected Rolldown/lightningcss bindings; verify libc/architecture compatibility and installed ICU, OpenSSL, libstdc++, zlib and PostgreSQL shared libraries. apt is unavailable on the assigned desktop: use supplied libraries or an explicitly permitted compatible public payload. Unknown native dependencies remain a blocker.

Use the desktop's supplied Playwright and bundled Chrome, as directed on PDF page 23. Record the actual Playwright version/module location, Chrome executable/version, required shared libraries and fonts. Launch with explicit `executable_path`/`executablePath` and `PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD=1`; do not assume a Mac probe browser cache or an unpinned `npx` download is available. If bundling instead, pin compatible automation/browser revisions and checksum/license the matching Linux archives, libraries and redistributable fonts. This project has no locked Playwright dependency yet; full browser closure remains pending until the supplied interface is measured. Vite/Vitest use Node/jsdom and need no browser download.

Static review currently finds only the local API fallback URL in executable client HTML/JS/CSS and no CDN/font/script imports. Package URL strings, SVG namespaces and comments do not imply runtime requests. Browser proof must still capture actual requests during initialization/login/site creation/report rendering, fail any non-loopback request, and check browser console/network failures with networking disabled. Supply local assets for any discovered runtime request before declaring closure.

## Fresh-cache replay

Run in a clean matching Linux VM/workspace, using public raw SDK and Node executables (not wrappers pointing to warm caches). Disconnect the VM's external network adapter through a supported mechanism before starting. Alternatively, if permitted, Linux `unshare --user --map-root-user --net` plus enabling loopback inside that namespace can isolate the shell; permission/support must be checked on that Linux host. Preserve evidence that external routing is disabled and localhost works. `--offline`, an unreachable proxy or a Mac cache test alone is not network isolation. No Docker is required.

```sh
python3 scripts/offline-dependencies.py replay \
  --bundle /path/to/package-bundle --state /path/outside/source/new-replay \
  --dotnet /path/to/public-sdk/dotnet --node-bin /path/to/public-node/bin \
  --pg-bin /path/to/public-postgresql/bin
```

Replay verifies archives/pins before use, makes a safe source-only export from the current workspace, creates new HOME/NuGet/npm caches and empty user/global npmrc files, and generates wrappers with an explicit environment allowlist. Wrappers forward only the named application settings needed by the synthetic relational runner; they do not dump them. NuGet has only the local folder feed; npm uses `--offline` configuration with audit/funding requests disabled. All npm tarballs seed the new content-addressed cache. It runs root install, format, check (build/test/lint), licenses and, with `--pg-bin`, the disposable relational suite. EF tooling and the disposable migration source copy use those same isolated wrappers/configuration. Normal checks require no `.env`; only run/db-update commands load it. Review any formatter changes in the replay copy. On failure, preserve the exact command, exit and safe logs; no failed replay is a pass. State/source/caches remain at the explicitly generated new path for review and manual removal.

The relational runner creates random database names in its own private socket-only cluster, rejects names outside its generated allowlist, and stops/deletes only that temporary cluster. It accepts a public binary directory, never an application connection or existing data directory. After replay, perform browser/runtime proof with synthetic settings, a new disposable database and new local browser profile; clean only those generated resources. Record build warnings, counts/skips, migration bytes and cleanup.

CI is **online** Ubuntu 24.04 verification, with PostgreSQL 18 from the signed public PGDG repository; it does not close offline or assigned-desktop gates. Legacy SQL Server build/format/integration commands are explicitly separate Make targets and CI job. The license scanner covers all four project lockfiles. Legacy-only packages are excluded from this default closure; explicit legacy restore/build uses the original public bundle or a separately reviewed legacy feed. Inventory deliveryScopes records both paths. For an offline default check, retained legacy license evidence is verified against the unchanged exact package/version declarations; regeneration of legacy evidence requires explicit legacy restore.

References: [PostgreSQL Ubuntu provisioning](https://www.postgresql.org/download/linux/ubuntu/), [npm cache add/verify](https://docs.npmjs.com/cli/v10/commands/npm-cache/), [EF local tool restore](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-tool-restore), [NuGet content hash versus signed archive hash](https://github.com/NuGet/Home/issues/10787).

## Verified Linux preparation — 2026-12-18

A previous verification recorded a fresh source/cache replay on Ubuntu24.04.3 ARM64, glibc2.39, with the exact SDK/Node/npm pins, PostgreSQL18.7 and Playwright1.66.0/Chromium160.0.8195.19. The normal user (UID1000) ran all application checks and browser interactions. A root-created Linux `unshare --net` namespace had only loopback, no external IPv4/IPv6 route and an external socket probe failed ENETUNREACH; root then dropped groups/UID/GID before testing. The VM's general network adapter remained connected for provisioning/control, outside the isolated test namespaces. This is actual process-level Linux network isolation, not an npm-offline flag or proxy simulation. Choose new state/evidence paths for a fresh replay. Tools/OS/browser libraries were provisioned online first; NuGet/EF/npm restoration and runtime proof occurred offline.

A read-only Parallels transfer can preserve read-only source file modes. After copying only the safe export to a new owned VM directory, restore owner-write permissions there before replay (`chmod -R u+rwX /path/to/new/source-copy`). Never apply this to unrelated/private source or database directories. Public apt key files must be world-readable and all containing directories traversable (`install -d -m755`, key mode644); signature verification stays enabled.

The runtime smoke used a new synthetic admin, a browser-created site and a public-API site assignment before site-scoped stock reporting. It checked initialization/login, persistence after a full API restart/new login and all8report tabs plus stock reporting against the built client.173browser requests were all loopback; no page/console/HTTP errors. The first missing-site fixture failure is retained as a failure, with no application contract changed. That historical smoke is separate from the reusable resettable suite in `scripts/test-browser.py`, documented in the root README. Both runs cleaned their private clusters/API/client/browser processes. This preparation proof does not establish exact assigned-desktop architecture, permissions or browser versions; verify these against the final package and target environment.
