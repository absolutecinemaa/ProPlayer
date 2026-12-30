using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ProPlayer.Media;

/// <summary>
/// Decodes still images (JPEG, PNG, BMP, GIF, TIFF, WebP, HEIF/HEIC, AVIF, JXL, ICO,
/// and major camera RAW formats) to tightly packed premultiplied BGRA8 pixels using a
/// 3-tier pipeline (WIC, embedded RAW JPEG preview extraction, FFmpeg fallback), with
/// thread-safe LRU caches for full images and filmstrip thumbnails plus background neighbor prefetch.
/// </summary>
public static class ImageLoader
{
    private const long MaxCacheBytes = 256L * 1024 * 1024;
    private const int MaxCacheEntries = 12;
    private const int MaxThumbCacheEntries = 160;

    private const int RawMinWicDimension = 640;
    private const int ScanChunkBytes = 256 * 1024;
    private const long MaxRawScanBytes = 64L * 1024 * 1024;
    private const long MaxEmbeddedJpegBytes = 32L * 1024 * 1024;
    private const int MinFullEmbeddedJpegBytes = 24 * 1024;
    private const int MinThumbEmbeddedJpegBytes = 4 * 1024;
    private const int MaxJpegSegments = 256;

    private static readonly string[] RawExtensions =
    {
        ".dng", ".cr2", ".cr3", ".nef", ".nrw", ".arw", ".srf", ".sr2",
        ".orf", ".rw2", ".raf", ".pef", ".srw", ".3fr", ".iiq", ".rwl",
        ".erf", ".mrw", ".dcr", ".kdc", ".x3f",
    };

    /// <summary>Cinema / post-production still &amp; vector formats decoded directly via FFmpeg (DaVinci Resolve stills, VFX stills, SVG).</summary>
    private static readonly string[] FfmpegDirectExtensions =
    {
        ".svg", ".dpx", ".exr", ".cin", ".tga", ".jp2", ".j2k", ".hdr", ".sgi",
        ".ppm", ".pgm", ".pbm", ".pnm", ".pam",
    };

    /// <summary>File extensions treated as images by <see cref="IsImage"/> and <see cref="ListSiblingImages"/>.</summary>
    public static readonly string[] ImageExtensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".ico",
        ".avif", ".jxl", ".svg",
        ".dpx", ".exr", ".cin", ".tga", ".jp2", ".j2k", ".hdr", ".sgi",
        ".ppm", ".pgm", ".pbm", ".pnm", ".pam",
        ".dng", ".cr2", ".cr3", ".nef", ".nrw", ".arw", ".srf", ".sr2",
        ".orf", ".rw2", ".raf", ".pef", ".srw", ".3fr", ".iiq", ".rwl",
        ".erf", ".mrw", ".dcr", ".kdc", ".x3f",
    };

    private static readonly HashSet<string> ImageExtensionSet = new(ImageExtensions, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> RawExtensionSet = new(RawExtensions, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> FfmpegDirectExtensionSet = new(FfmpegDirectExtensions, StringComparer.OrdinalIgnoreCase);

    private readonly record struct CacheEntry(string Key, LoadedImage Image, long ByteSize);
    private readonly record struct ThumbCacheEntry(string Key, LoadedImage Image);
    private readonly record struct InFlightEntry(Task<LoadedImage?> Task, long Generation);
    private readonly record struct EmbeddedJpegCandidate(long Offset, int Length, int Width, int Height)
    {
        public long PixelCount => (long)Width * Height;
        public int MaxDimension => Math.Max(Width, Height);
    }

    private sealed class PrefetchBatch
    {
        public readonly CancellationTokenSource Cts = new();
        public int RefCount;

        public PrefetchBatch(int initialRefs) => RefCount = initialRefs;

        public void Release()
        {
            if (Interlocked.Decrement(ref RefCount) == 0)
                Cts.Dispose();
        }
    }

    private static readonly object _cacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<CacheEntry> _lru = new();
    private static readonly Dictionary<string, InFlightEntry> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private static long _totalBytes;
    private static long _cacheGeneration;

    private static readonly object _thumbCacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<ThumbCacheEntry>> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<ThumbCacheEntry> _thumbLru = new();
    private static readonly Dictionary<string, InFlightEntry> _thumbInFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim _thumbGate = new(4, 4);
    private static readonly SemaphoreSlim SlowThumbGate = new(1, 1);
    private static long _thumbCacheGeneration;

    private static readonly object _prefetchLock = new();
    private static readonly SemaphoreSlim _prefetchGate = new(2, 2);
    private static readonly SemaphoreSlim SlowPrefetchGate = new(1, 1);
    private static PrefetchBatch? _prefetchBatch;

    /// <summary>A decoded image as tightly packed, top-down, premultiplied BGRA8 pixels.</summary>
    public sealed class LoadedImage
    {
        public byte[] Bgra { get; init; } = Array.Empty<byte>();
        public int Width { get; init; }
        public int Height { get; init; }
    }

    /// <summary>Returns true when the path has a recognized image file extension.</summary>
    public static bool IsImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string extension = Path.GetExtension(path);
            return extension.Length > 0 && ImageExtensionSet.Contains(extension);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Returns true when the path has a recognized camera RAW file extension.</summary>
    public static bool IsRawImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string extension = Path.GetExtension(path);
            return extension.Length > 0 && RawExtensionSet.Contains(extension);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Instant O(1) lookup in the filmstrip thumbnail LRU cache. Normalizes the path and marks
    /// the entry as most-recently-used when found.
    /// </summary>
    public static LoadedImage? TryGetCachedThumbnail(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string key = NormalizeKey(path);
        lock (_thumbCacheLock)
        {
            if (_thumbCache.TryGetValue(key, out LinkedListNode<ThumbCacheEntry>? node))
            {
                _thumbLru.Remove(node);
                _thumbLru.AddFirst(node);
                return node.Value.Image;
            }
        }
        return null;
    }

    /// <summary>
    /// Returns a cached filmstrip thumbnail immediately if present, otherwise decodes it via
    /// the fast thumbnail path (WIC embedded thumbnail, RAW embedded JPEG preview, downscaled
    /// WIC decode, or FFmpeg fallback) with in-flight deduplication and a 160-entry LRU cache.
    /// When <paramref name="slowSource"/> is true, limits thumbnail decoding to 1 concurrent read.
    /// </summary>
    public static async Task<LoadedImage?> LoadThumbnailAsync(string path, int maxDimension = 128, CancellationToken ct = default, bool slowSource = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        ct.ThrowIfCancellationRequested();
        if (maxDimension <= 0) maxDimension = 128;

        string key = NormalizeKey(path);
        Task<LoadedImage?> loadTask;
        lock (_thumbCacheLock)
        {
            if (_thumbCache.TryGetValue(key, out LinkedListNode<ThumbCacheEntry>? node))
            {
                _thumbLru.Remove(node);
                _thumbLru.AddFirst(node);
                return node.Value.Image;
            }

            if (_thumbInFlight.TryGetValue(key, out InFlightEntry existing))
            {
                loadTask = existing.Task;
            }
            else
            {
                long generation = _thumbCacheGeneration;
                loadTask = LoadThumbnailAndStoreAsync(key, maxDimension, generation, slowSource);
                _thumbInFlight[key] = new InFlightEntry(loadTask, generation);
            }
        }

        return ct.CanBeCanceled
            ? await loadTask.WaitAsync(ct).ConfigureAwait(false)
            : await loadTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Instant O(1) lookup in the LRU memory cache. Normalizes the path and marks the entry
    /// as most-recently-used when found.
    /// </summary>
    public static LoadedImage? TryGetCached(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string key = NormalizeKey(path);
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Image;
            }
        }
        return null;
    }

    /// <summary>
    /// Returns a cached image immediately if present, otherwise decodes it (deduplicating
    /// concurrent in-flight loads for the same path) and stores the result in the LRU cache
    /// (budget: up to 256 MB of pixel data or 12 images, always keeping at least 1).
    /// </summary>
    public static async Task<LoadedImage?> LoadCachedAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        ct.ThrowIfCancellationRequested();

        string key = NormalizeKey(path);
        Task<LoadedImage?> loadTask;
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Image;
            }

            if (_inFlight.TryGetValue(key, out InFlightEntry existing))
            {
                loadTask = existing.Task;
            }
            else
            {
                long generation = _cacheGeneration;
                loadTask = LoadAndStoreAsync(key, generation);
                _inFlight[key] = new InFlightEntry(loadTask, generation);
            }
        }

        return ct.CanBeCanceled
            ? await loadTask.WaitAsync(ct).ConfigureAwait(false)
            : await loadTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Cancels the previous prefetch batch and decodes neighboring images in priority order
    /// (+1, -1, +2, -2, ... wrapping around when <paramref name="list"/> has more than 1 item),
    /// skipping already cached or in-flight paths. Concurrency is capped at 2 background decodes
    /// (or 1 with <paramref name="radius"/> clamped to 1 when <paramref name="slowSource"/> is true).
    /// </summary>
    public static void PrefetchNeighbors(IReadOnlyList<string> list, int currentIndex, int radius = 2, bool slowSource = false)
    {
        if (list is null || list.Count <= 1 || radius <= 0 || currentIndex < 0 || currentIndex >= list.Count)
        {
            CancelPrefetch();
            return;
        }

        if (slowSource)
            radius = Math.Min(radius, 1);

        int count = list.Count;
        int maxTargets = Math.Min(radius * 2, MaxCacheEntries - 1);
        var targets = new List<string>(maxTargets);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            NormalizeKey(list[currentIndex]),
        };

        for (int offset = 1; offset <= radius && targets.Count < maxTargets; offset++)
        {
            int nextIndex = ((currentIndex + offset) % count + count) % count;
            TryAddPrefetchTarget(list[nextIndex], targets, seen);
            if (targets.Count >= maxTargets) break;

            int prevIndex = ((currentIndex - offset) % count + count) % count;
            TryAddPrefetchTarget(list[prevIndex], targets, seen);
        }

        if (targets.Count == 0)
        {
            CancelPrefetch();
            return;
        }

        SemaphoreSlim gate = slowSource ? SlowPrefetchGate : _prefetchGate;
        int workerCount = Math.Min(slowSource ? 1 : 2, targets.Count);
        var batch = new PrefetchBatch(workerCount + 1);
        PrefetchBatch? previous;
        lock (_prefetchLock)
        {
            previous = _prefetchBatch;
            _prefetchBatch = batch;
        }

        if (previous is not null)
        {
            previous.Cts.Cancel();
            previous.Release();
        }

        CancellationToken token = batch.Cts.Token;
        int nextTarget = -1;

        for (int w = 0; w < workerCount; w++)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        int idx = Interlocked.Increment(ref nextTarget);
                        if (idx >= targets.Count) break;

                        string target = targets[idx];
                        if (IsCachedOrInFlight(target)) continue;

                        await gate.WaitAsync(token).ConfigureAwait(false);
                        try
                        {
                            if (token.IsCancellationRequested) break;
                            if (IsCachedOrInFlight(target)) continue;
                            await LoadCachedAsync(target, token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                        catch
                        {
                            // Best-effort background prefetch.
                        }
                        finally
                        {
                            gate.Release();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    batch.Release();
                }
            });
        }
    }

    /// <summary>Cancels pending prefetches and clears both the full-image and thumbnail LRU caches.</summary>
    public static void ClearCache()
    {
        CancelPrefetch();
        lock (_cacheLock)
        {
            _cacheGeneration++;
            _cache.Clear();
            _lru.Clear();
            _inFlight.Clear();
            _totalBytes = 0;
        }
        lock (_thumbCacheLock)
        {
            _thumbCacheGeneration++;
            _thumbCache.Clear();
            _thumbLru.Clear();
            _thumbInFlight.Clear();
        }
    }

    /// <summary>
    /// Decodes an image file to premultiplied BGRA8 using a 3-tier pipeline:
    /// 1) WIC <see cref="BitmapDecoder"/>,
    /// 2) Embedded full-res JPEG extraction for camera RAW files (including when WIC only yields a &lt;640 px preview),
    /// 3) FFmpeg (<see cref="FfShim"/>) fallback.
    /// Images whose largest dimension exceeds <paramref name="maxDimension"/> are scaled down proportionally.
    /// Returns null on failure or cancellation.
    /// </summary>
    public static async Task<LoadedImage?> LoadAsync(string path, int maxDimension = 16384, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path) || ct.IsCancellationRequested) return null;

        try
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath) || ct.IsCancellationRequested) return null;
            if (maxDimension <= 0) maxDimension = 16384;

            if (FfmpegDirectExtensionSet.Contains(Path.GetExtension(fullPath)))
                return TryLoadWithFfmpeg(fullPath, maxDimension, ct);

            bool isRaw = IsRawImage(fullPath);

            // Tier 1: WIC BitmapDecoder (with EXIF orientation + sRGB color management).
            LoadedImage? wicImage = await TryDecodeWithWicAsync(fullPath, maxDimension, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return null;

            if (wicImage is not null &&
                (!isRaw || Math.Max(wicImage.Width, wicImage.Height) >= Math.Min(RawMinWicDimension, maxDimension)))
            {
                return wicImage;
            }

            // Tier 2: Fast embedded full-res JPEG extractor for camera RAW files.
            if (isRaw)
            {
                LoadedImage? embeddedJpeg = await ExtractBestEmbeddedJpegAsync(
                    fullPath,
                    maxDimension,
                    MinFullEmbeddedJpegBytes,
                    preferSmallestAtOrAboveTarget: false,
                    ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return null;

                if (embeddedJpeg is not null)
                {
                    if (wicImage is null ||
                        Math.Max(embeddedJpeg.Width, embeddedJpeg.Height) > Math.Max(wicImage.Width, wicImage.Height))
                    {
                        return embeddedJpeg;
                    }
                    return wicImage;
                }

                if (wicImage is not null)
                    return wicImage;
            }

            // Tier 3: FFmpeg fallback (CinemaDNG/uncompressed stills/exotic codecs).
            return TryLoadWithFfmpeg(fullPath, maxDimension, ct);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Lists image files next to <paramref name="currentPath"/> (same folder, non-recursive),
    /// naturally sorted by file name. The current file is included even when its extension is
    /// not recognized, as long as it exists.
    /// </summary>
    public static List<string> ListSiblingImages(string currentPath)
    {
        var images = new List<string>();
        if (string.IsNullOrWhiteSpace(currentPath)) return images;

        string fullPath;
        try { fullPath = Path.GetFullPath(currentPath); }
        catch { return images; }

        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory)) return images;

        string currentName = Path.GetFileName(fullPath);
        bool currentExists;
        try { currentExists = File.Exists(fullPath); }
        catch { currentExists = false; }

        try
        {
            if (Directory.Exists(directory))
            {
                foreach (string candidate in Directory.EnumerateFiles(directory))
                {
                    if (IsImage(candidate) ||
                        string.Equals(Path.GetFileName(candidate), currentName, StringComparison.OrdinalIgnoreCase))
                    {
                        images.Add(candidate);
                    }
                }
            }
        }
        catch
        {
            // Return whatever was collected; still make sure the current image is present.
        }

        if (currentExists && !images.Any(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase)))
            images.Add(fullPath);

        ExplorerOrderHelper.SortLikeExplorer(directory, images);
        return images;
    }

    private static Task<LoadedImage?> LoadAndStoreAsync(string key, long generation)
    {
        return Task.Run(async () =>
        {
            LoadedImage? image = null;
            try
            {
                image = await LoadAsync(key).ConfigureAwait(false);
            }
            catch
            {
                image = null;
            }
            finally
            {
                lock (_cacheLock)
                {
                    if (_inFlight.TryGetValue(key, out InFlightEntry entry) && entry.Generation == generation)
                        _inFlight.Remove(key);

                    if (image is not null && generation == _cacheGeneration)
                        PutInCacheLocked(key, image);
                }
            }
            return image;
        });
    }

    private static Task<LoadedImage?> LoadThumbnailAndStoreAsync(string key, int maxDimension, long generation, bool slowSource)
    {
        SemaphoreSlim gate = slowSource ? SlowThumbGate : _thumbGate;
        return Task.Run(async () =>
        {
            LoadedImage? image = null;
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                image = await DecodeThumbnailAsync(key, maxDimension, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                image = null;
            }
            finally
            {
                gate.Release();
                lock (_thumbCacheLock)
                {
                    if (_thumbInFlight.TryGetValue(key, out InFlightEntry entry) && entry.Generation == generation)
                        _thumbInFlight.Remove(key);

                    if (image is not null && generation == _thumbCacheGeneration)
                        PutInThumbCacheLocked(key, image);
                }
            }
            return image;
        });
    }

    private static async Task<LoadedImage?> DecodeThumbnailAsync(string path, int maxDimension, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path) || ct.IsCancellationRequested) return null;

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch { return null; }
        if (!File.Exists(fullPath) || ct.IsCancellationRequested) return null;

        if (FfmpegDirectExtensionSet.Contains(Path.GetExtension(fullPath)))
            return TryLoadWithFfmpeg(fullPath, maxDimension, ct);

        bool isRaw = IsRawImage(fullPath);

        // Fast path: WIC embedded thumbnail (sub-millisecond for JPEG/HEIC/RAW) or downscaled WIC decode.
        try
        {
            using var fs = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65536,
                FileOptions.SequentialScan);
            using IRandomAccessStream stream = WindowsRuntimeStreamExtensions.AsRandomAccessStream(fs);
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return null;

            LoadedImage? embeddedThumb = await TryDecodeWicThumbnailAsync(decoder, maxDimension, ct).ConfigureAwait(false);
            if (embeddedThumb is not null)
                return embeddedThumb;

            // Avoid expensive full-sensor RAW WIC decode when an embedded JPEG preview is available.
            if (!isRaw)
            {
                LoadedImage? downscaled = await DecodeFromDecoderAsync(decoder, maxDimension, ct).ConfigureAwait(false);
                if (downscaled is not null)
                    return downscaled;
            }
        }
        catch
        {
            // Fall through to RAW embedded JPEG / WIC / FFmpeg fallbacks.
        }

        if (isRaw)
        {
            LoadedImage? rawJpegThumb = await ExtractBestEmbeddedJpegAsync(
                fullPath,
                maxDimension,
                MinThumbEmbeddedJpegBytes,
                preferSmallestAtOrAboveTarget: true,
                ct).ConfigureAwait(false);
            if (rawJpegThumb is not null)
                return rawJpegThumb;

            LoadedImage? rawWic = await TryDecodeWithWicAsync(fullPath, maxDimension, ct).ConfigureAwait(false);
            if (rawWic is not null)
                return rawWic;
        }

        return TryLoadWithFfmpeg(fullPath, maxDimension, ct);
    }

    private static async Task<LoadedImage?> TryDecodeWicThumbnailAsync(BitmapDecoder decoder, int maxDimension, CancellationToken ct)
    {
        try
        {
            using ImageStream thumbStream = await decoder.GetThumbnailAsync().AsTask(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return null;

            BitmapDecoder thumbDecoder = await BitmapDecoder.CreateAsync(thumbStream).AsTask(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return null;

            LoadedImage? thumb = await DecodeFromDecoderAsync(thumbDecoder, maxDimension, ct).ConfigureAwait(false);
            if (thumb is null) return null;

            // Reject sideways thumbnails whose orientation disagrees with a non-square main image.
            uint mainW = decoder.OrientedPixelWidth;
            uint mainH = decoder.OrientedPixelHeight;
            if (mainW > 0 && mainH > 0)
            {
                uint mainMax = Math.Max(mainW, mainH);
                uint mainMin = Math.Min(mainW, mainH);
                if (mainMax * 100 > mainMin * 108)
                {
                    bool mainLandscape = mainW >= mainH;
                    bool thumbLandscape = thumb.Width >= thumb.Height;
                    if (mainLandscape != thumbLandscape)
                        return null;
                }
            }

            return thumb;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<LoadedImage?> TryDecodeWithWicAsync(string fullPath, int maxDimension, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65536,
                FileOptions.SequentialScan);
            using IRandomAccessStream stream = WindowsRuntimeStreamExtensions.AsRandomAccessStream(fs);
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return null;
            return await DecodeFromDecoderAsync(decoder, maxDimension, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<LoadedImage?> DecodeFromDecoderAsync(BitmapDecoder decoder, int maxDimension, CancellationToken ct)
    {
        SoftwareBitmap? bitmap = null;
        try
        {
            // Scaling is applied before EXIF rotation/flip, so use raw pixel dimensions here.
            uint sourceWidth = decoder.PixelWidth;
            uint sourceHeight = decoder.PixelHeight;
            if (sourceWidth == 0 || sourceHeight == 0) return null;

            var transform = new BitmapTransform();
            long largest = Math.Max(sourceWidth, sourceHeight);
            if (largest > maxDimension)
            {
                double scale = (double)maxDimension / largest;
                uint scaledWidth = (uint)Math.Max(1, Math.Round(sourceWidth * scale));
                uint scaledHeight = (uint)Math.Max(1, Math.Round(sourceHeight * scale));
                if (scaledWidth < sourceWidth || scaledHeight < sourceHeight)
                {
                    transform.ScaledWidth = scaledWidth;
                    transform.ScaledHeight = scaledHeight;
                }
            }

            // Windows 10 WIC ColorManageToSRgb clobbers alpha to opaque (255) on transparent PNG/WebP/TIFF;
            // keep sRGB color management for opaque photos (JPEG/HEIC/RAW) and preserve true alpha when present.
            ColorManagementMode colorMode = decoder.BitmapAlphaMode == BitmapAlphaMode.Ignore
                ? ColorManagementMode.ColorManageToSRgb
                : ColorManagementMode.DoNotColorManage;

            bitmap = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.RespectExifOrientation,
                colorMode).AsTask(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return null;

            int width = bitmap.PixelWidth;
            int height = bitmap.PixelHeight;
            if (width <= 0 || height <= 0) return null;

            long byteCountLong = (long)width * height * 4;
            if (byteCountLong <= 0 || byteCountLong > int.MaxValue) return null;

            // Bgra8 rows are always a multiple of 4 bytes, so the stride equals width * 4
            // and CopyToBuffer produces tightly packed rows.
            byte[] pixels = new byte[(int)byteCountLong];
            IBuffer buffer = pixels.AsBuffer();
            bitmap.CopyToBuffer(buffer);

            return new LoadedImage
            {
                Bgra = pixels,
                Width = width,
                Height = height,
            };
        }
        catch
        {
            return null;
        }
        finally
        {
            bitmap?.Dispose();
        }
    }

    private static async Task<LoadedImage?> ExtractBestEmbeddedJpegAsync(
        string fullPath,
        int maxDimension,
        int minPayloadBytes,
        bool preferSmallestAtOrAboveTarget,
        CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                ScanChunkBytes,
                FileOptions.RandomAccess);

            long fileLength = fs.Length;
            if (fileLength < minPayloadBytes) return null;

            List<EmbeddedJpegCandidate> candidates = FindEmbeddedJpegs(fs, fileLength, minPayloadBytes, ct);
            if (candidates.Count == 0 || ct.IsCancellationRequested) return null;

            if (preferSmallestAtOrAboveTarget)
            {
                candidates.Sort((a, b) =>
                {
                    bool aEnough = a.MaxDimension >= maxDimension;
                    bool bEnough = b.MaxDimension >= maxDimension;
                    if (aEnough != bEnough) return aEnough ? -1 : 1;
                    if (aEnough)
                    {
                        int cmpDim = a.PixelCount.CompareTo(b.PixelCount);
                        return cmpDim != 0 ? cmpDim : a.Length.CompareTo(b.Length);
                    }
                    int cmpLargest = b.PixelCount.CompareTo(a.PixelCount);
                    return cmpLargest != 0 ? cmpLargest : b.Length.CompareTo(a.Length);
                });
            }
            else
            {
                candidates.Sort(static (a, b) =>
                {
                    int cmpPixels = b.PixelCount.CompareTo(a.PixelCount);
                    return cmpPixels != 0 ? cmpPixels : b.Length.CompareTo(a.Length);
                });
            }

            foreach (EmbeddedJpegCandidate candidate in candidates)
            {
                if (ct.IsCancellationRequested) return null;

                byte[] jpegBytes = new byte[candidate.Length];
                fs.Position = candidate.Offset;
                int totalRead = 0;
                while (totalRead < jpegBytes.Length)
                {
                    int read = fs.Read(jpegBytes, totalRead, jpegBytes.Length - totalRead);
                    if (read <= 0) break;
                    totalRead += read;
                }
                if (totalRead != jpegBytes.Length) continue;

                try
                {
                    using var memStream = new MemoryStream(jpegBytes, writable: false);
                    using IRandomAccessStream ras = WindowsRuntimeStreamExtensions.AsRandomAccessStream(memStream);
                    BitmapDecoder decoder = await BitmapDecoder.CreateAsync(ras).AsTask(ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) return null;

                    LoadedImage? image = await DecodeFromDecoderAsync(decoder, maxDimension, ct).ConfigureAwait(false);
                    if (image is not null)
                        return image;
                }
                catch
                {
                    // Try the next candidate if this embedded stream is malformed or unsupported.
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static List<EmbeddedJpegCandidate> FindEmbeddedJpegs(
        FileStream fs,
        long fileLength,
        int minPayloadBytes,
        CancellationToken ct)
    {
        var candidates = new List<EmbeddedJpegCandidate>(4);
        long scanLimit = Math.Min(fileLength, MaxRawScanBytes);
        var scanner = new ChunkedFileReader(fs, fileLength, ScanChunkBytes);

        long pos = 0;
        while (pos + 4 <= scanLimit)
        {
            if (ct.IsCancellationRequested)
                return candidates;

            long ffPos = scanner.FindNextFF(pos, scanLimit);
            if (ffPos < 0 || ffPos + 3 >= scanLimit)
                break;

            int b1 = scanner.ReadByte(ffPos + 1);
            int b2 = scanner.ReadByte(ffPos + 2);
            int b3 = scanner.ReadByte(ffPos + 3);

            if (b1 == 0xD8 && b2 == 0xFF && IsValidJpegStartMarker(b3))
            {
                long maxEnd = Math.Min(fileLength, ffPos + MaxEmbeddedJpegBytes);
                if (TryParseEmbeddedJpeg(ref scanner, ffPos, maxEnd, out long endOffset, out int width, out int height))
                {
                    long length = endOffset - ffPos;
                    if (length >= minPayloadBytes && length <= MaxEmbeddedJpegBytes && length <= int.MaxValue)
                        candidates.Add(new EmbeddedJpegCandidate(ffPos, (int)length, width, height));

                    pos = endOffset;
                    continue;
                }

                pos = ffPos + 2;
                continue;
            }

            pos = ffPos + 1;
        }

        return candidates;
    }

    private static bool TryParseEmbeddedJpeg(
        ref ChunkedFileReader scanner,
        long startOffset,
        long maxEnd,
        out long endOffset,
        out int width,
        out int height)
    {
        endOffset = 0;
        width = 0;
        height = 0;

        long pos = startOffset + 2;
        bool hasSof = false;

        for (int seg = 0; seg < MaxJpegSegments; seg++)
        {
            if (pos + 2 > maxEnd) return false;

            int marker = scanner.ReadByte(pos++);
            if (marker != 0xFF) return false;
            while (marker == 0xFF)
            {
                if (pos >= maxEnd) return false;
                marker = scanner.ReadByte(pos++);
                if (marker < 0) return false;
            }

            if (marker == 0x00 || marker == 0xD8 || marker == 0xD9)
                return false;

            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                continue;

            if (marker == 0xDA)
            {
                if (!hasSof) return false;

                int sosLen = scanner.ReadUInt16BE(pos);
                if (sosLen < 6 || pos + sosLen > maxEnd) return false;
                pos += sosLen;

                while (pos + 1 < maxEnd)
                {
                    long ffPos = scanner.FindNextFF(pos, maxEnd);
                    if (ffPos < 0 || ffPos + 1 >= maxEnd) return false;

                    int next = scanner.ReadByte(ffPos + 1);
                    while (next == 0xFF)
                    {
                        ffPos++;
                        if (ffPos + 1 >= maxEnd) return false;
                        next = scanner.ReadByte(ffPos + 1);
                    }

                    if (next < 0) return false;
                    if (next == 0x00 || (next >= 0xD0 && next <= 0xD7))
                    {
                        pos = ffPos + 2;
                        continue;
                    }

                    if (next == 0xD9)
                    {
                        endOffset = ffPos + 2;
                        return true;
                    }

                    return false;
                }

                return false;
            }

            int segLen = scanner.ReadUInt16BE(pos);
            if (segLen < 2 || pos + segLen > maxEnd) return false;

            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                if (segLen < 8) return false;
                int precision = scanner.ReadByte(pos + 2);
                int sofH = scanner.ReadUInt16BE(pos + 3);
                int sofW = scanner.ReadUInt16BE(pos + 5);
                // Require 8-bit baseline/extended/progressive DCT to reject lossless RAW sensor streams (SOF3/12-14 bit).
                if (precision != 8 || sofW < 16 || sofH < 16 || sofW > 24000 || sofH > 24000)
                    return false;

                width = sofW;
                height = sofH;
                hasSof = true;
            }

            pos += segLen;
        }

        return false;
    }

    private static bool IsValidJpegStartMarker(int marker) =>
        marker is >= 0xE0 and <= 0xEF ||
        marker is 0xDB or 0xC0 or 0xC1 or 0xC2 or 0xC4 or 0xDD or 0xFE;

    private struct ChunkedFileReader
    {
        private readonly FileStream _fs;
        private readonly long _fileLength;
        private readonly byte[] _buffer;
        private long _bufStart;
        private int _bufLength;

        public ChunkedFileReader(FileStream fs, long fileLength, int chunkSize)
        {
            _fs = fs;
            _fileLength = fileLength;
            _buffer = new byte[chunkSize];
            _bufStart = -1;
            _bufLength = 0;
        }

        private bool EnsureOffset(long offset)
        {
            if (offset < 0 || offset >= _fileLength) return false;
            if (_bufStart >= 0 && offset >= _bufStart && offset < _bufStart + _bufLength)
                return true;

            _fs.Position = offset;
            int toRead = (int)Math.Min(_buffer.Length, _fileLength - offset);
            int read = _fs.Read(_buffer, 0, toRead);
            if (read <= 0)
            {
                _bufStart = -1;
                _bufLength = 0;
                return false;
            }

            _bufStart = offset;
            _bufLength = read;
            return true;
        }

        public int ReadByte(long offset)
        {
            if (!EnsureOffset(offset)) return -1;
            return _buffer[(int)(offset - _bufStart)];
        }

        public int ReadUInt16BE(long offset)
        {
            int hi = ReadByte(offset);
            if (hi < 0) return -1;
            int lo = ReadByte(offset + 1);
            if (lo < 0) return -1;
            return (hi << 8) | lo;
        }

        public long FindNextFF(long startOffset, long limitOffset)
        {
            long pos = startOffset;
            long end = Math.Min(_fileLength, limitOffset);

            while (pos < end)
            {
                if (!EnsureOffset(pos)) return -1;
                int localStart = (int)(pos - _bufStart);
                int available = (int)Math.Min(_bufLength - localStart, end - pos);
                int idx = _buffer.AsSpan(localStart, available).IndexOf((byte)0xFF);
                if (idx >= 0)
                    return pos + idx;

                pos += available;
            }

            return -1;
        }
    }

    private static unsafe LoadedImage? TryLoadWithFfmpeg(string fullPath, int maxDimension, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = FfShim.ffp_create();
            if (handle == IntPtr.Zero) return null;

            if (FfShim.ffp_open(handle, fullPath, 0) < 0) return null;
            if (FfShim.ffp_get_info(handle, out var info) < 0) return null;
            if (info.Width <= 0 || info.Height <= 0) return null;
            if (ct.IsCancellationRequested) return null;

            int outW = info.Width;
            int outH = info.Height;
            long largest = Math.Max(outW, outH);
            bool isSvg = string.Equals(Path.GetExtension(fullPath), ".svg", StringComparison.OrdinalIgnoreCase);
            if (isSvg)
            {
                // Vector SVGs can have tiny intrinsic viewBoxes (e.g. 24x24): rasterize razor-sharp up to 2048px.
                int targetLargest = Math.Min(2048, maxDimension);
                if (largest > 0 && largest != targetLargest)
                {
                    double scale = (double)targetLargest / largest;
                    outW = Math.Max(1, (int)Math.Round(outW * scale));
                    outH = Math.Max(1, (int)Math.Round(outH * scale));
                }
            }
            else if (largest > maxDimension)
            {
                double scale = (double)maxDimension / largest;
                outW = Math.Max(1, (int)Math.Round(outW * scale));
                outH = Math.Max(1, (int)Math.Round(outH * scale));
            }

            long byteCountLong = (long)outW * outH * 4;
            if (byteCountLong <= 0 || byteCountLong > int.MaxValue) return null;

            byte[] pixels = new byte[(int)byteCountLong];
            int ok;
            fixed (byte* p = pixels)
                ok = FfShim.ffp_grab_bgra(handle, 0, outW, outH, p);

            if (ok <= 0 || ct.IsCancellationRequested) return null;

            return new LoadedImage
            {
                Bgra = pixels,
                Width = outW,
                Height = outH,
            };
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero)
                FfShim.ffp_destroy(handle);
        }
    }

    private static void PutInThumbCacheLocked(string key, LoadedImage image)
    {
        if (_thumbCache.TryGetValue(key, out LinkedListNode<ThumbCacheEntry>? existing))
        {
            _thumbLru.Remove(existing);
            _thumbCache.Remove(key);
        }

        var node = new LinkedListNode<ThumbCacheEntry>(new ThumbCacheEntry(key, image));
        _thumbLru.AddFirst(node);
        _thumbCache[key] = node;

        while (_thumbCache.Count > MaxThumbCacheEntries)
        {
            LinkedListNode<ThumbCacheEntry>? tail = _thumbLru.Last;
            if (tail is null) break;
            _thumbLru.RemoveLast();
            _thumbCache.Remove(tail.Value.Key);
        }
    }

    private static void PutInCacheLocked(string key, LoadedImage image)
    {
        if (_cache.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
        {
            _totalBytes -= existing.Value.ByteSize;
            _lru.Remove(existing);
            _cache.Remove(key);
        }

        long byteSize = image.Bgra.LongLength;
        var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, image, byteSize));
        _lru.AddFirst(node);
        _cache[key] = node;
        _totalBytes += byteSize;

        while (_cache.Count > 1 && (_cache.Count > MaxCacheEntries || _totalBytes > MaxCacheBytes))
        {
            LinkedListNode<CacheEntry>? tail = _lru.Last;
            if (tail is null) break;
            _lru.RemoveLast();
            _cache.Remove(tail.Value.Key);
            _totalBytes -= tail.Value.ByteSize;
        }
    }

    private static bool IsCachedOrInFlight(string normalizedKey)
    {
        lock (_cacheLock)
            return _cache.ContainsKey(normalizedKey) || _inFlight.ContainsKey(normalizedKey);
    }

    private static void TryAddPrefetchTarget(string? path, List<string> targets, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string key = NormalizeKey(path);
        if (!seen.Add(key) || IsCachedOrInFlight(key)) return;
        targets.Add(key);
    }

    private static void CancelPrefetch()
    {
        PrefetchBatch? previous;
        lock (_prefetchLock)
        {
            previous = _prefetchBatch;
            _prefetchBatch = null;
        }

        if (previous is not null)
        {
            previous.Cts.Cancel();
            previous.Release();
        }
    }

    private static string NormalizeKey(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string x, string y);
}
