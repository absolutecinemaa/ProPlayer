namespace ProPlayer.Media;

/// <summary>A decoded, CPU-side frame. Planes are tightly packed copies owned by us.</summary>
public sealed class VideoFrame
{
    public byte[][] Planes = [];
    public int[] RowPitch = [];
    public int[] PlaneWidth = [];
    public int[] PlaneHeight = [];

    public int Width;
    public int Height;
    public int Layout;          // 0 = planar YUV/gray, 1 = packed RGBA8
    public int Depth;           // 8, 10, 12, 16
    public bool HasAlpha;
    public int PlaneCount;

    public int ColorSpace;
    public int ColorRange;
    public int ColorPrimaries;
    public int ColorTrc;

    public long PtsUs;          // relative to the first frame
    public long DurationUs;
    public int KeyFrame;
    public int AlphaPlaneSlot = -1;
    public bool Hw;
}
