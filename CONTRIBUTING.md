# Contributing to ProPlayer

Thank you for your interest in contributing to **ProPlayer**!

## Prerequisites

- **Windows 10 (1809 / 17763+) or Windows 11 (x64)**
- **Visual Studio 2022** (or Build Tools) with **Desktop development with C++** (MSVC x64)
- **CMake 3.20+**
- **.NET 8 SDK** (x64)
- **FFmpeg 9 shared dev build** (`include/`, `lib/`, `bin/`) extracted to `third_party/ffmpeg/`
  - Recommended: [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) `ffmpeg-master-latest-win64-gpl-shared.zip`
- *(Optional)* **Inno Setup 6** for compiling `installer/ProPlayer.iss`

## Building from Source

```powershell
# 1. Configure and build the native C shim (ffshim.dll)
cmake -S . -B build/native -G "Visual Studio 17 2022" -A x64
cmake --build build/native --config Release

# 2. Stage native DLLs for ProPlayer.csproj
New-Item -ItemType Directory -Path src/ProPlayer/natives -Force | Out-Null
Copy-Item build/native/third_party/ffshim/Release/ffshim.dll src/ProPlayer/natives/ -Force
Copy-Item third_party/ffmpeg/bin/av*.dll, third_party/ffmpeg/bin/sw*.dll src/ProPlayer/natives/ -Force

# 3. Build or publish the WinUI 3 application
dotnet build src/ProPlayer/ProPlayer.csproj -c Release -p:Platform=x64
dotnet publish src/ProPlayer/ProPlayer.csproj -c Release -p:Platform=x64 -o dist/ProPlayer -nologo
```

### Native Shim ABI Rules

`third_party/ffshim/ffshim.h` is the sole boundary between FFmpeg and C#. Whenever you modify a struct, field order, or exported function in `ffshim.h`, update `src/ProPlayer/Media/FfShim.cs` in the exact same commit.

- Strings inside `FFPStreamInfo` are fixed UTF-8 byte arrays decoded manually (never ANSI / `ByValTStr`).
- Always rebuild and re-stage `ffshim.dll` into `src/ProPlayer/natives/` after changing `ffshim.c`.
- Never share a single `ffp_*` handle across threads.

## Adding a New Language Pack (`src/ProPlayer/locales/`)

When localization packs are used in `src/ProPlayer/locales/`:

1. Copy the base language JSON file (for example `en.json`) to `src/ProPlayer/locales/<bcp47>.json` (such as `de.json`, `es.json`, `fr.json`, `ja.json`).
2. Save the file as **UTF-8 without BOM**.
3. Keep all JSON keys and format placeholders (`{0}`, `{1}`, etc.) identical to the base file; translate only the string values.
4. Keep UI labels concise so buttons, menus, and tooltips fit cleanly inside the compact player bar and settings dialogs.
5. Note any new language in your pull request description and test switching to it at runtime.

## Code Style & Guidelines

- **C#**: file-scoped namespaces, `nullable enable`, `ImplicitUsings`, English code comments, event handlers named `OnXxxClick` / `OnMenuXxx` / `OnXxxToggled`.
- **C (ffshim)**: C11, MSVC `/W3 /O2 /utf-8`, exported symbols via `FFSHIM_API`.
- **Encoding**: Always save source, XAML, JSON, Markdown, and installer files as **UTF-8 without BOM**. Do not rewrite Cyrillic files with PowerShell 5.1 `Get-Content`/`Set-Content` without explicit UTF-8 encoding.
- **Dependencies**: Avoid adding new NuGet packages or MVVM frameworks without discussing it in an issue first.
- **Shortcuts**: Handle hotkeys in `MainWindow.OnRootKeyDown` rather than `KeyboardAccelerator` (WinUI displays accelerator tooltips over video).
- **Startup latency**: Keep `MainWindow`'s constructor and `OnRootLoaded` lightweight; initialize D3D11 lazily on first open.

## Pull Request Checklist

- [ ] Build succeeds cleanly in Release x64 (both native `ffshim` and C# app).
- [ ] Tested against representative media in `samples/` (video with alpha, multi-track MKV, audio-only, photo/RAW).
- [ ] No generated artifacts (`build/`, `dist/`, `natives/*.dll`, `*.proplayer.json`) committed.
- [ ] Documentation (`README.md`, `CHANGELOG.md`) updated if user-facing behavior or shortcuts changed.
