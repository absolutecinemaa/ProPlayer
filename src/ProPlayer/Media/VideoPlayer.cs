using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;

namespace ProPlayer.Media;

/// <summary>
/// Owns the native decoder, a bounded frame queue and the playback clock.
/// One background thread decodes; the UI thread pulls frames that are due.
/// All shim calls after Open happen on the decode thread; track switches and
/// seeks are posted to it as requests.
/// </summary>
public sealed class VideoPlayer : IDisposable
{
    private IntPtr _h;
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _hasVideo;

    private const int DefaultMaxQueuedFrames = 6;
    private const int SlowMaxQueuedFrames = 24;
    private const int DefaultAudioTargetMs = 900;
    private const int SlowAudioTargetMs = 1500;
    private const int DefaultRebufferResumeFrames = 8;
    private const int DefaultRebufferResumeAudioMs = 600;
    private const double SlowCallPromoteMs = 350.0;
    private const int SlowCallPromoteStreak = 3;
    private const int AvErrorEagain = -11; // verified by _Static_assert in ffshim.c

    private readonly record struct QueuedFrame(VideoFrame Frame, int LoopIndex);
    private readonly record struct LoopBoundary(int LoopIndex, double StartRawUs);

    private readonly object _lock = new();
    private readonly object _audioStateLock = new();
    private readonly object _poolLock = new();
    private readonly Stack<VideoFrame> _framePool = new();
    private readonly Queue<QueuedFrame> _frames = new();
    private int _consecutiveSlowFrames;
    private readonly Queue<LoopBoundary> _pendingLoopStarts = new();
    private double _maxQueuedPtsUs;
    private volatile bool _loopEnabled;
    private int _decodeLoopIndex;
    private int _activeLoopIndex;
    private double _activeLoopStartRawUs;
    private double _decodeLoopStartRawUs;
    private double _lastDecodedPtsUs;
    private double _lastDecodedDurUs;
    private int _decodedFramesInLoop;

    private volatile bool _slowSource;
    private volatile int _maxQueuedFrames = DefaultMaxQueuedFrames;
    private volatile int _audioTargetMs = DefaultAudioTargetMs;
    private int _rebufferResumeFrames = DefaultRebufferResumeFrames;
    private int _rebufferResumeAudioMs = DefaultRebufferResumeAudioMs;
    private volatile bool _buffering;
    private volatile bool _videoEof;
    private int _audioEagainWhileFull;

    private readonly Stopwatch _clock = new();
    private double _baseUs;
    private double _pausedUs;
    private volatile float _playbackRate = 1f;
    private volatile bool _playing;

    private long _startPtsUs;
    private long _seekRequest = -1;
    private int _seekGen;
    private bool _seekPending;
    private double _seekTargetUs;
    private AudioSwitchRequest? _audioSwitchRequest;
    private AudioDeviceSwitchRequest? _audioDeviceSwitchRequest;
    private SubtitleRequest? _subtitleRequest;
    private volatile bool _audioEof;
    private bool _pendingAudioInit;
    private bool _needAudioAnchor;
    private double _expectedAudioPtsUs = double.NaN;
    private int _audioReadErrors;
    private int _videoReadErrors;

    private string? _audioDeviceId;
    private volatile float _volume = 1f;
    private volatile float _loudnessStrength;
    private AudioEngine? _audio;
    private float[] _audioScratch = Array.Empty<float>();
    private const int AudioScratchFrames = 4096;
    private const double AudioDiscontinuityThresholdUs = 40_000.0;

    private volatile List<MediaStream> _streams = new();
    private volatile List<SubtitleEvent> _subtitles = new();

    private readonly Stopwatch _decodeWatch = Stopwatch.StartNew();
    private int _decodeCount;
    public double DecodeFps { get; private set; }

    public MediaInfo Info { get; private set; } = new();
    public double DurationUs { get; private set; }

    /// <summary>False for audio-only files.</summary>
    public bool HasVideo => _hasVideo;

    public bool IsPlaying => _playing;

    public bool IsBuffering => _buffering;

    public bool IsSlowSource => _slowSource;

    /// <summary>When true, playback loops seamlessly (gapless) without seeking back through the UI.</summary>
    public bool LoopEnabled
    {
        get => _loopEnabled;
        set
        {
            if (_loopEnabled == value) return;
            _loopEnabled = value;
            if (value)
            {
                lock (_lock) Monitor.PulseAll(_lock);
            }
        }
    }

    public double BufferedUntilUs
    {
        get
        {
            double pos = PositionUs;
            double until = pos;
            AudioEngine? audio;
            double maxVideoPts;
            bool hasVideo;
            bool hasFrames;
            bool hasPendingLoop;
            bool seekPending;
            lock (_lock)
            {
                audio = _audio;
                maxVideoPts = _maxQueuedPtsUs;
                hasVideo = _hasVideo;
                hasFrames = _frames.Count > 0;
                hasPendingLoop = _pendingLoopStarts.Count > 0;
                seekPending = _seekPending;
            }

            if (!seekPending)
            {
                if (hasVideo && hasFrames)
                {
                    double videoUntil = hasPendingLoop && DurationUs > 0 ? DurationUs : maxVideoPts;
                    if (videoUntil > until)
                        until = videoUntil;
                }

                if (audio is not null)
                {
                    double audioUntil = pos + audio.BufferedMs * 1000.0;
                    if (!hasVideo || audioUntil > until)
                        until = audioUntil;
                }
            }

            if (until < pos) until = pos;
            if (DurationUs > 0 && until > DurationUs) until = DurationUs;
            return until;
        }
    }

    public float PlaybackRate => _playbackRate;

    /// <summary>All streams of the opened file (video, audio, subtitle).</summary>
    public IReadOnlyList<MediaStream> Streams => _streams;

    /// <summary>Events of the currently selected subtitle stream (empty when off).</summary>
    public IReadOnlyList<SubtitleEvent> Subtitles => _subtitles;

    /// <summary>Returns a thread-safe snapshot copy of the currently loaded embedded subtitle events.</summary>
    public IReadOnlyList<SubtitleEvent> GetSubtitleEvents()
    {
        var events = _subtitles;
        return events.Count == 0 ? Array.Empty<SubtitleEvent>() : events.ToArray();
    }

    /// <summary>AV stream index of the active audio track, or -1 when unknown/none.</summary>
    public int AudioStreamIndex { get; private set; } = -1;

    /// <summary>AV stream index of the active subtitle track, or -1 when subtitles are off.</summary>
    public int SubtitleStreamIndex { get; private set; } = -1;

    /// <summary>Monotonically incremented on every Seek call.</summary>
    public int SeekGeneration => Volatile.Read(ref _seekGen);

    public double PositionUs
    {
        get
        {
            AudioEngine? audio;
            double baseUs;
            double elapsedUs;
            float rate;
            bool hasVideo;
            bool loopEnabled;
            double activeStart;
            lock (_lock)
            {
                if (_seekPending) return _seekTargetUs;
                if (!_playing || _buffering) return _pausedUs;
                audio = _audio;
                baseUs = _baseUs;
                elapsedUs = _clock.Elapsed.TotalSeconds * 1_000_000.0;
                rate = _playbackRate;
                hasVideo = _hasVideo;
                loopEnabled = _loopEnabled;
                activeStart = _activeLoopStartRawUs;
            }

            double rawPos = audio is not null
                ? audio.PositionUs
                : baseUs + elapsedUs * rate;

            if (hasVideo)
            {
                lock (_lock)
                {
                    if (_seekPending) return _seekTargetUs;
                    if (!_playing || _buffering) return _pausedUs;
                    AdvanceActiveLoopLocked(rawPos);
                    activeStart = _activeLoopStartRawUs;
                }

                double p = rawPos - activeStart;
                if (p < 0) p = 0;
                return DurationUs > 0 && p > DurationUs ? DurationUs : p;
            }

            if (DurationUs > 0)
            {
                if (loopEnabled && rawPos >= DurationUs)
                    return rawPos % DurationUs;
                if (rawPos > DurationUs)
                    return DurationUs;
            }
            return rawPos;
        }
    }

    public void Open(string path, bool hardwareDecode = true, bool slowSource = false, bool deferAudioInit = false, string? audioDeviceId = null)
    {
        _audioDeviceId = audioDeviceId;
        _slowSource = slowSource;
        _maxQueuedFrames = slowSource ? SlowMaxQueuedFrames : DefaultMaxQueuedFrames;
        _audioTargetMs = slowSource ? SlowAudioTargetMs : DefaultAudioTargetMs;
        _rebufferResumeFrames = DefaultRebufferResumeFrames;
        _rebufferResumeAudioMs = DefaultRebufferResumeAudioMs;
        _buffering = false;
        _videoEof = false;
        _audioEagainWhileFull = 0;
        lock (_lock)
        {
            _maxQueuedPtsUs = 0;
            ResetLoopStateLocked();
        }

        _h = FfShim.ffp_create();
        if (_h == IntPtr.Zero) throw new InvalidOperationException("ffshim: out of memory");

        int r = FfShim.ffp_open(_h, path, hardwareDecode ? 1 : 0);
        if (r < 0)
        {
            var err = FfShim.ErrorText(_h);
            FfShim.ffp_destroy(_h);
            _h = IntPtr.Zero;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? "Не удалось открыть файл" : err);
        }

        FfShim.ffp_get_info(_h, out var info);

        // Audio-only files have no decodable video stream: ffp_has_video() == 0
        // (and typically width/height == 0).
        bool hasVideo = FfShim.ffp_has_video(_h) != 0 && info.Width > 0 && info.Height > 0;
        _hasVideo = hasVideo;

        long duration = info.DurationUs;
        if (duration <= 0 && hasVideo && info.FrameCount > 0 && info.Fps > 0.001)
            duration = (long)(info.FrameCount / info.Fps * 1_000_000.0);

        DurationUs = duration > 0 ? duration : 0;

        // First frame: gives us the timeline origin, an immediate preview, and
        // reveals whether the hardware decoder engaged. Audio-only files have
        // nothing to prime.
        if (hasVideo)
        {
            if (FfShim.ffp_next_frame(_h, out var first) == 1)
            {
                _startPtsUs = first.PtsUs;
                EnqueueFrame(CopyFrame(first), _seekGen, 0);
            }
            else
            {
                _startPtsUs = info.StartTimeUs;
            }
        }
        else
        {
            _startPtsUs = 0;
        }

        FfShim.ffp_get_info(_h, out info);

        // Container streams (video / audio / subtitle).
        var streams = new List<MediaStream>();
        int streamCount = FfShim.ffp_stream_count(_h);
        for (int i = 0; i < streamCount; i++)
        {
            int sr = FfShim.ffp_get_stream_info(_h, i, out var si);
            if (sr < 0) continue;
            var info2 = StreamInfo.FromRaw(si);
            // Accept both "0 on success" and "1 on success" conventions, but
            // ignore an untouched (all-zero) struct from a failed query.
            if (sr == 0 && info2.Index == 0 && info2.Type == 0 && string.IsNullOrEmpty(info2.Codec)) continue;

            streams.Add(new MediaStream
            {
                Index = info2.Index,
                Type = info2.Type,
                Channels = info2.Channels,
                SampleRate = info2.SampleRate,
                Bits = info2.Bits,
                IsDefault = info2.IsDefault,
                Codec = info2.Codec,
                Language = info2.Language,
                Title = info2.Title,
            });
        }
        _streams = streams;

        var audioStreams = streams.Where(s => s.IsAudio).ToList();
        var defaultAudio = audioStreams.FirstOrDefault(s => s.IsDefault) ?? audioStreams.FirstOrDefault();
        AudioStreamIndex = defaultAudio?.Index ?? -1;
        SubtitleStreamIndex = -1;
        _subtitles = new List<SubtitleEvent>();
        _audioEof = false;
        _needAudioAnchor = true;
        _expectedAudioPtsUs = double.NaN;
        _audioReadErrors = 0;
        _videoReadErrors = 0;
        lock (_lock)
        {
            _seekRequest = -1;
            _seekPending = false;
            _seekTargetUs = 0;
            _audioSwitchRequest = null;
            _audioDeviceSwitchRequest = null;
            _subtitleRequest = null;
        }

        bool hasAudio = info.NbAudioStreams > 0 || audioStreams.Count > 0;
        _pendingAudioInit = false;
        if (hasAudio && deferAudioInit)
        {
            _pendingAudioInit = true;
        }
        else if (hasAudio)
        {
            try
            {
                _audio = AudioEngine.CreateOnMta(_audioDeviceId);
                _audio.SetPlaybackRate(_playbackRate);
                _audio.SetVolume(_volume);
                _audio.SetLoudnessNormalization(_loudnessStrength);
                FfShim.ffp_set_audio_output(_h, _audio.SampleRate, _audio.Channels);
                _audioScratch = new float[AudioScratchFrames * _audio.Channels];
                PumpAudio();
            }
            catch
            {
                _audio?.Dispose();
                _audio = null;
            }
        }

        Info = new MediaInfo
        {
            Width = info.Width,
            Height = info.Height,
            Fps = info.Fps,
            DurationUs = duration,
            FrameCount = info.FrameCount,
            Codec = info.Codec ?? "",
            Format = info.Format ?? "",
            BitDepth = info.BitDepth,
            HasAlpha = info.HasAlpha != 0,
            Rotation = info.Rotation,
            IsHdr = info.IsHdr != 0,
            Interlaced = info.Interlaced != 0,
            ColorSpace = info.ColorSpace,
            ColorRange = info.ColorRange,
            ColorPrimaries = info.ColorPrimaries,
            ColorTrc = info.ColorTrc,
            AudioStreams = info.NbAudioStreams > 0 ? info.NbAudioStreams : audioStreams.Count,
            HardwareDecode = info.Hw != 0,
            HasVideo = hasVideo,
            AudioCodec = defaultAudio?.Codec ?? (hasVideo ? "" : info.Codec ?? ""),
            AudioChannels = defaultAudio is { Channels: > 0 } ? defaultAudio.Channels : (_audio?.Channels ?? 0),
            AudioSampleRate = defaultAudio is { SampleRate: > 0 } ? defaultAudio.SampleRate : (_audio?.SampleRate ?? 0),
        };

        _stop = false;
        if (!deferAudioInit)
            StartDecodeThread();
    }

    /// <summary>
    /// Initializes WASAPI audio on the caller's apartment (UI STA thread) and starts
    /// the background decode thread. Used after <see cref="Open"/> with <c>deferAudioInit: true</c>.
    /// </summary>
    public void InitializeAudioAndStart()
    {
        if (_h == IntPtr.Zero || _thread is not null || _stop) return;

        if (_pendingAudioInit)
        {
            _pendingAudioInit = false;
            try
            {
                _audio = AudioEngine.CreateOnMta(_audioDeviceId);
                _audio.SetPlaybackRate(_playbackRate);
                _audio.SetVolume(_volume);
                _audio.SetLoudnessNormalization(_loudnessStrength);
                _needAudioAnchor = true;
                _expectedAudioPtsUs = double.NaN;
                FfShim.ffp_set_audio_output(_h, _audio.SampleRate, _audio.Channels);
                _audioScratch = new float[AudioScratchFrames * _audio.Channels];
                if (Info.AudioChannels == 0 || Info.AudioSampleRate == 0)
                {
                    Info = Info.WithAudio(
                        Info.AudioCodec,
                        Info.AudioChannels > 0 ? Info.AudioChannels : _audio.Channels,
                        Info.AudioSampleRate > 0 ? Info.AudioSampleRate : _audio.SampleRate);
                }
            }
            catch
            {
                _audio?.Dispose();
                _audio = null;
            }
        }

        StartDecodeThread();
    }

    private void StartDecodeThread()
    {
        if (_thread is not null || _stop) return;
        _thread = new Thread(DecodeLoop)
        {
            IsBackground = true,
            Name = "ProPlayer.Decode",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    public void Play()
    {
        if (_h == IntPtr.Zero || _playing) return;
        if (DurationUs > 0 && _pausedUs >= DurationUs - 1000) Seek(0);
        double fromUs;
        AudioEngine? audio;
        lock (_audioStateLock)
        {
            lock (_lock)
            {
                if (_playing) return;
                fromUs = _pausedUs;
                _baseUs = fromUs;
                _buffering = false;
                _clock.Restart();
                _playing = true;
                audio = _audio;
            }
            audio?.Play(fromUs);
        }
        try { GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; } catch { }
    }

    public void Pause()
    {
        if (!_playing) return;
        double cur;
        AudioEngine? audio;
        lock (_audioStateLock)
        {
            cur = PositionUs;
            lock (_lock)
            {
                if (!_playing) return;
                ShiftLoopBoundariesLocked(_activeLoopStartRawUs);
                _pausedUs = cur;
                _baseUs = cur;
                _buffering = false;
                _playing = false;
                _clock.Stop();
                audio = _audio;
            }
            audio?.Pause(cur);
        }
        try { GCSettings.LatencyMode = GCLatencyMode.Interactive; } catch { }
    }

    public void SetPlaybackRate(float rate)
    {
        if (!float.IsFinite(rate)) rate = 1f;
        float clamped = Math.Clamp(rate, 0.25f, 4.0f);

        AudioEngine? audio;
        lock (_lock)
        {
            if (MathF.Abs(clamped - _playbackRate) < 0.002f) return;

            if (_playing && _audio is null && !_seekPending)
            {
                double rawCur = _baseUs + _clock.Elapsed.TotalSeconds * 1_000_000.0 * _playbackRate;
                if (_hasVideo)
                {
                    AdvanceActiveLoopLocked(rawCur);
                    double wrapped = Math.Max(0, rawCur - _activeLoopStartRawUs);
                    if (DurationUs > 0 && wrapped > DurationUs) wrapped = DurationUs;
                    ShiftLoopBoundariesLocked(_activeLoopStartRawUs);
                    _baseUs = wrapped;
                    _pausedUs = wrapped;
                }
                else
                {
                    double cur = DurationUs > 0 && rawCur > DurationUs ? DurationUs : rawCur;
                    _baseUs = cur;
                    _pausedUs = cur;
                }
                _clock.Restart();
            }

            _playbackRate = clamped;
            audio = _audio;
            Monitor.PulseAll(_lock);
        }

        audio?.SetPlaybackRate(clamped);
    }

    public void TogglePlay()
    {
        if (_playing) Pause();
        else Play();
    }

    public void Seek(double us)
    {
        if (_h == IntPtr.Zero) return;
        if (DurationUs > 0) us = Math.Clamp(us, 0, DurationUs);
        if (us < 0) us = 0;

        // Clear queued pre-seek frames immediately and block TryTakeFrame until
        // the decode thread produces the target frame, so stale future frames
        // can never leak into the renderer's _next slot and freeze video.
        lock (_audioStateLock)
        {
            lock (_lock)
            {
                _pausedUs = us;
                _baseUs = us;
                _buffering = false;
                _videoEof = false;
                _audioEagainWhileFull = 0;
                if (_playing) _clock.Restart();
                _seekGen++;
                _seekPending = true;
                _seekTargetUs = us;
                // For audio-only files _startPtsUs is 0, so the request is the plain
                // presentation time; the decode thread just seeks and refills audio.
                _seekRequest = (long)(_startPtsUs + us);
                _frames.Clear();
                _maxQueuedPtsUs = 0;
                ResetLoopStateLocked();
                Monitor.PulseAll(_lock);
            }

            _audio?.Seek(us);
        }
        _audioEof = false;
        _audioReadErrors = 0;
    }

    /// <summary>Move the clock to a frame's timestamp (used for frame stepping).</summary>
    public void SetPosition(double us)
    {
        if (DurationUs > 0) us = Math.Clamp(us, 0, DurationUs);
        if (us < 0) us = 0;
        lock (_lock)
        {
            _pausedUs = us;
            _baseUs = _pausedUs;
            if (_playing) _clock.Restart();
        }
    }

    /// <summary>
    /// Switch the active audio stream. Blocks until the decode thread has
    /// performed the switch (resampler is re-armed to the device format and
    /// the audio buffer is flushed). Returns false on failure/timeout.
    /// </summary>
    public bool SelectAudio(int streamIndex)
    {
        if (_h == IntPtr.Zero || _thread is null || _audio is null || streamIndex < 0) return false;

        var req = new AudioSwitchRequest(streamIndex);
        lock (_lock)
        {
            if (_audioSwitchRequest is not null) return false;
            _audioSwitchRequest = req;
            Monitor.PulseAll(_lock);
        }

        if (!req.Done.Wait(3000)) return false;
        req.Done.Dispose();
        return req.Success;
    }

    /// <summary>
    /// Select a text subtitle stream (AV stream index), or -1 to turn
    /// subtitles off. Parses the events and makes them available through
    /// <see cref="Subtitles"/> / <see cref="GetSubtitleAt"/>. Returns false if
    /// the stream is rejected (e.g. bitmap subtitles) or on timeout.
    /// </summary>
    public bool SelectSubtitle(int streamIndex)
    {
        if (_h == IntPtr.Zero || _thread is null || streamIndex < -1) return false;

        var req = new SubtitleRequest(streamIndex);
        lock (_lock)
        {
            if (_subtitleRequest is not null) return false;
            _subtitleRequest = req;
            Monitor.PulseAll(_lock);
        }

        if (!req.Done.Wait(5000)) return false;
        req.Done.Dispose();
        return req.Success;
    }

    /// <summary>
    /// Returns the text of the last subtitle event whose [StartUs, EndUs)
    /// contains <paramref name="positionUs"/>, or null when none is active.
    /// </summary>
    public string? GetSubtitleAt(double positionUs)
    {
        var events = _subtitles;
        int count = events.Count;
        if (count == 0) return null;

        // Upper bound: last event with StartUs <= positionUs.
        int lo = 0, hi = count - 1, idx = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (events[mid].StartUs <= positionUs)
            {
                idx = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        for (int i = idx; i >= 0; i--)
        {
            var e = events[i];
            if (positionUs >= e.StartUs && positionUs < e.EndUs) return e.Text;
        }
        return null;
    }

    public bool TryTakeFrame(out VideoFrame frame)
    {
        frame = null!;
        if (!_hasVideo) return false;

        AudioEngine? audio;
        lock (_lock)
        {
            if (_seekPending) return false;
            audio = _audio;
        }

        // Read audio clock outside _lock to avoid lock-order inversion.
        double? audioRawUs = audio is not null ? audio.PositionUs : null;

        bool starved;
        lock (_lock)
        {
            if (_seekPending) return false;

            if (_playing && !_buffering)
            {
                double clockRaw = audioRawUs ?? (_baseUs + _clock.Elapsed.TotalSeconds * 1_000_000.0 * _playbackRate);
                AdvanceActiveLoopLocked(clockRaw);
            }

            while (_frames.Count > 0 && _frames.Peek().LoopIndex < _activeLoopIndex)
                ReturnFrame(_frames.Dequeue().Frame);

            if (_frames.Count == 0)
            {
                _maxQueuedPtsUs = 0;
                starved = _slowSource && _playing && !_buffering && !_videoEof;
                if (!starved) return false;
            }
            else
            {
                var head = _frames.Peek();
                if (head.LoopIndex > _activeLoopIndex)
                    return false;

                _frames.Dequeue();
                frame = head.Frame;
                if (_frames.Count == 0) _maxQueuedPtsUs = 0;
                Monitor.PulseAll(_lock);
                return true;
            }
        }
        if (starved) TryEnterBuffering();
        return false;
    }

    public int QueuedFrames
    {
        get { lock (_lock) return _frames.Count; }
    }

    /// <summary>
    /// Recreates the WASAPI output engine on the requested device (or default when null).
    /// Safe to call from the UI thread while decoding is active.
    /// </summary>
    public void SetAudioOutputDevice(string? deviceId)
    {
        _audioDeviceId = deviceId;
        if (_h == IntPtr.Zero || _audio is null) return;

        AudioEngine newEngine;
        try
        {
            newEngine = new AudioEngine(deviceId);
            newEngine.SetPlaybackRate(_playbackRate);
            newEngine.SetVolume(_volume);
            newEngine.SetLoudnessNormalization(_loudnessStrength);
        }
        catch
        {
            return;
        }

        if (_thread is null)
        {
            AudioEngine? old;
            lock (_audioStateLock)
            {
                lock (_lock)
                {
                    old = _audio;
                    _audio = newEngine;
                    _needAudioAnchor = true;
                    _expectedAudioPtsUs = double.NaN;
                }
                FfShim.ffp_set_audio_output(_h, newEngine.SampleRate, newEngine.Channels);
                _audioScratch = new float[AudioScratchFrames * newEngine.Channels];
            }
            old?.Dispose();
            return;
        }

        var req = new AudioDeviceSwitchRequest(newEngine);
        bool posted;
        lock (_lock)
        {
            if (_audioDeviceSwitchRequest is not null)
            {
                posted = false;
            }
            else
            {
                _audioDeviceSwitchRequest = req;
                Monitor.PulseAll(_lock);
                posted = true;
            }
        }

        if (!posted)
        {
            newEngine.Dispose();
            req.Done.Dispose();
            return;
        }

        if (req.Done.Wait(3000))
        {
            req.Done.Dispose();
            return;
        }

        // Timed out: only dispose newEngine if the decode thread did not claim it yet.
        bool removed = false;
        lock (_lock)
        {
            if (ReferenceEquals(_audioDeviceSwitchRequest, req))
            {
                _audioDeviceSwitchRequest = null;
                removed = true;
            }
        }
        if (removed)
        {
            newEngine.Dispose();
            req.Done.Dispose();
        }
    }

    private sealed class AudioSwitchRequest
    {
        public AudioSwitchRequest(int streamIndex) => StreamIndex = streamIndex;
        public int StreamIndex { get; }
        public bool Success;
        public readonly ManualResetEventSlim Done = new(false);
    }

    private sealed class AudioDeviceSwitchRequest
    {
        public AudioDeviceSwitchRequest(AudioEngine newEngine) => NewEngine = newEngine;
        public AudioEngine NewEngine { get; }
        public readonly ManualResetEventSlim Done = new(false);
    }

    private sealed class SubtitleRequest
    {
        public SubtitleRequest(int streamIndex) => StreamIndex = streamIndex;
        public int StreamIndex { get; }
        public bool Success;
        public List<SubtitleEvent> Events = new();
        public readonly ManualResetEventSlim Done = new(false);
    }

    private void DecodeLoop()
    {
        while (!_stop)
        {
            AudioSwitchRequest? audioReq;
            AudioDeviceSwitchRequest? deviceReq;
            SubtitleRequest? subReq;
            long seek;
            int seekGen;
            double targetUs;
            lock (_lock)
            {
                audioReq = _audioSwitchRequest;
                _audioSwitchRequest = null;
                deviceReq = _audioDeviceSwitchRequest;
                _audioDeviceSwitchRequest = null;
                subReq = _subtitleRequest;
                _subtitleRequest = null;
                seek = _seekRequest;
                _seekRequest = -1;
                seekGen = _seekGen;
                targetUs = _seekTargetUs;
            }

            if (deviceReq is not null) ProcessAudioDeviceSwitch(deviceReq);
            if (audioReq is not null) ProcessAudioSwitch(audioReq);
            if (subReq is not null) ProcessSubtitle(subReq);

            if (seek >= 0)
            {
                ProcessSeek(seek, seekGen, targetUs);
                continue;
            }

            if (!_hasVideo)
            {
                // Audio-only: no video frames to decode; keep the audio buffer fed.
                if (_audioEof && _loopEnabled && _playing && !_seekPending && !_stop)
                {
                    if (FfShim.ffp_seek_us(_h, 0) >= 0)
                    {
                        _audioEof = false;
                        _audioReadErrors = 0;
                    }
                }
                TryEnterBuffering();
                bool audioEagainOnly = PumpAudio(measureLatency: true);
                TryExitBuffering();
                if (!(_buffering && !_audioEof && !audioEagainOnly && _audioReadErrors == 0
                      && _audio is not null && _audio.BufferedMs < _rebufferResumeAudioMs))
                {
                    WaitOnLock(10);
                }
                continue;
            }

            TryEnterBuffering();
            bool audioEagain = PumpAudio(measureLatency: true);
            if (audioEagain && _buffering && QueuedFrames >= _maxQueuedFrames)
            {
                if (++_audioEagainWhileFull >= 8)
                    TryExitBuffering(forceForFullVideoQueue: true);
            }
            else
            {
                _audioEagainWhileFull = 0;
                TryExitBuffering();
            }

            int curGen;
            int curLoopIndex;
            bool needAudioPump = false;
            lock (_lock)
            {
                while (!_stop && _seekRequest < 0 && _audioSwitchRequest is null && _audioDeviceSwitchRequest is null && _subtitleRequest is null
                       && _frames.Count >= _maxQueuedFrames)
                {
                    // Never starve audio while the video queue is full (e.g. UI temporarily busy/resizing).
                    if (_audio is not null && !_audioEof && _audio.BufferedMs < _audioTargetMs * 0.6)
                    {
                        needAudioPump = true;
                        break;
                    }
                    Monitor.Wait(_lock, 20);
                }
                if (_stop || needAudioPump || _seekRequest >= 0 || _audioSwitchRequest is not null || _audioDeviceSwitchRequest is not null || _subtitleRequest is not null)
                    continue;
                curGen = _seekGen;
                curLoopIndex = _decodeLoopIndex;
            }

            long vt0 = !_slowSource ? Stopwatch.GetTimestamp() : 0;
            int r = FfShim.ffp_next_frame(_h, out var f);
            if (vt0 != 0)
            {
                if (Stopwatch.GetElapsedTime(vt0).TotalMilliseconds > SlowCallPromoteMs)
                {
                    if (++_consecutiveSlowFrames >= SlowCallPromoteStreak)
                        PromoteSlowSource();
                }
                else
                {
                    _consecutiveSlowFrames = 0;
                }
            }

            if (r == 1)
            {
                _videoReadErrors = 0;
                _videoEof = false;
                EnqueueFrame(RentAndCopyFrame(f), curGen, curLoopIndex);
                TryExitBuffering();

                _decodeCount++;
                if (_decodeWatch.ElapsedMilliseconds >= 1000)
                {
                    DecodeFps = _decodeCount * 1000.0 / _decodeWatch.ElapsedMilliseconds;
                    _decodeCount = 0;
                    _decodeWatch.Restart();
                }
            }
            else if (r == 0)
            {
                _videoReadErrors = 0;
                if (_loopEnabled && _playing && !_seekPending && !_stop && _decodedFramesInLoop > 0)
                {
                    // Let remaining tail audio of the current loop drain while video frames
                    // are still queued so the audio seam stays intact.
                    if (_audio is not null && !_audioEof && QueuedFrames > 1)
                    {
                        PumpAudio(measureLatency: true);
                        if (!_audioEof)
                        {
                            WaitOnLock(10);
                            continue;
                        }
                    }

                    if (TryWrapVideoLoop(curGen))
                        continue;
                }

                _videoEof = true;
                TryExitBuffering();
                WaitOnLock(25); // wait for a seek request or stop
            }
            else if (r == AvErrorEagain)
            {
                // Demux burst cap reached; pump audio so packet queues drain.
                PumpAudio(measureLatency: true);
                TryExitBuffering();
                if (++_videoReadErrors >= 4) WaitOnLock(5);
            }
            else
            {
                _videoReadErrors++;
                WaitOnLock(Math.Min(50, 10 * _videoReadErrors));
            }
        }
    }

    private void WaitOnLock(int ms)
    {
        lock (_lock)
        {
            if (!_stop && _seekRequest < 0 && _audioSwitchRequest is null && _audioDeviceSwitchRequest is null && _subtitleRequest is null)
                Monitor.Wait(_lock, ms);
        }
    }

    private void ProcessSeek(long seek, int seekGen, double targetUs)
    {
        int sr = FfShim.ffp_seek_us(_h, seek);
        DropQueued();
        _audioEof = false;
        _videoEof = false;
        _audioEagainWhileFull = 0;
        _audioReadErrors = 0;
        _videoReadErrors = 0;
        _needAudioAnchor = true;
        _expectedAudioPtsUs = double.NaN;

        double? landedPtsUs = null;
        if (sr >= 0 && _hasVideo)
        {
            // Frame-accurate seek: the demuxer lands on a keyframe, so walk
            // forward until the requested timestamp is reached. Keep a single
            // reusable fallback frame for seeks past the final video PTS.
            VideoFrame? fallback = null;
            bool enqueued = false;
            int eagainCount = 0;
            int lastErr = 0;

            for (int guard = 0; guard < 600; guard++)
            {
                if (_stop || Volatile.Read(ref _seekGen) != seekGen) break;

                int rr = FfShim.ffp_next_frame(_h, out var nf);
                if (rr == AvErrorEagain)
                {
                    // Demux burst cap reached; retry to continue past interleaved packets
                    // without playing audio before the target video frame is ready.
                    if (++eagainCount < 16)
                    {
                        guard--;
                        continue;
                    }
                    lastErr = rr;
                    break;
                }
                if (rr != 1)
                {
                    lastErr = rr;
                    break;
                }
                eagainCount = 0;

                if (nf.PtsUs >= seek - 1000 || guard == 599)
                {
                    var landed = RentAndCopyFrame(nf);
                    landedPtsUs = landed.PtsUs;
                    EnqueueFrame(landed, seekGen, 0);
                    enqueued = true;
                    break;
                }

                // Only retain the latest pre-target frame close to the seek point
                // to avoid copying frames unnecessarily on normal long-GOP seeks.
                if (seek - nf.PtsUs <= 1_500_000)
                {
                    CopyFrameInto(ref fallback, nf);
                }
            }

            if (!enqueued && !_stop && Volatile.Read(ref _seekGen) == seekGen)
            {
                if (fallback is not null)
                {
                    landedPtsUs = fallback.PtsUs;
                    EnqueueFrame(fallback, seekGen, 0);
                }
                else if (lastErr == 0 && seek > _startPtsUs)
                {
                    // Seek landed past EOF with no decoded frames: step back once.
                    long back = Math.Max(_startPtsUs, seek - 1_500_000);
                    if (FfShim.ffp_seek_us(_h, back) >= 0)
                    {
                        VideoFrame? tail = null;
                        for (int i = 0; i < 120; i++)
                        {
                            if (_stop || Volatile.Read(ref _seekGen) != seekGen) break;
                            if (FfShim.ffp_next_frame(_h, out var tf) != 1) break;
                            CopyFrameInto(ref tail, tf);
                        }
                        if (tail is not null)
                        {
                            landedPtsUs = tail.PtsUs;
                            EnqueueFrame(tail, seekGen, 0);
                        }
                    }
                }
            }
            else if (fallback is not null)
            {
                ReturnFrame(fallback);
            }
        }

        // Only re-anchor the clock and release _seekPending if no newer seek arrived.
        // When paused on video, snap _pausedUs to the landed frame's exact PTS so OnRendering
        // always displays the newly decoded frame immediately (never stuck in _next).
        double anchorUs = (!_playing && landedPtsUs.HasValue) ? landedPtsUs.Value : targetUs;
        lock (_audioStateLock)
        {
            lock (_lock)
            {
                if (_seekGen != seekGen) return;
                _baseUs = anchorUs;
                _pausedUs = anchorUs;
                _buffering = false;
                if (_playing) _clock.Restart();
            }
            _audio?.Seek(anchorUs);
        }

        // Refill audio right away (and anchor clock to its actual decoded PTS).
        _needAudioAnchor = true;
        _expectedAudioPtsUs = double.NaN;
        PumpAudio();

        lock (_lock)
        {
            if (_seekGen == seekGen)
            {
                _seekPending = false;
                Monitor.PulseAll(_lock);
            }
        }
    }

    private void ProcessAudioDeviceSwitch(AudioDeviceSwitchRequest req)
    {
        AudioEngine? oldAudio = null;
        try
        {
            if (_h == IntPtr.Zero)
            {
                req.NewEngine.Dispose();
                return;
            }

            double curUs = PositionUs;
            bool wasPlaying;
            lock (_audioStateLock)
            {
                lock (_lock)
                {
                    wasPlaying = _playing && !_buffering;
                    oldAudio = _audio;
                    _audio = req.NewEngine;
                    _needAudioAnchor = true;
                    _expectedAudioPtsUs = double.NaN;
                }

                FfShim.ffp_set_audio_output(_h, req.NewEngine.SampleRate, req.NewEngine.Channels);
                _audioScratch = new float[AudioScratchFrames * req.NewEngine.Channels];
                req.NewEngine.Seek(curUs);
                if (wasPlaying)
                    req.NewEngine.Play(curUs);
            }
        }
        catch
        {
        }
        finally
        {
            oldAudio?.Dispose();
            req.Done.Set();
        }
    }

    private void ProcessAudioSwitch(AudioSwitchRequest req)
    {
        bool ok = false;
        try
        {
            if (_audio is not null && _h != IntPtr.Zero)
            {
                int r = FfShim.ffp_select_audio(_h, req.StreamIndex);
                if (r >= 0)
                {
                    // The shim resets its resampler on a stream switch; re-apply
                    // the device output format before reading again.
                    FfShim.ffp_set_audio_output(_h, _audio.SampleRate, _audio.Channels);
                    _audioScratch = new float[AudioScratchFrames * _audio.Channels];
                    _audio.Reset();      // flush old-stream samples, keep the clock continuous
                    _needAudioAnchor = true;
                    _expectedAudioPtsUs = double.NaN;
                    _audioEof = false;
                    AudioStreamIndex = req.StreamIndex;

                    // Keep MediaInfo in sync with the newly selected track.
                    var stream = _streams.FirstOrDefault(s => s.Index == req.StreamIndex);
                    Info = Info.WithAudio(
                        stream?.Codec ?? "",
                        stream is { Channels: > 0 } ? stream.Channels : _audio.Channels,
                        stream is { SampleRate: > 0 } ? stream.SampleRate : _audio.SampleRate);
                    PumpAudio();
                    ok = true;
                }
            }
        }
        catch
        {
            ok = false;
        }
        finally
        {
            req.Success = ok;
            req.Done.Set();
        }
    }

    private void ProcessSubtitle(SubtitleRequest req)
    {
        bool ok = false;
        var events = new List<SubtitleEvent>();
        try
        {
            if (_h != IntPtr.Zero)
            {
                int r = FfShim.ffp_select_subtitle(_h, req.StreamIndex);
                if (r >= 0)
                {
                    ok = true;
                    if (req.StreamIndex >= 0)
                    {
                        int count = FfShim.ffp_subtitle_count(_h);
                        if (count > 0)
                        {
                            var buf = new byte[4096];
                            for (int i = 0; i < count; i++)
                            {
                                long start = 0, end = 0;
                                int got = 0;
                                for (int attempt = 0; attempt < 4; attempt++)
                                {
                                    got = FfShim.ffp_subtitle_event(_h, i, out start, out end, buf, buf.Length);
                                    if (got == 1) break;
                                    // 0 = out of range or buffer too small; grow and retry.
                                    if (buf.Length >= 1 << 20) break;
                                    buf = new byte[buf.Length * 4];
                                }
                                if (got != 1) continue;

                                string text = DecodeUtf8Z(buf).TrimEnd();
                                events.Add(new SubtitleEvent(start, end, text));
                            }
                            events.Sort((a, b) => a.StartUs.CompareTo(b.StartUs));
                        }
                    }

                    _subtitles = events;
                    SubtitleStreamIndex = req.StreamIndex;
                }
            }
        }
        catch
        {
            ok = false;
        }
        finally
        {
            req.Success = ok;
            req.Events = events;
            req.Done.Set();
        }
    }

    private static string DecodeUtf8Z(byte[] buffer)
    {
        int len = Array.IndexOf(buffer, (byte)0);
        if (len < 0) len = buffer.Length;
        return len == 0 ? "" : Encoding.UTF8.GetString(buffer, 0, len);
    }

    private void PromoteSlowSource()
    {
        if (_slowSource) return;
        _slowSource = true;
        _maxQueuedFrames = SlowMaxQueuedFrames;
        _audioTargetMs = SlowAudioTargetMs;
    }

    private void TryEnterBuffering()
    {
        if (!_slowSource || !_playing || _buffering || _stop) return;

        lock (_audioStateLock)
        {
            AudioEngine? audio;
            bool hasVideo;
            bool videoEof;
            bool audioEof;
            int frameCount;
            lock (_lock)
            {
                if (!_slowSource || !_playing || _buffering || _seekPending || _seekRequest >= 0 || _stop)
                    return;
                audio = _audio;
                hasVideo = _hasVideo;
                videoEof = _videoEof;
                audioEof = _audioEof;
                frameCount = _frames.Count;
            }

            bool videoStarved = !videoEof && hasVideo && frameCount == 0 && (audio is null || audio.BufferedMs < 60.0);
            bool audioOnlyStarved = !hasVideo && !audioEof && audio is not null && audio.BufferedMs < 40.0;
            if (!videoStarved && !audioOnlyStarved) return;

            double cur = PositionUs;
            lock (_lock)
            {
                if (!_slowSource || !_playing || _buffering || _seekPending || _seekRequest >= 0 || _stop)
                    return;
                if (hasVideo && (_videoEof || _frames.Count > 0))
                    return;
                if (!hasVideo && _audioEof)
                    return;

                _pausedUs = cur;
                _baseUs = cur;
                _clock.Stop();
                _buffering = true;
                audio = _audio;
                _audioEagainWhileFull = 0;
            }

            audio?.Pause(cur);
        }
    }

    private void TryExitBuffering(bool forceForFullVideoQueue = false)
    {
        if (!_buffering) return;

        lock (_audioStateLock)
        {
            AudioEngine? audio;
            bool hasVideo;
            bool videoEof;
            bool audioEof;
            int frameCount;
            int resumeFrames;
            int resumeAudioMs;
            lock (_lock)
            {
                if (!_buffering || !_playing || _seekPending || _seekRequest >= 0 || _stop)
                    return;
                audio = _audio;
                hasVideo = _hasVideo;
                videoEof = _videoEof;
                audioEof = _audioEof;
                frameCount = _frames.Count;
                resumeFrames = _rebufferResumeFrames;
                resumeAudioMs = _rebufferResumeAudioMs;
            }

            bool videoReady = !hasVideo || videoEof || frameCount >= resumeFrames;
            bool audioReady = audio is null || audioEof || audio.BufferedMs >= resumeAudioMs
                              || (forceForFullVideoQueue && hasVideo && frameCount >= _maxQueuedFrames);
            if (!videoReady || !audioReady) return;

            double resumeUs;
            lock (_lock)
            {
                if (!_buffering || !_playing || _seekPending || _seekRequest >= 0 || _stop)
                    return;
                _buffering = false;
                resumeUs = _pausedUs;
                _baseUs = resumeUs;
                _clock.Restart();
                audio = _audio;
                _audioEagainWhileFull = 0;
            }

            audio?.Play(resumeUs);
        }
    }

    private bool PumpAudio(bool measureLatency = false)
    {
        if (_audio is null || _audioEof || _audioScratch.Length == 0) return false;

        int targetMs = _audioTargetMs;
        float rate = _playbackRate;
        int maxReads = targetMs > 500 ? 32 : 16;
        if (rate > 1.2f)
            maxReads = Math.Clamp((int)Math.Ceiling((targetMs > 500 ? 24 : 12) * rate), targetMs > 500 ? 24 : 16, 40);

        int guard = 0;
        bool justLooped = false;
        while (_audio.BufferedMs < _audioTargetMs && guard++ < maxReads)
        {
            long t0 = measureLatency && !_slowSource ? Stopwatch.GetTimestamp() : 0;
            int got = FfShim.ffp_read_audio(_h, out _, _audioScratch, AudioScratchFrames);
            if (t0 != 0 && Stopwatch.GetElapsedTime(t0).TotalMilliseconds > SlowCallPromoteMs)
                PromoteSlowSource();

            if (got > 0)
            {
                bool wrappedAudioOnly = justLooped;
                justLooped = false;
                _audioReadErrors = 0;

                long audioPtsUs = FfShim.ffp_last_audio_pts_us(_h);
                if (!wrappedAudioOnly && audioPtsUs != -1 && audioPtsUs != long.MinValue && _audio.SampleRate > 0)
                {
                    double loopOffsetUs;
                    lock (_lock)
                        loopOffsetUs = _hasVideo ? _decodeLoopStartRawUs : 0.0;

                    double relPtsUs = (audioPtsUs - _startPtsUs) + loopOffsetUs;
                    double chunkDurUs = got * 1_000_000.0 / _audio.SampleRate;

                    if (_needAudioAnchor)
                    {
                        _audio.AnchorToPts(relPtsUs);
                        _needAudioAnchor = false;
                        _expectedAudioPtsUs = relPtsUs + chunkDurUs;
                    }
                    else if (!double.IsNaN(_expectedAudioPtsUs))
                    {
                        double driftUs = relPtsUs - _expectedAudioPtsUs;
                        if (Math.Abs(driftUs) > AudioDiscontinuityThresholdUs)
                            _audio.AnchorToPts(relPtsUs);
                        _expectedAudioPtsUs = relPtsUs + chunkDurUs;
                    }
                    else
                    {
                        _expectedAudioPtsUs = relPtsUs + chunkDurUs;
                    }
                }
                else if (wrappedAudioOnly)
                {
                    // Seamless audio-only loop: let the modulo clock continue uninterrupted.
                    _expectedAudioPtsUs = double.NaN;
                }

                _audio.Add(_audioScratch, got);
            }
            else if (got == 0)
            {
                // Audio-only gapless loop: seek back to 0:00 and keep appending
                // directly behind the final samples already in BufferedWaveProvider.
                if (!_hasVideo && _loopEnabled && _playing && !_seekPending && !_stop && !justLooped)
                {
                    if (FfShim.ffp_seek_us(_h, 0) >= 0)
                    {
                        justLooped = true;
                        _audioReadErrors = 0;
                        _audioEof = false;
                        continue;
                    }
                }

                _audioEof = true;
                break;
            }
            else if (got == AvErrorEagain)
            {
                // Audio demux cap hit (e.g. gap or sparse audio): yield to video decode.
                return true;
            }
            else
            {
                if (++_audioReadErrors >= 16)
                    _audioEof = true;
                break;
            }
        }
        return false;
    }

    private bool TryWrapVideoLoop(int expectedSeekGen)
    {
        lock (_lock)
        {
            if (_stop || !_playing || !_loopEnabled || _seekPending || _seekGen != expectedSeekGen)
                return false;
        }

        if (FfShim.ffp_seek_us(_h, _startPtsUs) < 0)
            return false;

        AudioEngine? audio;
        double rate;
        double baseUs;
        double fallbackElapsed;
        lock (_lock)
        {
            if (_stop || _seekGen != expectedSeekGen) return false;
            audio = _audio;
            rate = _playbackRate;
            baseUs = _baseUs;
            fallbackElapsed = _clock.Elapsed.TotalSeconds * 1_000_000.0;
        }

        double currentRawUs = audio is not null ? audio.PositionUs : baseUs + fallbackElapsed * rate;

        lock (_lock)
        {
            if (_stop || _seekGen != expectedSeekGen) return false;

            double lastEndUs = _lastDecodedPtsUs + (_lastDecodedDurUs > 0
                ? _lastDecodedDurUs
                : (Info.FrameDurationUs > 0 ? Info.FrameDurationUs : 33_333.3));
            double videoSpanUs = DurationUs > 0 ? Math.Max(DurationUs, lastEndUs) : lastEndUs;
            double videoWrapRawUs = _decodeLoopStartRawUs + videoSpanUs;

            double nextStartRawUs;
            if (audio is not null)
            {
                // BufferedMs is wall-time remaining in BufferedWaveProvider; scale by rate for media time.
                double bufferedMediaUs = audio.BufferedMs * 1000.0 * rate;
                double audioWrapRawUs = currentRawUs + bufferedMediaUs;
                nextStartRawUs = Math.Max(currentRawUs, audioWrapRawUs);
                if (audio.BufferedMs <= 1.0 && videoWrapRawUs > nextStartRawUs)
                    nextStartRawUs = videoWrapRawUs;
            }
            else
            {
                nextStartRawUs = Math.Max(currentRawUs, videoWrapRawUs);
            }

            _decodeLoopIndex++;
            _decodeLoopStartRawUs = nextStartRawUs;
            _pendingLoopStarts.Enqueue(new LoopBoundary(_decodeLoopIndex, nextStartRawUs));
            _decodedFramesInLoop = 0;
            _lastDecodedPtsUs = 0;
            _lastDecodedDurUs = 0;
            _videoEof = false;
            _audioEof = false;
            _expectedAudioPtsUs = double.NaN;
            _audioReadErrors = 0;
            _audioEagainWhileFull = 0;
            Monitor.PulseAll(_lock);
        }

        // Immediately append audio from 0:00 behind the previous loop's tail.
        PumpAudio(measureLatency: true);
        TryExitBuffering();
        return true;
    }

    private void AdvanceActiveLoopLocked(double rawPos)
    {
        while (_pendingLoopStarts.Count > 0 && rawPos >= _pendingLoopStarts.Peek().StartRawUs)
        {
            var next = _pendingLoopStarts.Dequeue();
            _activeLoopIndex = next.LoopIndex;
            _activeLoopStartRawUs = next.StartRawUs;
        }
    }

    private void ShiftLoopBoundariesLocked(double offsetUs)
    {
        if (Math.Abs(offsetUs) < 1e-6) return;
        int count = _pendingLoopStarts.Count;
        for (int i = 0; i < count; i++)
        {
            var b = _pendingLoopStarts.Dequeue();
            _pendingLoopStarts.Enqueue(new LoopBoundary(b.LoopIndex, b.StartRawUs - offsetUs));
        }
        _decodeLoopStartRawUs -= offsetUs;
        _activeLoopStartRawUs = 0;
    }

    private void ResetLoopStateLocked()
    {
        _pendingLoopStarts.Clear();
        _decodeLoopIndex = 0;
        _activeLoopIndex = 0;
        _activeLoopStartRawUs = 0;
        _decodeLoopStartRawUs = 0;
        _lastDecodedPtsUs = 0;
        _lastDecodedDurUs = 0;
        _decodedFramesInLoop = 0;
    }

    /// <summary>Returns a consumed VideoFrame back to the bounded pool to avoid LOH churn.</summary>
    public void ReturnFrame(VideoFrame? frame)
    {
        if (frame is null || _stop) return;
        lock (_poolLock)
        {
            if (_framePool.Count < _maxQueuedFrames + 4)
                _framePool.Push(frame);
        }
    }

    private VideoFrame RentAndCopyFrame(in FfShim.Frame f)
    {
        VideoFrame? reused = null;
        lock (_poolLock)
        {
            if (_framePool.Count > 0)
                reused = _framePool.Pop();
        }
        CopyFrameInto(ref reused, f);
        return reused!;
    }

    private void EnqueueFrame(VideoFrame frame, int expectedSeekGen, int loopIndex)
    {
        bool rejected = false;
        lock (_lock)
        {
            if (_stop || _seekGen != expectedSeekGen)
            {
                rejected = true;
            }
            else
            {
                if (_frames.Count == 0 || (loopIndex == _decodeLoopIndex && frame.PtsUs > _maxQueuedPtsUs))
                    _maxQueuedPtsUs = frame.PtsUs;
                if (loopIndex == _decodeLoopIndex)
                {
                    _decodedFramesInLoop++;
                    if (frame.PtsUs >= _lastDecodedPtsUs)
                    {
                        _lastDecodedPtsUs = frame.PtsUs;
                        if (frame.DurationUs > 0) _lastDecodedDurUs = frame.DurationUs;
                    }
                }
                _frames.Enqueue(new QueuedFrame(frame, loopIndex));
                Monitor.PulseAll(_lock);
            }
        }
        if (rejected) ReturnFrame(frame);
    }

    private void DropQueued()
    {
        List<VideoFrame>? dropped = null;
        lock (_lock)
        {
            if (_frames.Count > 0)
            {
                dropped = new List<VideoFrame>(_frames.Count);
                while (_frames.Count > 0)
                    dropped.Add(_frames.Dequeue().Frame);
            }
            _maxQueuedPtsUs = 0;
            ResetLoopStateLocked();
            Monitor.PulseAll(_lock);
        }
        if (dropped is not null)
        {
            for (int i = 0; i < dropped.Count; i++)
                ReturnFrame(dropped[i]);
        }
    }

    private unsafe void CopyFrameInto(ref VideoFrame? target, in FfShim.Frame f)
    {
        bool packedRgba = f.Layout == 1;
        int planeCount = Math.Max(1, f.PlaneCount);
        int planes = packedRgba ? 1 : planeCount;

        if (target is null ||
            target.Width != f.Width ||
            target.Height != f.Height ||
            target.Layout != f.Layout ||
            target.Depth != f.Depth ||
            target.Planes.Length != planes ||
            target.AlphaPlaneSlot != f.AlphaPlane)
        {
            target = CopyFrame(f);
            return;
        }

        target.HasAlpha = f.HasAlpha != 0;
        target.ColorSpace = f.ColorSpace;
        target.ColorRange = f.ColorRange;
        target.ColorPrimaries = f.ColorPrimaries;
        target.ColorTrc = f.ColorTrc;
        target.PtsUs = f.PtsUs - _startPtsUs;
        target.DurationUs = f.DurationUs;
        target.KeyFrame = f.KeyFrame;
        target.PlaneCount = planeCount;
        target.Hw = f.Hw != 0;

        int bytesPerSample = f.Depth > 8 ? 2 : 1;
        int bytesPerPixel = packedRgba ? 4 : bytesPerSample;

        for (int p = 0; p < planes; p++)
        {
            int pw, ph;
            if (packedRgba || p == 0 || p == f.AlphaPlane)
            {
                pw = f.Width;
                ph = f.Height;
            }
            else
            {
                int sw = Math.Max(1, f.SubsampleW);
                int sh = Math.Max(1, f.SubsampleH);
                pw = (f.Width + sw - 1) / sw;
                ph = (f.Height + sh - 1) / sh;
            }

            int pitch = pw * (f.Layout == 3 && p == 1 ? bytesPerPixel * 2 : bytesPerPixel);
            int need = pitch * ph;
            if (target.Planes[p].Length != need)
            {
                target = CopyFrame(f);
                return;
            }

            var buffer = target.Planes[p];
            int linesize = f.Linesize[p];
            long src = f.Data[p];
            CopyPlaneFast(src, linesize, buffer, pitch, ph);

            target.RowPitch[p] = pitch;
            target.PlaneWidth[p] = pw;
            target.PlaneHeight[p] = ph;
        }
    }

    private static unsafe void CopyPlaneFast(long src, int linesize, byte[] buffer, int pitch, int ph)
    {
        int need = pitch * ph;
        if (src == 0)
        {
            Array.Clear(buffer, 0, need);
            return;
        }

        fixed (byte* dstBase = buffer)
        {
            if (linesize == pitch)
            {
                Buffer.MemoryCopy((void*)src, dstBase, need, need);
            }
            else if (linesize < 0)
            {
                long stride = -(long)linesize;
                for (int y = 0; y < ph; y++)
                    Buffer.MemoryCopy((void*)(src + (long)(ph - 1 - y) * stride), dstBase + (long)y * pitch, pitch, pitch);
            }
            else
            {
                for (int y = 0; y < ph; y++)
                    Buffer.MemoryCopy((void*)(src + (long)y * linesize), dstBase + (long)y * pitch, pitch, pitch);
            }
        }
    }

    private unsafe VideoFrame CopyFrame(in FfShim.Frame f)
    {
        var vf = new VideoFrame
        {
            Width = f.Width,
            Height = f.Height,
            Layout = f.Layout,
            Depth = f.Depth,
            HasAlpha = f.HasAlpha != 0,
            ColorSpace = f.ColorSpace,
            ColorRange = f.ColorRange,
            ColorPrimaries = f.ColorPrimaries,
            ColorTrc = f.ColorTrc,
            PtsUs = f.PtsUs - _startPtsUs,
            DurationUs = f.DurationUs,
            KeyFrame = f.KeyFrame,
            PlaneCount = Math.Max(1, f.PlaneCount),
            Hw = f.Hw != 0,
        };

        bool packedRgba = f.Layout == 1;
        int planes = packedRgba ? 1 : vf.PlaneCount;
        int bytesPerSample = f.Depth > 8 ? 2 : 1;
        int bytesPerPixel = packedRgba ? 4 : bytesPerSample;

        vf.Planes = new byte[planes][];
        vf.RowPitch = new int[planes];
        vf.PlaneWidth = new int[planes];
        vf.PlaneHeight = new int[planes];
        vf.AlphaPlaneSlot = f.AlphaPlane;

        for (int p = 0; p < planes; p++)
        {
            int pw, ph;
            if (packedRgba)
            {
                pw = f.Width;
                ph = f.Height;
            }
            else if (p == 0 || p == f.AlphaPlane)
            {
                pw = f.Width;
                ph = f.Height;
            }
            else
            {
                int sw = Math.Max(1, f.SubsampleW);
                int sh = Math.Max(1, f.SubsampleH);
                pw = (f.Width + sw - 1) / sw;
                ph = (f.Height + sh - 1) / sh;
            }

            int pitch = pw * (f.Layout == 3 && p == 1 ? bytesPerPixel * 2 : bytesPerPixel);
            var buffer = new byte[pitch * ph];
            int linesize = f.Linesize[p];
            long src = f.Data[p];

            CopyPlaneFast(src, linesize, buffer, pitch, ph);

            vf.Planes[p] = buffer;
            vf.RowPitch[p] = pitch;
            vf.PlaneWidth[p] = pw;
            vf.PlaneHeight[p] = ph;
        }

        vf.AlphaPlaneSlot = f.AlphaPlane;
        return vf;
    }

    public void SetVolume(float volume)
    {
        float clamped = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 3f) : 0f;
        _volume = clamped;
        _audio?.SetVolume(clamped);
    }

    public void SetLoudnessNormalization(float strength)
    {
        float clamped = float.IsFinite(strength) ? Math.Clamp(strength, 0f, 1f) : 0f;
        _loudnessStrength = clamped;
        _audio?.SetLoudnessNormalization(clamped);
    }

    public float LoudnessNormalizationStrength => _loudnessStrength;

    public void Dispose()
    {
        _stop = true;
        _playing = false;
        _buffering = false;
        lock (_lock)
        {
            _seekPending = false;
            Monitor.PulseAll(_lock);
        }
        try { _thread?.Join(1000); } catch { }
        _thread = null;

        // Fail any requests the decode thread never got to process.
        lock (_lock)
        {
            if (_audioSwitchRequest is { } a)
            {
                _audioSwitchRequest = null;
                a.Success = false;
                a.Done.Set();
            }
            if (_audioDeviceSwitchRequest is { } d)
            {
                _audioDeviceSwitchRequest = null;
                d.NewEngine.Dispose();
                d.Done.Set();
            }
            if (_subtitleRequest is { } s)
            {
                _subtitleRequest = null;
                s.Success = false;
                s.Done.Set();
            }
        }

        if (_h != IntPtr.Zero)
        {
            FfShim.ffp_destroy(_h);
            _h = IntPtr.Zero;
        }

        lock (_lock)
        {
            _frames.Clear();
            _maxQueuedPtsUs = 0;
            ResetLoopStateLocked();
        }
        lock (_poolLock)
        {
            _framePool.Clear();
        }
        _audio?.Dispose();
        _audio = null;
        try { GCSettings.LatencyMode = GCLatencyMode.Interactive; } catch { }
    }
}
