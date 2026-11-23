# Spaceful — Privacy

**Short version:** Spaceful works entirely on your PC. It has no account, no analytics, no advertising and no telemetry. It never uploads your files, file names, folder paths or reports. The only network traffic comes from Microsoft Store checking whether you own Spaceful Premium.

## What Spaceful processes
| Data | Why | Where it goes |
|---|---|---|
| File and folder names, paths, sizes, dates, attributes | To browse, analyse and find large files | Memory only, while the app is open |
| File **contents** | Only when you run Duplicates: files of identical size are read to compute SHA-256 fingerprints | Memory only; contents are never stored or sent |
| Files you choose to move or recycle | Only when you confirm | Moved within the same folder, or to the Windows Recycle Bin |

Spaceful does not open file contents during storage analysis, large-file search, browsing or organisation previews.

## What Spaceful stores (on this PC only)
Location: `%LOCALAPPDATA%\Spaceful` (for the Store version, Windows keeps this inside the app's private package storage and deletes it on uninstall).

| File | Contents | Your control |
|---|---|---|
| `settings.json` | Theme, size units, default scan folders, excluded folders, start page, window size, notification and history preferences | Settings page |
| `spaceful.db` | Recent folders opened in Explore; totals of past analyses (path, total size, file/folder counts, per-category totals); the undo journal for organisation changes (source and destination paths) | Settings → Privacy → *Remember recent activity* off; *Clear history* |
| `logs\spaceful.log` | Error records: time, area name, error type and code. **No file names, paths or messages.** Capped at 256 KB | Delete any time |

No file contents, hashes, thumbnails or full scan results are stored. Exported reports are written only where you choose to save them.

## What Spaceful transmits
- **Microsoft Store licensing:** Spaceful asks Windows' Store service whether your Microsoft account owns the Spaceful Premium add-on, and shows the Store's purchase window when you choose to buy. This is handled by Microsoft under the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement). Spaceful sends no file data as part of this.
- **Updates** are delivered by Microsoft Store.
- **Nothing else.** Spaceful contains no telemetry, crash-reporting, analytics or advertising SDKs, and makes no other network requests.

## Notifications
If enabled, Spaceful may show a Windows notification when a long scan finishes while it's in the background. The notification is created locally and mentions only the scan you ran.

## Children
Spaceful doesn't collect personal information from anyone, including children.

## Contact
Use the support link on Spaceful's Microsoft Store page.
