# Cero

A clean, Native AOT **WinUI 3 + `libmpv`** video player for Windows x64.

## Highlights
- **Direct D3D11 `gpu-next` playback:** HDR tone-mapping, optional HDR passthrough, hardware decoding (`auto-safe`), deinterlacing, display-refresh sync, motion interpolation, and stackable GLSL shaders (`G` to cycle).
- **Modern Windows 11 chrome:** Edge gradient, solid panel, and floating pill OSD layouts; custom top bar; translucent Stats/Info HUD (`I`); live timeline hover & drag timestamp pill; smooth fade animations; Fluent icons (`Outlined` / `Solid`).
- **Smart windowing:** Hardcoded `80%` default launch size, optional `Fit window to video aspect ratio` with container-header pre-sizing and `WM_SIZING` aspect locking, `Remember window position & size`, and per-instance `Always on top` (`T`).
- **Library & input UX:** Folder drop playlists (`P`, natural sorting), external audio/subtitle drop, custom subtitle fonts & styling, audio device switching, customizable right-click menu, Precision Touchpad / wheel gestures, and customizable keyboard shortcuts (`?` overlay) with validated custom mpv commands.
- **OS integration:** Windows `SystemMediaTransportControls` (SMTC), `ITaskbarList3` taskbar thumbnail buttons, Windows Default Apps registration (`Open Default apps` button), optional single-instance mode, multi-instance live settings sync, `.backup` export/import, and layer-split rotating logs (`%LOCALAPPDATA%\Cero\logs\`).

## Architecture
Cero is organized as a strictly acyclic solution (`Cero.slnx`) with Native AOT compatibility and zero reflection:
- `src/Cero.Core` — Pure `net10.0` models, persistence (source-gen JSON), playback helpers, preferences, and validation.
- `src/Cero.Native` — Isolated `[LibraryImport]` P/Invokes and raw Win32 / DXGI / `libmpv` interop.
- `src/Cero.Platform` — OS services, IPC (`SingleInstanceGate`, `ReloadGate`), SMTC, and keyboard/touchpad mapping.
- `src/Cero.App` — WinUI 3 shell, controllers, themes, and Windows UI.
- `tests/` — `Cero.Core.Tests`, `Cero.Platform.Tests`, and FlaUI end-to-end `Cero.UiTests`.

## Prerequisites to Build
- Windows 10/11 x64
- .NET SDK (`net10.0` / `net10.0-windows10.0.26100.0`) with Visual Studio C++ Desktop build tools (for Native AOT publishing)
- Windows App SDK `2.7.2` (restored via NuGet)
- **External binaries (not committed to Git due to GitHub's 100 MB limit):**
  - Place a 64-bit **`libmpv-2.dll`** at `src/Cero.App/libmpv-2.dll` (bundled build is GPL — see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).
  - For building the installer, place **`WindowsAppRuntimeInstall-x64.exe`** at `installer/WindowsAppRuntimeInstall-x64.exe` and install Inno Setup 6.7+ / 7.x.

## Build, Test & Package
```powershell
# Build solution
dotnet build Cero.slnx -c Release -p:Platform=x64

# Run tests
dotnet test tests/Cero.Core.Tests/Cero.Core.Tests.csproj -c Release -p:Platform=x64
dotnet test tests/Cero.Platform.Tests/Cero.Platform.Tests.csproj -c Release -p:Platform=x64
dotnet test tests/Cero.UiTests/Cero.UiTests.csproj -c Release -p:Platform=x64

# Publish Native AOT & build installer
powershell -ExecutionPolicy Bypass -File installer\build-release.ps1
```

## License
Cero is licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

