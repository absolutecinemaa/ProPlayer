using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ProPlayer.Media;

/// <summary>Metadata for an active WASAPI audio render endpoint.</summary>
public sealed record AudioOutputDeviceInfo(string Id, string Name, int Channels, int SampleRate, bool IsDefault);

/// <summary>
/// WASAPI shared-mode output. The decoder resamples to the device mix format,
/// so the engine applies K-weighted loudness leveling, software gain (0..300%)
/// with a true-peak soft limiter, converts f32 into the device layout, and owns
/// the silence-drift-free clock.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid KsDataFormatSubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    // 70 ms shared-mode WASAPI buffer prevents dropouts during Win32 window resize/drag
    // while real-time volume/pause/mute in TrackedWaveProvider stay responsive.
    private const int PreferredLatencyMs = 70;
    private const int FallbackLatencyMs = 110;
    private const float LimiterThreshold = 0.88f; // -1.1 dBFS
    private const float LimiterHeadroom = 1.0f - LimiterThreshold;

    private enum SampleEncoding
    {
        Float32,
        Int16,
        Int24,
        Int32,
    }

    private readonly MMDevice _device;
    private readonly WasapiOut _output;
    private readonly BufferedWaveProvider _buffer;
    private readonly TrackedWaveProvider _tracked;
    private readonly WaveFormat _format;
    private readonly SampleEncoding _sampleEncoding;
    private readonly long _latencyBytes;
    private readonly object _sync = new();

    private readonly record struct RateSpan(long EndPlayedBytes, float Rate);

    private byte[] _scratch = new byte[64 * 1024];
    private float[] _dspScratch = Array.Empty<float>();
    private readonly WsolaStretcher _wsola;
    private readonly KWeightedLoudnessLeveler _leveler;
    private readonly List<RateSpan> _rateSpans = new();
    private long _posAtPlay;
    private double _baseUs;
    private double _lastReportedUs;
    private bool _hasPtsAnchor;
    private bool _freshAfterReset = true;
    private float _rate = 1f;
    private float _volume = 1f;
    private float _loudnessStrength;
    private bool _playing;

    public string DeviceId { get; }
    public string DeviceName { get; }

    public static IReadOnlyList<AudioOutputDeviceInfo> ListOutputDevices()
    {
        var result = new List<AudioOutputDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            try
            {
                using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = def.ID;
            }
            catch
            {
            }

            foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (dev)
                {
                    try
                    {
                        var fmt = dev.AudioClient.MixFormat;
                        string id = dev.ID ?? "";
                        string name = dev.FriendlyName ?? id;
                        bool isDefault = defaultId is not null &&
                            string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        result.Add(new AudioOutputDeviceInfo(id, name, fmt.Channels, fmt.SampleRate, isDefault));
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }
        return result;
    }

    /// <summary>
    /// Creates an <see cref="AudioEngine"/> on a clean MTA thread with no UI SynchronizationContext,
    /// isolating WASAPI from UI STA modal resize/drag loops so audio never stutters when resizing windows.
    /// </summary>
    public static AudioEngine CreateOnMta(string? deviceId = null)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA && SynchronizationContext.Current is null)
            return new AudioEngine(deviceId);

        AudioEngine? result = null;
        Exception? error = null;
        var t = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(null);
            try { result = new AudioEngine(deviceId); }
            catch (Exception ex) { error = ex; }
        })
        {
            IsBackground = true,
            Name = "ProPlayer.AudioInit",
        };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        t.Join();

        if (error is not null) throw error;
        return result!;
    }

    public AudioEngine(string? deviceId = null)
    {
        using var enumerator = new MMDeviceEnumerator();
        MMDevice? selected = null;
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            try
            {
                var candidate = enumerator.GetDevice(deviceId);
                if (candidate.State == DeviceState.Active)
                    selected = candidate;
                else
                    candidate.Dispose();
            }
            catch
            {
            }
        }

        _device = selected ?? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        try
        {
            DeviceId = _device.ID ?? "";
            DeviceName = _device.FriendlyName ?? DeviceId;
            _format = _device.AudioClient.MixFormat;
            _sampleEncoding = DetectSampleEncoding(_format);
            _wsola = new WsolaStretcher(_format.SampleRate, _format.Channels);
            _leveler = new KWeightedLoudnessLeveler(_format.SampleRate, _format.Channels);

            _buffer = new BufferedWaveProvider(_format)
            {
                BufferDuration = TimeSpan.FromSeconds(3),
                DiscardOnBufferOverflow = true,
                ReadFully = false,
            };
            _tracked = new TrackedWaveProvider(_buffer, _sampleEncoding, _format.Channels);

            int actualLatencyMs;
            (_output, actualLatencyMs) = CreateAndInitOutput(_device, _tracked);
            // Do not touch _output.Volume (Windows mixer / endpoint volume): gain 0..300% is handled in software.
            _latencyBytes = _format.AverageBytesPerSecond > 0
                ? (long)Math.Round(_format.AverageBytesPerSecond * (actualLatencyMs / 1000.0))
                : 0;
            _buffer.ClearBuffer();
        }
        catch
        {
            _device.Dispose();
            throw;
        }
    }

    private static (WasapiOut Output, int LatencyMs) CreateAndInitOutput(MMDevice device, IWaveProvider provider)
    {
        // Try low-latency event-driven shared mode first, then polling fallbacks.
        var attempts = new (bool EventSync, int LatencyMs)[]
        {
            (true, PreferredLatencyMs),
            (false, PreferredLatencyMs),
            (false, FallbackLatencyMs),
        };

        Exception? lastError = null;
        foreach (var (eventSync, latencyMs) in attempts)
        {
            WasapiOut? candidate = null;
            try
            {
                candidate = new WasapiOut(device, AudioClientShareMode.Shared, eventSync, latencyMs);
                candidate.Init(provider);
                return (candidate, latencyMs);
            }
            catch (Exception ex)
            {
                lastError = ex;
                try { candidate?.Dispose(); } catch { }
            }
        }

        throw lastError ?? new InvalidOperationException("Failed to initialize WASAPI output.");
    }

    public int SampleRate => _format.SampleRate;
    public int Channels => _format.Channels;
    public double BufferedMs => _buffer.BufferedDuration.TotalMilliseconds;
    public bool IsPlaying => _playing;

    public float LoudnessNormalizationStrength
    {
        get
        {
            lock (_sync)
            {
                return _loudnessStrength;
            }
        }
    }

    public float PlaybackRate
    {
        get
        {
            lock (_sync)
            {
                return _rate;
            }
        }
    }

    private static SampleEncoding DetectSampleEncoding(WaveFormat format)
    {
        if (format.Encoding == WaveFormatEncoding.IeeeFloat)
            return SampleEncoding.Float32;

        if (format is WaveFormatExtensible ext)
        {
            if (ext.SubFormat == KsDataFormatSubtypeIeeeFloat && format.BitsPerSample == 32)
                return SampleEncoding.Float32;
            if (ext.SubFormat == KsDataFormatSubtypePcm)
            {
                return format.BitsPerSample switch
                {
                    32 => SampleEncoding.Int32,
                    24 => SampleEncoding.Int24,
                    _ => SampleEncoding.Int16,
                };
            }
        }

        return format.BitsPerSample switch
        {
            32 => SampleEncoding.Int32,
            24 => SampleEncoding.Int24,
            _ => SampleEncoding.Int16,
        };
    }

    public double PositionUs
    {
        get
        {
            lock (_sync)
            {
                return PositionUsLocked();
            }
        }
    }

    public void Play(double fromUs)
    {
        lock (_sync)
        {
            long rawNow = GetPlayedBytesLocked();
            long effNow = Math.Max(0, rawNow - _latencyBytes);

            if (_hasPtsAnchor)
            {
                // Preserve the PTS anchor established by AnchorToPts() after open/seek/switch.
                _lastReportedUs = _baseUs;
            }
            else if (_rateSpans.Count > 0 && Math.Abs(fromUs - _baseUs) <= 50_000.0)
            {
                long shift = effNow - _posAtPlay;
                if (shift != 0)
                {
                    for (int i = 0; i < _rateSpans.Count; i++)
                        _rateSpans[i] = new RateSpan(_rateSpans[i].EndPlayedBytes + shift, _rateSpans[i].Rate);
                }
                _baseUs = fromUs;
                _posAtPlay = effNow;
                _lastReportedUs = fromUs;
            }
            else
            {
                _rateSpans.Clear();
                if (Math.Abs(fromUs - _baseUs) > 50_000.0)
                    _wsola.Clear();
                _baseUs = fromUs;
                _posAtPlay = _freshAfterReset ? rawNow : effNow;
                _lastReportedUs = fromUs;
            }

            _output.Play();
            _playing = true;
        }
    }

    public void Pause(double atUs)
    {
        lock (_sync)
        {
            long rawNow = GetPlayedBytesLocked();
            long effNow = Math.Max(_posAtPlay, rawNow - _latencyBytes);
            AnchorClockLocked(effNow);
            _baseUs = atUs;
            _hasPtsAnchor = false;
            _lastReportedUs = atUs;
            _output.Pause();
            _playing = false;
        }
    }

    /// <summary>
    /// Converts UI volume (0..1 = 0..100%, 1..3 = 100..300% boost) into perceptual linear amplitude.
    /// Uses a 2.5-power curve below 100% (~50 dB drop at 10%, -15 dB at 50%) so low slider positions
    /// are genuinely quiet while 100..300% boosts smoothly up to +9.5 dB through the soft limiter.
    /// </summary>
    public static float ToPerceptualGain(float volume)
    {
        if (!float.IsFinite(volume) || volume <= 0.0001f) return 0f;
        float clamped = Math.Clamp(volume, 0f, 3f);
        return clamped <= 1f ? MathF.Pow(clamped, 2.5f) : clamped;
    }

    public void SetVolume(float volume)
    {
        float clamped = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 3f) : 0f;
        float gain = ToPerceptualGain(clamped);
        lock (_sync)
        {
            _volume = clamped;
        }
        _tracked.SetTargetGain(gain);
    }

    public void SetLoudnessNormalization(float strength)
    {
        float clamped = float.IsFinite(strength) ? Math.Clamp(strength, 0f, 1f) : 0f;
        lock (_sync)
        {
            _loudnessStrength = clamped;
            if (clamped <= 0.0001f)
                _leveler.Reset();
        }
    }

    /// <summary>
    /// Re-anchors the playback clock to the presentation timestamp of the next
    /// audio chunk about to be appended (empty buffer after open/seek/switch, or
    /// mid-stream container discontinuity).
    /// </summary>
    public void AnchorToPts(double ptsUs)
    {
        lock (_sync)
        {
            long rawNow = GetPlayedBytesLocked();
            int bufferedBytes = _buffer.BufferedBytes;
            if (bufferedBytes <= 0)
            {
                _rateSpans.Clear();
                _baseUs = ptsUs;
                _posAtPlay = rawNow;
                _freshAfterReset = true;
            }
            else
            {
                long effNow = Math.Max(_posAtPlay, rawNow - _latencyBytes);
                long endBytes = rawNow + bufferedBytes;
                double mediaToEndUs = ComputeSpanMediaUsLocked(effNow, endBytes);
                _baseUs = ptsUs - mediaToEndUs;
                _posAtPlay = effNow;
                _freshAfterReset = false;
            }

            _hasPtsAnchor = true;
            _lastReportedUs = _baseUs;
        }
    }

    public void SetPlaybackRate(float rate)
    {
        if (!float.IsFinite(rate)) rate = 1f;
        float clamped = Math.Clamp(rate, 0.25f, 4.0f);

        lock (_sync)
        {
            if (MathF.Abs(clamped - _rate) < 0.002f) return;

            long rawNow = GetPlayedBytesLocked();
            long effNow = Math.Max(_posAtPlay, rawNow - _latencyBytes);
            AnchorClockLocked(effNow);

            // Preserve the rate of audio already queued in BufferedWaveProvider so
            // speed switches (playing or paused) stay glitch-free and lip-synced.
            long queuedBytes = _buffer.BufferedBytes;
            if (queuedBytes > 0)
            {
                long endPos = rawNow + queuedBytes;
                long prevEnd = _rateSpans.Count > 0 ? _rateSpans[^1].EndPlayedBytes : effNow;
                if (endPos > prevEnd)
                    _rateSpans.Add(new RateSpan(endPos, _rate));
            }
            else
            {
                _rateSpans.Clear();
            }

            _rate = clamped;
            if (MathF.Abs(_rate - 1.0f) < 0.005f)
                _wsola.Clear();
        }
    }

    public void Seek(double us)
    {
        lock (_sync)
        {
            _buffer.ClearBuffer();
            _wsola.Clear();
            _leveler.Reset();
            _rateSpans.Clear();
            _baseUs = us;
            _posAtPlay = GetPlayedBytesLocked();
            _lastReportedUs = us;
            _hasPtsAnchor = false;
            _freshAfterReset = true;
        }
    }

    /// <summary>
    /// Drops queued samples without moving the playback clock. Used when the
    /// decoder switches stream: the output format is still the device mix format.
    /// </summary>
    public void Reconfigure()
    {
        lock (_sync)
        {
            long rawNow = GetPlayedBytesLocked();
            long effNow = Math.Max(_posAtPlay, rawNow - _latencyBytes);
            AnchorClockLocked(effNow);
            _buffer.ClearBuffer();
            _wsola.Clear();
            _leveler.Reset();
            _rateSpans.Clear();
            _posAtPlay = rawNow;
            _hasPtsAnchor = false;
            _freshAfterReset = true;
        }
    }

    /// <summary>
    /// Drops queued samples and re-anchors the clock at the current position,
    /// so playback time stays continuous across an audio stream switch.
    /// </summary>
    public void Reset()
    {
        lock (_sync)
        {
            long rawNow = GetPlayedBytesLocked();
            long effNow = Math.Max(_posAtPlay, rawNow - _latencyBytes);
            AnchorClockLocked(effNow);
            _buffer.ClearBuffer();
            _wsola.Clear();
            _leveler.Reset();
            _rateSpans.Clear();
            _posAtPlay = rawNow;
            _hasPtsAnchor = false;
            _freshAfterReset = true;
        }
    }

    private long GetPlayedBytesLocked() => _tracked.RealBytesRead;

    private double ComputeSpanMediaUsLocked(long startBytes, long endBytes)
    {
        if (endBytes <= startBytes || _format.AverageBytesPerSecond <= 0) return 0.0;

        double usPerByte = 1_000_000.0 / _format.AverageBytesPerSecond;
        double total = 0.0;
        long cursor = startBytes;

        for (int i = 0; i < _rateSpans.Count; i++)
        {
            var span = _rateSpans[i];
            if (span.EndPlayedBytes <= cursor) continue;
            long segEnd = Math.Min(endBytes, span.EndPlayedBytes);
            total += (segEnd - cursor) * usPerByte * span.Rate;
            cursor = segEnd;
            if (cursor >= endBytes) return total;
        }

        return total + (endBytes - cursor) * usPerByte * _rate;
    }

    private void AnchorClockLocked(long now)
    {
        if (!_playing || _format.AverageBytesPerSecond <= 0)
        {
            if (now > _posAtPlay) _posAtPlay = now;
            return;
        }

        if (now <= _posAtPlay) return;

        double usPerByte = 1_000_000.0 / _format.AverageBytesPerSecond;
        long cursor = _posAtPlay;
        int removeCount = 0;

        for (int i = 0; i < _rateSpans.Count && cursor < now; i++)
        {
            var span = _rateSpans[i];
            if (span.EndPlayedBytes <= cursor)
            {
                removeCount = i + 1;
                continue;
            }

            long segEnd = Math.Min(now, span.EndPlayedBytes);
            _baseUs += (segEnd - cursor) * usPerByte * span.Rate;
            cursor = segEnd;

            if (span.EndPlayedBytes <= now)
                removeCount = i + 1;
        }

        if (removeCount > 0)
            _rateSpans.RemoveRange(0, removeCount);

        if (cursor < now)
            _baseUs += (now - cursor) * usPerByte * _rate;

        _posAtPlay = now;
        _freshAfterReset = false;
    }

    private double PositionUsLocked()
    {
        double pos = _baseUs;
        if (_playing && _format.AverageBytesPerSecond > 0)
        {
            long rawNow = GetPlayedBytesLocked();
            long effNow = rawNow - _latencyBytes;
            if (effNow > _posAtPlay)
            {
                _freshAfterReset = false;
                pos = _baseUs + ComputeSpanMediaUsLocked(_posAtPlay, effNow);
            }
        }

        if (pos < _baseUs) pos = _baseUs;
        if (pos < _lastReportedUs) pos = _lastReportedUs;
        else _lastReportedUs = pos;
        return pos;
    }

    public void Add(float[] interleaved, int frames)
    {
        if (frames <= 0 || Channels <= 0) return;

        int maxFrames = interleaved.Length / Channels;
        if (frames > maxFrames) frames = maxFrames;
        if (frames <= 0) return;

        lock (_sync)
        {
            if (MathF.Abs(_rate - 1.0f) < 0.005f)
            {
                WriteFloatConvertedLocked(interleaved, frames);
                return;
            }

            int outFrames = _wsola.Process(interleaved, frames, _rate, out float[] stretched);
            if (outFrames > 0)
                WriteFloatConvertedLocked(stretched, outFrames);
        }
    }

    private void WriteFloatConvertedLocked(float[] interleaved, int frames)
    {
        int ch = Channels;
        int samples = frames * ch;
        if (_dspScratch.Length < samples) _dspScratch = new float[samples * 2];

        Array.Copy(interleaved, 0, _dspScratch, 0, samples);

        // 1. Real-time K-weighted broadcast loudness leveler (before user volume).
        if (_loudnessStrength > 0.0001f)
            _leveler.Process(_dspScratch, frames, _loudnessStrength);

        // User volume (perceptual curve + soft limiter) is applied at WASAPI Read() time inside
        // TrackedWaveProvider so volume/mute changes take effect within 30ms with zero buffer lag.
        int bytesPerSample = _sampleEncoding switch
        {
            SampleEncoding.Float32 => 4,
            SampleEncoding.Int32 => 4,
            SampleEncoding.Int24 => 3,
            _ => 2,
        };
        int need = samples * bytesPerSample;
        if (_scratch.Length < need) _scratch = new byte[need * 2];

        switch (_sampleEncoding)
        {
            case SampleEncoding.Float32:
                MemoryMarshal.AsBytes(_dspScratch.AsSpan(0, samples)).CopyTo(_scratch);
                break;

            case SampleEncoding.Int32:
            {
                var ints = MemoryMarshal.Cast<byte, int>(_scratch.AsSpan(0, need));
                for (int i = 0; i < samples; i++)
                {
                    float v = Math.Clamp(_dspScratch[i], -1f, 1f);
                    ints[i] = (int)Math.Clamp(v * 2147483648.0, int.MinValue, int.MaxValue);
                }
                break;
            }

            case SampleEncoding.Int24:
            {
                int o = 0;
                for (int i = 0; i < samples; i++)
                {
                    float v = Math.Clamp(_dspScratch[i], -1f, 1f);
                    int s = (int)Math.Clamp(v * 8388607.0, -8388608.0, 8388607.0);
                    _scratch[o++] = (byte)(s & 0xFF);
                    _scratch[o++] = (byte)((s >> 8) & 0xFF);
                    _scratch[o++] = (byte)((s >> 16) & 0xFF);
                }
                break;
            }

            default:
            {
                var shorts = MemoryMarshal.Cast<byte, short>(_scratch.AsSpan(0, need));
                for (int i = 0; i < samples; i++)
                {
                    float v = Math.Clamp(_dspScratch[i], -1f, 1f);
                    shorts[i] = (short)(v * 32767f);
                }
                break;
            }
        }

        _buffer.AddSamples(_scratch, 0, need);
    }

    private static float SoftLimit(float sample)
    {
        if (!float.IsFinite(sample)) return 0f;
        float abs = MathF.Abs(sample);
        if (abs <= LimiterThreshold) return sample;
        float limited = LimiterThreshold + LimiterHeadroom * MathF.Tanh((abs - LimiterThreshold) / LimiterHeadroom);
        return sample < 0f ? -limited : limited;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _playing = false;
            _wsola.Clear();
            _leveler.Reset();
            _rateSpans.Clear();
        }
        try { _output.Stop(); } catch { }
        _output.Dispose();
        _device.Dispose();
    }

    /// <summary>
    /// Wraps a BufferedWaveProvider (with ReadFully = false), counts ONLY real
    /// decoded bytes read by WASAPI, zero-fills underrun tails without advancing
    /// the playback clock, and applies perceptual software gain + soft limiter
    /// directly in the low-latency WASAPI render callback (no 0.5s buffer lag).
    /// </summary>
    private sealed class TrackedWaveProvider : IWaveProvider
    {
        private readonly BufferedWaveProvider _inner;
        private readonly SampleEncoding _encoding;
        private readonly int _channels;
        private readonly int _bytesPerFrame;
        private long _realBytesRead;
        private float _targetGain = 1f;
        private float _appliedGain = 1f;
        private bool _gainInitialized;

        public TrackedWaveProvider(BufferedWaveProvider inner, SampleEncoding encoding, int channels)
        {
            _inner = inner;
            _encoding = encoding;
            _channels = Math.Max(1, channels);
            int bps = encoding switch
            {
                SampleEncoding.Float32 => 4,
                SampleEncoding.Int32 => 4,
                SampleEncoding.Int24 => 3,
                _ => 2,
            };
            _bytesPerFrame = _channels * bps;
        }

        public WaveFormat WaveFormat => _inner.WaveFormat;
        public long RealBytesRead => Volatile.Read(ref _realBytesRead);

        public void SetTargetGain(float gain)
        {
            Volatile.Write(ref _targetGain, gain);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                Interlocked.Add(ref _realBytesRead, read);
                ApplyGainInPlace(buffer.AsSpan(offset, read));
            }
            if (read < count)
                Array.Clear(buffer, offset + read, count - read);
            return count;
        }

        private void ApplyGainInPlace(Span<byte> data)
        {
            float target = Volatile.Read(ref _targetGain);
            if (!_gainInitialized)
            {
                _appliedGain = target;
                _gainInitialized = true;
            }

            int frames = _bytesPerFrame > 0 ? data.Length / _bytesPerFrame : 0;
            if (frames <= 0) return;

            float start = _appliedGain;
            bool ramping = MathF.Abs(target - start) > 1e-4f;
            if (!ramping && target <= 0.00001f)
            {
                data.Clear();
                _appliedGain = 0f;
                return;
            }
            if (!ramping && MathF.Abs(target - 1f) < 1e-4f)
            {
                _appliedGain = 1f;
                return;
            }

            int rampFrames = ramping ? Math.Min(frames, 128) : 0;
            float step = rampFrames > 0 ? (target - start) / rampFrames : 0f;
            int ch = _channels;

            switch (_encoding)
            {
                case SampleEncoding.Float32:
                {
                    var samples = MemoryMarshal.Cast<byte, float>(data);
                    for (int f = 0; f < frames; f++)
                    {
                        float g = f < rampFrames ? start + step * (f + 1) : target;
                        int baseIdx = f * ch;
                        for (int c = 0; c < ch; c++)
                            samples[baseIdx + c] = SoftLimit(samples[baseIdx + c] * g);
                    }
                    break;
                }
                case SampleEncoding.Int16:
                {
                    var samples = MemoryMarshal.Cast<byte, short>(data);
                    for (int f = 0; f < frames; f++)
                    {
                        float g = f < rampFrames ? start + step * (f + 1) : target;
                        int baseIdx = f * ch;
                        for (int c = 0; c < ch; c++)
                        {
                            float s = SoftLimit((samples[baseIdx + c] / 32768f) * g);
                            samples[baseIdx + c] = (short)Math.Clamp(s * 32767f, short.MinValue, short.MaxValue);
                        }
                    }
                    break;
                }
                case SampleEncoding.Int32:
                {
                    var samples = MemoryMarshal.Cast<byte, int>(data);
                    for (int f = 0; f < frames; f++)
                    {
                        float g = f < rampFrames ? start + step * (f + 1) : target;
                        int baseIdx = f * ch;
                        for (int c = 0; c < ch; c++)
                        {
                            float s = SoftLimit((float)(samples[baseIdx + c] / 2147483648.0) * g);
                            samples[baseIdx + c] = (int)Math.Clamp(s * 2147483648.0, int.MinValue, int.MaxValue);
                        }
                    }
                    break;
                }
                case SampleEncoding.Int24:
                {
                    int o = 0;
                    for (int f = 0; f < frames; f++)
                    {
                        float g = f < rampFrames ? start + step * (f + 1) : target;
                        for (int c = 0; c < ch; c++)
                        {
                            int raw = data[o] | (data[o + 1] << 8) | ((sbyte)data[o + 2] << 16);
                            float s = SoftLimit((raw / 8388608f) * g);
                            int outVal = (int)Math.Clamp(s * 8388607.0, -8388608.0, 8388607.0);
                            data[o++] = (byte)(outVal & 0xFF);
                            data[o++] = (byte)((outVal >> 8) & 0xFF);
                            data[o++] = (byte)((outVal >> 16) & 0xFF);
                        }
                    }
                    break;
                }
            }

            _appliedGain = target;
        }
    }

    /// <summary>
    /// Real-time ITU-R BS.1770 / EBU R128 style K-weighted perceptual loudness
    /// leveler with silence gate and asymmetric dialogue-friendly ballistics.
    /// </summary>
    private sealed class KWeightedLoudnessLeveler
    {
        private const double TargetLufs = -16.0;
        private const double SilenceGateLufs = -52.0;
        private const double MinGainDb = -12.0;
        private const double MaxGainDb = 18.0;
        private const double EnergyFloor = 1e-12;
        private const double SilenceGateEnergy = 6.3095734448e-6; // 10^(-52/10)
        private const double DbToLn = 0.11512925464970229; // ln(10) / 20
        private const int ControlBlock = 32;

        private readonly int _channels;
        private readonly double[] _weights;
        private readonly double _shortAlpha;
        private readonly double _momAlpha;
        private readonly double _attackAlpha;
        private readonly double _releaseAlpha;
        private readonly double _relaxAlpha;

        // Stage 1: +4 dB high-shelf @ ~1.6 kHz
        private readonly double _hsB0, _hsB1, _hsB2, _hsA1, _hsA2;
        // Stage 2: high-pass @ ~60 Hz
        private readonly double _hpB0, _hpB1, _hpB2, _hpA1, _hpA2;

        private readonly double[] _hsZ1;
        private readonly double[] _hsZ2;
        private readonly double[] _hpZ1;
        private readonly double[] _hpZ2;

        private double _shortEnergy;
        private double _momEnergy;
        private double _smoothedGainDb;
        private float _lastLinearGain = 1f;
        private bool _primed;

        public KWeightedLoudnessLeveler(int sampleRate, int channels)
        {
            _channels = Math.Max(1, channels);
            double sr = Math.Max(8000, sampleRate);

            _weights = BuildChannelWeights(_channels);
            _hsZ1 = new double[_channels];
            _hsZ2 = new double[_channels];
            _hpZ1 = new double[_channels];
            _hpZ2 = new double[_channels];

            // RBJ high-shelf: +4 dB @ 1600 Hz, Q = 0.7071
            double fShelf = Math.Min(1600.0, sr * 0.45);
            double gainA = Math.Pow(10.0, 4.0 / 40.0);
            double wShelf = 2.0 * Math.PI * fShelf / sr;
            double cosS = Math.Cos(wShelf);
            double sinS = Math.Sin(wShelf);
            double alphaS = sinS / (2.0 * 0.7071067811865476);
            double betaS = 2.0 * Math.Sqrt(gainA) * alphaS;
            double hsA0 = (gainA + 1.0) - (gainA - 1.0) * cosS + betaS;
            _hsB0 = (gainA * ((gainA + 1.0) + (gainA - 1.0) * cosS + betaS)) / hsA0;
            _hsB1 = (-2.0 * gainA * ((gainA - 1.0) + (gainA + 1.0) * cosS)) / hsA0;
            _hsB2 = (gainA * ((gainA + 1.0) + (gainA - 1.0) * cosS - betaS)) / hsA0;
            _hsA1 = (2.0 * ((gainA - 1.0) - (gainA + 1.0) * cosS)) / hsA0;
            _hsA2 = ((gainA + 1.0) - (gainA - 1.0) * cosS - betaS) / hsA0;

            // RBJ high-pass: 60 Hz, Q = 0.7071
            double fHp = Math.Min(60.0, sr * 0.45);
            double wHp = 2.0 * Math.PI * fHp / sr;
            double cosH = Math.Cos(wHp);
            double sinH = Math.Sin(wHp);
            double alphaH = sinH / (2.0 * 0.7071067811865476);
            double hpA0 = 1.0 + alphaH;
            _hpB0 = ((1.0 + cosH) * 0.5) / hpA0;
            _hpB1 = (-(1.0 + cosH)) / hpA0;
            _hpB2 = ((1.0 + cosH) * 0.5) / hpA0;
            _hpA1 = (-2.0 * cosH) / hpA0;
            _hpA2 = (1.0 - alphaH) / hpA0;

            // Per-sample exponential envelope & asymmetric ballistic coefficients.
            _shortAlpha = 1.0 - Math.Exp(-1.0 / (sr * 0.400));
            _momAlpha = 1.0 - Math.Exp(-1.0 / (sr * 0.100));
            _attackAlpha = 1.0 - Math.Exp(-ControlBlock / (sr * 0.160));
            _releaseAlpha = 1.0 - Math.Exp(-ControlBlock / (sr * 1.200));
            _relaxAlpha = 1.0 - Math.Exp(-ControlBlock / (sr * 8.000));
        }

        private static double[] BuildChannelWeights(int channels)
        {
            var w = new double[channels];
            Array.Fill(w, 1.0);
            if (channels == 6)
            {
                // 5.1: FL, FR, FC, LFE (excluded), surround L/R (+1.5 dB => ~1.41 energy weight)
                w[3] = 0.0;
                w[4] = 1.41;
                w[5] = 1.41;
            }
            else if (channels == 8)
            {
                // 7.1: FL, FR, FC, LFE (excluded), BL, BR, SL, SR
                w[3] = 0.0;
                w[4] = 1.41;
                w[5] = 1.41;
                w[6] = 1.41;
                w[7] = 1.41;
            }
            return w;
        }

        public void Reset()
        {
            Array.Clear(_hsZ1);
            Array.Clear(_hsZ2);
            Array.Clear(_hpZ1);
            Array.Clear(_hpZ2);
            _shortEnergy = 0.0;
            _momEnergy = 0.0;
            _smoothedGainDb = 0.0;
            _lastLinearGain = 1f;
            _primed = false;
        }

        public void Process(float[] interleaved, int frames, float strength)
        {
            int ch = _channels;
            float s = Math.Clamp(strength, 0f, 1f);
            if (frames <= 0 || s <= 0.0001f) return;

            int frame = 0;
            while (frame < frames)
            {
                int blockEnd = Math.Min(frames, frame + ControlBlock);
                int blockFrames = blockEnd - frame;

                for (int i = frame; i < blockEnd; i++)
                {
                    int baseIdx = i * ch;
                    double weightedEnergy = 0.0;
                    for (int c = 0; c < ch; c++)
                    {
                        double wc = _weights[c];
                        if (wc == 0.0) continue;

                        float raw = interleaved[baseIdx + c];
                        double x = float.IsFinite(raw) ? raw : 0.0;

                        // Stage 1: high-shelf (Direct Form II Transposed)
                        double y1 = _hsB0 * x + _hsZ1[c];
                        _hsZ1[c] = _hsB1 * x - _hsA1 * y1 + _hsZ2[c];
                        _hsZ2[c] = _hsB2 * x - _hsA2 * y1;

                        // Stage 2: high-pass (Direct Form II Transposed)
                        double y2 = _hpB0 * y1 + _hpZ1[c];
                        _hpZ1[c] = _hpB1 * y1 - _hpA1 * y2 + _hpZ2[c];
                        _hpZ2[c] = _hpB2 * y1 - _hpA2 * y2;

                        weightedEnergy += wc * y2 * y2;
                    }

                    if (!_primed)
                    {
                        if (weightedEnergy >= SilenceGateEnergy)
                        {
                            _shortEnergy = weightedEnergy;
                            _momEnergy = weightedEnergy;
                            _primed = true;
                        }
                    }
                    else
                    {
                        _shortEnergy += _shortAlpha * (weightedEnergy - _shortEnergy);
                        _momEnergy += _momAlpha * (weightedEnergy - _momEnergy);
                    }
                }

                float nextGain = _lastLinearGain;
                if (_primed)
                {
                    double momLufs = -0.691 + 10.0 * Math.Log10(Math.Max(_momEnergy, EnergyFloor));
                    double shortLufs = -0.691 + 10.0 * Math.Log10(Math.Max(_shortEnergy, EnergyFloor));

                    if (momLufs < SilenceGateLufs)
                    {
                        // Silence gate: hold gain steady and gently relax toward 0 dB so pauses never pump.
                        double k = blockFrames == ControlBlock
                            ? _relaxAlpha
                            : 1.0 - Math.Pow(1.0 - _relaxAlpha, (double)blockFrames / ControlBlock);
                        _smoothedGainDb += k * (0.0 - _smoothedGainDb);
                    }
                    else
                    {
                        double measuredLufs = Math.Max(shortLufs, momLufs - 3.0);
                        double desiredDb = Math.Clamp(TargetLufs - measuredLufs, MinGainDb, MaxGainDb) * s;
                        double baseAlpha = desiredDb < _smoothedGainDb ? _attackAlpha : _releaseAlpha;
                        double k = blockFrames == ControlBlock
                            ? baseAlpha
                            : 1.0 - Math.Pow(1.0 - baseAlpha, (double)blockFrames / ControlBlock);
                        _smoothedGainDb += k * (desiredDb - _smoothedGainDb);
                    }

                    nextGain = (float)Math.Exp(_smoothedGainDb * DbToLn);
                }

                float prevGain = _lastLinearGain;
                float step = (nextGain - prevGain) / blockFrames;
                for (int i = 0; i < blockFrames; i++)
                {
                    float g = prevGain + step * (i + 1);
                    int baseIdx = (frame + i) * ch;
                    for (int c = 0; c < ch; c++)
                        interleaved[baseIdx + c] *= g;
                }
                _lastLinearGain = nextGain;
                frame = blockEnd;
            }
        }
    }

    /// <summary>
    /// Real-time pitch-preserving WSOLA (Waveform Similarity Overlap-Add)
    /// time-stretcher for interleaved float32 PCM.
    /// </summary>
    private sealed class WsolaStretcher
    {
        private readonly int _channels;
        private readonly int _n;
        private readonly int _ov;
        private readonly int _hs;
        private readonly int _seek;
        private readonly float[] _fadeIn;
        private readonly float[] _fadeOut;
        private readonly float[] _prevTail;
        private readonly float[] _refMono;

        private float[] _inBuf = Array.Empty<float>();
        private float[] _outBuf = Array.Empty<float>();
        private float[] _monoBuf = Array.Empty<float>();
        private int _inCount;
        private int _nomPos;
        private double _haAccum;
        private float _refEnergy;
        private bool _primed;

        public WsolaStretcher(int sampleRate, int channels)
        {
            _channels = Math.Max(1, channels);
            int n = Math.Max(4, ((int)(sampleRate * 0.028)) & ~1);
            _n = n;
            _ov = n / 2;
            _hs = n - _ov; // equals _ov for exact 50% COLA overlap
            _seek = Math.Max(1, (int)(sampleRate * 0.006));

            _fadeIn = new float[_ov];
            _fadeOut = new float[_ov];
            for (int i = 0; i < _ov; i++)
            {
                float w = 0.5f * (1f - MathF.Cos(MathF.PI * (i + 0.5f) / _ov));
                _fadeIn[i] = w;
                _fadeOut[i] = 1f - w;
            }

            _prevTail = new float[_ov * _channels];
            _refMono = new float[_ov];
        }

        public void Clear()
        {
            _inCount = 0;
            _nomPos = 0;
            _haAccum = 0;
            _refEnergy = 0;
            _primed = false;
            Array.Clear(_prevTail);
            Array.Clear(_refMono);
        }

        public int Process(float[] input, int frames, float rate, out float[] output)
        {
            if (frames <= 0)
            {
                output = _outBuf;
                return 0;
            }

            EnsureInputCapacity(_inCount + frames);
            Array.Copy(input, 0, _inBuf, _inCount * _channels, frames * _channels);
            _inCount += frames;

            int outFrames = 0;

            if (!_primed)
            {
                if (_inCount < _n)
                {
                    output = _outBuf;
                    return 0;
                }

                EnsureOutputCapacity(_hs);
                Array.Copy(_inBuf, 0, _outBuf, 0, _hs * _channels);
                outFrames = _hs;
                UpdatePrevTail(_hs);
                _primed = true;
                AdvanceNominal(rate);
            }

            while (_inCount >= _nomPos + _seek + _n)
            {
                int searchStart = Math.Max(0, _nomPos - _seek);
                int searchEnd = _nomPos + _seek;
                int bestPos = FindBestOffset(searchStart, searchEnd);

                EnsureOutputCapacity(outFrames + _hs);
                int outBase = outFrames * _channels;
                int inBase = bestPos * _channels;

                for (int i = 0; i < _ov; i++)
                {
                    float wIn = _fadeIn[i];
                    float wOut = _fadeOut[i];
                    int tOff = i * _channels;
                    int sOff = inBase + tOff;
                    int dOff = outBase + tOff;
                    for (int c = 0; c < _channels; c++)
                        _outBuf[dOff + c] = _prevTail[tOff + c] * wOut + _inBuf[sOff + c] * wIn;
                }

                outFrames += _hs;
                UpdatePrevTail(bestPos + _hs);
                AdvanceNominal(rate);
            }

            int discard = _nomPos - _seek;
            if (discard > 0)
            {
                int drop = Math.Min(discard, _inCount);
                int keep = _inCount - drop;
                if (keep > 0)
                    Array.Copy(_inBuf, drop * _channels, _inBuf, 0, keep * _channels);
                _inCount = keep;
                _nomPos -= drop;
            }

            output = _outBuf;
            return outFrames;
        }

        private void AdvanceNominal(float rate)
        {
            _haAccum += _hs * (double)rate;
            int ha = (int)Math.Round(_haAccum);
            if (ha < 1) ha = 1;
            _haAccum -= ha;
            _nomPos += ha;
        }

        private int FindBestOffset(int searchStart, int searchEnd)
        {
            if (_refEnergy < 1e-7f) return _nomPos;

            int winLen = (searchEnd - searchStart) + _ov;
            EnsureMonoCapacity(winLen);

            if (_channels == 1)
            {
                Array.Copy(_inBuf, searchStart, _monoBuf, 0, winLen);
            }
            else if (_channels == 2)
            {
                for (int i = 0; i < winLen; i++)
                {
                    int idx = (searchStart + i) * 2;
                    _monoBuf[i] = (_inBuf[idx] + _inBuf[idx + 1]) * 0.5f;
                }
            }
            else
            {
                float invCh = 1f / _channels;
                for (int i = 0; i < winLen; i++)
                {
                    int idx = (searchStart + i) * _channels;
                    float sum = 0f;
                    for (int c = 0; c < _channels; c++) sum += _inBuf[idx + c];
                    _monoBuf[i] = sum * invCh;
                }
            }

            int maxRel = searchEnd - searchStart;
            int bestRel = Math.Clamp(_nomPos - searchStart, 0, maxRel);
            float bestScore = ComputeScore(bestRel, 2);

            for (int rel = 0; rel <= maxRel; rel += 2)
            {
                float score = ComputeScore(rel, 2);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestRel = rel;
                }
            }

            // Re-evaluate peak and immediate neighbors with stride 1 on the same scale.
            bestScore = ComputeScore(bestRel, 1);
            int fineStart = Math.Max(0, bestRel - 1);
            int fineEnd = Math.Min(maxRel, bestRel + 1);
            for (int rel = fineStart; rel <= fineEnd; rel++)
            {
                if (rel == bestRel) continue;
                float score = ComputeScore(rel, 1);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestRel = rel;
                }
            }

            return searchStart + bestRel;
        }

        private float ComputeScore(int rel, int stride)
        {
            float dot = 0f;
            float candEnergy = 0f;
            for (int i = 0; i < _ov; i += stride)
            {
                float r = _refMono[i];
                float s = _monoBuf[rel + i];
                dot += r * s;
                candEnergy += s * s;
            }
            return dot / MathF.Sqrt(candEnergy + 1e-9f);
        }

        private void UpdatePrevTail(int startFrame)
        {
            Array.Copy(_inBuf, startFrame * _channels, _prevTail, 0, _ov * _channels);

            float energy = 0f;
            if (_channels == 1)
            {
                Array.Copy(_prevTail, 0, _refMono, 0, _ov);
                for (int i = 0; i < _ov; i++) energy += _refMono[i] * _refMono[i];
            }
            else if (_channels == 2)
            {
                for (int i = 0; i < _ov; i++)
                {
                    float m = (_prevTail[i * 2] + _prevTail[i * 2 + 1]) * 0.5f;
                    _refMono[i] = m;
                    energy += m * m;
                }
            }
            else
            {
                float invCh = 1f / _channels;
                for (int i = 0; i < _ov; i++)
                {
                    int idx = i * _channels;
                    float sum = 0f;
                    for (int c = 0; c < _channels; c++) sum += _prevTail[idx + c];
                    float m = sum * invCh;
                    _refMono[i] = m;
                    energy += m * m;
                }
            }
            _refEnergy = energy;
        }

        private void EnsureInputCapacity(int frames)
        {
            int need = frames * _channels;
            if (_inBuf.Length >= need) return;
            int next = Math.Max(need, Math.Max(_inBuf.Length * 2, (_n + _seek * 2 + 4096) * _channels));
            Array.Resize(ref _inBuf, next);
        }

        private void EnsureOutputCapacity(int frames)
        {
            int need = frames * _channels;
            if (_outBuf.Length >= need) return;
            int next = Math.Max(need, Math.Max(_outBuf.Length * 2, 16384 * _channels));
            Array.Resize(ref _outBuf, next);
        }

        private void EnsureMonoCapacity(int frames)
        {
            if (_monoBuf.Length >= frames) return;
            int next = Math.Max(frames, Math.Max(_monoBuf.Length * 2, _ov + _seek * 2 + 64));
            Array.Resize(ref _monoBuf, next);
        }
    }
}
