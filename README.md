<div align="center">

# ProPlayer

### The Fast, Modern Windows Media Player That Opens Almost Everything

**Native WinUI 3 + Direct3D 11 + FFmpeg 9 media player for Windows 10 & Windows 11.**  
Play **4K/8K HDR video**, **ProRes 4444 with Alpha**, **Blackmagic RAW (.braw)**, **5.1 / 7.1 surround audio**, **lossless FLAC**, and **21 Camera RAW photo formats** — with instant warm-start, GPU 3D LUTs, EBU R128 loudness leveling, 300% volume boost, and built-in Whisper AI subtitles.

<br />

<a href="https://github.com/absolutecinemaa/ProPlayer/releases/latest/download/ProPlayer-Setup-x64.exe">
  <img src="https://img.shields.io/badge/⬇_DOWNLOAD_PROPLAYER_0.7.2_BETA-Windows_10_/_11_(x64_.exe)-111318?style=for-the-badge&logo=windows&logoColor=white&labelColor=2563EB" alt="Download ProPlayer 0.7.2 Beta for Windows x64" height="48" />
</a>

<br /><br />

[![Latest Release](https://img.shields.io/github/v/release/absolutecinemaa/ProPlayer?include_prereleases&style=flat-square&label=Latest%20Release&color=2563EB)](https://github.com/absolutecinemaa/ProPlayer/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0f172a?style=flat-square)](https://github.com/absolutecinemaa/ProPlayer/releases/latest)
[![License](https://img.shields.io/badge/License-MIT-10b981?style=flat-square)](LICENSE)
[![Languages](https://img.shields.io/badge/Languages-EN%20%7C%20RU%20%7C%20DE%20%7C%20ES%20%7C%20ZH-334155?style=flat-square)](#)

> **Just want to install it?** Click the blue **Download** button above and run `ProPlayer-Setup-x64.exe`.  
> One-click installer includes automatic file associations and Windows Explorer thumbnails (even for ProRes, Alpha, RAW, and audio!).

<br />

![ProPlayer — Fast Native Windows Video Player with Deep Smoked Glass UI, GPU 3D LUTs, and Subtitles](docs/preview.png)

</div>

---

## Why ProPlayer?

Most Windows media players force a trade-off: **VLC** looks dated and struggles with ProRes Alpha, RAW, and modern HiDPI UI; **Windows Media Player / Movies & TV** can't open MKV, ProRes, BRAW, or FLAC properly; **DaVinci Resolve / Premiere** take 20 seconds just to preview a single clip.

**ProPlayer gives you YouTube-level simplicity + Picasa-fast photo browsing + broadcast post-production tools** in one lightweight, native Windows app that opens files in milliseconds.

| Feature | **ProPlayer** | VLC | Windows Media Player |
|---|:---:|:---:|:---:|
| **Instant Warm-Start** (reopens files in < 50 ms) | **Yes** | No | No |
| **Modern Deep Smoked Glass UI** (+ Solid Fill mode for low-end PCs) | **Yes** | Legacy Qt | Basic |
| **ProRes 4444 / 4444 XQ with True Alpha** (checkerboard or frosted desktop glass) | **Yes** | Broken / opaque | No |
| **Native Blackmagic RAW (`.braw`) & Cinema RAW** (EXR, DPX, DNxHR, Bayer) | **Yes** | No | No |
| **GPU 3D `.cube` LUTs + Auto Sony S-Log / HDR Tone-Mapping** | **Yes** | No | No |
| **Frame-Accurate Paused Scrubbing & Rock-Solid A/V Sync (< 8 ms)** | **Yes** | Keyframe lag | Keyframe lag |
| **5.1 / 7.1 Surround + Real-Time EBU R128 Loudness Leveler + 300% Boost** | **Yes** | Basic compressor | No |
| **Built-In Offline Whisper AI Subtitles** (transcribe, search, edit, `.srt/.vtt/.ass`) | **Yes** | No | No |
| **OBS-Style Zero-Copy Fullscreen Projector** (clean feed to 2nd/3rd monitor) | **Yes** | No | No |
| **21 Camera RAW Photo Formats + Animated Filmstrip + 5%–1200% Zoom** | **Yes** | No | Partial |
| **Windows Explorer Thumbnails for ProRes, Alpha, RAW & Audio** | **Yes** | No | No |

---

## Plays Almost Every Media Format Out of the Box

| Category | Supported Formats |
|---|---|
| **Video** | MP4, MKV, MOV, WebM, AVI, WMV, TS, M2TS, MTS, MXF, MPG, MPEG, FLV, 3GP, OGV, VOB — H.264, H.265/HEVC (8/10/12-bit), AV1, VP9, ProRes 422/4444/XQ, DNxHR/DNxHD, CineForm, HDR PQ & HLG |
| **Cinema & RAW Video** | Blackmagic RAW (`.braw` via installed Blackmagic RAW SDK), OpenEXR, DPX, JPEG2000/XYZ12 MXF, Bayer RAW, ProRes RAW |
| **Audio & Surround** | MP3, FLAC, WAV, M4A, AAC, OGG, Opus, WMA, ALAC, AIFF, AC-3, E-AC-3, DTS — **Mono, Stereo, 5.1, and 7.1** discrete WASAPI output |
| **Photos & Camera RAW** | JPG, PNG, WebP, GIF, BMP, TIFF, HEIC, AVIF, ICO + **21 Camera RAW formats**: `.cr2`, `.cr3`, `.nef`, `.arw`, `.dng`, `.orf`, `.rw2`, `.raf`, `.pef`, `.srw`, `.3fr`, `.iiq`, `.rwl`, `.erf`, `.kdc`, `.dcr`, `.mrw`, `.nrw`, `.sr2`, `.srf`, `.x3f` |
| **Subtitles & Color** | Embedded SRT/ASS/WebVTT/MOV_TEXT, external `.srt`, `.vtt`, `.ass`, `.ssa`, offline Whisper AI transcription, 3D `.cube` LUTs, Sony XML color metadata |

---

## Key Highlights

### Real-Time Optical Glass UI & Performance Mode
- **Deep Smoked Glass**: hardware-accelerated 9-tap separable Gaussian blur with soft elevation shadows (zero blocky artifacts, zero harsh white borders).
- **Two Switchable Bar Styles**: Floating Capsule or Full-Width Vignette — switch live in Settings.
- **Solid Fill Mode**: one-click toggle in Settings for low-end PCs or integrated GPUs — disables all blur passes completely.
- **Warm-Start Resident Mode**: closing the window frees all file/audio locks instantly and keeps a tiny background host ready so your next double-click opens almost instantaneously (`Menu → Exit` or `Ctrl+Q` exits completely).

### Pro Audio Engine & Rock-Solid A/V Sync
- **Sample-Accurate A/V Sync (< 8 ms)**: hardware-clocked 30 ms WASAPI output anchored directly to decoded audio PTS with zero silence-underrun drift across seeks, pauses, and speed changes.
- **5.1 / 7.1 Surround Sound**: outputs discrete multichannel layouts directly to multichannel Windows audio devices, with an output device selector in Settings.
- **Real-Time EBU R128 Loudness Leveler**: K-weighted perceptual loudness rider with `-52 dBFS` silence gate (never pumps background noise during pauses) and a live `0%–100%` strength slider — non-destructive, never modifies your files.
- **Volume Boost up to 300%**: magnetic snap at `100%`, warm amber boost indicator (`100%–300%`), live percentage readout, `Ctrl + drag` 8× fine precision, and a smooth true-peak soft limiter so loud playback never clips.
- **Cover Art & Zoomable Waveform**: audio files with embedded album art display a centered cover card, heavily blurred ambient backdrop, and high-contrast zoomable waveform (`Ctrl + Wheel`).

<div align="center">
  <img src="docs/preview_audio.png" alt="ProPlayer Audio Cover Art & Zoomable Waveform" width="49%" />
  <img src="docs/preview_alpha.png" alt="ProPlayer ProRes 4444 Alpha Channel on Frosted Glass" width="49%" />
</div>

### Built-In Offline Whisper AI Subtitles & Side Panel
- **Transcribe Any Video Offline**: generate accurate subtitles locally using Whisper **Light / Medium / Large** models with automatic or manual language selection.
- **Interactive Side Panel**: search by word, click any line to jump straight to that moment, double-click to edit inline, right-click to copy, or load any external `.srt` / `.vtt` / `.ass` / `.ssa` file.
- **Independent Overlay Toggle**: turning off subtitles via the bottom bar hides only the center video overlay while keeping the right-hand transcript visible.
- **Timeline Markers**: add color-coded markers with notes & clickable URLs directly on the timeline with magnetic playhead snapping.

<div align="center">
  <img src="docs/preview_drawer.png" alt="ProPlayer Side Panel with File Info, Markers, and Subtitles" width="90%" />
</div>

### Color Grading, Canvas Zoom & Multi-Monitor Projector
- **GPU 3D LUTs (`.cube`)**: 9 built-in conversion LUTs (S-Log2/3, C-Log, V-Log, LogC, RED, PQ/HLG → Rec.709), automatic Sony XML sidecar detection, and LUT-baked PNG screenshots.
- **5% – 1200% Canvas Zoom & Middle-Mouse Pan**: `Ctrl + Wheel` zooms smoothly toward the cursor (even down to **5%** to preview thumbnails!), and **Middle Mouse Button** pans freely across the canvas at any zoom level.
- **Zero-Copy Fullscreen Projector**: right-click any video to send a clean, borderless, UI-free output to a 2nd or 3rd monitor directly on the GPU (just like OBS Studio).

---

## Keyboard & Mouse Controls

| Control | Action |
|---|---|
| `Space` / `K` / Click video | Play / Pause |
| `←` / `→` (tap) | Video: ±1 frame · Audio: ±1 sec · Photo: Previous / Next |
| `Shift + ←` / `Shift + →` | Seek ±1 second |
| `←` / `→` (hold) | Smooth shuttle **2× → 4× → 8×** |
| `|<` / `>|` buttons | Click: Previous / Next file in folder · Hold: **2× → 4×** shuttle |
| `Ctrl + Drag` (timeline / volume) | 8× fine-precision scrubbing & volume adjustment |
| `Ctrl + Wheel` | Smooth GPU zoom (**5% – 1200%**) toward cursor (or waveform zoom) |
| `Middle Mouse Drag` | Pan canvas freely at any zoom level |
| `Ctrl + 0` | Reset zoom & pan to 100% |
| `F` / Double-click | Fullscreen |
| `S` | Save PNG screenshot (with active 3D LUT applied) |
| `M` / `↑` `↓` / Wheel | Mute / Volume (`0% – 300%`) |
| `A` / `V` | Cycle audio tracks / Toggle center subtitle overlay |
| `R` / `I` / `B` | Seamless loop / Toggle side panel / Quick marker |
| `Ctrl + O` / `Ctrl + Q` | Open file / Full exit (closes warm-start host) |

---

## Building from Source

Requirements: Windows 10/11 x64, Visual Studio 2022 (MSVC C11/C++17), CMake, .NET 8 SDK, FFmpeg 9 shared build in `third_party/ffmpeg`.

```powershell
# 1. Build native FFmpeg shim & Explorer thumbnail handler
cmake -S . -B build/native -A x64
cmake --build build/native --config Release
Copy-Item build/native/third_party/ffshim/Release/ffshim.dll src/ProPlayer/natives/ -Force

# 2. Publish self-contained WinUI 3 app
dotnet publish src/ProPlayer/ProPlayer.csproj -c Release -p:Platform=x64 -o dist/ProPlayer

# 3. (Optional) Build Windows installer with Inno Setup 6
iscc installer/ProPlayer.iss
```

---

## License

MIT License — free for personal and commercial use.
