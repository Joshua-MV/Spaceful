# Spaceful — Testing

## Automated tests
`tests/Spaceful.Core.Tests` (xUnit v3, Microsoft.Testing.Platform) — 124 tests (123 run by default, 1 opt-in).

```powershell
dotnet build tests/Spaceful.Core.Tests
dotnet exec tests/Spaceful.Core.Tests/bin/Debug/net10.0-windows/Spaceful.Core.Tests.dll
# or: dotnet test --project tests/Spaceful.Core.Tests
```

Every test that touches the disk works inside its own `%TEMP%\SpacefulTests\<guid>` directory (`TempTree`), cleaned up afterwards without following junctions. Tests never touch real user files: destructive tests use a `FakeRecycleBin` that asserts every path is inside the temp tree. App data and logs are redirected to a temp folder for the test run.

| Area | What is covered |
|---|---|
| Path safety | Traversal (`..`), device paths, `\\?\` prefixes, ADS, quotes, relative paths, segment-aware containment, safe names |
| Protected locations | Windows, System32, Program Files, `$Recycle.Bin`, drive roots, profile root, AppData |
| Folder scanning / analysis | Exact totals, tree sizes and counts, sorting, categories, largest files/folders, 5,000-file directory, hidden files, junction loops (two junctions incl. one pointing to an ancestor), access-denied folder via a real deny ACE, cancellation, pause/resume, cancel-while-paused, invalid & missing paths, system-area classification |
| Treemap | Area proportionality, bounds, no overlaps, zero weights |
| Hashing | SHA-256 known vector, partial vs full hash, reading files held open by another writer |
| Duplicates | Same content different names, same name different content, same size different content, difference after the partial-hash region, hard links not reported, empty/min-size files, overlapping roots, junctions, protected locations, dependency folders, cancellation, progress phases |
| Large files | Threshold, ordering, max results/truncation, exclusions, dependency folders |
| Deletion safety | Valid recycle, protected/drive root/missing/relative refused, System attribute refused, changed-since-scan refused, per-file Recycle Bin errors, keep-one-copy rule, network paths have no Recycle Bin |
| Organisation | Plans by type/images/installers/stale, no overwrite (`(2)` naming), skips partial downloads, hidden, Office lock files, recent files; apply + undo round trip removes created folders; destination appearing after planning; undo when original name is taken; forged plan outside root refused; protected root refused |
| Database | Round trip with hostile paths (parameterisation), disable history, corruption recovery (garbage file → quarantined + recreated), reopen persistence, malformed category data |
| Settings | Round trip, corrupt JSON → defaults + backup, clamping & bad-path removal, **no licence fields** |
| Licensing | Starts Free, active licence unlocks, purchase verified before unlocking, "succeeded" without licence stays Free (pending), cancelled/network/server/unavailable stay Free, already-purchased restores, offline keeps session-verified licence, offline without verification stays Free, exceptions fail closed, refund revokes, Store change event refreshes |
| Entitlements | Every feature configured, premium features locked in Free, free utility preserved, unknown features fail closed |
| Reports | CSV formula-injection escaping, HTML encoding + CSP |
| Formatting | Binary/decimal sizes |

Opt-in: `SPACEFUL_RUN_RECYCLE_TESTS=1` runs a round trip through the real Windows Recycle Bin (leaves one small test file there).

## Manual / UI verification performed (2026-11-23, Debug, x64, Windows 11 26100)
Driven through Windows UI Automation (`tools/Invoke-UI.ps1`) with window-only captures (`tools/Capture-Window.ps1`):
- Home: live drive capacity, empty states, breakdown from a real analysis, recents, light and dark themes.
- Storage: full system-drive analysis (hundreds of thousands of files) in seconds; progress bar, pause/cancel controls, unreadable-folder and linked-folder notices, treemap, ranked lists. Idle CPU after the scan ≈ 0; working set ≈ 240 MB with the whole-drive tree in memory.
- Large files: a full user profile searched in a few seconds.
- Duplicates: the default folders searched and grouped in under a minute.
- Organise: Downloads image rule preview (not applied to real files).
- Premium: upgrade dialog, simulated purchase → unlock only after licence query.
- Explore: navigation, breadcrumbs, responsive details pane.

Bugs found and fixed during this pass: BreadcrumbBar overflow item crashed typed `x:Bind` templates; empty state visible during first scan; screen readers announced type names for list items; Explorer columns too narrow at 1280 px; "Other" dominating the category breakdown; dev folders producing unsafe duplicate suggestions.

## Not yet covered
- UI automation tests are ad-hoc scripts, not a CI suite.
- Packaged (MSIX) runtime, WACK, real Store purchases (see MICROSOFT_STORE_RELEASE.md).
- ARM64 hardware, high-contrast themes (resources defined, not visually inspected), screen-reader walkthrough with Narrator.
- Very large trees (multi-million files) for memory ceiling.

## End-to-end UI test (robot)
`tools/Run-UiTests.ps1` drives the real app through Windows UI Automation — 77 checks across every page, in Free and in simulated Premium, including real Recycle Bin deletes, organisation moves and undo.

```powershell
powershell -ExecutionPolicy Bypass -File tools\Run-UiTests.ps1
```

Safety: it works only inside `%USERPROFILE%\SpacefulTestLab` (re-created by `tools/New-TestLab.ps1` with generated files) and runs the app against an isolated data folder (`SPACEFUL_DATA_DIR`, honoured by Debug builds only), so your real files, settings and history are never touched. It never sends keystrokes (which could land in another window); everything is done through accessibility actions. Test files it deletes go to your Recycle Bin (~650 MB) — empty it afterwards. It closes any open Spaceful window first.

Last result (2026-11-23): **77/77 passed**. Not automatable: the Windows folder picker and Save dialog (their inner controls aren't exposed to UI Automation) — check by hand: Storage → Choose a folder…, Large files → Change…, Organise → Choose…, Storage → Export report (Premium).

## Release verification
`tools/Verify-Release.ps1` builds the Store package and fails if it contains your Windows user name, profile or repository path, the licence simulator, the Debug data-folder switch, or any capability besides runFullTrust. Run it before every upload.

## Bugs found by the full test pass (all fixed)
Explore grid→list toggle left the grid showing; Storage list tabs unreachable by screen readers (SelectorBar exposed one tab); icon+text buttons had no accessible name; licence badge not announced; no visible delete button in Explore; build paths containing the Windows user name embedded in release DLLs; `explorer.exe` launched by bare name; purchase window could be opened twice / for an existing owner.
