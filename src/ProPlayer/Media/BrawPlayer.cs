using System.Diagnostics;

namespace ProPlayer.Media;

/// <summary>
/// Native Blackmagic RAW (.braw) video player backed by <see cref="BrawClipDecoder"/>.
/// Decodes frames on a dedicated background thread directly to BGRA8 (<c>Layout = 4</c>)
/// using half-resolution scaling when playing clips wider than 2560 px.
/// </summary>
public sealed class BrawPlayer : IDisposable
{
    private const int RingSize = 4;
    private const int MaxQueuedPlaying = 2;
    private const int HalfResWidthThreshold = 2560;

    private readonly BrawClipDecoder _decoder;
    private readonly object _lock = new();
    private readonly Queue<VideoFrame> _queue = new();
    private readonly byte[]?[] _ring = new byte[]?[RingSize];
    private readonly Stopwatch _clock = new();
    private readonly Thread _thread;

    private int _ringIndex;
    private double _clockBaseUs;
    private float _playbackRate = 1f;
    private bool _playing;
    private bool _loopEnabled;
    private bool _disposed;

    private int _seekGen;
    private long _pendingFrameIndex = -1;
    private bool _forceFullFrame;
    private long _nextFrameToDecode;

    public MediaInfo Info { get; }
    public string FilePath => _decoder.FilePath;
    public long DurationUs => Info.DurationUs;
    public int SeekGeneration => Volatile.Read(ref _seekGen);

    public bool IsPlaying
    {
        get
        {
            lock (_lock) return _playing;
        }
    }

    public bool LoopEnabled
    {
        get
        {
            lock (_lock) return _loopEnabled;
        }
        set
        {
            lock (_lock) _loopEnabled = value;
        }
    }

    public float PlaybackRate
    {
        get
        {
            lock (_lock) return _playbackRate;
        }
    }

    public double PositionUs
    {
        get
        {
            lock (_lock)
            {
                return GetPositionUsLocked();
            }
        }
    }

    private BrawPlayer(BrawClipDecoder decoder)
    {
        _decoder = decoder;
        double fps = decoder.FrameRate > 0.001 ? decoder.FrameRate : 24.0;
        Info = new MediaInfo
        {
            Width = decoder.Width,
            Height = decoder.Height,
            Fps = fps,
            DurationUs = decoder.DurationUs,
            FrameCount = decoder.FrameCount,
            Codec = "braw",
            Format = "braw",
            BitDepth = 12,
            HasAlpha = false,
            Rotation = 0,
            IsHdr = false,
            Interlaced = false,
            ColorSpace = 1,
            ColorRange = 2,
            AudioStreams = 0,
            HardwareDecode = false,
            HasVideo = true,
            CameraType = decoder.CameraType ?? "",
        };

        _thread = new Thread(DecodeLoop)
        {
            IsBackground = true,
            Name = "ProPlayer.BrawDecode",
        };
        _thread.Start();
    }

    /// <summary>Opens a <c>.braw</c> clip using the local Blackmagic RAW SDK.</summary>
    public static BrawPlayer? Open(string path, out string? errorMessage)
    {
        if (!BrawClipDecoder.TryOpen(path, out var decoder, out errorMessage) || decoder is null)
            return null;

        return new BrawPlayer(decoder);
    }

    public void Play()
    {
        lock (_lock)
        {
            if (_disposed || _playing) return;
            if (DurationUs > 0 && GetPositionUsLocked() >= DurationUs - 1500)
            {
                _clockBaseUs = 0;
                _pendingFrameIndex = 0;
                _queue.Clear();
                Interlocked.Increment(ref _seekGen);
            }
            _playing = true;
            _clock.Restart();
            Monitor.PulseAll(_lock);
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_disposed || !_playing) return;
            _clockBaseUs = GetPositionUsLocked();
            _clock.Reset();
            _playing = false;
            if (Info.Width > HalfResWidthThreshold)
                _forceFullFrame = true;
            Monitor.PulseAll(_lock);
        }
    }

    public void TogglePlay()
    {
        lock (_lock)
        {
            if (_playing) Pause();
            else Play();
        }
    }

    public void SetPlaybackRate(float rate)
    {
        if (!float.IsFinite(rate)) rate = 1f;
        rate = Math.Clamp(rate, 0.25f, 2.5f);
        lock (_lock)
        {
            if (_playing)
            {
                _clockBaseUs = GetPositionUsLocked();
                _clock.Restart();
            }
            _playbackRate = rate;
            Monitor.PulseAll(_lock);
        }
    }

    public void SetPosition(double us)
    {
        lock (_lock)
        {
            double clamped = ClampUs(us);
            _clockBaseUs = clamped;
            if (_playing) _clock.Restart();
            else _clock.Reset();
        }
    }

    public void Seek(double us)
    {
        lock (_lock)
        {
            if (_disposed) return;
            double clamped = ClampUs(us);
            long frameIdx = FrameIndexFromUs(clamped);
            _clockBaseUs = clamped;
            if (_playing) _clock.Restart();
            else _clock.Reset();

            _queue.Clear();
            _pendingFrameIndex = frameIdx;
            _forceFullFrame = false;
            Interlocked.Increment(ref _seekGen);
            Monitor.PulseAll(_lock);
        }
    }

    public void Step(int deltaFrames)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (_playing)
            {
                _clockBaseUs = GetPositionUsLocked();
                _clock.Reset();
                _playing = false;
            }

            long maxFrame = Math.Max(0, Info.FrameCount - 1);
            long curFrame = FrameIndexFromUs(_clockBaseUs);
            long target = Math.Clamp(curFrame + deltaFrames, 0, maxFrame);
            _clockBaseUs = target * Info.FrameDurationUs;

            _queue.Clear();
            _pendingFrameIndex = target;
            _forceFullFrame = false;
            Interlocked.Increment(ref _seekGen);
            Monitor.PulseAll(_lock);
        }
    }

    public bool TryTakeFrame(out VideoFrame frame)
    {
        lock (_lock)
        {
            if (_queue.Count > 0)
            {
                frame = _queue.Dequeue();
                Monitor.PulseAll(_lock);
                return true;
            }
        }
        frame = null!;
        return false;
    }

    /// <summary>Decodes a single full-resolution BGRA8 frame for screenshots.</summary>
    public bool TryGrabFrameBgra(double us, out byte[]? bgra, out int width, out int height)
    {
        bgra = null;
        width = 0;
        height = 0;
        long frameIdx = FrameIndexFromUs(ClampUs(us));
        if (!_decoder.TryDecodeFrameBgra(frameIdx, out byte[]? raw, out int w, out int h, out int stride, out _, BrawResolutionScale.Full) || raw is null)
            return false;

        int packedStride = w * 4;
        if (stride == packedStride && raw.Length >= packedStride * h)
        {
            bgra = raw;
        }
        else
        {
            var packed = new byte[packedStride * h];
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(raw, y * stride, packed, y * packedStride, packedStride);
            bgra = packed;
        }
        width = w;
        height = h;
        return true;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _playing = false;
            _clock.Reset();
            _queue.Clear();
            Monitor.PulseAll(_lock);
        }

        try { _thread.Join(3000); } catch { }
        _decoder.Dispose();
    }

    private double GetPositionUsLocked()
    {
        double pos = _clockBaseUs;
        if (_playing)
            pos += _clock.Elapsed.TotalMilliseconds * 1000.0 * _playbackRate;

        double dur = DurationUs;
        if (dur > 0)
        {
            if (_loopEnabled && _playing && pos >= dur)
            {
                pos %= dur;
                _clockBaseUs = pos;
                _clock.Restart();
            }
            else if (pos > dur)
            {
                pos = dur;
            }
        }
        return pos < 0 ? 0 : pos;
    }

    private double ClampUs(double us)
    {
        if (double.IsNaN(us) || double.IsInfinity(us) || us < 0) return 0;
        double dur = DurationUs;
        return dur > 0 ? Math.Min(us, dur) : us;
    }

    private long FrameIndexFromUs(double us)
    {
        if (Info.FrameCount <= 0) return 0;
        long idx = (long)Math.Floor(us / Info.FrameDurationUs + 1e-4);
        return Math.Clamp(idx, 0, Math.Max(0, Info.FrameCount - 1));
    }

    private void DecodeLoop()
    {
        double frameDurUs = Info.FrameDurationUs;
        long frameCount = Info.FrameCount;
        long lastDecodedFrame = -1;
        bool lastDecodedWasHalf = false;

        while (true)
        {
            long frameToDecode;
            bool isPlaying;
            bool forceFull;
            int epoch;

            lock (_lock)
            {
                while (true)
                {
                    if (_disposed) return;

                    if (_pendingFrameIndex >= 0)
                    {
                        _nextFrameToDecode = _pendingFrameIndex;
                        _pendingFrameIndex = -1;
                        _forceFullFrame = false;
                        lastDecodedFrame = -1;
                        break;
                    }

                    if (_forceFullFrame && lastDecodedFrame >= 0 && lastDecodedWasHalf)
                    {
                        _nextFrameToDecode = lastDecodedFrame;
                        _forceFullFrame = false;
                        break;
                    }
                    _forceFullFrame = false;

                    if (!_playing)
                    {
                        if (lastDecodedFrame < 0 && frameCount > 0)
                            break;
                        Monitor.Wait(_lock, 50);
                        continue;
                    }

                    if (_queue.Count >= MaxQueuedPlaying)
                    {
                        Monitor.Wait(_lock, 15);
                        continue;
                    }

                    double posUs = GetPositionUsLocked();
                    long curFrame = FrameIndexFromUs(posUs);
                    if (_nextFrameToDecode < curFrame)
                        _nextFrameToDecode = curFrame;

                    if (frameCount > 0 && _nextFrameToDecode >= frameCount)
                    {
                        if (_loopEnabled)
                        {
                            _nextFrameToDecode = 0;
                            _clockBaseUs = 0;
                            _clock.Restart();
                            Interlocked.Increment(ref _seekGen);
                            break;
                        }
                        Monitor.Wait(_lock, 25);
                        continue;
                    }

                    break;
                }

                frameToDecode = Math.Clamp(_nextFrameToDecode, 0, Math.Max(0, frameCount - 1));
                isPlaying = _playing;
                forceFull = !_playing;
                epoch = Volatile.Read(ref _seekGen);
            }

            bool useHalf = Info.Width > HalfResWidthThreshold && isPlaying && !forceFull;
            var scale = useHalf ? BrawResolutionScale.Half : BrawResolutionScale.Full;

            int estW = useHalf ? Math.Max(1, (Info.Width + 1) / 2) : Info.Width;
            int estH = useHalf ? Math.Max(1, (Info.Height + 1) / 2) : Info.Height;
            int minBytes = Math.Max(4, estW * estH * 4);
            // Allow modest row-alignment slack from SDK output.
            int allocBytes = minBytes + estH * 64;

            int slot = _ringIndex++ % RingSize;
            byte[] buf = _ring[slot] is { } existing && existing.Length >= allocBytes
                ? existing
                : (_ring[slot] = new byte[allocBytes]);

            bool ok = _decoder.TryDecodeFrameBgraInto(
                frameToDecode, buf, out int w, out int h, out int stride, out _, scale);

            if (!ok)
            {
                // Fallback to fresh allocation if alignment exceeded slack.
                ok = _decoder.TryDecodeFrameBgra(
                    frameToDecode, out byte[]? fresh, out w, out h, out stride, out _, scale);
                if (!ok || fresh is null)
                {
                    lock (_lock)
                    {
                        if (_disposed) return;
                        _nextFrameToDecode = frameToDecode + 1;
                        Monitor.Wait(_lock, 20);
                    }
                    continue;
                }
                buf = fresh;
                _ring[slot] = fresh;
            }

            var frame = new VideoFrame
            {
                Planes = new[] { buf },
                RowPitch = new[] { stride },
                PlaneWidth = new[] { w },
                PlaneHeight = new[] { h },
                Width = w,
                Height = h,
                Layout = 4, // packed BGRA8, direct GPU upload
                Depth = 8,
                HasAlpha = false,
                PlaneCount = 1,
                ColorSpace = 1,
                ColorRange = 2,
                PtsUs = (long)Math.Round(frameToDecode * frameDurUs),
                DurationUs = (long)Math.Round(frameDurUs),
                KeyFrame = 1,
            };

            lock (_lock)
            {
                if (_disposed) return;
                if (epoch != Volatile.Read(ref _seekGen))
                    continue; // stale decode superseded by seek/step

                if (!_playing && _queue.Count > 0)
                    _queue.Clear();

                _queue.Enqueue(frame);
                lastDecodedFrame = frameToDecode;
                lastDecodedWasHalf = useHalf;
                _nextFrameToDecode = frameToDecode + 1;
                Monitor.PulseAll(_lock);
            }
        }
    }
}
