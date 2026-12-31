<p align="center">
  <img src="installer/assets/logo-256.png" width="64" height="64" alt="Cero logo" />
</p>
<h1 align="center">Cero</h1>
<p align="center">A WinUI 3 + <code>libmpv</code> video player for Windows x64, published as Native AOT.</p>

![Cero playing Big Buck Bunny with the edge-gradient OSD](assets/screenshots/player-hero.jpg)

## Download

Download the latest installer (`Cero-Setup-<version>-x64.exe`) from **[GitHub Releases](https://github.com/rsivateja03/Cero/releases/latest)** (or browse [all releases](https://github.com/rsivateja03/Cero/releases)).

- **OS:** Windows 10/11 x64
- **Bundled:** `libmpv-2.dll` (`v0.42.0`, GPL build) and the Windows App SDK `2.7.2` runtime installer
- **Checksums:** Each release includes a `.sha256` file next to the installer. The installer is not code-signed, so Windows SmartScreen may warn on first run.
- **Data & logs:** `%LOCALAPPDATA%\Cero\` (settings, resume state, shader cache, subtitle fonts, rotating logs in `logs\`)

## What it does

- **Playback:** Direct3D 11 `gpu-next` (or `gpu`) output, hardware decoding (`auto-safe`), HDR passthrough and tone-mapping, deinterlacing, display-refresh sync, motion interpolation, and stackable GLSL shaders (`G` to cycle).
- **UI & overlays:** Edge-gradient, solid-panel, and floating-pill OSD layouts; software-decoded keyframe hover thumbnails on the seek bar; stats HUD (`I`); keyboard shortcuts overlay (`?`); Outlined/Solid Fluent icons.
- **Files & subtitles:** Folder-based playlists with natural sorting (`P`), drag-and-drop for videos, external audio tracks, and subtitles (`.srt`, `.ass`, `.ssa`, `.vtt`), custom subtitle fonts and color/size/border/shadow styling, audio device picker.
- **Supported video containers:** `.mkv`, `.mp4`, `.m4v`, `.webm`, `.mov`, `.avi`, `.wmv`, `.flv`, `.mpg`, `.mpeg`, `.ts`, `.mts`, `.m2ts`.
- **Window & input:** Aspect-ratio-locked resizing, optional fit-to-video and remember position/size, always on top (`T`), Precision Touchpad and wheel gestures, customizable context menu, customizable shortcuts including custom `mpv` commands.
- **Windows integration:** SMTC media controls, taskbar thumbnail buttons, Default Apps registration, optional single-instance mode, live settings sync across windows, and `.backup` export/import.

**Not included:** `yt-dlp` / online streaming URLs and standalone audio-only playback.

## Screenshots

![Stats overlay, keyboard shortcuts, and solid-panel OSD](assets/screenshots/player-overlays.jpg)

<table>
  <tr>
    <td><img src="assets/screenshots/settings-video.jpg" alt="Video settings with blurred edges and hover seek thumbnail" /></td>
    <td><img src="assets/screenshots/settings-subtitles.jpg" alt="Subtitle settings and color picker" /></td>
  </tr>
  <tr>
    <td align="center">Video settings, blurred edges, and hover seek preview</td>
    <td align="center">Subtitle appearance and color picker</td>
  </tr>
</table>

<sub>Screenshots use <em>Big Buck Bunny</em> (&copy; Blender Foundation, CC BY 3.0).</sub>

## AI usage

Most of the code in this repo was written by AI. I directed the features, UI/UX choices, and manual testing/bug-finding, and had AI handle implementation, debugging, and audits.

## Building from source

### Prerequisites

- Windows 10/11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`net10.0` / `net10.0-windows10.0.26100.0`)
- Visual Studio C++ Desktop build tools (required for Native AOT publishing)
- NuGet dependencies (restored automatically — see [Directory.Packages.props](Directory.Packages.props)):
  - `Microsoft.WindowsAppSDK` `2.7.2`
  - `CommunityToolkit.WinUI.Controls.SettingsControls` `8.3.261208`
  - `MinVer` `8.0.0`
  - Test only: `FlaUI.UIA3` `5.0.0`, `xunit` `2.9.3`, `xunit.runner.visualstudio` `3.1.4`, `Microsoft.NET.Test.Sdk` `17.14.1`

### External binaries (not committed to Git)

1. **`libmpv-2.dll`** — Download [`libmpv-v0.42.0-x86_64-w64-mingw32-gpl.zip`](https://github.com/mpv-player/mpv/releases/tag/v0.42.0) and copy `libmpv-2.dll` to `src/Cero.App/libmpv-2.dll`.
2. **Installer only:**
   - Download [`WindowsAppRuntimeInstall-x64.exe`](https://aka.ms/windowsappsdk/2.7/2.7.2/windowsappruntimeinstall-x64.exe) (Windows App SDK `2.7.2`) to `installer/WindowsAppRuntimeInstall-x64.exe`.
   - Install [Inno Setup `7.1.1`](https://github.com/jrsoftware/issrc/releases/tag/is-7_1_1) (or 6.7+).

### Commands

```powershell
# Build
dotnet build Cero.slnx -c Release -p:Platform=x64

# Test
dotnet test tests/Cero.Core.Tests/Cero.Core.Tests.csproj -c Release -p:Platform=x64
dotnet test tests/Cero.Platform.Tests/Cero.Platform.Tests.csproj -c Release -p:Platform=x64
dotnet test tests/Cero.UiTests/Cero.UiTests.csproj -c Release -p:Platform=x64

# Publish Native AOT & build installer
powershell -ExecutionPolicy Bypass -File installer\build-release.ps1
```

Versions come from Git `v*` tags via `MinVer` (or pass `-SetVersion x.y.z` to `build-release.ps1`). Pass `-SkipInstaller` to publish to `publish\Cero` without Inno Setup.

## License

Cero is licensed under **GPL-3.0** — see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
