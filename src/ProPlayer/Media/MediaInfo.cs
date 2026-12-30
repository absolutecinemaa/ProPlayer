namespace ProPlayer.Media;

/// <summary>
/// One stream in the container (video, audio or subtitle), as exposed by
/// <see cref="VideoPlayer.Streams"/>.
/// </summary>
public sealed class MediaStream
{
    /// <summary>AV stream index (pass to VideoPlayer.SelectAudio / SelectSubtitle).</summary>
    public int Index { get; init; }
    /// <summary>0 = video, 1 = audio, 2 = subtitle.</summary>
    public int Type { get; init; }
    public int Channels { get; init; }
    public int SampleRate { get; init; }
    public int Bits { get; init; }
    public bool IsDefault { get; init; }
    public string Codec { get; init; } = "";
    public string Language { get; init; } = "";
    public string Title { get; init; } = "";

    public bool IsVideo => Type == 0;
    public bool IsAudio => Type == 1;
    public bool IsSubtitle => Type == 2;

    public string TypeName => Type switch
    {
        0 => "Видео",
        1 => "Аудио",
        2 => "Субтитры",
        _ => "Другое",
    };

    /// <summary>One-line label for track menus, e.g. "AC-3 · 6 ch · 48 kHz · rus".</summary>
    public string DisplayName
    {
        get
        {
            var parts = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(Title)) parts.Add(Title.Trim());
            else if (!string.IsNullOrWhiteSpace(Codec)) parts.Add(Codec.Trim().ToUpperInvariant());

            if (IsAudio)
            {
                if (Channels > 0) parts.Add(Channels == 1 ? "моно" : Channels == 2 ? "стерео" : $"{Channels} ch");
                if (SampleRate > 0) parts.Add($"{SampleRate / 1000.0:0.###} kHz");
            }

            if (!string.IsNullOrWhiteSpace(Language)) parts.Add(Language.Trim());
            if (IsDefault) parts.Add("по умолчанию");
            return parts.Count > 0 ? string.Join(" · ", parts) : TypeName;
        }
    }
}

/// <summary>A parsed text subtitle event; interval is [StartUs, EndUs).</summary>
public sealed record SubtitleEvent(long StartUs, long EndUs, string Text);

public sealed class MediaInfo
{
    public int Width { get; init; }
    public int Height { get; init; }
    public double Fps { get; init; }
    public long DurationUs { get; init; }
    public long FrameCount { get; init; }
    public string Codec { get; init; } = "";
    public string Format { get; init; } = "";
    public int BitDepth { get; init; }
    public bool HasAlpha { get; init; }
    public int Rotation { get; init; }
    public bool IsHdr { get; init; }
    public bool Interlaced { get; init; }
    public int ColorSpace { get; init; }
    public int ColorRange { get; init; }
    public int ColorPrimaries { get; init; }
    public int ColorTrc { get; init; }
    public int AudioStreams { get; init; }
    public bool HardwareDecode { get; init; }

    /// <summary>False for audio-only files (no decodable video stream).</summary>
    public bool HasVideo { get; init; } = true;

    /// <summary>Codec of the default/active audio stream (e.g. "flac", "aac").</summary>
    public string AudioCodec { get; init; } = "";
    public int AudioChannels { get; init; }
    public int AudioSampleRate { get; init; }
    public string CameraType { get; init; } = "";

    /// <summary>Width/height as they should be shown (rotation applied).</summary>
    public int DisplayWidth => (Rotation is 90 or 270) ? Height : Width;
    public int DisplayHeight => (Rotation is 90 or 270) ? Width : Height;

    public double FrameDurationUs => Fps > 0.001 ? 1_000_000.0 / Fps : 40_000.0;

    public string ShortLabel
    {
        get
        {
            if (!HasVideo)
            {
                var acodec = FormatAudioCodec(AudioCodec);
                var parts = new List<string>(3);
                if (acodec.Length > 0) parts.Add(acodec);
                if (AudioSampleRate > 0) parts.Add($"{AudioSampleRate / 1000.0:0.###} kHz");
                if (AudioChannels > 0) parts.Add($"{AudioChannels} ch");
                return parts.Count > 0 ? string.Join(" · ", parts) : "Аудио";
            }

            var codec = Codec.ToUpperInvariant();
            if (codec == "PRORES" && HasAlpha) codec = "ProRes 4444";
            else if (codec == "PRORES") codec = "ProRes";
            else if (codec == "DNXHD") codec = "DNxHR";
            else if (codec.StartsWith("HEVC")) codec = "HEVC";
            else if (codec.StartsWith("H264")) codec = "H.264";

            var bits = BitDepth > 8 ? $" {BitDepth}-bit" : "";
            var alpha = HasAlpha ? " · ALPHA" : "";
            var hw = HardwareDecode ? " · HW" : "";
            return $"{codec}{bits} · {Width}×{Height} · {Fps:0.##} fps{alpha}{hw}";
        }
    }

    /// <summary>Copy of this info with the active audio track's fields replaced.</summary>
    internal MediaInfo WithAudio(string codec, int channels, int sampleRate) => new()
    {
        Width = Width,
        Height = Height,
        Fps = Fps,
        DurationUs = DurationUs,
        FrameCount = FrameCount,
        Codec = Codec,
        Format = Format,
        BitDepth = BitDepth,
        HasAlpha = HasAlpha,
        Rotation = Rotation,
        IsHdr = IsHdr,
        Interlaced = Interlaced,
        ColorSpace = ColorSpace,
        ColorRange = ColorRange,
        ColorPrimaries = ColorPrimaries,
        ColorTrc = ColorTrc,
        AudioStreams = AudioStreams,
        HardwareDecode = HardwareDecode,
        HasVideo = HasVideo,
        AudioCodec = codec,
        AudioChannels = channels,
        AudioSampleRate = sampleRate,
        CameraType = CameraType,
    };

    private static string FormatAudioCodec(string? codec)
    {
        var c = (codec ?? "").Trim().ToUpperInvariant();
        if (c.Length == 0) return "";
        return c switch
        {
            "OPUS" => "Opus",
            "VORBIS" => "Vorbis",
            "AC3" => "AC-3",
            "EAC3" => "E-AC-3",
            "PCM_S16LE" or "PCM_S24LE" or "PCM_S32LE" or "PCM_F32LE" or "PCM_S16BE" or "PCM_S24BE" or "PCM" => "PCM",
            _ => c,
        };
    }
}
