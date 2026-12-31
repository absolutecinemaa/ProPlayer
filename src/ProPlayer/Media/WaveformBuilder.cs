using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace ProPlayer.Media;

/// <summary>
/// Extracts 100 Hz waveform peak amplitudes in the background using a dedicated
/// ffshim handle so playback decoding is never disturbed.
/// </summary>
public sealed class WaveformBuilder : IDisposable
{
    public const double PeaksPerSecond = 100.0;

    private const int ChunkFrames = 4096;
    private const int TargetSampleRate = 48000;
    private const int TargetChannels = 2;
    private const int AvErrorEagain = -11;
    private const int MaxConsecutiveEagain = 64;
    private const int ProgressIntervalMs = 120;
    private const float PeakWeight = 0.65f;
    private const float RmsWeight = 0.35f;

    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private int _generation;
    private bool _disposed;

    /// <summary>
    /// Raised periodically (~120 ms) and once on completion on the supplied
    /// <see cref="DispatcherQueue"/> with (peaksArray, validPeakCount, durationSeconds).
    /// Entries in [0..validPeakCount) are immutable once published.
    /// </summary>
    public event Action<float[], int, double>? Updated;

    /// <summary>
    /// Starts background waveform extraction for <paramref name="path"/>.
    /// Any previous in-flight run is cancelled immediately.
    /// </summary>
    public void Start(string path, double durationSeconds, DispatcherQueue dispatcher, bool slowSource = false)
    {
        if (string.IsNullOrEmpty(path) || dispatcher is null) return;

        CancellationTokenSource cts;
        CancellationToken ct;
        int gen;
        lock (_sync)
        {
            if (_disposed) return;
            CancelLocked();
            gen = _generation;
            cts = new CancellationTokenSource();
            ct = cts.Token;
            _cts = cts;
        }

        double initialDuration = SanitizeNonNegative(durationSeconds);
        Task.Run(() => Run(path, initialDuration, dispatcher, gen, cts, ct, slowSource), ct);
    }

    /// <summary>Cancels any in-flight waveform extraction.</summary>
    public void Cancel()
    {
        lock (_sync) CancelLocked();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            CancelLocked();
        }
    }

    private void CancelLocked()
    {
        _generation++;
        var old = _cts;
        _cts = null;
        if (old is not null)
        {
            try { old.Cancel(); } catch { }
            try { old.Dispose(); } catch { }
        }
    }

    private void Run(string path, double initialDuration, DispatcherQueue dispatcher,
                     int gen, CancellationTokenSource cts, CancellationToken ct, bool slowSource)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (ct.IsCancellationRequested) return;

            handle = FfShim.ffp_create();
            if (handle == IntPtr.Zero) return;

            // Audio-only open discards all video/subtitle streams at demuxer level (zero video RAM accumulation).
            if (FfShim.ffp_open_audio_only(handle, path) < 0) return;

            FfShim.ffp_get_info(handle, out var info);
            if (info.NbAudioStreams <= 0) return;

            double knownDuration = initialDuration;
            if (knownDuration <= 0.0 && info.DurationUs > 0)
                knownDuration = info.DurationUs / 1_000_000.0;

            // Request a known stereo f32 layout so our scratch buffer is strictly bounded.
            // On the current shim this matches the default (48 kHz, 2 ch) and is a no-op.
            if (FfShim.ffp_set_audio_output(handle, TargetSampleRate, TargetChannels) < 0)
                return;

            int initialCap = knownDuration > 0.0
                ? Math.Max(128, (int)Math.Min(Math.Ceiling(knownDuration * PeaksPerSecond) + 64.0, 400_000.0))
                : 1024;

            float[] peaks = new float[initialCap];
            float[] scratch = new float[ChunkFrames * TargetChannels];

            int sampleRate = TargetSampleRate;
            double framesPerBucket = sampleRate / PeaksPerSecond;
            long totalFrames = 0;
            int bucketIndex = 0;
            long nextBucketFrame = (long)Math.Round(framesPerBucket);

            float bucketPeak = 0f;
            double bucketSumSq = 0.0;
            int bucketSampleCount = 0;

            int consecutiveEagain = 0;
            int consecutiveErrors = 0;
            int readCount = 0;
            int lastReportedCount = 0;
            bool gotFormat = false;
            var watch = Stopwatch.StartNew();

            while (!ct.IsCancellationRequested)
            {
                int got = FfShim.ffp_read_audio(handle, out var fmt, scratch, ChunkFrames);
                if (got == 0) break; // EOF

                if (slowSource && ++readCount % 6 == 0)
                    Thread.Sleep(5);

                if (got == AvErrorEagain)
                {
                    if (++consecutiveEagain >= MaxConsecutiveEagain) break;
                    continue;
                }

                if (got < 0)
                {
                    if (++consecutiveErrors >= 16) break;
                    continue;
                }

                consecutiveEagain = 0;
                consecutiveErrors = 0;

                int channels = fmt.Channels is > 0 and <= TargetChannels ? fmt.Channels : TargetChannels;
                if (!gotFormat && fmt.SampleRate > 0)
                {
                    gotFormat = true;
                    sampleRate = fmt.SampleRate;
                    framesPerBucket = sampleRate / PeaksPerSecond;
                    nextBucketFrame = (long)Math.Round((bucketIndex + 1) * framesPerBucket);
                }

                int frameOffset = 0;
                while (frameOffset < got)
                {
                    long framesLeftInBucket = nextBucketFrame - totalFrames;
                    if (framesLeftInBucket <= 0)
                    {
                        FinalizeBucket(ref peaks, ref bucketIndex, ref bucketPeak,
                                       ref bucketSumSq, ref bucketSampleCount);
                        nextBucketFrame = (long)Math.Round((bucketIndex + 1) * framesPerBucket);
                        continue;
                    }

                    int take = (int)Math.Min(got - frameOffset, framesLeftInBucket);
                    int sampleStart = frameOffset * channels;
                    int sampleEnd = sampleStart + take * channels;

                    for (int s = sampleStart; s < sampleEnd; s++)
                    {
                        float sample = scratch[s];
                        if (!float.IsFinite(sample)) continue;
                        float abs = sample < 0f ? -sample : sample;
                        if (abs > bucketPeak) bucketPeak = abs;
                        bucketSumSq += (double)sample * sample;
                    }

                    bucketSampleCount += take * channels;
                    totalFrames += take;
                    frameOffset += take;

                    if (totalFrames >= nextBucketFrame)
                    {
                        FinalizeBucket(ref peaks, ref bucketIndex, ref bucketPeak,
                                       ref bucketSumSq, ref bucketSampleCount);
                        nextBucketFrame = (long)Math.Round((bucketIndex + 1) * framesPerBucket);
                    }
                }

                if (watch.ElapsedMilliseconds >= ProgressIntervalMs && bucketIndex > lastReportedCount)
                {
                    lastReportedCount = bucketIndex;
                    watch.Restart();
                    double progressDuration = Math.Max(knownDuration, bucketIndex / PeaksPerSecond);
                    DispatchUpdate(dispatcher, gen, ct, peaks, bucketIndex, progressDuration);
                }
            }

            if (ct.IsCancellationRequested) return;

            if (bucketSampleCount > 0)
            {
                FinalizeBucket(ref peaks, ref bucketIndex, ref bucketPeak,
                               ref bucketSumSq, ref bucketSampleCount);
            }

            if (bucketIndex > 0)
            {
                double decodedDuration = sampleRate > 0
                    ? totalFrames / (double)sampleRate
                    : bucketIndex / PeaksPerSecond;
                double finalDuration = Math.Max(knownDuration, decodedDuration);
                DispatchUpdate(dispatcher, gen, ct, peaks, bucketIndex, finalDuration);
            }
        }
        catch
        {
            // Waveform extraction is best-effort and must never surface background errors.
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                try { FfShim.ffp_destroy(handle); } catch { }
            }

            lock (_sync)
            {
                if (ReferenceEquals(_cts, cts))
                {
                    _cts = null;
                    try { cts.Dispose(); } catch { }
                }
            }
        }
    }

    private void DispatchUpdate(DispatcherQueue dispatcher, int gen, CancellationToken ct,
                                float[] peaks, int count, double durationSeconds)
    {
        dispatcher.TryEnqueue(() =>
        {
            if (gen == Volatile.Read(ref _generation) && !ct.IsCancellationRequested)
                Updated?.Invoke(peaks, count, durationSeconds);
        });
    }

    private static void FinalizeBucket(ref float[] peaks, ref int bucketIndex,
                                       ref float bucketPeak, ref double bucketSumSq,
                                       ref int bucketSampleCount)
    {
        float rms = bucketSampleCount > 0
            ? MathF.Sqrt((float)(bucketSumSq / bucketSampleCount))
            : 0f;
        float value = Math.Clamp(PeakWeight * bucketPeak + RmsWeight * rms, 0f, 1f);

        if (bucketIndex >= peaks.Length)
        {
            // Allocate a fresh array so previously published snapshots remain immutable.
            var grown = new float[Math.Max(peaks.Length * 2, bucketIndex + 64)];
            Array.Copy(peaks, 0, grown, 0, bucketIndex);
            peaks = grown;
        }

        peaks[bucketIndex++] = value;
        bucketPeak = 0f;
        bucketSumSq = 0.0;
        bucketSampleCount = 0;
    }

    private static double SanitizeNonNegative(double value)
    {
        if (!double.IsFinite(value) || value < 0.0) return 0.0;
        return value;
    }
}
