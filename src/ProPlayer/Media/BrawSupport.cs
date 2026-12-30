using System.Runtime.InteropServices;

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
/// Discovery and diagnostic probe helpers for Blackmagic RAW (.braw) media.
/// </summary>
/// <remarks>
/// Bundled FFmpeg (<c>third_party\ffmpeg\bin\ffmpeg.exe -formats</c> / <c>-decoders</c>)
/// does NOT include a <c>braw</c> demuxer or decoder (it includes <c>prores_raw</c> and
/// <c>r3d</c>, but not Blackmagic RAW). Playback of <c>.braw</c> therefore requires the
/// official Blackmagic RAW SDK (<c>BlackmagicRawAPI.dll</c>), which is installed with the
/// free Blackmagic RAW Player/SDK or bundled with DaVinci Resolve.
///
/// Current path used by ProPlayer:
/// <list type="number">
///   <item>Detect <c>.braw</c> via <see cref="IsBraw"/> before dispatching to FFmpeg.</item>
///   <item>Locate <c>BlackmagicRawAPI.dll</c> via <see cref="FindBlackmagicRawDll"/>.</item>
///   <item>Verify the DLL loads safely and exports either
///     <c>CreateBlackmagicRawFactoryInstanceFromPath</c> or
///     <c>CreateBlackmagicRawFactoryInstance</c> (note: DaVinci Resolve's build exports
///     <c>CreateBlackmagicRawFactoryInstance</c>).</item>
///   <item>Return a structured diagnostic result and user-facing message so <c>MainWindow</c>
///     can report missing SDK or pending native decoder integration gracefully without crashing.</item>
/// </list>
/// </remarks>
public static class BrawSupport
{
    private const string BrawExtension = ".braw";
    private const string DllFileName = "BlackmagicRawAPI.dll";
    private const string ExportFromPath = "CreateBlackmagicRawFactoryInstanceFromPath";
    private const string ExportInstance = "CreateBlackmagicRawFactoryInstance";

    /// <summary>
    /// Verified against bundled FFmpeg 9 shared build (<c>ffmpeg -formats</c> and
    /// <c>ffmpeg -decoders</c>): no <c>braw</c> / <c>blackmagic</c> demuxer or decoder exists.
    /// </summary>
    public const bool BundledFfmpegHasBrawDemuxer = false;

    /// <summary>
    /// Indicates whether direct COM frame decoding via <c>IBlackmagicRawFactory</c> is wired
    /// into the playback engine. Currently false (discovery and diagnostics only).
    /// </summary>
    public const bool IsNativePlaybackImplemented = false;

    private static readonly string[] SystemCandidatePaths =
    {
        @"C:\Program Files\Blackmagic Design\Blackmagic RAW\Blackmagic RAW Player\BlackmagicRawAPI.dll",
        @"C:\Program Files\Blackmagic Design\Blackmagic RAW\Blackmagic RAW SDK\Win\Libraries\BlackmagicRawAPI.dll",
        @"C:\Program Files\Blackmagic Design\DaVinci Resolve\BlackmagicRawAPI.dll",
    };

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
    /// app directory, Blackmagic RAW Player, Blackmagic RAW SDK, then DaVinci Resolve.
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
    /// Safely probes a <c>.braw</c> path and verifies that <c>BlackmagicRawAPI.dll</c> is
    /// installed, loadable, and exposes a supported factory entry point.
    /// </summary>
    /// <param name="path">Path to the <c>.braw</c> clip.</param>
    /// <param name="errorMessage">Localized-ready message when the probe fails, otherwise null.</param>
    /// <returns>
    /// True when the clip exists and a compatible <c>BlackmagicRawAPI.dll</c> was loaded and
    /// verified; false otherwise. Check <see cref="IsNativePlaybackImplemented"/> or
    /// <see cref="GetPlaybackUnavailableMessage"/> before attempting playback.
    /// </returns>
    public static bool TryOpenBrawInfo(string path, out string? errorMessage)
    {
        BrawDiagnosticResult result = Probe(path);
        errorMessage = result.ErrorMessage;
        return result.IsSdkReady;
    }

    /// <summary>
    /// Runs the full non-throwing diagnostic probe for a <c>.braw</c> file and returns
    /// structured status metadata suitable for UI display or custom localization.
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

        nint moduleHandle = 0;
        try
        {
            if (!NativeLibrary.TryLoad(dllPath, out moduleHandle))
            {
                return new BrawDiagnosticResult(
                    BrawProbeStatus.SdkLoadFailed,
                    path,
                    dllPath,
                    null,
                    fileSize,
                    BundledFfmpegHasBrawDemuxer,
                    IsNativePlaybackImplemented,
                    $"Не удалось загрузить BlackmagicRawAPI.dll ({dllPath}). Убедитесь, что установлена 64-разрядная версия Blackmagic RAW Player/SDK или DaVinci Resolve.");
            }

            string? exportName = null;
            if (NativeLibrary.TryGetExport(moduleHandle, ExportFromPath, out _))
                exportName = ExportFromPath;
            else if (NativeLibrary.TryGetExport(moduleHandle, ExportInstance, out _))
                exportName = ExportInstance;

            if (exportName is null)
            {
                return new BrawDiagnosticResult(
                    BrawProbeStatus.SdkExportMissing,
                    path,
                    dllPath,
                    null,
                    fileSize,
                    BundledFfmpegHasBrawDemuxer,
                    IsNativePlaybackImplemented,
                    $"Библиотека BlackmagicRawAPI.dll ({dllPath}) не содержит ожидаемого экспорта ({ExportFromPath} / {ExportInstance}).");
            }

            return new BrawDiagnosticResult(
                BrawProbeStatus.SdkAvailable,
                path,
                dllPath,
                exportName,
                fileSize,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                null);
        }
        catch (Exception ex)
        {
            return new BrawDiagnosticResult(
                BrawProbeStatus.SdkLoadFailed,
                path,
                dllPath,
                null,
                fileSize,
                BundledFfmpegHasBrawDemuxer,
                IsNativePlaybackImplemented,
                $"Ошибка проверки BlackmagicRawAPI.dll ({dllPath}): {ex.Message}");
        }
        finally
        {
            if (moduleHandle != 0)
            {
                try { NativeLibrary.Free(moduleHandle); }
                catch { }
            }
        }
    }

    /// <summary>
    /// Default user-facing message explaining how to provide <c>BlackmagicRawAPI.dll</c>.
    /// </summary>
    public static string GetSdkMissingMessage() =>
        "Для работы с файлами Blackmagic RAW (.braw) требуется Blackmagic RAW SDK, который не найден в системе. " +
        "Установите бесплатный Blackmagic RAW Player или Blackmagic RAW SDK (blackmagicdesign.com/products/blackmagicraw), " +
        "либо скопируйте 64-разрядную библиотеку BlackmagicRawAPI.dll в папку рядом с ProPlayer.exe.";

    /// <summary>
    /// User-facing status message shown when <c>BlackmagicRawAPI.dll</c> is valid and present,
    /// until native COM frame decoding is wired into the player pipeline.
    /// </summary>
    public static string GetPlaybackUnavailableMessage(string? dllPath) =>
        dllPath is not null
            ? $"Blackmagic RAW SDK обнаружен ({dllPath}), но прямое воспроизведение .braw пока не подключено к декодеру ProPlayer. " +
              "Встроенный FFmpeg не содержит демуксер braw — для просмотра используйте Blackmagic RAW Player или DaVinci Resolve."
            : GetSdkMissingMessage();
}
