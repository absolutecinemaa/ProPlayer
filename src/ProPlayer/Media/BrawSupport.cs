using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace ProPlayer.Media;

/// <summary>Outcome of probing a Blackmagic RAW (.braw) file and the local SDK runtime.</summary>
public enum BrawProbeStatus
{
    InvalidPath = 0,
    NotBrawFile = 1,
    FileNotFound = 2,
    SdkMissing = 3,
    SdkLoadFailed = 4,
    SdkExportMissing = 5,
    SdkAvailable = 6,
}

/// <summary>Output resolution scale for Blackmagic RAW frame decoding.</summary>
public enum BrawResolutionScale : uint
{
    Full = 0x66756C6C,    // 'full'
    Half = 0x68616C66,    // 'half'
    Quarter = 0x71727472, // 'qrtr'
    Eighth = 0x65697468,  // 'eith'
}

/// <summary>Structured diagnostic details returned by <see cref="BrawSupport.Probe"/>.</summary>
public sealed record BrawDiagnosticResult(
    BrawProbeStatus Status,
    string? Path,
    string? DllPath,
    string? FactoryExportName,
    long FileSizeBytes,
    bool FfmpegHasBrawDemuxer,
    bool NativePlaybackImplemented,
    string? ErrorMessage)
{
    public bool IsSdkReady => Status == BrawProbeStatus.SdkAvailable;
}

/// <summary>
/// Discovery, COM runtime binding, and diagnostic helpers for Blackmagic RAW (.braw) media.
/// </summary>
/// <remarks>
/// Bundled FFmpeg does not include a <c>braw</c> demuxer or decoder. ProPlayer does not bundle
/// Blackmagic's proprietary <c>BlackmagicRawAPI.dll</c>; instead, it dynamically loads the DLL
/// when installed on the user's PC (app folder, Blackmagic RAW Player, Blackmagic RAW SDK,
/// Blackmagic RAW Speed Test, or DaVinci Resolve) and decodes clips via <see cref="BrawClipDecoder"/>.
///
/// Interface GUIDs and vtable slot offsets are resolved directly from the DLL's embedded COM
/// TypeLib when available (verified live against SDK 6.0 CameraSupport in DaVinci Resolve and
/// Blackmagic RAW Player, SHA-256 identical) with verified SDK 6.0 fallbacks.
/// </remarks>
public static unsafe class BrawSupport
{
    private const string BrawExtension = ".braw";
    private const string DllFileName = "BlackmagicRawAPI.dll";
    private const string ExportFromPath = "CreateBlackmagicRawFactoryInstanceFromPath";
    private const string ExportInstance = "CreateBlackmagicRawFactoryInstance";
    private const uint LoadWithAlteredSearchPath = 0x00000008;

    /// <summary>
    /// Official Blackmagic Design support page where users can download the free
    /// Blackmagic RAW Player / SDK.
    /// </summary>
    public const string OfficialDownloadUrl = "https://www.blackmagicdesign.com/support/family/davinci-resolve-and-fusion";

    /// <summary>
    /// Verified against bundled FFmpeg 9 shared build (<c>ffmpeg -formats</c> and
    /// <c>ffmpeg -decoders</c>): no <c>braw</c> / <c>blackmagic</c> demuxer or decoder exists.
    /// </summary>
    public const bool BundledFfmpegHasBrawDemuxer = false;

    /// <summary>
    /// True because direct COM decoding via <see cref="BrawClipDecoder"/> is implemented and
    /// verified against the installed <c>BlackmagicRawAPI.dll</c>.
    /// </summary>
    public const bool IsNativePlaybackImplemented = true;

    private static readonly object RuntimeLock = new();
    private static BrawRuntime? s_runtime;

    private static readonly string[] SystemCandidatePaths = BuildCandidatePaths();

    private static string[] BuildCandidatePaths()
    {
        var paths = new List<string>(10);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        AddIfNotEmpty(paths, pf, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW Player\BlackmagicRawAPI\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf86, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW Player\BlackmagicRawAPI\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW Player\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf86, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW Player\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW SDK\Win\Libraries\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf86, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW SDK\Win\Libraries\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf, @"Blackmagic Design\DaVinci Resolve\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW Speed Test\BlackmagicRawAPI\BlackmagicRawAPI.dll");
        AddIfNotEmpty(paths, pf86, @"Blackmagic Design\Blackmagic RAW\Blackmagic RAW Speed Test\BlackmagicRawAPI\BlackmagicRawAPI.dll");

        return paths.ToArray();
    }

    private static void AddIfNotEmpty(List<string> list, string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(root)) return;
        string full = Path.Combine(root, relative);
        if (!list.Contains(full, StringComparer.OrdinalIgnoreCase))
            list.Add(full);
    }

    /// <summary>Returns true when <paramref name="path"/> ends with the <c>.braw</c> extension.</summary>
    public static bool IsBraw(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            return string.Equals(Path.GetExtension(path), BrawExtension, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Searches standard locations for <c>BlackmagicRawAPI.dll</c> in priority order:
    /// app directory, Blackmagic RAW Player, Blackmagic RAW SDK, DaVinci Resolve, then Speed Test.
    /// </summary>
    public static string? FindBlackmagicRawDll()
    {
        try
        {
            string localCandidate = Path.Combine(AppContext.BaseDirectory, DllFileName);
            if (File.Exists(localCandidate))
                return localCandidate;
        }
        catch
        {
            // Continue probing system paths.
        }

        foreach (string candidate in SystemCandidatePaths)
        {
            try
            {
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Ignore inaccessible candidate locations.
            }
        }

        return null;
    }

    /// <summary>Returns true if <c>BlackmagicRawAPI.dll</c> is present in a known search path.</summary>
    public static bool IsSdkAvailable => FindBlackmagicRawDll() is not null;

    /// <summary>
    /// Returns true when <paramref name="path"/> is a <c>.braw</c> file and no local
    /// <c>BlackmagicRawAPI.dll</c> runtime was found, indicating the UI should offer
    /// downloading Blackmagic RAW from <see cref="OfficialDownloadUrl"/>.
    /// </summary>
    public static bool NeedsSdkInstall(string path) => IsBraw(path) && !IsSdkAvailable;

    /// <summary>
    /// Safely probes a <c>.braw</c> path and verifies that <c>BlackmagicRawAPI.dll</c> is
    /// installed, loadable, exposes a supported factory entry point, and creates a valid
    /// <c>IBlackmagicRawFactory</c> COM instance.
    /// </summary>
    public static bool TryOpenBrawInfo(string path, out string? errorMessage)
    {
        BrawDiagnosticResult result = Probe(path);
        errorMessage = result.ErrorMessage;
        return result.IsSdkReady;
    }

    /// <summary>
    /// Runs the full non-throwing diagnostic probe for a <c>.braw</c> file and returns
    /// structured status metadata suitable for UI display or localization.
    /// </summary>
    public static BrawDiagnosticResult Probe(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new BrawDiagnosticResult(
                BrawProbeStatus.InvalidPath,
                path,
                null,
                null,
                0,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                "Путь к файлу .braw не указан.");
        }

        if (!IsBraw(path))
        {
            return new BrawDiagnosticResult(
                BrawProbeStatus.NotBrawFile,
                path,
                null,
                null,
                0,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                "Указанный файл не имеет расширения .braw.");
        }

        long fileSize = 0;
        try
        {
            if (!File.Exists(path))
            {
                return new BrawDiagnosticResult(
                    BrawProbeStatus.FileNotFound,
                    path,
                    null,
                    null,
                    0,
                    BundledFfmpegHasBrawDemuxer,
                    IsNativePlaybackImplemented,
                    $"Файл не найден: {path}");
            }

            fileSize = new FileInfo(path).Length;
        }
        catch (Exception ex)
        {
            return new BrawDiagnosticResult(
                BrawProbeStatus.InvalidPath,
                path,
                null,
                null,
                0,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                $"Не удалось получить доступ к файлу .braw: {ex.Message}");
        }

        string? dllPath = FindBlackmagicRawDll();
        if (dllPath is null)
        {
            return new BrawDiagnosticResult(
                BrawProbeStatus.SdkMissing,
                path,
                null,
                null,
                fileSize,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                GetSdkMissingMessage());
        }

        if (!TryGetRuntime(dllPath, out BrawRuntime? runtime, out BrawProbeStatus failStatus, out string? err))
        {
            return new BrawDiagnosticResult(
                failStatus,
                path,
                dllPath,
                null,
                fileSize,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                err);
        }

        nint factory = 0;
        try
        {
            if (!runtime!.TryCreateFactory(out factory, out string? factoryErr))
            {
                return new BrawDiagnosticResult(
                    BrawProbeStatus.SdkLoadFailed,
                    path,
                    dllPath,
                    runtime.ExportName,
                    fileSize,
                    BundledFfmpegHasBrawDemuxer,
                    IsNativePlaybackImplemented,
                    factoryErr);
            }

            return new BrawDiagnosticResult(
                BrawProbeStatus.SdkAvailable,
                path,
                dllPath,
                runtime.ExportName,
                fileSize,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                null);
        }
        finally
        {
            if (factory != 0)
                BrawCom.Release(factory);
        }
    }

    /// <summary>
    /// Default user-facing message explaining how to install <c>BlackmagicRawAPI.dll</c>.
    /// </summary>
    public static string GetSdkMissingMessage() =>
        "Для воспроизведения файлов Blackmagic RAW (.braw) требуется Blackmagic RAW Player / SDK, который не найден в системе. " +
        $"Скачайте его бесплатно на официальном сайте Blackmagic Design ({OfficialDownloadUrl}) " +
        "или скопируйте 64-разрядную библиотеку BlackmagicRawAPI.dll в папку рядом с ProPlayer.exe.";

    /// <summary>
    /// Kept for caller compatibility; reports SDK status for a <c>.braw</c> path.
    /// </summary>
    public static string GetPlaybackUnavailableMessage(string? dllPath) =>
        dllPath is not null
            ? $"Blackmagic RAW SDK обнаружен ({dllPath}). Используйте BrawClipDecoder.TryOpen для декодирования кадров .braw."
            : GetSdkMissingMessage();

    internal static bool TryGetRuntime(
        string? preferredDllPath,
        out BrawRuntime? runtime,
        out BrawProbeStatus failureStatus,
        out string? errorMessage)
    {
        string? dllPath = preferredDllPath ?? FindBlackmagicRawDll();
        if (dllPath is null)
        {
            runtime = null;
            failureStatus = BrawProbeStatus.SdkMissing;
            errorMessage = GetSdkMissingMessage();
            return false;
        }

        lock (RuntimeLock)
        {
            if (s_runtime is not null && string.Equals(s_runtime.DllPath, dllPath, StringComparison.OrdinalIgnoreCase))
            {
                runtime = s_runtime;
                failureStatus = BrawProbeStatus.SdkAvailable;
                errorMessage = null;
                return true;
            }

            // Keep an already-initialized runtime alive if callers request the same process-wide SDK.
            if (s_runtime is not null)
            {
                runtime = s_runtime;
                failureStatus = BrawProbeStatus.SdkAvailable;
                errorMessage = null;
                return true;
            }

            nint hMod = 0;
            try
            {
                hMod = LoadLibraryExW(dllPath, 0, LoadWithAlteredSearchPath);
                if (hMod == 0)
                {
                    int win32Err = Marshal.GetLastWin32Error();
                    runtime = null;
                    failureStatus = BrawProbeStatus.SdkLoadFailed;
                    errorMessage = $"Не удалось загрузить BlackmagicRawAPI.dll ({dllPath}, код ошибки Win32: {win32Err}). Убедитесь, что установлена 64-разрядная версия Blackmagic RAW Player/SDK или DaVinci Resolve.";
                    return false;
                }

                nint exportPtr = GetProcAddress(hMod, ExportInstance);
                string? exportName = null;
                bool takesPath = false;

                if (exportPtr != 0)
                {
                    exportName = ExportInstance;
                    takesPath = false;
                }
                else
                {
                    exportPtr = GetProcAddress(hMod, ExportFromPath);
                    if (exportPtr != 0)
                    {
                        exportName = ExportFromPath;
                        takesPath = true;
                    }
                }

                if (exportPtr == 0 || exportName is null)
                {
                    runtime = null;
                    failureStatus = BrawProbeStatus.SdkExportMissing;
                    errorMessage = $"Библиотека BlackmagicRawAPI.dll ({dllPath}) не содержит ожидаемого экспорта ({ExportInstance} / {ExportFromPath}).";
                    FreeLibrary(hMod);
                    return false;
                }

                var loaded = BrawRuntime.Create(dllPath, hMod, exportName, exportPtr, takesPath);
                s_runtime = loaded;
                runtime = loaded;
                failureStatus = BrawProbeStatus.SdkAvailable;
                errorMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                if (hMod != 0 && s_runtime is null)
                {
                    try { FreeLibrary(hMod); } catch { }
                }

                runtime = null;
                failureStatus = BrawProbeStatus.SdkLoadFailed;
                errorMessage = $"Ошибка инициализации BlackmagicRawAPI.dll ({dllPath}): {ex.Message}";
                return false;
            }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string lpLibFileName, nint hFile, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern nint GetProcAddress(nint hModule, string lpProcName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(nint hLibModule);
}

/// <summary>
/// Thread-safe, crash-safe native Blackmagic RAW (<c>.braw</c>) clip decoder backed by the
/// locally installed <c>BlackmagicRawAPI.dll</c> COM API.
/// </summary>
public sealed unsafe class BrawClipDecoder : IDisposable
{
    private const uint ResourceFormatBGRAU8 = 0x62677261;   // 'bgra'
    private const uint ResourceTypeBufferCPU = 0x63707562;  // 'cpub'
    private const uint PipelineCPU = 0x63707562;            // 'cpub'

    private readonly object _sync = new();
    private readonly BrawRuntime _runtime;

    private nint _factory;
    private nint _codec;
    private nint _clip;
    private nint _clipAudio;
    private CallbackObject* _cbObj;
    private bool _disposed;

    // Per-decode callback state (protected by _sync; FlushJobs ensures completion before returning).
    private long _activeFrameIndex;
    private BrawResolutionScale _requestedScale = BrawResolutionScale.Full;
    private byte[]? _destinationBuffer;
    private byte[]? _decodedBgra;
    private int _decodedWidth;
    private int _decodedHeight;
    private int _decodedStride;
    private bool _readCompleteSeen;
    private bool _processCompleteSeen;
    private bool _decodeFailed;
    private string? _decodeError;

    public string FilePath { get; }
    public string DllPath { get; }
    public string SdkVersion { get; private set; } = "";
    public string CameraSupportVersion { get; private set; } = "";
    public string CameraType { get; private set; } = "";

    public int Width { get; private set; }
    public int Height { get; private set; }
    public double FrameRate { get; private set; }
    public long FrameCount { get; private set; }
    public long DurationUs =>
        (FrameRate > 0.001 && FrameCount > 0)
            ? (long)Math.Round(FrameCount * 1_000_000.0 / FrameRate)
            : (AudioSampleRate > 0 && AudioSampleCount > 0 ? AudioSampleCount * 1_000_000L / AudioSampleRate : 0);

    public bool HasAudio => _clipAudio != 0 && AudioChannelCount > 0 && AudioSampleRate > 0 && AudioSampleCount > 0;
    public uint AudioFormat { get; private set; }
    public int AudioBitDepth { get; private set; }
    public int AudioChannelCount { get; private set; }
    public int AudioSampleRate { get; private set; }
    public long AudioSampleCount { get; private set; }

    private BrawClipDecoder(string filePath, BrawRuntime runtime)
    {
        FilePath = filePath;
        DllPath = runtime.DllPath;
        _runtime = runtime;
    }

    ~BrawClipDecoder()
    {
        Dispose(false);
    }

    /// <summary>
    /// Attempts to open a <c>.braw</c> clip using the installed <c>BlackmagicRawAPI.dll</c>.
    /// Never throws; returns a localized error message on failure.
    /// </summary>
    public static bool TryOpen(
        string path,
        out BrawClipDecoder? decoder,
        out string? errorMessage,
        int cpuThreads = 0)
    {
        decoder = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(path))
        {
            errorMessage = "Путь к файлу .braw не указан.";
            return false;
        }

        if (!BrawSupport.IsBraw(path))
        {
            errorMessage = "Указанный файл не имеет расширения .braw.";
            return false;
        }

        if (!File.Exists(path))
        {
            errorMessage = $"Файл не найден: {path}";
            return false;
        }

        if (!BrawSupport.TryGetRuntime(null, out BrawRuntime? runtime, out _, out string? rtErr) || runtime is null)
        {
            errorMessage = rtErr ?? BrawSupport.GetSdkMissingMessage();
            return false;
        }

        var instance = new BrawClipDecoder(path, runtime);
        if (!instance.Initialize(cpuThreads, out errorMessage))
        {
            instance.Dispose();
            return false;
        }

        decoder = instance;
        return true;
    }

    private bool Initialize(int cpuThreads, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            if (!_runtime.TryCreateFactory(out _factory, out errorMessage))
                return false;

            // CreateCodec (IBlackmagicRawFactory)
            nint codec = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)BrawCom.Vtbl(_factory, _runtime.FactoryCreateCodecSlot))(_factory, &codec);
            if (hr != 0 || codec == 0)
            {
                errorMessage = $"Не удалось создать декодер Blackmagic RAW (CreateCodec, HRESULT 0x{hr:X8}).";
                return false;
            }
            _codec = codec;

            // Configure CPU pipeline and version info via IBlackmagicRawConfiguration (optional, non-fatal if unavailable)
            if (BrawCom.QueryInterface(_codec, _runtime.ConfigIid, out nint cfg) == 0 && cfg != 0)
            {
                try
                {
                    int hrPipe = ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)BrawCom.Vtbl(cfg, _runtime.ConfigSetPipelineSlot))(cfg, PipelineCPU, 0, 0);
                    if (hrPipe != 0)
                    {
                        errorMessage = $"Не удалось включить CPU-конвейер Blackmagic RAW (SetPipeline, HRESULT 0x{hrPipe:X8}).";
                        return false;
                    }

                    if (cpuThreads > 0 && _runtime.ConfigSetCpuThreadsSlot > 0)
                    {
                        ((delegate* unmanaged[Stdcall]<nint, uint, int>)BrawCom.Vtbl(cfg, _runtime.ConfigSetCpuThreadsSlot))(cfg, (uint)cpuThreads);
                    }

                    if (_runtime.ConfigGetVersionSlot > 0)
                        SdkVersion = BrawCom.ReadBstrOut(cfg, _runtime.ConfigGetVersionSlot);

                    if (_runtime.ConfigGetCameraSupportVersionSlot > 0)
                        CameraSupportVersion = BrawCom.ReadBstrOut(cfg, _runtime.ConfigGetCameraSupportVersionSlot);
                }
                finally
                {
                    BrawCom.Release(cfg);
                }
            }

            // Register callback COM object
            _cbObj = CreateCallbackObject(this, _runtime.CallbackVtbl);
            hr = ((delegate* unmanaged[Stdcall]<nint, nint, int>)BrawCom.Vtbl(_codec, _runtime.RawSetCallbackSlot))(_codec, (nint)_cbObj);
            if (hr != 0)
            {
                errorMessage = $"Не удалось зарегистрировать обработчик событий Blackmagic RAW (SetCallback, HRESULT 0x{hr:X8}).";
                return false;
            }

            // OpenClip
            nint bstrPath = Marshal.StringToBSTR(FilePath);
            nint clip = 0;
            try
            {
                hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)BrawCom.Vtbl(_codec, _runtime.RawOpenClipSlot))(_codec, bstrPath, &clip);
            }
            finally
            {
                Marshal.FreeBSTR(bstrPath);
            }

            if (hr != 0 || clip == 0)
            {
                errorMessage = $"Не удалось открыть клип Blackmagic RAW ({FilePath}, OpenClip HRESULT 0x{hr:X8}).";
                return false;
            }
            _clip = clip;

            // Read video properties
            uint w = 0, h = 0;
            float fps = 0;
            ulong frameCount = 0;

            hr = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(_clip, _runtime.ClipGetWidthSlot))(_clip, &w);
            if (hr != 0)
            {
                errorMessage = $"Не удалось получить ширину клипа (GetWidth, HRESULT 0x{hr:X8}).";
                return false;
            }

            hr = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(_clip, _runtime.ClipGetHeightSlot))(_clip, &h);
            if (hr != 0)
            {
                errorMessage = $"Не удалось получить высоту клипа (GetHeight, HRESULT 0x{hr:X8}).";
                return false;
            }

            hr = ((delegate* unmanaged[Stdcall]<nint, float*, int>)BrawCom.Vtbl(_clip, _runtime.ClipGetFrameRateSlot))(_clip, &fps);
            if (hr != 0)
            {
                errorMessage = $"Не удалось получить частоту кадров (GetFrameRate, HRESULT 0x{hr:X8}).";
                return false;
            }

            hr = ((delegate* unmanaged[Stdcall]<nint, ulong*, int>)BrawCom.Vtbl(_clip, _runtime.ClipGetFrameCountSlot))(_clip, &frameCount);
            if (hr != 0)
            {
                errorMessage = $"Не удалось получить число кадров (GetFrameCount, HRESULT 0x{hr:X8}).";
                return false;
            }

            Width = checked((int)w);
            Height = checked((int)h);
            FrameRate = fps;
            FrameCount = frameCount <= long.MaxValue ? (long)frameCount : long.MaxValue;

            if (_runtime.ClipGetCameraTypeSlot > 0)
                CameraType = BrawCom.ReadBstrOut(_clip, _runtime.ClipGetCameraTypeSlot);

            // Query optional clip audio interface
            if (BrawCom.QueryInterface(_clip, _runtime.ClipAudioIid, out nint aud) == 0 && aud != 0)
            {
                uint afmt = 0, abits = 0, ach = 0, asr = 0;
                ulong acount = 0;

                int hrFmt = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(aud, _runtime.AudioGetFormatSlot))(aud, &afmt);
                int hrBits = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(aud, _runtime.AudioGetBitDepthSlot))(aud, &abits);
                int hrCh = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(aud, _runtime.AudioGetChannelCountSlot))(aud, &ach);
                int hrSr = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(aud, _runtime.AudioGetSampleRateSlot))(aud, &asr);
                int hrCnt = ((delegate* unmanaged[Stdcall]<nint, ulong*, int>)BrawCom.Vtbl(aud, _runtime.AudioGetSampleCountSlot))(aud, &acount);

                if (hrFmt == 0 && hrBits == 0 && hrCh == 0 && hrSr == 0 && hrCnt == 0 && ach > 0 && asr > 0)
                {
                    _clipAudio = aud;
                    AudioFormat = afmt;
                    AudioBitDepth = (int)abits;
                    AudioChannelCount = (int)ach;
                    AudioSampleRate = (int)asr;
                    AudioSampleCount = acount <= long.MaxValue ? (long)acount : long.MaxValue;
                }
                else
                {
                    BrawCom.Release(aud);
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Исключение при открытии клипа Blackmagic RAW: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Synchronously decodes <paramref name="frameIndex"/> to packed 8-bit BGRA pixels
    /// (<c>blackmagicRawResourceFormatBGRAU8</c>) in a newly allocated buffer.
    /// </summary>
    public bool TryDecodeFrameBgra(
        long frameIndex,
        out byte[]? bgra,
        out int width,
        out int height,
        out int stride,
        out string? errorMessage,
        BrawResolutionScale scale = BrawResolutionScale.Full)
    {
        return DecodeFrameInternal(frameIndex, destination: null, out bgra, out width, out height, out stride, out errorMessage, scale);
    }

    /// <summary>
    /// Synchronously decodes <paramref name="frameIndex"/> to packed 8-bit BGRA pixels
    /// (<c>blackmagicRawResourceFormatBGRAU8</c>) directly into caller-provided <paramref name="destination"/>.
    /// </summary>
    public bool TryDecodeFrameBgraInto(
        long frameIndex,
        byte[] destination,
        out int width,
        out int height,
        out int stride,
        out string? errorMessage,
        BrawResolutionScale scale = BrawResolutionScale.Full)
    {
        if (destination is null || destination.Length == 0)
        {
            width = 0;
            height = 0;
            stride = 0;
            errorMessage = "Буфер назначения пуст.";
            return false;
        }

        return DecodeFrameInternal(frameIndex, destination, out _, out width, out height, out stride, out errorMessage, scale);
    }

    private bool DecodeFrameInternal(
        long frameIndex,
        byte[]? destination,
        out byte[]? bgra,
        out int width,
        out int height,
        out int stride,
        out string? errorMessage,
        BrawResolutionScale scale)
    {
        bgra = null;
        width = 0;
        height = 0;
        stride = 0;
        errorMessage = null;

        lock (_sync)
        {
            if (_disposed || _codec == 0 || _clip == 0)
            {
                errorMessage = "Декодер Blackmagic RAW уже закрыт.";
                return false;
            }

            if (frameIndex < 0 || (FrameCount > 0 && frameIndex >= FrameCount))
            {
                errorMessage = $"Индекс кадра вне диапазона: {frameIndex} (всего кадров: {FrameCount}).";
                return false;
            }

            _activeFrameIndex = frameIndex;
            _requestedScale = scale;
            _destinationBuffer = destination;
            _decodedBgra = null;
            _decodedWidth = 0;
            _decodedHeight = 0;
            _decodedStride = 0;
            _readCompleteSeen = false;
            _processCompleteSeen = false;
            _decodeFailed = false;
            _decodeError = null;

            nint readJob = 0;
            try
            {
                int hr = ((delegate* unmanaged[Stdcall]<nint, ulong, nint*, int>)BrawCom.Vtbl(_clip, _runtime.ClipCreateJobReadFrameSlot))(_clip, (ulong)frameIndex, &readJob);
                if (hr != 0 || readJob == 0)
                {
                    errorMessage = $"Не удалось создать задачу чтения кадра {frameIndex} (CreateJobReadFrame, HRESULT 0x{hr:X8}).";
                    return false;
                }

                hr = ((delegate* unmanaged[Stdcall]<nint, int>)BrawCom.Vtbl(readJob, _runtime.JobSubmitSlot))(readJob);
                BrawCom.Release(readJob);
                readJob = 0;
                if (hr != 0)
                {
                    errorMessage = $"Не удалось отправить задачу чтения кадра {frameIndex} (Submit, HRESULT 0x{hr:X8}).";
                    return false;
                }

                hr = ((delegate* unmanaged[Stdcall]<nint, int>)BrawCom.Vtbl(_codec, _runtime.RawFlushJobsSlot))(_codec);
                if (hr != 0)
                {
                    errorMessage = $"Ошибка ожидания задач декодирования Blackmagic RAW (FlushJobs, HRESULT 0x{hr:X8}).";
                    return false;
                }

                if (_decodeFailed)
                {
                    errorMessage = _decodeError ?? $"Не удалось декодировать кадр {frameIndex}.";
                    return false;
                }

                if (!_readCompleteSeen || !_processCompleteSeen || _decodedWidth <= 0 || _decodedHeight <= 0)
                {
                    errorMessage = $"Blackmagic RAW SDK не вернул декодированный кадр {frameIndex}.";
                    return false;
                }

                bgra = _destinationBuffer ?? _decodedBgra;
                width = _decodedWidth;
                height = _decodedHeight;
                stride = _decodedStride;
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Исключение при декодировании кадра {frameIndex}: {ex.Message}";
                return false;
            }
            finally
            {
                if (readJob != 0)
                    BrawCom.Release(readJob);

                _destinationBuffer = null;
                _decodedBgra = null;
            }
        }
    }

    /// <summary>
    /// Reads raw little-endian PCM audio samples starting at <paramref name="sampleFrameIndex"/>.
    /// </summary>
    public bool TryReadAudioSamples(
        long sampleFrameIndex,
        int maxSampleCount,
        byte[] buffer,
        out int samplesRead,
        out int bytesRead,
        out string? errorMessage)
    {
        samplesRead = 0;
        bytesRead = 0;
        errorMessage = null;

        if (buffer is null || buffer.Length == 0 || maxSampleCount <= 0 || sampleFrameIndex < 0)
        {
            errorMessage = "Некорректные параметры чтения аудио.";
            return false;
        }

        lock (_sync)
        {
            if (_disposed || _clipAudio == 0)
            {
                errorMessage = "Клип Blackmagic RAW не содержит аудио или уже закрыт.";
                return false;
            }

            try
            {
                uint sr = 0, br = 0;
                int hr;
                fixed (byte* pBuf = buffer)
                {
                    hr = ((delegate* unmanaged[Stdcall]<nint, long, nint, uint, uint, uint*, uint*, int>)
                        BrawCom.Vtbl(_clipAudio, _runtime.AudioGetSamplesSlot))(
                        _clipAudio,
                        sampleFrameIndex,
                        (nint)pBuf,
                        (uint)buffer.Length,
                        (uint)maxSampleCount,
                        &sr,
                        &br);
                }

                if (hr != 0)
                {
                    errorMessage = $"Ошибка чтения аудио Blackmagic RAW (GetAudioSamples, HRESULT 0x{hr:X8}).";
                    return false;
                }

                samplesRead = (int)sr;
                bytesRead = (int)br;
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Исключение при чтении аудио Blackmagic RAW: {ex.Message}";
                return false;
            }
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                if (_codec != 0)
                {
                    try { ((delegate* unmanaged[Stdcall]<nint, int>)BrawCom.Vtbl(_codec, _runtime.RawFlushJobsSlot))(_codec); } catch { }
                    try { ((delegate* unmanaged[Stdcall]<nint, nint, int>)BrawCom.Vtbl(_codec, _runtime.RawSetCallbackSlot))(_codec, 0); } catch { }
                }
            }
            catch { }

            if (_clipAudio != 0)
            {
                BrawCom.Release(_clipAudio);
                _clipAudio = 0;
            }

            if (_clip != 0)
            {
                BrawCom.Release(_clip);
                _clip = 0;
            }

            if (_codec != 0)
            {
                BrawCom.Release(_codec);
                _codec = 0;
            }

            if (_factory != 0)
            {
                BrawCom.Release(_factory);
                _factory = 0;
            }

            if (_cbObj is not null)
            {
                var cb = _cbObj;
                _cbObj = null;
                ReleaseCallbackObject(cb);
            }
        }
    }

    private void HandleReadComplete(nint job, int result, nint frame)
    {
        _readCompleteSeen = true;
        if (result != 0 || frame == 0)
        {
            _decodeFailed = true;
            _decodeError = $"Ошибка чтения кадра {_activeFrameIndex} (ReadComplete, HRESULT 0x{result:X8}).";
            return;
        }

        nint procJob = 0;
        try
        {
            if (_runtime.FrameSetResolutionScaleSlot > 0)
            {
                int hrScale = ((delegate* unmanaged[Stdcall]<nint, uint, int>)
                    BrawCom.Vtbl(frame, _runtime.FrameSetResolutionScaleSlot))(frame, (uint)_requestedScale);
                if (hrScale != 0 && _requestedScale != BrawResolutionScale.Full)
                {
                    _decodeFailed = true;
                    _decodeError = $"Не удалось задать масштаб декодирования (SetResolutionScale, HRESULT 0x{hrScale:X8}).";
                    return;
                }
            }

            int hrFmt = ((delegate* unmanaged[Stdcall]<nint, uint, int>)
                BrawCom.Vtbl(frame, _runtime.FrameSetResourceFormatSlot))(frame, ResourceFormatBGRAU8);
            if (hrFmt != 0)
            {
                _decodeFailed = true;
                _decodeError = $"Не удалось задать формат BGRA8 (SetResourceFormat, HRESULT 0x{hrFmt:X8}).";
                return;
            }

            int hrCreate = ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)
                BrawCom.Vtbl(frame, _runtime.FrameCreateJobDecodeAndProcessSlot))(frame, 0, 0, &procJob);
            if (hrCreate != 0 || procJob == 0)
            {
                _decodeFailed = true;
                _decodeError = $"Не удалось создать задачу декодирования кадра {_activeFrameIndex} (CreateJobDecodeAndProcessFrame, HRESULT 0x{hrCreate:X8}).";
                return;
            }

            int hrSub = ((delegate* unmanaged[Stdcall]<nint, int>)
                BrawCom.Vtbl(procJob, _runtime.JobSubmitSlot))(procJob);
            if (hrSub != 0)
            {
                _decodeFailed = true;
                _decodeError = $"Не удалось отправить задачу декодирования кадра {_activeFrameIndex} (Submit, HRESULT 0x{hrSub:X8}).";
            }
        }
        finally
        {
            if (procJob != 0)
                BrawCom.Release(procJob);
        }
    }

    private void HandleProcessComplete(nint job, int result, nint processedImage)
    {
        _processCompleteSeen = true;
        if (result != 0 || processedImage == 0)
        {
            _decodeFailed = true;
            _decodeError = $"Ошибка обработки кадра {_activeFrameIndex} (ProcessComplete, HRESULT 0x{result:X8}).";
            return;
        }

        uint w = 0, h = 0, sizeBytes = 0, resType = 0, resFmt = 0;
        nint resPtr = 0;

        int hrW = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(processedImage, _runtime.ImageGetWidthSlot))(processedImage, &w);
        int hrH = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(processedImage, _runtime.ImageGetHeightSlot))(processedImage, &h);
        int hrRes = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)BrawCom.Vtbl(processedImage, _runtime.ImageGetResourceSlot))(processedImage, &resPtr);
        int hrType = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(processedImage, _runtime.ImageGetResourceTypeSlot))(processedImage, &resType);
        int hrFmt = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(processedImage, _runtime.ImageGetResourceFormatSlot))(processedImage, &resFmt);
        int hrSize = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)BrawCom.Vtbl(processedImage, _runtime.ImageGetResourceSizeBytesSlot))(processedImage, &sizeBytes);

        if (hrW != 0 || hrH != 0 || hrRes != 0 || hrType != 0 || hrFmt != 0 || hrSize != 0)
        {
            _decodeFailed = true;
            _decodeError = $"Не удалось прочитать параметры декодированного кадра {_activeFrameIndex}.";
            return;
        }

        if (resType != ResourceTypeBufferCPU || resFmt != ResourceFormatBGRAU8)
        {
            _decodeFailed = true;
            _decodeError = $"Неожиданный формат ресурса Blackmagic RAW (type=0x{resType:X8}, format=0x{resFmt:X8}).";
            return;
        }

        if (w == 0 || h == 0 || resPtr == 0 || sizeBytes == 0)
        {
            _decodeFailed = true;
            _decodeError = $"Blackmagic RAW SDK вернул пустой буфер кадра {_activeFrameIndex}.";
            return;
        }

        long minBytes = (long)w * h * 4;
        if (sizeBytes < minBytes)
        {
            _decodeFailed = true;
            _decodeError = $"Размер буфера кадра {_activeFrameIndex} меньше ожидаемого ({sizeBytes} < {minBytes}).";
            return;
        }

        int stride = (int)(sizeBytes / h);
        if (stride < checked((int)(w * 4)))
        {
            _decodeFailed = true;
            _decodeError = $"Некорректный шаг строки кадра {_activeFrameIndex} ({stride}).";
            return;
        }

        byte[] target;
        if (_destinationBuffer is not null)
        {
            if (_destinationBuffer.Length < sizeBytes)
            {
                _decodeFailed = true;
                _decodeError = $"Буфер назначения мал для кадра {_activeFrameIndex} ({_destinationBuffer.Length} < {sizeBytes}).";
                return;
            }
            target = _destinationBuffer;
        }
        else
        {
            target = new byte[sizeBytes];
            _decodedBgra = target;
        }

        fixed (byte* pDst = target)
        {
            Buffer.MemoryCopy((void*)resPtr, pDst, target.Length, sizeBytes);
        }

        _decodedWidth = checked((int)w);
        _decodedHeight = checked((int)h);
        _decodedStride = stride;
    }

    // ---- Unmanaged COM IBlackmagicRawCallback implementation ----

    [StructLayout(LayoutKind.Sequential)]
    private struct CallbackObject
    {
        public nint Vtbl;
        public nint GcHandle;
        public Guid CallbackIid;
        public int RefCount;
    }

    private static CallbackObject* CreateCallbackObject(BrawClipDecoder owner, nint vtbl)
    {
        var cb = (CallbackObject*)Marshal.AllocHGlobal(sizeof(CallbackObject));
        cb->Vtbl = vtbl;
        cb->GcHandle = GCHandle.ToIntPtr(GCHandle.Alloc(owner, GCHandleType.Weak));
        cb->CallbackIid = owner._runtime.CallbackIid;
        cb->RefCount = 1;
        return cb;
    }

    private static void ReleaseCallbackObject(CallbackObject* cb)
    {
        if (cb is null) return;
        int remaining = Interlocked.Decrement(ref cb->RefCount);
        if (remaining == 0)
        {
            if (cb->GcHandle != 0)
            {
                try { GCHandle.FromIntPtr(cb->GcHandle).Free(); } catch { }
                cb->GcHandle = 0;
            }
            Marshal.FreeHGlobal((nint)cb);
        }
    }

    private static BrawClipDecoder? TryGetTarget(nint self)
    {
        if (self == 0) return null;
        nint handlePtr = ((CallbackObject*)self)->GcHandle;
        if (handlePtr == 0) return null;
        return GCHandle.FromIntPtr(handlePtr).Target as BrawClipDecoder;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static int CbQueryInterface(nint self, Guid* riid, nint* ppv)
    {
        if (self == 0 || riid == null || ppv == null)
            return unchecked((int)0x80004003); // E_POINTER

        var cb = (CallbackObject*)self;
        if (*riid == BrawCom.IID_IUnknown || *riid == cb->CallbackIid)
        {
            *ppv = self;
            Interlocked.Increment(ref cb->RefCount);
            return 0;
        }

        *ppv = 0;
        return unchecked((int)0x80004002); // E_NOINTERFACE
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static uint CbAddRef(nint self)
    {
        if (self == 0) return 0;
        return (uint)Interlocked.Increment(ref ((CallbackObject*)self)->RefCount);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static uint CbRelease(nint self)
    {
        if (self == 0) return 0;
        var cb = (CallbackObject*)self;
        int remaining = Interlocked.Decrement(ref cb->RefCount);
        if (remaining == 0)
        {
            if (cb->GcHandle != 0)
            {
                try { GCHandle.FromIntPtr(cb->GcHandle).Free(); } catch { }
                cb->GcHandle = 0;
            }
            Marshal.FreeHGlobal(self);
        }
        return remaining > 0 ? (uint)remaining : 0u;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbReadComplete(nint self, nint job, int result, nint frame)
    {
        try
        {
            BrawClipDecoder? owner = TryGetTarget(self);
            owner?.HandleReadComplete(job, result, frame);
        }
        catch (Exception ex)
        {
            try
            {
                BrawClipDecoder? owner = TryGetTarget(self);
                if (owner is not null)
                {
                    owner._decodeFailed = true;
                    owner._decodeError = $"Исключение в ReadComplete: {ex.Message}";
                }
            }
            catch { }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbProcessComplete(nint self, nint job, int result, nint processedImage)
    {
        try
        {
            BrawClipDecoder? owner = TryGetTarget(self);
            owner?.HandleProcessComplete(job, result, processedImage);
        }
        catch (Exception ex)
        {
            try
            {
                BrawClipDecoder? owner = TryGetTarget(self);
                if (owner is not null)
                {
                    owner._decodeFailed = true;
                    owner._decodeError = $"Исключение в ProcessComplete: {ex.Message}";
                }
            }
            catch { }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbReadAudioComplete(nint self, nint job, int result, nint audioBuffer) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbDecodeComplete(nint self, nint job, int result) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbTrimProgress(nint self, nint job, float progress) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbTrimComplete(nint self, nint job, int result) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbSidecarWarning(nint self, nint clip, nint fileName, uint lineNumber, nint info) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbSidecarError(nint self, nint clip, nint fileName, uint lineNumber, nint info) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbPreparePipelineComplete(nint self, nint userData, int result) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    internal static void CbNoOp(nint self, nint a, nint b, nint c) { }
}

internal static unsafe class BrawCom
{
    internal static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");

    internal static nint Vtbl(nint obj, int slot) => *(nint*)(*(nint*)obj + slot * sizeof(nint));

    internal static int QueryInterface(nint obj, in Guid iid, out nint ppv)
    {
        if (obj == 0)
        {
            ppv = 0;
            return unchecked((int)0x80004003);
        }

        Guid g = iid;
        nint res = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Vtbl(obj, 0))(obj, &g, &res);
        ppv = res;
        return hr;
    }

    internal static uint Release(nint obj)
    {
        if (obj == 0) return 0;
        try
        {
            return ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(obj, 2))(obj);
        }
        catch
        {
            return 0;
        }
    }

    internal static string ReadBstrOut(nint obj, int slot)
    {
        nint bstr = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(obj, slot))(obj, &bstr);
        if (hr != 0 || bstr == 0) return "";
        try
        {
            return Marshal.PtrToStringBSTR(bstr) ?? "";
        }
        finally
        {
            Marshal.FreeBSTR(bstr);
        }
    }
}

internal sealed unsafe class BrawRuntime
{
    // Verified live against DaVinci Resolve & Blackmagic RAW Player BlackmagicRawAPI.dll (SDK 6.0 CameraSupport).
    private static readonly Guid DefaultFactoryIid = new("78DEEB84-98C9-434A-B7E5-7AACC2988399");
    private static readonly Guid DefaultRawIid = new("C25C15E2-D1D0-4743-9EA8-F21F69751AF3");
    private static readonly Guid DefaultConfigIid = new("267E9866-FB40-4BFB-8BF8-96EA3F7DA36E");
    private static readonly Guid DefaultClipAudioIid = new("76D4ACED-E0D6-45BB-B547-56B7435B2A1D");
    private static readonly Guid DefaultCallbackIid = new("E9F98FAC-33DB-4A65-BB94-8A82B027AED0");

    public string DllPath { get; }
    public nint ModuleHandle { get; }
    public string ExportName { get; }
    private readonly nint _exportPtr;
    private readonly bool _exportTakesPath;

    // Resolved IIDs (updated from embedded TypeLib when present)
    public Guid FactoryIid { get; private set; } = DefaultFactoryIid;
    public Guid RawIid { get; private set; } = DefaultRawIid;
    public Guid ConfigIid { get; private set; } = DefaultConfigIid;
    public Guid ClipAudioIid { get; private set; } = DefaultClipAudioIid;
    public Guid CallbackIid { get; private set; } = DefaultCallbackIid;

    // Resolved vtable slot indices (SDK 6.0 defaults, dynamically adjusted from TypeLib)
    public int FactoryCreateCodecSlot { get; private set; } = 3;

    public int RawOpenClipSlot { get; private set; } = 3;
    public int RawSetCallbackSlot { get; private set; } = 7;
    public int RawFlushJobsSlot { get; private set; } = 10;

    public int ConfigSetPipelineSlot { get; private set; } = 3;
    public int ConfigSetCpuThreadsSlot { get; private set; } = 6;
    public int ConfigGetVersionSlot { get; private set; } = 12;
    public int ConfigGetCameraSupportVersionSlot { get; private set; } = 13;

    public int ClipGetWidthSlot { get; private set; } = 3;
    public int ClipGetHeightSlot { get; private set; } = 4;
    public int ClipGetFrameRateSlot { get; private set; } = 5;
    public int ClipGetFrameCountSlot { get; private set; } = 6;
    public int ClipGetCameraTypeSlot { get; private set; } = 11;
    public int ClipCreateJobReadFrameSlot { get; private set; } = 18;

    public int AudioGetFormatSlot { get; private set; } = 3;
    public int AudioGetBitDepthSlot { get; private set; } = 4;
    public int AudioGetChannelCountSlot { get; private set; } = 5;
    public int AudioGetSampleRateSlot { get; private set; } = 6;
    public int AudioGetSampleCountSlot { get; private set; } = 7;
    public int AudioGetSamplesSlot { get; private set; } = 8;

    public int FrameSetResolutionScaleSlot { get; private set; } = 9;
    public int FrameSetResourceFormatSlot { get; private set; } = 11;
    public int FrameCreateJobDecodeAndProcessSlot { get; private set; } = 14;

    public int ImageGetWidthSlot { get; private set; } = 3;
    public int ImageGetHeightSlot { get; private set; } = 4;
    public int ImageGetResourceSlot { get; private set; } = 5;
    public int ImageGetResourceTypeSlot { get; private set; } = 6;
    public int ImageGetResourceFormatSlot { get; private set; } = 7;
    public int ImageGetResourceSizeBytesSlot { get; private set; } = 8;

    public int JobSubmitSlot { get; private set; } = 3;

    public nint CallbackVtbl { get; private set; }

    private BrawRuntime(string dllPath, nint moduleHandle, string exportName, nint exportPtr, bool exportTakesPath)
    {
        DllPath = dllPath;
        ModuleHandle = moduleHandle;
        ExportName = exportName;
        _exportPtr = exportPtr;
        _exportTakesPath = exportTakesPath;
    }

    public static BrawRuntime Create(string dllPath, nint moduleHandle, string exportName, nint exportPtr, bool exportTakesPath)
    {
        var rt = new BrawRuntime(dllPath, moduleHandle, exportName, exportPtr, exportTakesPath);
        Dictionary<string, int> callbackSlots = rt.TryResolveFromTypeLib(dllPath);
        rt.CallbackVtbl = BuildCallbackVtbl(callbackSlots);
        return rt;
    }

    public bool TryCreateFactory(out nint factory, out string? errorMessage)
    {
        factory = 0;
        errorMessage = null;
        try
        {
            if (_exportTakesPath)
            {
                string dir = Path.GetDirectoryName(DllPath) ?? "";
                fixed (char* pDir = dir)
                {
                    factory = ((delegate* unmanaged[Stdcall]<char*, nint>)_exportPtr)(pDir);
                }
            }
            else
            {
                factory = ((delegate* unmanaged[Stdcall]<nint>)_exportPtr)();
            }

            if (factory == 0)
            {
                errorMessage = $"Точка входа {ExportName} вернула NULL ({DllPath}).";
                return false;
            }

            // Verify IUnknown and resolved IBlackmagicRawFactory IID.
            if (BrawCom.QueryInterface(factory, BrawCom.IID_IUnknown, out nint unk) != 0 || unk == 0)
            {
                BrawCom.Release(factory);
                factory = 0;
                errorMessage = "IBlackmagicRawFactory не реализует IUnknown.";
                return false;
            }
            BrawCom.Release(unk);

            if (BrawCom.QueryInterface(factory, FactoryIid, out nint typed) == 0 && typed != 0)
            {
                BrawCom.Release(factory);
                factory = typed;
            }

            return true;
        }
        catch (Exception ex)
        {
            if (factory != 0)
            {
                BrawCom.Release(factory);
                factory = 0;
            }
            errorMessage = $"Ошибка создания IBlackmagicRawFactory: {ex.Message}";
            return false;
        }
    }

    private Dictionary<string, int> TryResolveFromTypeLib(string dllPath)
    {
        var cbSlots = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["ReadComplete"] = 3,
            ["ReadAudioComplete"] = 4,
            ["DecodeComplete"] = 5,
            ["ProcessComplete"] = 6,
            ["TrimProgress"] = 7,
            ["TrimComplete"] = 8,
            ["SidecarMetadataParseWarning"] = 9,
            ["SidecarMetadataParseError"] = 10,
            ["PreparePipelineComplete"] = 11,
        };

        ITypeLib? tlb = null;
        try
        {
            if (LoadTypeLib(dllPath, out tlb) != 0 || tlb is null)
                return cbSlots;

            int count = tlb.GetTypeInfoCount();
            for (int i = 0; i < count; i++)
            {
                ITypeInfo? ti = null;
                nint pAttr = 0;
                try
                {
                    tlb.GetDocumentation(i, out string name, out _, out _, out _);
                    tlb.GetTypeInfo(i, out ti);
                    if (ti is null) continue;

                    ti.GetTypeAttr(out pAttr);
                    if (pAttr == 0) continue;

                    var attr = Marshal.PtrToStructure<System.Runtime.InteropServices.ComTypes.TYPEATTR>(pAttr);
                    if (attr.typekind != System.Runtime.InteropServices.ComTypes.TYPEKIND.TKIND_INTERFACE)
                        continue;

                    switch (name)
                    {
                        case "IBlackmagicRawFactory":
                            FactoryIid = attr.guid;
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "CreateCodec") FactoryCreateCodecSlot = s;
                            });
                            break;
                        case "IBlackmagicRaw":
                            RawIid = attr.guid;
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "OpenClip") RawOpenClipSlot = s;
                                else if (m == "SetCallback") RawSetCallbackSlot = s;
                                else if (m == "FlushJobs") RawFlushJobsSlot = s;
                            });
                            break;
                        case "IBlackmagicRawConfiguration":
                            ConfigIid = attr.guid;
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "SetPipeline") ConfigSetPipelineSlot = s;
                                else if (m == "SetCPUThreads") ConfigSetCpuThreadsSlot = s;
                                else if (m == "GetVersion") ConfigGetVersionSlot = s;
                                else if (m == "GetCameraSupportVersion") ConfigGetCameraSupportVersionSlot = s;
                            });
                            break;
                        case "IBlackmagicRawClip":
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "GetWidth") ClipGetWidthSlot = s;
                                else if (m == "GetHeight") ClipGetHeightSlot = s;
                                else if (m == "GetFrameRate") ClipGetFrameRateSlot = s;
                                else if (m == "GetFrameCount") ClipGetFrameCountSlot = s;
                                else if (m == "GetCameraType") ClipGetCameraTypeSlot = s;
                                else if (m == "CreateJobReadFrame") ClipCreateJobReadFrameSlot = s;
                            });
                            break;
                        case "IBlackmagicRawClipAudio":
                            ClipAudioIid = attr.guid;
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "GetAudioFormat") AudioGetFormatSlot = s;
                                else if (m == "GetAudioBitDepth") AudioGetBitDepthSlot = s;
                                else if (m == "GetAudioChannelCount") AudioGetChannelCountSlot = s;
                                else if (m == "GetAudioSampleRate") AudioGetSampleRateSlot = s;
                                else if (m == "GetAudioSampleCount") AudioGetSampleCountSlot = s;
                                else if (m == "GetAudioSamples") AudioGetSamplesSlot = s;
                            });
                            break;
                        case "IBlackmagicRawFrame":
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "SetResolutionScale") FrameSetResolutionScaleSlot = s;
                                else if (m == "SetResourceFormat") FrameSetResourceFormatSlot = s;
                                else if (m == "CreateJobDecodeAndProcessFrame") FrameCreateJobDecodeAndProcessSlot = s;
                            });
                            break;
                        case "IBlackmagicRawProcessedImage":
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "GetWidth") ImageGetWidthSlot = s;
                                else if (m == "GetHeight") ImageGetHeightSlot = s;
                                else if (m == "GetResource") ImageGetResourceSlot = s;
                                else if (m == "GetResourceType") ImageGetResourceTypeSlot = s;
                                else if (m == "GetResourceFormat") ImageGetResourceFormatSlot = s;
                                else if (m == "GetResourceSizeBytes") ImageGetResourceSizeBytesSlot = s;
                            });
                            break;
                        case "IBlackmagicRawJob":
                            ReadSlots(ti, attr.cFuncs, (m, s) =>
                            {
                                if (m == "Submit") JobSubmitSlot = s;
                            });
                            break;
                        case "IBlackmagicRawCallback":
                            CallbackIid = attr.guid;
                            cbSlots.Clear();
                            ReadSlots(ti, attr.cFuncs, (m, s) => cbSlots[m] = s);
                            break;
                    }
                }
                finally
                {
                    if (ti is not null)
                    {
                        if (pAttr != 0) ti.ReleaseTypeAttr(pAttr);
                        try { Marshal.ReleaseComObject(ti); } catch { }
                    }
                }
            }
        }
        catch
        {
            // Keep verified SDK 6.0 defaults if TypeLib inspection fails.
        }
        finally
        {
            if (tlb is not null)
            {
                try { Marshal.ReleaseComObject(tlb); } catch { }
            }
        }

        return cbSlots;
    }

    private static void ReadSlots(ITypeInfo ti, int funcCount, Action<string, int> onMethod)
    {
        for (int f = 0; f < funcCount; f++)
        {
            nint pFunc = 0;
            try
            {
                ti.GetFuncDesc(f, out pFunc);
                if (pFunc == 0) continue;
                var fd = Marshal.PtrToStructure<System.Runtime.InteropServices.ComTypes.FUNCDESC>(pFunc);
                string[] names = new string[1];
                ti.GetNames(fd.memid, names, 1, out int cNames);
                if (cNames > 0 && !string.IsNullOrEmpty(names[0]) && fd.oVft >= 0)
                {
                    onMethod(names[0], fd.oVft / sizeof(nint));
                }
            }
            finally
            {
                if (pFunc != 0) ti.ReleaseFuncDesc(pFunc);
            }
        }
    }

    private static nint BuildCallbackVtbl(Dictionary<string, int> slots)
    {
        int maxSlot = 11;
        foreach (int s in slots.Values)
            if (s > maxSlot) maxSlot = s;

        nint* vtbl = (nint*)Marshal.AllocHGlobal((maxSlot + 1) * sizeof(nint));
        nint noOp = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, nint, void>)&BrawClipDecoder.CbNoOp;
        for (int i = 0; i <= maxSlot; i++)
            vtbl[i] = noOp;

        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&BrawClipDecoder.CbQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&BrawClipDecoder.CbAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&BrawClipDecoder.CbRelease;

        if (slots.TryGetValue("ReadComplete", out int sRead))
            vtbl[sRead] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, nint, void>)&BrawClipDecoder.CbReadComplete;
        if (slots.TryGetValue("ReadAudioComplete", out int sReadAudio))
            vtbl[sReadAudio] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, nint, void>)&BrawClipDecoder.CbReadAudioComplete;
        if (slots.TryGetValue("DecodeComplete", out int sDecode))
            vtbl[sDecode] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, void>)&BrawClipDecoder.CbDecodeComplete;
        if (slots.TryGetValue("ProcessComplete", out int sProc))
            vtbl[sProc] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, nint, void>)&BrawClipDecoder.CbProcessComplete;
        if (slots.TryGetValue("TrimProgress", out int sTrimP))
            vtbl[sTrimP] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, void>)&BrawClipDecoder.CbTrimProgress;
        if (slots.TryGetValue("TrimComplete", out int sTrimC))
            vtbl[sTrimC] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, void>)&BrawClipDecoder.CbTrimComplete;
        if (slots.TryGetValue("SidecarMetadataParseWarning", out int sWarn))
            vtbl[sWarn] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, uint, nint, void>)&BrawClipDecoder.CbSidecarWarning;
        if (slots.TryGetValue("SidecarMetadataParseError", out int sErr))
            vtbl[sErr] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, uint, nint, void>)&BrawClipDecoder.CbSidecarError;
        if (slots.TryGetValue("PreparePipelineComplete", out int sPrep))
            vtbl[sPrep] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, void>)&BrawClipDecoder.CbPreparePipelineComplete;

        return (nint)vtbl;
    }

    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadTypeLib(string szFile, out ITypeLib pptlib);
}
