# Changelog

All notable changes to **ProPlayer** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.7.1 Beta] - 2026-12-30

### Added
- **Native Blackmagic RAW (`.braw`) Playback**: Dedicated `BrawPlayer` wrapping `BrawClipDecoder` for live BGRA8 (`Layout = 4`) GPU-accelerated playback with automatic half-res scaling above 2560 px while playing, full-res pause/step frames, Blackmagic Film Gen5 → Rec.709 auto-LUT support, `CameraType` in file info, and full-res screenshots.
- **Blackmagic RAW SDK Download Dialog**: Friendly monochrome dialog prompting users to install the free Blackmagic RAW Player / SDK from Blackmagic Design when `BlackmagicRawAPI.dll` is not installed.
- **Windows Taskbar Status (`ITaskbarList3`)**: Live playback progress bar and play/pause overlay badge on the taskbar button.

## [0.7.0 Beta] - 2026-12-30

### Added
- **Video Playback Engine**: Custom C11 FFmpeg shim (`ffshim.dll`) + WinUI 3 + Direct3D 11 rendering pipeline with direct planar YUV (8/10/12/16-bit, 4:2:0 / 4:2:2 / 4:4:4) and semi-planar NV12/P010 shaders, BT.601/709/2020 color matrices, limited/full range handling, and rotation metadata support.
- **ProRes 4444 / 4444 XQ & Alpha Channel**: Native YUVA 10/12-bit decoding with GPU checkerboard compositing so transparent backgrounds stay accurate without burning in black.
- **Hardware Decoding (D3D11VA)**: GPU-accelerated decode path for H.264, HEVC, VP9, and AV1 (`HW` badge); software decode for ProRes/DNxHR and Apple ProRes RAW (`prores_raw`).
- **HDR Metadata Detection**: PQ/HLG transfer detection surfaced in media info panel.
- **3D LUT & Sony XML Support**: Foundation for `.cube` 3D LUT color transforms and Sony camera XML sidecar metadata.
- **Blackmagic RAW (`.braw`) SDK Discovery**: Non-crashing `.braw` detection and runtime probe (`BrawSupport`) locating `BlackmagicRawAPI.dll` across local app folder, Blackmagic RAW Player/SDK, and DaVinci Resolve, with export verification (`CreateBlackmagicRawFactoryInstanceFromPath` / `CreateBlackmagicRawFactoryInstance`) and actionable user guidance.
- **Zero-Copy Projector Output**: Multi-display projector windows (`ProjectorWindow`) driven directly from the shared D3D11 `VideoRenderer`.
- **Picasa-Fast Photo & Camera RAW Viewer**: 3-tier `ImageLoader` pipeline (WIC with EXIF orientation and sRGB color management, embedded full-res JPEG extraction for Camera RAW formats including `.dng`, `.cr2`, `.cr3`, `.nef`, `.arw`, `.orf`, `.rw2`, `.raf`, `.pef`, `.srw`, plus FFmpeg fallback), LRU full-image and filmstrip thumbnail caches, background neighbor prefetch, zoom/pan, and folder browsing.
- **Audio Engine & Waveform**: WASAPI shared-mode output (`AudioEngine`) acting as the master A/V sync clock, multi-audio track switching (`A`), mute/volume controls, and waveform visualization (`AudioWaveformView` / `WaveformBuilder`).
- **Subtitles**: Built-in text subtitle decoding (SRT, ASS, `mov_text`, WebVTT) with crisp centered overlay (`V` / `C`).
- **Seamless Loop**: Continuous single-click or hotkey (`R`) looping.
- **Slow / Network Buffering**: Automatic path classification (`MediaSourceProbe`) switching between local low-latency and network/optical deep-queue rebuffer profiles (24-frame video queue, 1500 ms audio target, debounced scrubbing thumbnails).
- **Timeline Preview & Sidecar Markers**: Dedicated thumbnail decoder with caching, frame-accurate seeking, and color-coded markers stored in `<file>.proplayer.json` sidecar files with CSV export API.
- **Frameless Windows 11/10 UI**: Native `DesktopAcrylicBackdrop` (Win11) and DWM acrylic (Win10), frosted-blur D3D11 bottom bar, auto-hiding chrome, floating/full-width bar styles, recent files dropdown, info & markers drawer (`I`), and PNG full-resolution screenshots (`S`).
- **System Media Transport Controls (SMTC)**: OS media key and overlay integration target.
- **Windows Installer & Explorer Integration**:
  - Multi-language Inno Setup 6 installer (`installer/ProPlayer.iss` — English, Russian, German, Spanish) supporting per-user and per-machine installs, Windows 10/11 Default Apps registration, Explorer context menu, and conditional `ProPlayerThumb.dll` shell thumbnail provider registration.
  - Standalone PowerShell local install/uninstall scripts (`installer/install-local.ps1`, `installer/uninstall-local.ps1`).
- **CI / Release Automation**: GitHub Actions workflows for build verification (`.github/workflows/build.yml`) and tagged self-contained releases + Inno Setup installer + portable zip (`.github/workflows/release.yml`).
