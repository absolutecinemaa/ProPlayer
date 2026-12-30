using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ProPlayer.Media;

/// <summary>
/// WASAPI shared-mode output. The decoder resamples to the device mix format,
/// so the engine just converts f32 into the device layout and owns the clock.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid KsDataFormatSubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    private enum SampleEncoding
    {
        Float32,
        Int16,
        Int24,
        Int32,
    }

    private readonly WasapiOut _output;
    private readonly BufferedWaveProvider _buffer;
    private readonly WaveFormat _format;
    private readonly SampleEncoding _sampleEncoding;
    private readonly object _sync = new();

    private readonly record struct RateSpan(long EndPlayedBytes, float Rate);

    private byte[] _scratch = new byte[64 * 1024];
    private readonly WsolaStretcher _wsola;
    private readonly List<RateSpan> _rateSpans = new();
    private long _posAtPlay;
    private double _baseUs;
    private float _rate = 1f;
    private bool _playing;

    public AudioEngine()
    {
        var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        _format = device.AudioClient.MixFormat;
        _sampleEncoding = DetectSampleEncoding(_format);
        _wsola = new WsolaStretcher(_format.SampleRate, _format.Channels);

        _buffer = new BufferedWaveProvider(_format)
        {
            BufferDuration = TimeSpan.FromSeconds(3),
            DiscardOnBufferOverflow = true,
            ReadFully = true,
        };

        _output = new WasapiOut(AudioClientShareMode.Shared, 60);
        _output.Init(_buffer);
        _buffer.ClearBuffer();

        device.Dispose();
        enumerator.Dispose();
    }

    public int SampleRate => _format.SampleRate;
    public int Channels => _format.Channels;
    public double BufferedMs => _buffer.BufferedDuration.TotalMilliseconds;
    public bool IsPlaying => _playing;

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
            long now = GetPlayedBytesLocked();
            if (_rateSpans.Count > 0 && Math.Abs(fromUs - _baseUs) <= 50_000.0)
            {
                long shift = now - _posAtPlay;
                if (shift != 0)
                {
                    for (int i = 0; i < _rateSpans.Count; i++)
                        _rateSpans[i] = new RateSpan(_rateSpans[i].EndPlayedBytes + shift, _rateSpans[i].Rate);
                }
            }
            else
            {
                _rateSpans.Clear();
                if (Math.Abs(fromUs - _baseUs) > 50_000.0)
                    _wsola.Clear();
            }

            _baseUs = fromUs;
            _posAtPlay = now;
            _output.Play();
            _playing = true;
        }
    }

    public void Pause(double atUs)
    {
        lock (_sync)
        {
            AnchorClockLocked(GetPlayedBytesLocked());
            _baseUs = atUs;
            _output.Pause();
            _playing = false;
        }
    }

    public void SetVolume(float volume) => _output.Volume = Math.Clamp(volume, 0f, 1f);

    public void SetPlaybackRate(float rate)
    {
        if (!float.IsFinite(rate)) rate = 1f;
        float clamped = Math.Clamp(rate, 0.25f, 2.5f);

        lock (_sync)
        {
            if (MathF.Abs(clamped - _rate) < 0.002f) return;

            long now = GetPlayedBytesLocked();
            AnchorClockLocked(now);

            // Preserve the rate of audio already queued in BufferedWaveProvider so
            // speed switches (playing or paused) stay glitch-free and lip-synced.
            long queuedBytes = _buffer.BufferedBytes;
            if (queuedBytes > 0)
            {
                long endPos = now + queuedBytes;
                long prevEnd = _rateSpans.Count > 0 ? _rateSpans[^1].EndPlayedBytes : now;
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
            _rateSpans.Clear();
            _baseUs = us;
            _posAtPlay = GetPlayedBytesLocked();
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
            long now = GetPlayedBytesLocked();
            AnchorClockLocked(now);
            _buffer.ClearBuffer();
            _wsola.Clear();
            _rateSpans.Clear();
            _posAtPlay = now;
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
            long now = GetPlayedBytesLocked();
            AnchorClockLocked(now);
            _buffer.ClearBuffer();
            _wsola.Clear();
            _rateSpans.Clear();
            _posAtPlay = now;
        }
    }

    private long GetPlayedBytesLocked()
    {
        try
        {
            return _output.PlaybackState == PlaybackState.Stopped ? 0 : _output.GetPosition();
        }
        catch
        {
            return 0;
        }
    }

    private void AnchorClockLocked(long now)
    {
        if (!_playing || _format.AverageBytesPerSecond <= 0)
        {
            _posAtPlay = now;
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
    }

    private double PositionUsLocked()
    {
        if (!_playing || _format.AverageBytesPerSecond <= 0) return _baseUs;
        long now = GetPlayedBytesLocked();
        if (now <= _posAtPlay) return _baseUs;

        double pos = _baseUs;
        long cursor = _posAtPlay;
        double usPerByte = 1_000_000.0 / _format.AverageBytesPerSecond;

        for (int i = 0; i < _rateSpans.Count; i++)
        {
            var span = _rateSpans[i];
            if (span.EndPlayedBytes <= cursor) continue;
            long segEnd = Math.Min(now, span.EndPlayedBytes);
            pos += (segEnd - cursor) * usPerByte * span.Rate;
            cursor = segEnd;
            if (cursor >= now) return pos;
        }

        return pos + (now - cursor) * usPerByte * _rate;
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
        int samples = frames * Channels;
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
                MemoryMarshal.AsBytes(interleaved.AsSpan(0, samples)).CopyTo(_scratch);
                break;

            case SampleEncoding.Int32:
            {
                var ints = MemoryMarshal.Cast<byte, int>(_scratch.AsSpan(0, need));
                for (int i = 0; i < samples; i++)
                {
                    float v = Math.Clamp(interleaved[i], -1f, 1f);
                    ints[i] = (int)Math.Clamp(v * 2147483648.0, int.MinValue, int.MaxValue);
                }
                break;
            }

            case SampleEncoding.Int24:
            {
                int o = 0;
                for (int i = 0; i < samples; i++)
                {
                    float v = Math.Clamp(interleaved[i], -1f, 1f);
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
                    float v = Math.Clamp(interleaved[i], -1f, 1f);
                    shorts[i] = (short)(v * 32767f);
                }
                break;
            }
        }

        _buffer.AddSamples(_scratch, 0, need);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _playing = false;
            _wsola.Clear();
            _rateSpans.Clear();
        }
        try { _output.Stop(); } catch { }
        _output.Dispose();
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
