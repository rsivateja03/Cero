# Third-Party Notices

**Cero** — Copyright © 2026 Sivateja
Source: https://github.com/rsivateja03/Cero
Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE). This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

Cero dynamically links, embeds, or redistributes the following third-party components:

---

## Runtime & Bundled Components

### 1. mpv / libmpv (`libmpv-2.dll`, `v0.42.0`)
- **Copyright:** © 2000–2026 mpv/MPlayer/mplayer2 projects
- **License:** GPL build (GPLv2+ / GPLv3-compatible; distributed with Cero under GPL-3.0)
- **Bundled release:** `libmpv-v0.42.0-x86_64-w64-mingw32-gpl.zip` — https://github.com/mpv-player/mpv/releases/tag/v0.42.0
- **Source repository:** https://github.com/mpv-player/mpv
- **Notes:** Not committed to this repository; fetched during release builds. The prebuilt GPL archive statically bundles FFmpeg, `libass`, `libplacebo`, and related codecs/libraries depending on the upstream build configuration. Corresponding source and build metadata are published at the release tag linked above.

### 2. Microsoft Fluent UI System Icons
- **Usage:** Embedded vector paths in `src/Cero.App/Themes/FluentIcons.xaml` and taskbar `.ico` assets in `assets/taskbar/`
- **Copyright:** Copyright (c) Microsoft Corporation
- **License:** MIT License (full text below)
- **Source repository:** https://github.com/microsoft/fluentui-system-icons

### 3. CommunityToolkit.WinUI.Controls.SettingsControls (`8.3.261208`)
- **Usage:** `SettingsCard` and `SettingsExpander` controls in the Settings window
- **Copyright:** Copyright © .NET Foundation and Contributors
- **License:** MIT License (full text below)
- **Source repository:** https://github.com/CommunityToolkit/Windows

### 4. ONNX Runtime (`onnxruntime.dll`, `1.28.3`)
- **Usage:** Redistributed transitively by `Microsoft.WindowsAppSDK` `2.7.2`
- **Copyright:** Copyright (c) Microsoft Corporation
- **License:** MIT License (full text below)
- **Source repository:** https://github.com/microsoft/onnxruntime

### 5. Microsoft Windows App SDK (`2.7.2`) & Redistributed Microsoft Components
- **Usage:** `WindowsAppRuntimeInstall-x64.exe` (installer prerequisite) and binplaced runtime libraries pulled by `Microsoft.WindowsAppSDK` `2.7.2`:
  - `Microsoft.WindowsAppRuntime.Bootstrap.dll` (`2.7`)
  - `Microsoft.Windows.ApplicationModel.Background.UniversalBGTask.dll` (`2.7`)
  - `Microsoft.Windows.AI.MachineLearning.dll` (`2.5.103.17196`)
  - `DirectML.dll` (`1.15.4`)
  - `Microsoft.Web.WebView2.Core.dll` and `WebView2Loader.dll` (`1.0.3719.77`)
- **Copyright:** Copyright (c) Microsoft Corporation. All rights reserved.
- **License:** Microsoft Software License Terms (redistributed unmodified under the Distributable Code terms of the Windows App SDK license; not relicensed under GPL-3.0)
- **Source repository:** https://github.com/microsoft/WindowsAppSDK

---

## Build & Test Dependencies (not redistributed)

- **MinVer** (`8.0.0`) — Apache-2.0 License — https://github.com/adamralph/minver
- **Inno Setup** (`7.1.1`) — Inno Setup License — https://github.com/jrsoftware/issrc
- **FlaUI.UIA3** (`5.0.0`) — MIT License — https://github.com/FlaUI/FlaUI
- **xUnit** (`2.9.3`) & **xunit.runner.visualstudio** (`3.1.4`) — Apache-2.0 License — https://github.com/xunit/xunit
- **Microsoft.NET.Test.Sdk** (`17.14.1`) — MIT License — https://github.com/microsoft/vstest

---

## MIT License Text

Applies to the MIT-licensed components listed above (each retaining its own copyright notice):

- Copyright (c) Microsoft Corporation (Fluent UI System Icons, ONNX Runtime)
- Copyright © .NET Foundation and Contributors (Windows Community Toolkit)

```text
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
