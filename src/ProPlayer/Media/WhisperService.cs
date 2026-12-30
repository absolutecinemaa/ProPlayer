using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Whisper.net;

namespace ProPlayer.Media;

/// <summary>Supported local Whisper GGML model presets.</summary>
public enum WhisperModelKind
{
    Light = 0,   // ggml-base.bin (~148 MB, fast, multilingual)
    Medium = 1,  // ggml-medium-q5_0.bin (~539 MB, balanced)
    Large = 2,   // ggml-large-v3-turbo-q5_0.bin (~574 MB, highest quality & turbo speed)
}

/// <summary>Progress snapshot emitted by <see cref="WhisperService"/>.</summary>
public sealed record WhisperProgress(string Stage, double Percent, string Message);

/// <summary>
/// In-process speech-to-text service backed by <see cref="Whisper.net"/> and <see cref="FfShim"/>
/// audio extraction, with redundant multi-mirror model downloading.
/// </summary>
public static class WhisperService
{
    private const int TargetSampleRate = 16_000;
    private const int TargetChannels = 1;
    private const int AudioChunkFrames = 4096;
    private const int AvErrorEagain = -11; // verified by _Static_assert in ffshim.c
    private const int MaxConsecutiveEagain = 20_000;
    private const int MaxConsecutiveAudioErrors = 32;
    private const int MaxPreallocSamples = 30 * 60 * TargetSampleRate; // 30 min (~110 MB)
    private const long MinValidModelBytes = 10L * 1024 * 1024; // 10 MB
    private const int DownloadBufferBytes = 128 * 1024;
    private static readonly TimeSpan ReadStallTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(150);

    private static readonly string[] MirrorTemplates =
    [
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{0}",
        "https://hf-mirror.com/ggerganov/whisper.cpp/resolve/main/{0}",
        "https://modelscope.cn/models/ggerganov/whisper.cpp/resolve/master/{0}",
    ];

    private static readonly SemaphoreSlim DownloadLock = new(1, 1);

    private static readonly HttpClient Http = CreateHttpClient();

    /// <summary>Directory where downloaded GGML models are cached.</summary>
    public static string ModelsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPlayer", "models");

    /// <summary>Languages shown in the transcription UI.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
    [
        ("auto", "Авто"),
        ("ru", "Русский"),
        ("en", "English"),
        ("de", "Deutsch"),
        ("es", "Español"),
        ("fr", "Français"),
        ("zh", "中文"),
        ("ja", "日本語"),
        ("uk", "Українська"),
        ("it", "Italiano"),
        ("pt", "Português"),
        ("ko", "한국어"),
    ];

    /// <summary>Returns the GGML file name for <paramref name="kind"/>.</summary>
    public static string GetModelFileName(WhisperModelKind kind) => kind switch
    {
        WhisperModelKind.Light => "ggml-base.bin",
        WhisperModelKind.Medium => "ggml-medium-q5_0.bin",
        WhisperModelKind.Large => "ggml-large-v3-turbo-q5_0.bin",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Whisper model kind."),
    };

    /// <summary>Returns the full local path where <paramref name="kind"/> is stored.</summary>
    public static string GetModelPath(WhisperModelKind kind) =>
        Path.Combine(ModelsDirectory, GetModelFileName(kind));

    /// <summary>Returns true if the model file exists locally and is larger than 10 MB.</summary>
    public static bool IsModelDownloaded(WhisperModelKind kind)
    {
        try
        {
            string path = GetModelPath(kind);
            var info = new FileInfo(path);
            return info.Exists && info.Length > MinValidModelBytes;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Ensures <paramref name="kind"/> is present on disk, downloading it from redundant mirrors if missing.
    /// Returns the local path to the model file.
    /// </summary>
    public static async Task<string> EnsureModelDownloadedAsync(
        WhisperModelKind kind,
        IProgress<WhisperProgress>? progress = null,
        CancellationToken ct = default)
    {
        string modelPath = GetModelPath(kind);
        if (IsModelDownloaded(kind)) return modelPath;

        await DownloadLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsModelDownloaded(kind)) return modelPath;

            Directory.CreateDirectory(ModelsDirectory);
            string fileName = GetModelFileName(kind);
            string partPath = modelPath + ".part";
            var errors = new List<string>(MirrorTemplates.Length);

            foreach (string template in MirrorTemplates)
            {
                ct.ThrowIfCancellationRequested();
                string url = string.Format(CultureInfo.InvariantCulture, template, fileName);
                string host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

                try
                {
                    await DownloadFromMirrorAsync(url, host, partPath, progress, ct).ConfigureAwait(false);
                    File.Move(partPath, modelPath, overwrite: true);
                    progress?.Report(new WhisperProgress("downloading", 100, $"Модель загружена ({fileName})"));
                    return modelPath;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    TryDeleteFile(partPath);
                    throw;
                }
                catch (Exception ex)
                {
                    TryDeleteFile(partPath);
                    errors.Add($"{host}: {ex.Message}");
                    progress?.Report(new WhisperProgress("downloading", 0, $"Ошибка {host}, пробую следующее зеркало..."));
                }
            }

            throw new InvalidOperationException(
                "Не удалось загрузить модель Whisper ни с одного зеркала.\n" + string.Join("\n", errors));
        }
        finally
        {
            DownloadLock.Release();
        }
    }

    /// <summary>
    /// Downloads the requested model if missing, extracts 16 kHz mono PCM from <paramref name="mediaPath"/>
    /// via <see cref="FfShim"/>, and transcribes it in-process using <see cref="Whisper.net"/>.
    /// </summary>
    public static async Task<List<SubtitleEvent>> TranscribeAsync(
        string mediaPath,
        WhisperModelKind model,
        string language,
        IProgress<WhisperProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaPath);
        if (!File.Exists(mediaPath))
            throw new FileNotFoundException("Медиафайл не найден.", mediaPath);

        string modelPath = await EnsureModelDownloadedAsync(model, progress, ct).ConfigureAwait(false);

        return await Task.Run(async () =>
        {
            ct.ThrowIfCancellationRequested();

            progress?.Report(new WhisperProgress("extracting", 0, "Извлечение аудиодорожки..."));
            float[] samples = ExtractAudioMono16k(mediaPath, progress, ct);
            if (samples.Length == 0)
            {
                progress?.Report(new WhisperProgress("transcribing", 100, "Аудиодорожка пуста"));
                return new List<SubtitleEvent>();
            }

            double totalDurationSec = samples.Length / (double)TargetSampleRate;
            progress?.Report(new WhisperProgress("transcribing", 0, "Загрузка модели распознавания..."));

            ct.ThrowIfCancellationRequested();
            using var factory = WhisperFactory.FromPath(modelPath);

            double maxPercent = 0;
            var builder = factory.CreateBuilder();
            if (string.IsNullOrWhiteSpace(language) ||
                string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase))
            {
                builder.WithLanguage("auto");
            }
            else
            {
                builder.WithLanguage(language.Trim().ToLowerInvariant());
            }

            builder.WithProgressHandler(p =>
            {
                double clamped = Math.Clamp(p, 0, 99.9);
                double prev = Volatile.Read(ref maxPercent);
                if (clamped > prev)
                {
                    Volatile.Write(ref maxPercent, clamped);
                    progress?.Report(new WhisperProgress(
                        "transcribing",
                        clamped,
                        $"Распознавание речи: {clamped:0}%"));
                }
            });

            await using var processor = builder.Build();

            progress?.Report(new WhisperProgress("transcribing", 0, "Распознавание речи..."));
            var events = new List<SubtitleEvent>();

            await foreach (var seg in processor.ProcessAsync(samples, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();

                string text = (seg.Text ?? "").Trim();
                if (text.Length > 0)
                {
                    long startUs = Math.Max(0, (long)Math.Round(seg.Start.TotalMicroseconds));
                    long endUs = Math.Max(startUs, (long)Math.Round(seg.End.TotalMicroseconds));
                    events.Add(new SubtitleEvent(startUs, endUs, text));
                }

                if (totalDurationSec > 0)
                {
                    double pct = Math.Clamp(seg.End.TotalSeconds / totalDurationSec * 100.0, 0, 99.9);
                    double prev = Volatile.Read(ref maxPercent);
                    if (pct >= prev)
                    {
                        Volatile.Write(ref maxPercent, pct);
                    }
                    else
                    {
                        pct = prev;
                    }

                    progress?.Report(new WhisperProgress(
                        "transcribing",
                        pct,
                        $"Распознавание: {pct:0}% ({events.Count} сегм.)"));
                }
            }

            events.Sort(static (a, b) =>
            {
                int cmp = a.StartUs.CompareTo(b.StartUs);
                return cmp != 0 ? cmp : a.EndUs.CompareTo(b.EndUs);
            });

            progress?.Report(new WhisperProgress("transcribing", 100, $"Готово: {events.Count} сегм."));
            return events;
        }, ct).ConfigureAwait(false);
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AllowAutoRedirect = true,
        };
        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ProPlayer", "1.0"));
        return client;
    }

    private static async Task DownloadFromMirrorAsync(
        string url,
        string host,
        string partPath,
        IProgress<WhisperProgress>? progress,
        CancellationToken ct)
    {
        progress?.Report(new WhisperProgress("downloading", 0, $"Подключение к {host}..."));

        using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        headerCts.CancelAfter(ReadStallTimeout);

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, headerCts.Token)
                                       .ConfigureAwait(false);

        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode} ({response.ReasonPhrase})");

        string? mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null &&
            (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException($"Сервер вернул неожиданный тип контента: {mediaType}");
        }

        long? totalBytes = response.Content.Headers.ContentLength;
        if (totalBytes.HasValue && totalBytes.Value <= MinValidModelBytes)
            throw new InvalidDataException($"Файл слишком мал ({totalBytes.Value} байт)");

        TryDeleteFile(partPath);

        await using var source = await response.Content.ReadAsStreamAsync(headerCts.Token).ConfigureAwait(false);
        await using var dest = new FileStream(
            partPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            DownloadBufferBytes,
            useAsync: true);

        byte[] buffer = new byte[DownloadBufferBytes];
        long downloaded = 0;
        bool checkedHeader = false;
        var reportWatch = Stopwatch.StartNew();

        while (true)
        {
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(ReadStallTimeout);

            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), readCts.Token).ConfigureAwait(false);
            if (read == 0) break;

            if (!checkedHeader)
            {
                checkedHeader = true;
                if (LooksLikeHtml(buffer.AsSpan(0, read)))
                    throw new InvalidDataException("Получена HTML-страница вместо файла модели.");
            }

            await dest.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            downloaded += read;

            if (reportWatch.Elapsed >= ProgressInterval)
            {
                reportWatch.Restart();
                ReportDownloadProgress(progress, host, downloaded, totalBytes);
            }
        }

        await dest.FlushAsync(ct).ConfigureAwait(false);
        ReportDownloadProgress(progress, host, downloaded, totalBytes);

        if (downloaded <= MinValidModelBytes)
            throw new InvalidDataException($"Загруженный файл слишком мал ({downloaded / (1024.0 * 1024.0):0.0} МБ).");

        if (totalBytes.HasValue && downloaded < totalBytes.Value)
            throw new IOException($"Загрузка прервана ({downloaded} / {totalBytes.Value} байт).");
    }

    private static void ReportDownloadProgress(
        IProgress<WhisperProgress>? progress,
        string host,
        long downloaded,
        long? totalBytes)
    {
        if (progress is null) return;
        double dlMb = downloaded / (1024.0 * 1024.0);
        if (totalBytes is > 0)
        {
            double totalMb = totalBytes.Value / (1024.0 * 1024.0);
            double pct = Math.Clamp(downloaded * 100.0 / totalBytes.Value, 0, 100);
            progress.Report(new WhisperProgress(
                "downloading",
                pct,
                string.Create(CultureInfo.InvariantCulture, $"Загрузка ({host}): {dlMb:0.0} / {totalMb:0.0} МБ")));
        }
        else
        {
            progress.Report(new WhisperProgress(
                "downloading",
                0,
                string.Create(CultureInfo.InvariantCulture, $"Загрузка ({host}): {dlMb:0.0} МБ")));
        }
    }

    private static bool LooksLikeHtml(ReadOnlySpan<byte> chunk)
    {
        int i = 0;
        while (i < chunk.Length && (chunk[i] == (byte)' ' || chunk[i] == (byte)'\t' || chunk[i] == (byte)'\r' || chunk[i] == (byte)'\n'))
            i++;
        if (i >= chunk.Length || chunk[i] != (byte)'<') return false;

        int remaining = Math.Min(chunk.Length - i, 16);
        Span<byte> lower = stackalloc byte[remaining];
        for (int j = 0; j < remaining; j++)
        {
            byte b = chunk[i + j];
            lower[j] = b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
        }

        return lower.StartsWith("<!doctype"u8) ||
               lower.StartsWith("<html"u8) ||
               lower.StartsWith("<head"u8) ||
               lower.StartsWith("<body"u8);
    }

    private static float[] ExtractAudioMono16k(
        string mediaPath,
        IProgress<WhisperProgress>? progress,
        CancellationToken ct)
    {
        IntPtr h = FfShim.ffp_create();
        if (h == IntPtr.Zero)
            throw new InvalidOperationException("ffshim: недостаточно памяти.");

        try
        {
            int openRes = FfShim.ffp_open(h, mediaPath, 0);
            if (openRes < 0)
            {
                string err = FfShim.ErrorText(h);
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(err) ? "Не удалось открыть файл для извлечения аудио." : err);
            }

            if (FfShim.ffp_get_info(h, out var info) < 0)
                throw new InvalidOperationException("Не удалось получить информацию о медиафайле.");

            if (info.NbAudioStreams <= 0)
                throw new InvalidOperationException("В файле нет аудиодорожки для распознавания.");

            int outRes = FfShim.ffp_set_audio_output(h, TargetSampleRate, TargetChannels);
            if (outRes < 0)
            {
                string err = FfShim.ErrorText(h);
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(err) ? "Не удалось настроить ресэмплер аудио." : err);
            }

            double durationSec = info.DurationUs > 0 ? info.DurationUs / 1_000_000.0 : 0;
            int initialCap = AudioChunkFrames * 16;
            if (durationSec > 0)
            {
                double est = durationSec * TargetSampleRate + TargetSampleRate;
                if (est > initialCap)
                    initialCap = (int)Math.Min(est, MaxPreallocSamples);
            }

            var samples = new float[initialCap];
            int count = 0;
            var chunk = new float[AudioChunkFrames * TargetChannels];
            int consecutiveEagain = 0;
            int consecutiveErrors = 0;
            var reportWatch = Stopwatch.StartNew();

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                int got = FfShim.ffp_read_audio(h, out var fmt, chunk, AudioChunkFrames);
                if (got > 0)
                {
                    consecutiveEagain = 0;
                    consecutiveErrors = 0;

                    if (count + got > samples.Length)
                    {
                        int newSize = samples.Length;
                        while (newSize < count + got)
                            newSize = newSize < int.MaxValue / 2 ? newSize * 2 : count + got;
                        Array.Resize(ref samples, newSize);
                    }

                    if (fmt.Channels > 1 && got * fmt.Channels <= chunk.Length)
                    {
                        int ch = fmt.Channels;
                        for (int i = 0; i < got; i++)
                        {
                            float sum = 0;
                            int baseIdx = i * ch;
                            for (int c = 0; c < ch; c++) sum += chunk[baseIdx + c];
                            samples[count++] = sum / ch;
                        }
                    }
                    else
                    {
                        Array.Copy(chunk, 0, samples, count, got);
                        count += got;
                    }

                    if (reportWatch.Elapsed >= ProgressInterval)
                    {
                        reportWatch.Restart();
                        double extractedSec = count / (double)TargetSampleRate;
                        double pct = durationSec > 0 ? Math.Clamp(extractedSec / durationSec * 100.0, 0, 100) : 0;
                        progress?.Report(new WhisperProgress(
                            "extracting",
                            pct,
                            $"Извлечение аудио: {extractedSec:0.0} с"));
                    }
                }
                else if (got == 0)
                {
                    break;
                }
                else if (got == AvErrorEagain)
                {
                    if (++consecutiveEagain > MaxConsecutiveEagain)
                        break;
                }
                else
                {
                    if (++consecutiveErrors >= MaxConsecutiveAudioErrors)
                    {
                        string err = FfShim.ErrorText(h);
                        throw new InvalidOperationException(
                            string.IsNullOrWhiteSpace(err) ? "Ошибка декодирования аудио." : $"Ошибка декодирования аудио: {err}");
                    }
                }
            }

            if (count != samples.Length)
                Array.Resize(ref samples, count);

            double totalExtractedSec = count / (double)TargetSampleRate;
            progress?.Report(new WhisperProgress(
                "extracting",
                100,
                $"Аудио извлечено: {totalExtractedSec:0.0} с"));
            return samples;
        }
        finally
        {
            FfShim.ffp_destroy(h);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
