<div align="center">

# ProPlayer

**Быстрый профессиональный видео, аудио и фото плеер для Windows — с эстетикой современного стекла, скоростью Picasa 3, удобством YouTube и инструментами монтажной станции.**

*Fast, native Windows media player built with WinUI 3, Direct3D 11 & FFmpeg 9 — designed for editors, colorists, photographers, and anyone tired of clunky 2005-era players.*

[![Version](https://img.shields.io/badge/Version-0.7.0%20Beta-262B36?style=flat-square)](https://github.com/absolutecinemaa/ProPlayer/releases)
[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0D0F14?style=flat-square&logo=windows)](https://github.com/absolutecinemaa/ProPlayer/releases)
[![Stack](https://img.shields.io/badge/WinUI%203%20%2B%20D3D11%20%2B%20FFmpeg%209-181C24?style=flat-square)](https://github.com/absolutecinemaa/ProPlayer)
[![License: MIT](https://img.shields.io/badge/License-MIT-F0F3F8?style=flat-square)](LICENSE)

<br />

![ProPlayer Preview](docs/preview.png)

</div>

---

## Почему ProPlayer лучше VLC и стандартных плееров Windows?

Большинство плееров на Windows застряли между двумя крайностями: **стандартный Windows Media Player / Фотографии** красиво выглядят, но не открывают ProRes, альфа-канал, RAW, MXF и тормозят на больших папках; **VLC** открывает почти всё, но выглядит как программа из 2004 года, лагает при покадровом шаге, не умеет в 3D LUT, альфа-канал, Whisper-расшифровку и нормальный просмотр фото.

**ProPlayer объединяет скорость нативного D3D11-рендера, мощь FFmpeg 9 и чистый современный UI без лишнего мусора.**

| Возможность | **ProPlayer** | **VLC** | **Windows Media Player / Фото** |
|---|:---:|:---:|:---:|
| **Холодный старт** | **~320 мс** (ленивый GPU-рендер) | ~1–2 с | ~1–3 с |
| **Современный интерфейс (Glass UI)** | Парящая стеклянная капсула (GPU frosted-glass) или компактная панель во всю ширину | Устаревший Qt-интерфейс, перегруженные меню | Базовый UI без про-контролов |
| **ProRes 4444 + Alpha-канал** | Шахматный фон **или** затемнённая акриловая стеклянная подложка | Чёрный фон / нет наглядной альфы | Не открывает |
| **RAW-видео (ProRes RAW, OpenEXR, DPX, CineForm, DNxHR, Bayer, MXF)** | Нативный декод через FFmpeg 9 + диагностика BRAW | Частично / проблемы с 10–16 bit и EXR | Не поддерживается |
| **3D LUT (`.cube`) + Sony XML автоцвет** | GPU `Texture3D` + 9 встроенных LUT (S-Log3/2, C-Log3, LogC3, V-Log, BMD Gen5, PQ/HLG) + автодетект Sony `M01.XML` + **скриншот с LUT** | Нет | Нет |
| **Встроенная расшифровка Whisper AI** | 3 модели (`Light`/`Medium`/`Large`), поиск по словам, клик-переход, двойной клик для правки, ПКМ-копирование, сохранение в `.srt` | Нет (нужны сторонние плагины) | Нет |
| **Zero-Copy проектор на 2-й монитор (как в OBS)** | Чистый безрамочный вывод без дублирования текстур и без двойного vsync + сохранение при выходе | Нет (только дублирование/окно) | Нет |
| **Монтажные метки (маркеры)** | Цветные метки прямо на треке, примагничивание плейхеда (как в YouTube), комментарии с кликабельными ссылками, автопауза, sidecar JSON | Только базовые закладки | Нет |
| **Плавный GPU-зум (`Ctrl + колесо`)** | До 12× точно в точку под курсором + панорамирование ЛКМ (и видео, и фото) | Грубый zoom-окно / без курсорного фокуса | Только фото |
| **Фото как в Picasa 3 + 21 формат RAW камер** | LRU-кэш + фоновый префетч + плёнка миниатюр + Canon CR2/CR3, Sony ARW, Nikon NEF, Fuji RAF, DNG и др. | Не предназначен для фото | Медленно, нет RAW без расширений |
| **Аудио-режим с Waveform** | Компактное окно + скруглённый зазумленный серый Waveform с фиксированным плейхедом по центру + `Ctrl + колесо` зум | Пустой экран / конус | Обложка без волны |
| **Бесшовный повтор + скорость (как в Telegram)** | Gapless loop внутри декодера + `0.25×–2.5×` с WSOLA (без искажения голоса) + пресеты `0.5× / 1× / 1.25× / 1.5× / 1.75× / 2×` | Есть, но щелчки на стыках и неудобный слайдер | Базовый выбор скорости |
| **Медленные сетевые диски (SMB / NAS)** | Автодетект сети, 24-кадровый буфер, 1.5 с аудио-буфер, честный Rebuffering, полоска буфера, ленивый Thumbnailer | Часто фризит UI при открытии по SMB | Подвисает |
| **Миниатюры в Проводнике Windows** | Встроенный Shell Thumbnail Handler (`ProPlayerThumb.dll`) для 57 форматов (видео, RAW, фото, нота для аудио) | Нет | Не для ProRes / RAW / MKV |

---

## Галерея интерфейса

<table>
  <tr>
    <td width="50%">
      <strong>Субтитры + Whisper AI (поиск, правка, копирование)</strong><br />
      <img src="docs/preview_subtitles_whisper.png" alt="Subtitles and Whisper AI" />
    </td>
    <td width="50%">
      <strong>3D LUT (9 встроенных + .cube) и Zero-Copy Проектор</strong><br />
      <img src="docs/preview_lut.png" alt="3D LUT and Projector menu" />
    </td>
  </tr>
  <tr>
    <td width="50%">
      <strong>Аудио-режим: компактное окно + зазумленный Waveform</strong><br />
      <img src="docs/preview_audio_waveform.png" alt="Audio Waveform" />
    </td>
    <td width="50%">
      <strong>Фото-режим: скорость Picasa 3 + плёнка миниатюр + RAW</strong><br />
      <img src="docs/preview_photo_filmstrip.png" alt="Photo Filmstrip" />
    </td>
  </tr>
</table>

<details>
<summary><b>Настройки (монохромный UI, 3 вкладки, настройка кнопок нижней панели и багрепорт-лог)</b></summary>
<br />
<img src="docs/preview_settings.png" alt="Settings" />
</details>

---

## Ключевые особенности

- **Мгновенный старт и zero-bloat**: один экран, никаких навязчивых медиабиблиотек, рекламы и лишних панелей. Окно открывается за ~320 мс.
- **Кастомизируемый интерфейс**: выбор между парящей стеклянной капсулой и полноширинной виньеткой, настройка видимости каждой кнопки нижней панели, 5 языков (`Русский`, `English`, `Deutsch`, `Español`, `中文`).
- **Интеграция с Windows**: системная карточка «Играет сейчас» (SMTC при изменении громкости и аппаратные медиа-клавиши), ассоциации файлов, нативный `ProPlayerThumb.dll` для миниатюр в Проводнике.
- **Удобство багрепортов**: встроенный диагностический лог в Настройках → «О программе» с копированием в один клик и проверкой обновлений через GitHub Releases.

---

## Горячие клавиши

| Клавиша | Действие |
|---|---|
| `Space` / `K` / клик по видео | Play / Pause |
| `←` / `→` или `,` / `.` | Видео: шаг ±1 кадр · Фото: предыдущее / следующее |
| `Shift + ←` / `Shift + →` или `J` / `L` | Перемотка ±1 с |
| `0`–`9` | Мгновенный переход на `0%`–`90%` длительности (как в YouTube) |
| `Home` / `End` | В начало / в конец |
| `Ctrl + колесо` / `Ctrl + ±` | Плавный GPU-зум в точку под курсором (видео/фото) или масштаб Waveform (аудио) |
| `Ctrl + 0` | Сброс масштаба в `100%` |
| `Колесо мыши` | Видео/аудио: громкость ±5% · Фото: быстрое листание |
| `Shift + колесо` | Покадровый шаг |
| `↑` / `↓` / `M` | Громкость ±5% / Выключить звук |
| `Shift + ,` / `Shift + .` (`<` / `>`) | Уменьшить / увеличить скорость воспроизведения |
| `R` | Бесшовный повтор (Loop) |
| `F` / двойной клик по видео | Полный экран (двойной клик по фото: зум `100% ↔ 200%`) |
| `S` | PNG-скриншот текущего кадра (с применённым 3D LUT) |
| `B` | Быстрая метка на текущем кадре |
| `I` | Боковая панель («О файле» / «Метки» / «Субтитры») |
| `A` / `V` (`C`) | Переключение аудиодорожки / субтитров |
| `Ctrl + O` | Открыть файл |
| `Esc` | Закрыть панель / выйти из полного экрана / закрыть проектор |

---

## Установка

### Готовый релиз
Скачайте установщик `ProPlayer-Setup-x64.exe` или портативный архив со страницы [Releases](https://github.com/absolutecinemaa/ProPlayer/releases).

### Локальная установка из собранной папки `dist\ProPlayer`
```powershell
powershell -ExecutionPolicy Bypass -File installer\install-local.ps1 -AssociateFiles -RegisterThumbnails
```
Для удаления:
```powershell
powershell -ExecutionPolicy Bypass -File installer\uninstall-local.ps1
```

---

## Сборка из исходников

Требования: **Windows 10/11 x64**, **Visual Studio 2022** (Desktop C++ + MSVC), **CMake**, **.NET 8 SDK**, shared-сборка **FFmpeg 9** в `third_party\ffmpeg\` (include/lib/bin).

```powershell
# 1. Сборка нативных DLL (ffshim.dll + ProPlayerThumb.dll)
cmake -S . -B build\native -A x64
cmake --build build\native --config Release

# 2. Копирование нативных DLL в src\ProPlayer\natives\
Copy-Item build\native\third_party\ffshim\Release\ffshim.dll src\ProPlayer\natives\ -Force
Copy-Item build\native\third_party\thumbhandler\Release\ProPlayerThumb.dll src\ProPlayer\natives\ -Force
Copy-Item third_party\ffmpeg\bin\*.dll src\ProPlayer\natives\ -Force

# 3. Публикация self-contained приложения
dotnet publish src\ProPlayer\ProPlayer.csproj -c Release -p:Platform=x64 -o dist\ProPlayer
```

---

## English Summary

**ProPlayer** is a fast, native Windows 10/11 (x64) media player built on **WinUI 3 + Direct3D 11 + FFmpeg 9**. It launches in ~320 ms and bridges the gap between modern consumer players and NLE viewers:
- **Pro formats**: ProRes 4444 with alpha (checkerboard or darkened frosted-glass backdrop), ProRes RAW, DNxHR, CineForm, OpenEXR, DPX, CinemaDNG/JPEG2000 MXF, Bayer rawvideo, HEVC 10-bit, plus 21 camera RAW photo formats.
- **Color & Output**: GPU 3D LUTs (`.cube` + 9 built-in camera log/HDR conversions + Sony XML sidecar auto-detection + LUT-baked screenshots) and OBS-style **zero-copy fullscreen projectors** on secondary monitors.
- **Built-in Whisper AI**: in-process transcription (`Light` / `Medium` / `Large` with multi-mirror model download), word search, click-to-seek, inline editing, and `.srt` sidecars.
- **Responsive UX**: Picasa-fast photo browsing with filmstrip thumbnails, smooth cursor-anchored GPU zoom (`Ctrl + Wheel`), zoomed gray audio waveform with centered playhead, gapless looping, pitch-preserving WSOLA playback speed (`0.25×–2.5×`), SMB/NAS network buffering, Windows SMTC ("Now Playing"), and a native Windows Explorer Shell Thumbnail Handler.

---

## Лицензия

[MIT License](LICENSE)
