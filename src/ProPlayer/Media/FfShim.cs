using System.Runtime.InteropServices;

namespace ProPlayer.Media;

/// <summary>Raw P/Invoke surface of ffshim.dll. Structures mirror ffshim.h exactly.</summary>
internal static unsafe class FfShim
{
    private const string Dll = "ffshim.dll";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct Info
    {
        public int Width;
        public int Height;
        public int PixFmt;
        public int BitDepth;
        public int HasAlpha;
        public int ColorSpace;
        public int ColorRange;
        public int ColorPrimaries;
        public int ColorTrc;
        public int IsHdr;
        public int Rotation;
        public int Interlaced;
        public int NbVideoStreams;
        public int NbAudioStreams;
        public double Fps;
        public long DurationUs;
        public long StartTimeUs;
        public long FrameCount;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Codec;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Format;
        public int Hw;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct FfpStreamInfo
    {
        public int Index;
        public int Type;            // 0 = video, 1 = audio, 2 = subtitle
        public int Channels;
        public int SampleRate;
        public int Bits;
        public int IsDefault;
        public fixed byte Codec[32];
        public fixed byte Language[16];
        public fixed byte Title[64];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Frame
    {
        public fixed long Data[4];
        public fixed int Linesize[4];
        public int Width;
        public int Height;
        public int PixFmt;
        public int KeyFrame;
        public int ColorSpace;
        public int ColorRange;
        public int ColorPrimaries;
        public int ColorTrc;
        public long PtsUs;
        public long DurationUs;
        public int Layout;
        public int PlaneCount;
        public int SubsampleW;
        public int SubsampleH;
        public int Depth;
        public int HasAlpha;
        public int AlphaPlane;
        public int Hw;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AudioFormat
    {
        public int SampleRate;
        public int Channels;
        public int IsFloat;
        public int Reserved;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ffp_create();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ffp_destroy(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_open(IntPtr h, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int hw);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_open_audio_only(IntPtr h, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void ffp_close(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_get_info(IntPtr h, out Info info);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr ffp_last_error(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_next_frame(IntPtr h, out Frame frame);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_seek_us(IntPtr h, long us);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_read_audio(IntPtr h, out AudioFormat fmt, float[] buffer, int maxFrames);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern long ffp_last_audio_pts_us(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_set_audio_output(IntPtr h, int sampleRate, int channels);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern unsafe int ffp_grab_bgra(IntPtr h, long us, int outW, int outH, byte* outPtr);

    // ---- Streams / track selection / subtitles --------------------------------

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_stream_count(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_get_stream_info(IntPtr h, int n, out FfpStreamInfo info);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_select_audio(IntPtr h, int streamIndex);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_select_subtitle(IntPtr h, int streamIndex);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_subtitle_count(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_subtitle_event(IntPtr h, int n, out long startUs, out long endUs,
        [Out] byte[] buffer, int outSize);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_has_video(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_read_attached_pic(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr output, int maxBytes);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_read_embedded_markers(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr output, int maxBytes);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int ffp_embed_markers(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string srcPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string tmpPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string markersJson,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string chaptersSpec);

    public static unsafe string? ReadEmbeddedMarkers(string path)
    {
        try
        {
            int size = ffp_read_embedded_markers(path, IntPtr.Zero, 0);
            if (size <= 0 || size > 4 * 1024 * 1024) return null;
            byte[] buf = new byte[size + 1];
            fixed (byte* p = buf)
            {
                int copied = ffp_read_embedded_markers(path, (IntPtr)p, buf.Length);
                if (copied <= 0) return null;
                int actual = Math.Min(copied, size);
                return System.Text.Encoding.UTF8.GetString(buf, 0, actual);
            }
        }
        catch
        {
            return null;
        }
    }

    public static bool EmbedMarkers(string srcPath, string tmpPath, string markersJson, string chaptersSpec)
    {
        try
        {
            return ffp_embed_markers(srcPath, tmpPath, markersJson ?? "", chaptersSpec ?? "") >= 0;
        }
        catch
        {
            return false;
        }
    }

    public static unsafe byte[]? ReadAttachedPic(string path)
    {
        try
        {
            int size = ffp_read_attached_pic(path, IntPtr.Zero, 0);
            if (size <= 0 || size > 32 * 1024 * 1024) return null;
            byte[] buf = new byte[size];
            fixed (byte* p = buf)
            {
                int copied = ffp_read_attached_pic(path, (IntPtr)p, size);
                return copied > 0 ? buf : null;
            }
        }
        catch
        {
            return null;
        }
    }

    public static string ErrorText(IntPtr h)
    {
        var p = ffp_last_error(h);
        return p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";
    }
}

/// <summary>Managed convenience record mirroring FFPStreamInfo.</summary>
public sealed record StreamInfo
{
    public int Index { get; init; }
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

    internal static unsafe StreamInfo FromRaw(FfShim.FfpStreamInfo raw)
    {
        static string Decode(byte* p, int max)
        {
            int n = 0;
            while (n < max && p[n] != 0) n++;
            return System.Text.Encoding.UTF8.GetString(p, n);
        }

        return new()
        {
            Index = raw.Index,
            Type = raw.Type,
            Channels = raw.Channels,
            SampleRate = raw.SampleRate,
            Bits = raw.Bits,
            IsDefault = raw.IsDefault != 0,
            Codec = Decode(raw.Codec, 32),
            Language = Decode(raw.Language, 16),
            Title = Decode(raw.Title, 64),
        };
    }

    public MediaStream ToMediaStream() => new()
    {
        Index = Index,
        Type = Type,
        Channels = Channels,
        SampleRate = SampleRate,
        Bits = Bits,
        IsDefault = IsDefault,
        Codec = Codec,
        Language = Language,
        Title = Title,
    };
}
