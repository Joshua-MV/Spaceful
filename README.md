# Spaceful

A premium, privacy-first Windows 11 utility for understanding and organising your files: storage analysis with an interactive treemap, a content-based duplicate finder, a large-file finder, smart organisation with preview and undo, and a fast file explorer. Native WinUI 3, local-only, one-time Premium purchase through Microsoft Store.

## Build and run (development)
Requires the .NET 10 SDK on Windows 10 19041+ / Windows 11. No Visual Studio needed.

```powershell
dotnet build Spaceful.slnx
.\src\Spaceful.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\Spaceful.exe
```

Debug builds are unpackaged and use an **in-memory Store simulator** (title bar shows "Development licensing"; Settings → Developer licensing picks the next simulated Store response). Release builds and Store packages never contain it.

## Test
```powershell
dotnet build tests/Spaceful.Core.Tests
dotnet exec tests/Spaceful.Core.Tests/bin/Debug/net10.0-windows/Spaceful.Core.Tests.dll
```

## Store package
```powershell
dotnet build src/Spaceful.App -c Release -p:SpacefulMsix=true -p:Platform=x64
```
See [MICROSOFT_STORE_RELEASE.md](MICROSOFT_STORE_RELEASE.md).

## Documents
- [ARCHITECTURE.md](ARCHITECTURE.md): structure, design decisions, free vs premium
- [SECURITY.md](SECURITY.md): threat model and mitigations
- [PRIVACY.md](PRIVACY.md): what is processed, stored and transmitted
- [TESTING.md](TESTING.md): test strategy and results
- [MICROSOFT_STORE_RELEASE.md](MICROSOFT_STORE_RELEASE.md): packaging and publishing

## Tools
- `tools/Generate-Assets.ps1`: renders every icon/tile/splash asset and the `.ico` from one vector definition.
- `tools/Invoke-UI.ps1`, `tools/Capture-Window.ps1`: UI Automation smoke-test helpers (capture the Spaceful window only).
