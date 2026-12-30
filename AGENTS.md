# AGENTS.md — ProPlayer

Гайд для агентов и разработчиков, которые работают с этим репозиторием.
Проект: **ProPlayer** — быстрый профессиональный аудио/видео/фото плеер для Windows
(WinUI 3 + D3D11 + FFmpeg через собственный C-шим).

---

## 1. Быстрый старт

| Что | Команда |
|---|---|
| Сборка всего (Debug) | `powershell -ExecutionPolicy Bypass -File M:\ProPlayer\build.ps1` |
| Сборка Release | `powershell -ExecutionPolicy Bypass -File M:\ProPlayer\build.ps1 -Release` |
| Только C# (шим уже собран) | `powershell -ExecutionPolicy Bypass -File M:\ProPlayer\build.ps1 -SkipNative` |
| Нативный шим вручную | `cmake --build M:\ProPlayer\build\native --config Release` |
| Публикация в `dist\ProPlayer` | `M:\ProPlayer\tools\dotnet\dotnet.exe publish M:\ProPlayer\src\ProPlayer\ProPlayer.csproj -c Release -p:Platform=x64 -o M:\ProPlayer\dist\ProPlayer -nologo` |
| Запуск | `M:\ProPlayer\dist\ProPlayer\ProPlayer.exe "файл"` или `M:\ProPlayer\run.cmd "файл"` |

Требования: Windows x64, MSVC (VS 2022), CMake, .NET 8 SDK — **локальный** SDK лежит в
`M:\ProPlayer\tools\dotnet\dotnet.exe` (системный dotnet может не иметь SDK). Если в
`dotnet` нет источника NuGet: `dotnet nuget add source https://api.nuget.org/v3/index.json -n nuget.org`.
FFmpeg 9 shared build (include/lib/bin) — `M:\ProPlayer\third_party\ffmpeg`.

`build.ps1` после сборки шима копирует `ffshim.dll` и все `av*/sw*.dll` в
`src\ProPlayer\natives\`, откуда csproj кладёт их в выходную папку. **Без этого шага
изменения в `ffshim.c` не попадут в приложение** (частая ловушка: собрали C#, забыли `-SkipNative` убрать).

---

## 2. Карта репозитория

```
M:\ProPlayer\
  AGENTS.md                     этот файл
  README.md                     пользовательское описание
  build.ps1                     нативная сборка + staging + dotnet build
  CMakeLists.txt                корневой CMake (только ffshim)
  run.cmd                       запуск dist-сборки
  src\ProPlayer\
    ProPlayer.csproj            WinUI 3 unpackaged, self-contained, net8.0-windows10.0.19041.0, x64
    App.xaml(.cs)               Application, тёмная тема, лог необработанных исключений в %LOCALAPPDATA%\ProPlayer\crash.log
    MainWindow.xaml(.cs)        ВЕСЬ UI и оркестрация (один экран, без страниц/навигации)
    Media\
      FfShim.cs                 P/Invoke к ffshim.dll, POD-структуры (FFPInfo, Frame, FfpStreamInfo, AudioFormat)
      VideoPlayer.cs            декодер-поток, очередь кадров, часы, seek, аудио-переключение, субтитры
      AudioEngine.cs            WASAPI (NAudio) + часы воспроизведения, конвертация f32→формат микшера
      VideoFrame.cs             CPU-кадр (плоскости + геометрия)
      MediaInfo.cs              MediaInfo, MediaStream, SubtitleEvent, ShortLabel
      Thumbnailer.cs            отдельный декодер для превью при перемотке + GrabPixels для плиток
      ImageLoader.cs            фото через WIC (BitmapDecoder), список фото в папке
      ScreenshotService.cs      PNG-скриншот (WIC BitmapEncoder)
      MarkerStore.cs            sidecar-метки (JSON) + CSV-экспорт
      RecentStore.cs            последние файлы (%LOCALAPPDATA%\ProPlayer\recent.json)
      MediaLibrary.cs           старый сканер библиотеки (не используется UI; можно не трогать)
    Rendering\
      VideoRenderer.cs          D3D11: сцены, шейдеры, текстуры, блюр-цепочка, alpha, blend state
      SwapChainPanelInterop.cs  ISwapChainPanelNative через vtable (IID 63AAD0B8-7C24-40FF-85A8-640D944CC325)
      WindowBlur.cs             Win10-акрил через SetWindowCompositionAttribute (Win11 — DesktopAcrylicBackdrop)
  third_party\ffshim\           ffshim.h / ffshim.c / CMakeLists.txt — стабильный C ABI над libav*
  third_party\ffmpeg\           shared FFmpeg 9 (BtbN build)
  tools\
    dotnet\                     локальный .NET 8 SDK
    ui.ps1                      управление окном ProPlayer из скриптов (UIA + SendInput) и скриншоты
    shot.ps1                    скриншот окна по имени процесса
    apidump\                    утилита для дампа API Vortice (если меняются вызовы D3D11)
    make-icon.ps1               генерация app.ico
    fix-strings.ps1             ремонт кириллицы после ANSI-порчи (см. ловушки)
  samples\                      тестовые файлы (alpha_1080p.mov, test_alpha.mov, multi_track.mkv, audio\, photos\)
  dist\ProPlayer\               опубликованная self-contained сборка
  docs\preview.png              скриншот для README
  build\                        промежуточные артефакты (native\, скриншоты)
```

---

## 3. Архитектура

### 3.1 Слои

```
MainWindow (XAML, CompositionTarget.Rendering)
   │  кадры по PTS, ввод, меню, chrome-анимации
   ▼
VideoPlayer (поток DecodeLoop)  ──►  FfShim (P/Invoke)  ──►  ffshim.dll  ──►  libavformat/libavcodec/libswresample/libswscale
   │  очередь кадров (BlockingCollection-подобная, 6 слотов)
   ▼
VideoRenderer (D3D11, SwapChainPanel)   +   AudioEngine (NAudio WasAPI)
```

- **ffshim** — единственное место, знающее FFmpeg. C# видит только POD-структуры из `ffshim.h`.
  При изменении ABI **обязательно** синхронно править `ffshim.h` и `FfShim.cs` (порядок и типы полей!).
  Шим сам классифицирует формат кадра в `layout`:
  - `0` — планарный YUV/GRAY (`plane_count` 1–4, `subsample_w/h`, `depth` 8/10/12/16, `alpha_plane`);
  - `1` — упакованный RGBA8 (после конвертации sws, используется для фото);
  - `3` — semi-planar NV12/P010 (2 плоскости: Y и чередующаяся UV; так приходят кадры D3D11VA).
  Для «неудобных» форматов шим конвертирует в канонический planar (или RGBA) через swscale.
- **D3D11VA**: `ffp_open(h, path, hw=1)` → `AV_HWDEVICE_TYPE_D3D11VA` + `get_format` → кадр копируется
  на CPU через `av_hwframe_transfer_data` и отдаётся как NV12/P010 (`layout=3`). ProRes/DNxHR — софт.
- **VideoRenderer**: сцена рендерится в offscreen-текстуру `_sceneTex`, затем:
  1) даунсэмплы `_blurA` (¼) → `_blurB` (1/16) → `_blurC` (1/64) → `_blurD` (1/160);
  2) резкая сцена выводится в swapchain;
  3) нижняя полоса (высота = видимая часть `PlayerBar`) рисуется из `_blurD` с альфа-градиентом
     (0 у верхней кромки → 1 к 55% высоты) и alpha-blend state. Верхняя полоса не блюрится (`top=0`).
  - Пиксельный шейдер `PSMain`: YUV→RGB (матрицы BT.601/709/2020, limited/full), альфа поверх шахматки,
    поворот через `Extra.x`; `Flags.x` = layout, `Flags.w` = hasAlpha, `Extra.y` = шахматка.
  - `Blit`-шейдер (`PSBlit`) с `Grad`-параметрами используется и для даунсэмпла, и для полос.
- **Часы**: если есть аудио — мастер-часы `AudioEngine.PositionUs` (по `WasapiOut.GetPosition()`),
  иначе Stopwatch. Видео показывает кадр, у которого `PtsUs <= pos + 0.8 мс`.
- **Потоки**: UI-поток (рендер, ввод), `DecodeLoop` (единственный, кто вызывает shim: чтение кадров,
  аудио, seek, переключение дорожек/субтитров), поток `Thumbnailer` (отдельный handle на тот же файл),
  потоки `LoadThumbsAsync`/`GrabFullFrame` (Task.Run, свои handle).

### 3.2 Публичный API (для UI)

- `VideoPlayer.Open(string path, bool hardwareDecode = true)`, `Play/Pause/TogglePlay`, `Seek(us)`,
  `SetPosition(us)`, `PositionUs`, `DurationUs`, `IsPlaying`, `TryTakeFrame(out VideoFrame)`,
  `SetVolume`, `DecodeFps`, `Dispose`.
- `Info` (`MediaInfo`): `HasVideo`, `Width/Height/Fps/DurationUs/BitDepth/HasAlpha/Rotation/IsHdr/…`,
  `AudioStreams`, `AudioCodec/AudioChannels/AudioSampleRate`, `HardwareDecode`, `ShortLabel`.
- `Streams` (`IReadOnlyList<MediaStream>`: `Index, Type(0/1/2), Channels, SampleRate, Bits, IsDefault, Codec, Language, Title`),
  `AudioStreamIndex`, `SubtitleStreamIndex`, `SelectAudio(int)` (блокирующий, ≤3 с),
  `SelectSubtitle(int)` (`-1` = выкл; блокирующий, ≤5 с), `GetSubtitleAt(us)` (бинарный поиск по событиям).
- `Thumbnailer(path, w, h, dispatcher)` + событие `Ready(us, bgra)`; `Thumbnailer.GrabPixels(path, maxW, maxH)`
  для плиток/обложек; `ToBitmap(bgra, w, h)`.
- `ImageLoader.IsImage(path)`, `LoadAsync(path)` → `LoadedImage { Bgra, Width, Height }`,
  `ListSiblingImages(path)`.
- `ScreenshotService.SavePngAsync(bgra, w, h, sourcePath)` → путь PNG или null.
- `MarkerStore.Load/Save/ExportCsv/GetSidecarPath`, `MarkerFile`, `Marker`, `MarkerColor`.
- `RecentStore.Load/Add/Clear`, `RecentEntry`.

### 3.3 Модель UI (MainWindow)

Один экран, никакой навигации/плейлистов/страниц:
- `VideoPanel` (SwapChainPanel) — видео и фото; `AudioPlaceholder` — аудио-онли; `EmptyState` — подсказка.
- `TopBar` (48 px): кнопка-иконка (меню: Открыть, Настройки, О программе, Выход) + `TitleButton` по центру
  (клик → `RecentFlyout` со списком последних файлов).
- `PlayerBar` (122 px, градиент + блюр): ползунок `Progress` (+ `MarkerLayer` — цветные точки меток),
  время, `PlayButton`, для фото `PrevButton/NextButton/PhotoCounter`, кнопки `AudioTracksButton`,
  `SubtitlesButton`, `MarkerButton`, `ScreenshotButton`, `MuteButton`, `VolumeSlider`, `FullscreenButton`, `MoreButton`.
- `SubtitleText` — оверлей субтитров (26 px, по центру над панелью).
- `ThumbPreview` на `OverlayCanvas` — превью при наведении/перетаскивании ползунка (кэш по секундам).
- Chrome (TopBar + PlayerBar) автоскрывается через 2.6 с при воспроизведении (Storyboard `HideChromeSb`,
  `CubicEase EaseInOut`), возвращается по движению мыши; для фото не скрывается.
- Ползунок: `PointerPressed` → `UpdateScrubFromPointer` (вручную двигает `Progress.Value` по X указателя,
  `_suppressSlider`), на `PointerReleased` — `Seek`. **Не полагаться на клик по треку WinUI Slider** — он не двигает Value.
- Клик по видео — play/pause (`VideoPanel.Tapped`); ПКМ по видео — «О файле».
- Окно: нативное (тень, анимации, системные кнопки). Win11 22621+: `DesktopAcrylicBackdrop`, `DWMWA_WINDOW_CORNER_PREFERENCE=2`,
  `DWMWA_BORDER_COLOR=NONE`. Win10: `WindowBlur.EnableAcrylic(FF, …)` + `DWMWA_USE_IMMERSIVE_DARK_MODE=1`, тёмный фон.
  `ExtendsContentIntoTitleBar` + `SetTitleBar(TopBar)`. Размер окна — 50% площади рабочей области с сохранением
  пропорций контента (`ApplyWindowSize`), по центру.
- Рендерер создаётся **лениво** (`EnsureRenderer()` при первом открытии) — не возвращать создание в `OnRootLoaded`,
  это замедляет старт.

### 3.4 Хранилища и форматы

- Последние файлы: `%LOCALAPPDATA%\ProPlayer\recent.json` (`RecentEntry[]`, до 20, dedupe по пути).
- Метки: sidecar `<file>.proplayer.json` рядом с медиа (`MarkerFile`: Version, MediaFile, MediaSize,
  MediaMtimeTicks, Markers[{Id, TimeUs, Color(строка), Note, CreatedAt}]). `MediaSize/MtimeTicks` —
  проверка принадлежности; при несовпадении не удалять, а решать на уровне UI.
- Скриншоты: `<имя>_yyyyMMdd_HHmmss.png` рядом с файлом; если папка только для чтения —
  `%USERPROFILE%\Pictures\ProPlayer\Screenshots`.
- Лог падений: `%LOCALAPPDATA%\ProPlayer\crash.log` (пишет `App.UnhandledException`).

---

## 4. Клавиши

| Клавиша | Действие |
|---|---|
| `Space` | Play/Pause (в фото — ничего) |
| `←` / `→` | Видео: покадрово; фото: предыдущее/следующее |
| `Shift+←` / `Shift+→` | ±1 с |
| `J` / `L` / `K` | −1 с / +1 с / пауза |
| `Home` / `End` | В начало / в конец |
| `F` | Полный экран |
| `S` | Скриншот текущего кадра |
| `A` | Следующая аудиодорожка |
| `V` | Следующие субтитры (цикл: Выкл → 1 → 2 → …) |
| `Ctrl+O` | Открыть файл |
| `Esc` | Выйти из полного экрана / скрыть превью |

Клавиши обрабатываются в `OnRootKeyDown` через `Root.AddHandler(KeyDownEvent, …, handledEventsToo: true)`.
**Не использовать `KeyboardAccelerator`** — WinUI показывает его тултип («Пробел») поверх видео.

---

## 5. Тестирование и отладка

- Тестовые файлы в `samples\`: `alpha_1080p.mov` (ProRes 4444 12-bit alpha), `test_alpha.mov`,
  `prores422_1080p.mov`, `alpha_4k.mov`, `hevc10_4k.mp4`, `test_av.mp4` (H.264+AAC),
  `multi_track.mkv` (2 AAC + 2 SRT: rus/eng), `audio\tone.flac`, `audio\tone.mp3`,
  `photos\01_red.jpg, 02_bars.png, 03_portrait.jpg, 04_fractal.png`.
- `tools\ui.ps1` (запускать `powershell -ExecutionPolicy Bypass -File tools\ui.ps1 -Action …`):
  `front` (поднять окно поверх всех), `move x,y`, `nudge dx,dy` (реальные движения мыши — SetCursorPos
  сам по себе не всегда рождает PointerMoved), `clickat x,y`, `rclickat x,y`, `drag x1,y1,x2,y2`,
  `vk HEX` (например `20` — пробел, `27` — вправо, `56` — V, `41` — A, `53` — S), `keys`, `click <AutomationId>`,
  `shot [-Out путь]` (снимает **весь rect окна** через CopyFromScreen, включая swapchain).
- Координаты для кликов брать из UIA (`BoundingRectangle`), а не «на глаз»: окно центрируется и меняет размер.
- UIA `InvokePattern` не работает для пунктов `MenuFlyout` (WinUI) — открывать флайаут через `InvokePattern`
  кнопки, затем находить пункт по `Name`+`ControlType=MenuItem` и кликать мышью по его rect.
- Быстрые проверки: `CurrentTime`/`TotalTime` (AutomationId) читаются через UIA; скриншоты — в `build\`.
- Метрика старта: время от `Start-Process` до `MainWindowHandle != 0` (Release ≈ 320–370 мс).
  Не добавлять тяжёлую работу в конструктор окна и `OnRootLoaded`.
- **Не запускать две сборки одновременно**: XAML-компилятор падает с «input.json is being used by another process».
  Если это случилось — подождать/закрыть другой процесс и повторить.

---

## 6. Известные ловушки

1. **Кириллица в файлах.** Никогда не перезаписывать `.cs/.xaml` через PowerShell `Get-Content`/`Set-Content`
   без явной UTF-8 (PS 5.1 читает как ANSI → «РќРµ СѓРґР°Р»). Использовать `edit`/`write`-инструменты
   или `[IO.File]::ReadAllText/WriteAllText(..., UTF8Encoding($false))`. Если испорчено — `tools\fix-strings.ps1`.
2. **ABI шима.** Меняешь `ffshim.h` → обнови `FfShim.cs` (структуры, `SizeConst`, порядок). Строки в
   `FFPStreamInfo` — UTF-8 в `fixed byte[]`, декодируются вручную (не `ByValTStr`/ANSI — будут кракозябры).
   Память, выделенную `av_strdup`, освобождать `av_free`, а не `free`.
3. **Vortice.Direct3D11 3.8.x**: слоты/размеры — `uint`; `VSSetShader(vs)` без `classInstances` (перегрузка с `null`
   кидает NRE); enum называется `Blend` (не `BlendOption`), поле `BlendEnable`, `BlendOperationAlpha`;
   `BlendDescription.RenderTarget[0] = new RenderTargetBlendDescription { … }`; `Result` — `SharpGen.Runtime.Result`;
   `CreateTexture2D(in desc)` (struct by-ref), `UpdateSubresource<T>(ReadOnlySpan<T>, resource, uint sub, uint rowPitch, uint depthPitch, Box?)`.
   Полный дамп API — `tools\apidump`.
4. **WinUI 3 без установленного workload.** PRI-генерация работает только благодаря пакету
   `Microsoft.Windows.SDK.BuildTools.MSIX` (иначе XamlCompiler/MrtCore падает на `Microsoft.Build.AppxPackage.dll`).
   Не отключать `AppxGeneratePriEnabled`.
5. **SwapChainPanel** в WinUI 3 реализует `ISwapChainPanelNative` с IID `63AAD0B8-7C24-40FF-85A8-640D944CC325`
   (UWP-IID `F92F19D2-…` не подходит). Создавать swapchain через `CreateSwapChainForComposition`, `AlphaMode.Premultiplied`.
6. **Потоки и shim.** Один handle `ffp_*` используется только из одного потока. Переключение аудио/субтитров
   выполняется на decode-потоке (запрос + `ManualResetEventSlim`), не из UI-потока напрямую.
7. **Субтитры**: только текстовые (subrip/ass/mov_text/webvtt/…); PGS/DVD отклоняются. Парсинг — на временном
   `AVFormatContext`, основной демуксер не трогается. В FFmpeg 9 классический `avcodec_decode_subtitle2` ещё доступен.
8. **`LoadedImage`** — вложенный класс `ImageLoader.LoadedImage`; `RecentStore.Clear()`; `MediaStream` — record с init-свойствами.
9. **Окно/DPI**: координаты `AppWindow.MoveAndResize` — физические пиксели; `ApplyWindowSize` учитывает
   `GetClientRect/GetWindowRect` (рамка ~8 px). Не вызывать `SetBorderAndTitleBar(false,false)` — теряются тень и анимации.
10. **Превью/плитки**: `Thumbnailer` открывает отдельный handle; `GrabPixels` — одноразовый handle в `Task.Run`.
    Не вызывать `ffp_grab_bgra` на основном handle плеера (собьёт позицию).

---

## 7. Ограничения (актуальные)

- Нет плейлистов, навигации/библиотеки, очереди — сознательно (требование заказчика).
- Аудио-онли: воспроизведение есть, но без обложек/метаданных тегов; переключение дорожек — только у видео/аудио с несколькими потоками.
- Растровые субтитры (PGS/DVD) не рендерятся.
- Нет редактирования заметок меток в UI (только выбор цвета при добавлении + список с переходом);
  CSV-экспорт в API есть, в UI не выведен.
- Нет PiP/Cast; «…» содержит Метки/О файле/Настройки/О программе/Выход.
- HDR: PQ/HLG определяются и показываются в «О файле», но вывод на HDR-дисплей не тонируется (BT.709-подобный путь).
- Зависимости NuGet: `Microsoft.WindowsAppSDK 1.7.*`, `Microsoft.Windows.SDK.BuildTools 10.0.26100.*`,
  `Microsoft.Windows.SDK.BuildTools.MSIX 1.7.261119100`, `Vortice.Direct3D11 3.8.3`, `NAudio 2.2.1`.
- На Windows 10 нет Mica/скругления углов — используется тёмная рамка + акрил.

---

## 8. Стиль кода

- C#: file-scoped namespaces, `nullable enable`, `ImplicitUsings`, комментарии в коде — по-английски,
  UI-строки — по-русски. Имена обработчиков `OnXxxClick`, `OnMenuXxx`, `OnXxxToggled`.
- C (шим): C11, MSVC `/W3 /O2 /utf-8`, экспорт через `FFSHIM_API` (`FFSHIM_EXPORTS` определён в `ffshim.c`).
- Никаких новых NuGet-пакетов без необходимости; UI-зависимостей на MVVM-фреймворки нет — всё в code-behind.
- После изменений: собрать (`build.ps1`), запустить на `samples\`, проверить скриншотом `tools\ui.ps1 shot`,
  для релиза — `publish` в `dist\ProPlayer` и обновить `docs\preview.png` при заметных изменениях UI.
