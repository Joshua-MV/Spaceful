# Spaceful — Security

Spaceful reads, and on explicit request moves or recycles, the user's personal files. This document records the threat model, assumptions, sensitive operations and mitigations, and what has and hasn't been verified.

## Assets
1. The user's files (integrity and availability — accidental loss is the main risk).
2. Information about the user's files (names, paths, sizes) — privacy.
3. The Premium entitlement (revenue integrity).

## Trust boundaries and assumptions
- Spaceful runs as the signed-in user with `asInvoker`; it never requests elevation. It can only read what that user can read.
- File names, folder names and file contents are **untrusted input**: they may contain anything a downloaded file can be called (`=cmd|…`, `<script>`, very long names, Unicode tricks).
- The Microsoft Store licensing service is trusted; everything on local disk that Spaceful could read back (settings, database) is **not** trusted for licensing.
- The local administrator/malware with the user's privileges is out of scope (they can already do anything Spaceful can).

## Threats and mitigations

| Threat | Mitigation | Where | Tested |
|---|---|---|---|
| Accidental deletion of user data | Deletion only via Recycle Bin (`FOF_ALLOWUNDO`); explicit confirmation dialog listing every item and total size, default button = Cancel; no automatic deletion anywhere | `FileOperationService`, `ShellRecycleBin`, `Dialogs.ConfirmRecycleAsync` | ✔ |
| Silent permanent deletion | Refuse on drives without a Recycle Bin (network, removable); `FOF_WANTNUKEWARNING` makes Windows ask before any permanent delete (e.g. file bigger than the bin) | `FileOperationService.HasRecycleBin` | ✔ (network path) |
| Deleting system files / breaking Windows or apps | `ProtectedLocations`: Windows, System32, Program Files (x86), ProgramData, AppData, Spaceful's own data, `$Recycle.Bin`, `System Volume Information`, Recovery, Boot, drive roots, the profile root; System-attribute files refused | `ProtectedLocations`, `FileOperationService.Validate` | ✔ |
| Deleting the last copy of a duplicate | Selection must keep ≥1 copy per group (validated in core, not just UI) | `ValidateDuplicateSelection` | ✔ |
| Acting on stale scan results (file replaced since scan) | Size + last-write recorded at scan time and re-checked immediately before recycling | `ExpectedFileState` | ✔ |
| Breaking software projects | Duplicate/large-file scans skip `node_modules`, `.git`, venvs, build caches by default | `DependencyFolders` | ✔ |
| Path traversal (`..`), device paths (`\\.\`, `\\?\GLOBALROOT`), ADS (`file:stream`), quotes | `PathSafety.TryNormalize` rejects or canonicalises before any use; containment checks are segment-aware (`C:\foo` ≠ `C:\foobar`) | `PathSafety` | ✔ |
| Organisation moving files outside the chosen folder | Every source and destination re-validated as strictly inside the plan root before journalling | `OrganisationExecutor.Apply` | ✔ (forged plan test) |
| Overwriting files | `File.Move(overwrite:false)`; planner picks `name (2).ext`; a file appearing after planning causes that move to be skipped | `OrganisationRule`, executor | ✔ |
| Symlink / junction loops, double counting | Name-surrogate reparse points never followed; depth limit 256 | `FileWalker` | ✔ (junction loop test) |
| Inaccessible folders | Caught per directory, reported, scan continues; no elevation prompts | `FileWalker` | ✔ (ACL-deny test) |
| Executing discovered files | Scans never execute or interpret content. "Open" refuses executables, scripts, shortcuts, installers, disk images (`FileCategories.IsExecutableOrScript`) and offers Show in Explorer | `Shell.TryOpen` | Manual |
| Triggering cloud downloads | Online-only placeholders are never opened or hashed | `FileEntry.IsOnlineOnly` | Code review |
| Locking other apps' files | Hashing opens with `FileShare.ReadWrite | Delete`, read-only, sequential | `FileHasher` | ✔ |
| Report injection (CSV formula, HTML/script) | CSV cells starting `= + - @ \t \r` prefixed with `'` and RFC 4180-quoted; HTML fully encoded with a `default-src 'none'` CSP | `ReportExporter` | ✔ |
| SQL injection | Every statement parameterised | `Data/*` | ✔ (hostile path test) |
| Corrupted / tampered local data | DB: `PRAGMA quick_check` on open; failure → quarantined `*.corrupt-<time>` and recreated. Settings: size-capped, schema-validated, clamped, bad paths dropped; corrupt file backed up and defaults used. Writes are atomic (temp + replace) | `SpacefulDatabase`, `SettingsStore` | ✔ |
| Leaking paths via logs | Log records only area, exception type and HRESULT — no messages, paths or stacks (Release). Debug builds add stacks for crashes only | `Diagnostics.Log`, `App` | Code review |
| Explorer argument injection on "Show in Explorer" | Paths validated (quotes impossible) and passed as a single quoted `/select,` argument | `Shell.Reveal` | Code review |

## Licensing (revenue integrity)
- Premium = the Store reports `IsActive` for the durable add-on (matched by Store ID or offer token). Implemented in `LicenseService`; unit-tested with a fake gateway.
- A purchase result of `Succeeded`/`AlreadyPurchased` is **never** trusted alone — the licence is re-queried; if it isn't active yet the user sees "Purchase received" (pending) and stays Free.
- Cancelled, network, server and "Store unavailable" outcomes leave the tier unchanged.
- Nothing licence-related is written to disk by Spaceful; `AppSettings` has no licence fields (a test enforces this). Offline use relies on the Store's own secure licence cache.
- A failed refresh never downgrades a licence verified earlier in the same session; a successful query showing no licence (e.g. refund) does.
- **Development simulator:** `DevelopmentStoreGateway` lives in `Licensing/Development/`, is wrapped in `#if SPACEFUL_DEV_LICENSING`, is `<Compile Remove>`d for any non-Debug configuration, and is only used when the process has no package identity. The MSIX target fails the build if configuration ≠ Release or the symbol is defined. Verified: the Release `Spaceful.dll` and the packaged `Spaceful.dll` contain no `DevelopmentStoreGateway` type.

## Dependencies
- Runtime: Windows App SDK 2.7.0, Microsoft.Data.Sqlite 10.0.15 (SQLitePCLRaw bundle). Nothing else — no analytics, ads, crash reporters or HTTP libraries.
- Versions are pinned centrally in `Directory.Packages.props`. NuGet Audit runs on every restore (`NuGetAuditMode=all`, level `low`), and `dotnet list package --vulnerable --include-transitive` reported **no vulnerable packages** on 2026-11-23.

## Packaging and permissions
- MSIX capability: `runFullTrust` only (required for every packaged WinUI 3 desktop app). No `broadFileSystemAccess`, no internet-server, no device capabilities.
- `app.manifest`: `asInvoker`, PerMonitorV2, long-path aware.
- No startup task, background task, service, scheduled task or shell extension is installed. Uninstalling the MSIX removes all Spaceful data (stored under the package's redirected LocalAppData).

## Not yet verified
- Windows App Certification Kit (WACK) has not been run (requires installing a signed package).
- Real Store purchase/refund flows (requires the Partner Center add-on and a Store-signed package).
- No third-party penetration test or fuzzing of path handling beyond the unit tests.
- Packaged builds on ARM64 hardware.

## Reporting a vulnerability
Contact the publisher through the support link on the Microsoft Store listing. Please don't include personal file names or paths in reports.

## Audit 2026-11-23 (second pass)
- **Developer data in the package:** Release builds now map build paths (`PathMap`, `ContinuousIntegrationBuild`), so DLLs no longer contain `C:\Users\<name>\…`. `tools/Verify-Release.ps1` scans every package for the builder's user name, profile path and repo path. No email, account or personal data exists anywhere in the code or package.
- **No network code:** no HttpClient/WebRequest/sockets/URLs in the app; only Windows' Store service is used for licensing.
- **Process launching:** only `explorer.exe` by absolute `%WINDIR%` path (prevents a planted `explorer.exe` beside the app being run) and ShellExecute for user-chosen, non-executable documents. The risky-type block list was widened (`.appinstaller`, `.diagcab`, `.xll`, `.website`, `.mht`, Access databases…).
- **Minimal native surface:** test-only interop (CreateHardLink) moved out of the shipped product.

### Payments
| Risk | Guard | Test |
|---|---|---|
| Charged twice | The Store never sells a durable add-on twice (returns AlreadyPurchased, no charge). Spaceful additionally re-checks ownership with the Store before opening any purchase window, so owners never see one | `Owner_is_never_shown_a_purchase_window`, `Buying_again_after_unlock_does_not_contact_the_store` |
| Two payment windows (double-click, two Buy buttons) | Purchases are serialised; a second request returns "already in progress" without contacting the Store | `Double_click_opens_only_one_purchase_window` |
| Stuck after a Store crash | Lock always released | `Store_exception_during_purchase_releases_the_lock` |
| Unlock without paying (editing files, settings, database) | Premium exists only in memory, derived from the Store's signed licence; no file Spaceful reads can grant it | `Nothing_on_disk_can_grant_premium`, `Settings_contain_no_licence_state` |
| Unlock via the developer simulator | Not compiled into Release/Store builds; verified in every package by `Verify-Release.ps1` | Release scan |
| Pending / failed / cancelled / offline / refunded | See Licensing section above | 11 licence tests + robot purchase scenarios |

**Residual risk (true of every client-side app):** someone with technical skill can decompile and patch any locally installed program, including Store apps, to skip a licence check. Patched copies can't be redistributed through the Store and are piracy, not a flaw in Spaceful's logic. Obfuscation only slows this down and adds cost and false-positive antivirus risk; it isn't used. If revenue from piracy ever matters, the next step would be an online entitlement check against a server you run (Microsoft's Store Services collection API), which this design can add without changing the free/premium table.
