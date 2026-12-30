using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ProPlayer.Media;

/// <summary>
/// A 3D color lookup table stored as tightly packed RGBA float32 texels
/// (R fastest, then G, then B) matching both the Adobe/Iridas .cube layout
/// and D3D11 Texture3D slice layout.
/// </summary>
public sealed class Lut3D
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Size { get; init; }

    /// <summary>
    /// <c>Size * Size * Size * 4</c> floats laid out as <c>(R, G, B, 1.0f)</c>
    /// with R varying fastest, then G, then B.
    /// </summary>
    public float[] Data { get; init; } = Array.Empty<float>();

    public Vector3 DomainMin { get; init; } = Vector3.Zero;
    public Vector3 DomainMax { get; init; } = Vector3.One;
}

/// <summary>
/// Parses Adobe/Iridas .cube LUT files, generates analytical camera-log / HDR / RAW
/// conversion 3D LUTs lazily, detects recommended LUTs from sidecar metadata or codec
/// tags, and applies 3D LUTs on CPU BGRA8 buffers for screenshots.
/// </summary>
public static partial class LutEngine
{
    private const int BuiltInSize = 33;
    private const int MinLut3DSize = 2;
    private const int MaxLut3DSize = 65;
    private const int MinLut1DSize = 2;
    private const int MaxLut1DSize = 65536;
    private const long MaxSidecarXmlBytes = 2L * 1024 * 1024;

    private static readonly (string Id, string Name)[] BuiltInDefinitions =
    [
        ("slog3", "Sony S-Log3 / S-Gamut3.Cine → Rec.709"),
        ("slog2", "Sony S-Log2 / S-Gamut → Rec.709"),
        ("clog3", "Canon C-Log3 → Rec.709"),
        ("logc3", "ARRI LogC3 → Rec.709"),
        ("vlog", "Panasonic V-Log → Rec.709"),
        ("bmd5", "Blackmagic Film Gen5 → Rec.709"),
        ("pq709", "HDR PQ (ST.2084) → Rec.709"),
        ("hlg709", "HDR HLG → Rec.709"),
        ("raw_srgb", "RAW Linear → sRGB"),
    ];

    private static readonly ConcurrentDictionary<string, Lut3D> BuiltInCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ordered list of built-in conversion LUT identifiers and display names.</summary>
    public static IReadOnlyList<(string Id, string Name)> BuiltInList => BuiltInDefinitions;

    /// <summary>Alias for <see cref="BuiltInList"/>; preset data itself is generated lazily on demand.</summary>
    public static IReadOnlyList<(string Id, string Name)> BuiltInPresets => BuiltInDefinitions;

    // Exact D65 primary-derived RGB → Rec.709 linear 3×3 matrices (row-major).
    private readonly record struct Matrix3x3(
        float M00, float M01, float M02,
        float M10, float M11, float M12,
        float M20, float M21, float M22)
    {
        public Vector3 Transform(Vector3 v) => new(
            M00 * v.X + M01 * v.Y + M02 * v.Z,
            M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);
    }

    // Sony S-Gamut3.Cine: R(0.766,0.275), G(0.225,0.800), B(0.089,-0.087), W(D65)
    private static readonly Matrix3x3 SGamut3CineToRec709 = new(
         1.626947f, -0.540139f, -0.086809f,
        -0.178516f,  1.417941f, -0.239425f,
        -0.044436f, -0.195920f,  1.240356f);

    // Sony S-Gamut: R(0.730,0.280), G(0.140,0.855), B(0.100,-0.050), W(D65)
    private static readonly Matrix3x3 SGamutToRec709 = new(
         1.877915f, -0.794169f, -0.083746f,
        -0.176807f,  1.351000f, -0.174193f,
        -0.026201f, -0.148422f,  1.174623f);

    // Canon Cinema Gamut: R(0.740,0.270), G(0.170,1.140), B(0.080,-0.100), W(D65)
    private static readonly Matrix3x3 CanonCinemaGamutToRec709 = new(
         1.923861f, -0.798761f, -0.125101f,
        -0.204311f,  1.495899f, -0.291588f,
        -0.023685f, -0.420127f,  1.443812f);

    // ARRI Wide Gamut 3: R(0.684,0.313), G(0.221,0.848), B(0.0861,-0.102), W(D65)
    private static readonly Matrix3x3 Awg3ToRec709 = new(
         1.617523f, -0.537287f, -0.080237f,
        -0.070573f,  1.334613f, -0.264040f,
        -0.021102f, -0.226954f,  1.248056f);

    // Panasonic V-Gamut: R(0.730,0.280), G(0.165,0.840), B(0.100,-0.030), W(D65)
    private static readonly Matrix3x3 VGamutToRec709 = new(
         1.806576f, -0.695697f, -0.110879f,
        -0.170090f,  1.305955f, -0.135865f,
        -0.025206f, -0.154468f,  1.179674f);

    // Blackmagic Wide Gamut (Gen 5): R(0.7177215,0.3171181), G(0.2280410,0.8615690), B(0.1005841,-0.0820452), W(D65)
    private static readonly Matrix3x3 BmdWgToRec709 = new(
         1.568445f, -0.522716f, -0.045729f,
        -0.086361f,  1.344976f, -0.258615f,
        -0.052043f, -0.249147f,  1.301189f);

    // ITU-R BT.2020: R(0.708,0.292), G(0.170,0.797), B(0.131,0.046), W(D65)
    private static readonly Matrix3x3 Bt2020ToRec709 = new(
         1.660491f, -0.587641f, -0.072850f,
        -0.124550f,  1.132900f, -0.008349f,
        -0.018151f, -0.100579f,  1.118730f);

    /// <summary>Returns a lazily generated and cached built-in LUT, or null if the ID is unknown.</summary>
    public static Lut3D? GetBuiltIn(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        string key = id.Trim().ToLowerInvariant();
        if (BuiltInCache.TryGetValue(key, out Lut3D? cached))
            return cached;

        Lut3D? created = key switch
        {
            "slog3" => Generate("slog3", "Sony S-Log3 / S-Gamut3.Cine → Rec.709", EvalSLog3),
            "slog2" => Generate("slog2", "Sony S-Log2 / S-Gamut → Rec.709", EvalSLog2),
            "clog3" => Generate("clog3", "Canon C-Log3 → Rec.709", EvalCLog3),
            "logc3" => Generate("logc3", "ARRI LogC3 → Rec.709", EvalLogC3),
            "vlog" => Generate("vlog", "Panasonic V-Log → Rec.709", EvalVLog),
            "bmd5" => Generate("bmd5", "Blackmagic Film Gen5 → Rec.709", EvalBmdGen5),
            "pq709" => Generate("pq709", "HDR PQ (ST.2084) → Rec.709", EvalPq709),
            "hlg709" => Generate("hlg709", "HDR HLG → Rec.709", EvalHlg709),
            "raw_srgb" => Generate("raw_srgb", "RAW Linear → sRGB", EvalRawSrgb),
            _ => null,
        };

        if (created is null)
            return null;

        return BuiltInCache.GetOrAdd(key, created);
    }

    /// <summary>
    /// Parses a standard Iridas/Adobe <c>.cube</c> LUT file (3D sizes 2..65, or 1D fallback
    /// baked into a 33³ 3D LUT). Throws <see cref="InvalidDataException"/> on malformed data.
    /// </summary>
    public static Lut3D LoadCube(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("LUT file path is empty.", nameof(path));

        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"LUT file not found: {fullPath}", fullPath);

        string title = "";
        int size3D = 0;
        int size1D = 0;
        Vector3 domainMin = Vector3.Zero;
        Vector3 domainMax = Vector3.One;
        float[]? data = null;
        int floatCount = 0;
        int expectedTriplets = 0;
        bool is1D = false;

        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        int lineNo = 0;
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            lineNo++;
            string line = StripCubeComment(rawLine).Trim();
            if (line.Length == 0)
                continue;

            char first = line[0];
            bool looksNumeric = char.IsDigit(first) || first == '-' || first == '+' || first == '.';
            if (!looksNumeric)
            {
                if (TryMatchKeyword(line, "TITLE", out string titleArg))
                {
                    title = Unquote(titleArg);
                    continue;
                }

                if (TryMatchKeyword(line, "LUT_3D_SIZE", out string size3DArg))
                {
                    if (size1D > 0)
                        throw new InvalidDataException($"LUT file contains both LUT_1D_SIZE and LUT_3D_SIZE (line {lineNo}).");
                    if (!int.TryParse(size3DArg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSize) ||
                        parsedSize < MinLut3DSize || parsedSize > MaxLut3DSize)
                    {
                        throw new InvalidDataException($"Invalid LUT_3D_SIZE '{size3DArg}' (expected {MinLut3DSize}..{MaxLut3DSize}, line {lineNo}).");
                    }
                    if (data is not null)
                        throw new InvalidDataException($"Duplicate LUT_3D_SIZE directive (line {lineNo}).");

                    size3D = parsedSize;
                    expectedTriplets = parsedSize * parsedSize * parsedSize;
                    data = new float[expectedTriplets * 4];
                    is1D = false;
                    continue;
                }

                if (TryMatchKeyword(line, "LUT_1D_SIZE", out string size1DArg))
                {
                    if (size3D > 0)
                        throw new InvalidDataException($"LUT file contains both LUT_3D_SIZE and LUT_1D_SIZE (line {lineNo}).");
                    if (!int.TryParse(size1DArg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSize) ||
                        parsedSize < MinLut1DSize || parsedSize > MaxLut1DSize)
                    {
                        throw new InvalidDataException($"Invalid LUT_1D_SIZE '{size1DArg}' (expected {MinLut1DSize}..{MaxLut1DSize}, line {lineNo}).");
                    }
                    if (data is not null)
                        throw new InvalidDataException($"Duplicate LUT_1D_SIZE directive (line {lineNo}).");

                    size1D = parsedSize;
                    expectedTriplets = parsedSize;
                    data = new float[expectedTriplets * 3];
                    is1D = true;
                    continue;
                }

                if (TryMatchKeyword(line, "DOMAIN_MIN", out string minArg))
                {
                    domainMin = ParseVector3(minArg, "DOMAIN_MIN", lineNo);
                    continue;
                }

                if (TryMatchKeyword(line, "DOMAIN_MAX", out string maxArg))
                {
                    domainMax = ParseVector3(maxArg, "DOMAIN_MAX", lineNo);
                    continue;
                }

                bool isRange = TryMatchKeyword(line, "LUT_3D_INPUT_RANGE", out string rangeArg);
                if (!isRange)
                    isRange = TryMatchKeyword(line, "LUT_1D_INPUT_RANGE", out rangeArg);
                if (isRange)
                {
                    var (minVal, maxVal) = ParseRangePair(rangeArg, lineNo);
                    domainMin = new Vector3(minVal);
                    domainMax = new Vector3(maxVal);
                    continue;
                }

                // Ignore benign metadata keywords such as LUT_IN_VIDEO_RANGE.
                if (IsKnownHeaderKeyword(line))
                    continue;

                throw new InvalidDataException($"Unrecognized .cube directive on line {lineNo}: '{line}'.");
            }

            if (data is null)
                throw new InvalidDataException($"LUT data appeared before LUT_3D_SIZE / LUT_1D_SIZE (line {lineNo}).");

            int stride = is1D ? 3 : 4;
            int maxFloats = expectedTriplets * stride;
            if (floatCount >= maxFloats)
                throw new InvalidDataException($"LUT file has more entries than expected ({expectedTriplets}, line {lineNo}).");

            ParseRgbTriplet(line, lineNo, out float r, out float g, out float b);
            data[floatCount++] = r;
            data[floatCount++] = g;
            data[floatCount++] = b;
            if (!is1D)
                data[floatCount++] = 1.0f;
        }

        if (data is null)
            throw new InvalidDataException("LUT file does not declare LUT_3D_SIZE or LUT_1D_SIZE.");

        if (domainMax.X <= domainMin.X || domainMax.Y <= domainMin.Y || domainMax.Z <= domainMin.Z)
            throw new InvalidDataException($"Invalid LUT domain: DOMAIN_MAX ({domainMax}) must be greater than DOMAIN_MIN ({domainMin}).");

        int expectedFloats = expectedTriplets * (is1D ? 3 : 4);
        if (floatCount != expectedFloats)
            throw new InvalidDataException($"LUT file has {floatCount / (is1D ? 3 : 4)} entries, expected {expectedTriplets}.");

        string displayName = !string.IsNullOrWhiteSpace(title)
            ? title
            : Path.GetFileNameWithoutExtension(fullPath);

        if (is1D)
            data = Bake1DTo3D(data, size1D, BuiltInSize);

        return new Lut3D
        {
            Id = "custom:" + fullPath,
            Name = displayName,
            Size = is1D ? BuiltInSize : size3D,
            Data = data,
            DomainMin = domainMin,
            DomainMax = domainMax,
        };
    }

    /// <summary>
    /// Detects the recommended built-in conversion LUT ID from a Sony XML sidecar,
    /// camera-log filename hints, or container/codec metadata. Returns null for normal
    /// Rec.709 / sRGB media or WIC color-managed RAW still photos.
    /// </summary>
    public static string? DetectAutoLutId(string mediaPath, MediaInfo? info, bool isRawPhoto = false)
    {
        if (isRawPhoto)
            return null;

        if (!string.IsNullOrWhiteSpace(mediaPath))
        {
            string ext = "";
            string fileName = "";
            try
            {
                ext = Path.GetExtension(mediaPath);
                fileName = Path.GetFileNameWithoutExtension(mediaPath);
            }
            catch
            {
                // Ignore malformed paths.
            }

            // Blackmagic RAW SDK already applies the clip's native color/gamma metadata during decode.
            if (string.Equals(ext, ".braw", StringComparison.OrdinalIgnoreCase))
                return null;

            // 1) Sony NonRealTimeMeta XML sidecar (FX3/FX6/A7SIII/ZV-E1/Venice).
            if (TryDetectFromSonySidecar(mediaPath, out string? sidecarLutId))
                return sidecarLutId;

            // 2) Filename hints for camera-log recordings (guarded with separators/boundaries).
            string? fileHint = DetectFromFilename(fileName);
            if (fileHint is not null)
                return fileHint;
        }

        // 4) Container / codec metadata hints.
        if (info is not null)
        {
            if (info.ColorTrc == 16) // SMPTE ST 2084 PQ
                return "pq709";
            if (info.ColorTrc == 18) // ARIB STD-B67 HLG
                return "hlg709";

            string codec = (info.Codec ?? "").Trim().ToLowerInvariant();
            if (codec.Contains("prores_raw", StringComparison.Ordinal) ||
                codec is "cri" or "exr" or "dpx")
            {
                return "raw_srgb";
            }
        }

        return null;
    }

    /// <summary>
    /// Applies a 3D LUT in-place to a tightly packed BGRA8 pixel buffer using parallel
    /// trilinear interpolation, respecting <see cref="Lut3D.DomainMin"/> /
    /// <see cref="Lut3D.DomainMax"/> and preserving alpha.
    /// </summary>
    public static void ApplyToBgra(byte[] bgra, int width, int height, Lut3D lut)
    {
        if (bgra is null || lut is null || width <= 0 || height <= 0 || lut.Size < 2)
            return;

        int n = lut.Size;
        long requiredData = (long)n * n * n * 4;
        long requiredPixels = (long)width * height * 4;
        if (lut.Data is null || lut.Data.Length < requiredData || bgra.Length < requiredPixels)
            return;

        float[] data = lut.Data;
        int maxIdx = n - 1;
        int strideY = n * 4;
        int strideZ = n * n * 4;

        float minR = lut.DomainMin.X;
        float minG = lut.DomainMin.Y;
        float minB = lut.DomainMin.Z;
        float rangeR = lut.DomainMax.X - minR;
        float rangeG = lut.DomainMax.Y - minG;
        float rangeB = lut.DomainMax.Z - minB;
        float invR = rangeR > 1e-6f ? maxIdx / rangeR : 0f;
        float invG = rangeG > 1e-6f ? maxIdx / rangeG : 0f;
        float invB = rangeB > 1e-6f ? maxIdx / rangeB : 0f;

        void ProcessRow(int y)
        {
            int rowStart = y * width * 4;
            int rowEnd = rowStart + width * 4;
            const float inv255 = 1f / 255f;

            for (int i = rowStart; i < rowEnd; i += 4)
            {
                float b = bgra[i] * inv255;
                float g = bgra[i + 1] * inv255;
                float r = bgra[i + 2] * inv255;

                float rx = Math.Clamp((r - minR) * invR, 0f, maxIdx);
                float gy = Math.Clamp((g - minG) * invG, 0f, maxIdx);
                float bz = Math.Clamp((b - minB) * invB, 0f, maxIdx);

                int r0 = (int)rx;
                int g0 = (int)gy;
                int b0 = (int)bz;
                int r1 = r0 < maxIdx ? r0 + 1 : maxIdx;
                int g1 = g0 < maxIdx ? g0 + 1 : maxIdx;
                int b1 = b0 < maxIdx ? b0 + 1 : maxIdx;

                float fr = rx - r0;
                float fg = gy - g0;
                float fb = bz - b0;

                int z0 = b0 * strideZ;
                int z1 = b1 * strideZ;
                int y0 = g0 * strideY;
                int y1 = g1 * strideY;
                int x0 = r0 * 4;
                int x1 = r1 * 4;

                int i000 = z0 + y0 + x0;
                int i100 = z0 + y0 + x1;
                int i010 = z0 + y1 + x0;
                int i110 = z0 + y1 + x1;
                int i001 = z1 + y0 + x0;
                int i101 = z1 + y0 + x1;
                int i011 = z1 + y1 + x0;
                int i111 = z1 + y1 + x1;

                float c00r = data[i000] + (data[i100] - data[i000]) * fr;
                float c10r = data[i010] + (data[i110] - data[i010]) * fr;
                float c01r = data[i001] + (data[i101] - data[i001]) * fr;
                float c11r = data[i011] + (data[i111] - data[i011]) * fr;
                float outR = (c00r + (c10r - c00r) * fg) + ((c01r + (c11r - c01r) * fg) - (c00r + (c10r - c00r) * fg)) * fb;

                float c00g = data[i000 + 1] + (data[i100 + 1] - data[i000 + 1]) * fr;
                float c10g = data[i010 + 1] + (data[i110 + 1] - data[i010 + 1]) * fr;
                float c01g = data[i001 + 1] + (data[i101 + 1] - data[i001 + 1]) * fr;
                float c11g = data[i011 + 1] + (data[i111 + 1] - data[i011 + 1]) * fr;
                float outG = (c00g + (c10g - c00g) * fg) + ((c01g + (c11g - c01g) * fg) - (c00g + (c10g - c00g) * fg)) * fb;

                float c00b = data[i000 + 2] + (data[i100 + 2] - data[i000 + 2]) * fr;
                float c10b = data[i010 + 2] + (data[i110 + 2] - data[i010 + 2]) * fr;
                float c01b = data[i001 + 2] + (data[i101 + 2] - data[i001 + 2]) * fr;
                float c11b = data[i011 + 2] + (data[i111 + 2] - data[i011 + 2]) * fr;
                float outB = (c00b + (c10b - c00b) * fg) + ((c01b + (c11b - c01b) * fg) - (c00b + (c10b - c00b) * fg)) * fb;

                bgra[i] = (byte)(Math.Clamp(outB, 0f, 1f) * 255f + 0.5f);
                bgra[i + 1] = (byte)(Math.Clamp(outG, 0f, 1f) * 255f + 0.5f);
                bgra[i + 2] = (byte)(Math.Clamp(outR, 0f, 1f) * 255f + 0.5f);
                // Preserve bgra[i + 3] alpha untouched.
            }
        }

        if ((long)width * height >= 65536)
            Parallel.For(0, height, ProcessRow);
        else
            for (int y = 0; y < height; y++) ProcessRow(y);
    }

    // --- Built-in analytical LUT evaluation ---

    private static Lut3D Generate(string id, string name, Func<Vector3, Vector3> eval)
    {
        const int n = BuiltInSize;
        float[] data = new float[n * n * n * 4];
        float inv = 1f / (n - 1);
        int idx = 0;

        for (int b = 0; b < n; b++)
        {
            float fb = b * inv;
            for (int g = 0; g < n; g++)
            {
                float fg = g * inv;
                for (int r = 0; r < n; r++)
                {
                    Vector3 mapped = eval(new Vector3(r * inv, fg, fb));
                    data[idx++] = Math.Clamp(mapped.X, 0f, 1f);
                    data[idx++] = Math.Clamp(mapped.Y, 0f, 1f);
                    data[idx++] = Math.Clamp(mapped.Z, 0f, 1f);
                    data[idx++] = 1.0f;
                }
            }
        }

        return new Lut3D
        {
            Id = id,
            Name = name,
            Size = n,
            Data = data,
            DomainMin = Vector3.Zero,
            DomainMax = Vector3.One,
        };
    }

    private static Vector3 EvalSLog3(Vector3 c)
    {
        var lin = new Vector3(SLog3ToLinear(c.X), SLog3ToLinear(c.Y), SLog3ToLinear(c.Z));
        return ToneMapToRec709(SGamut3CineToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalSLog2(Vector3 c)
    {
        var lin = new Vector3(SLog2ToLinear(c.X), SLog2ToLinear(c.Y), SLog2ToLinear(c.Z));
        return ToneMapToRec709(SGamutToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalCLog3(Vector3 c)
    {
        var lin = new Vector3(CLog3ToLinear(c.X), CLog3ToLinear(c.Y), CLog3ToLinear(c.Z));
        return ToneMapToRec709(CanonCinemaGamutToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalLogC3(Vector3 c)
    {
        var lin = new Vector3(LogC3ToLinear(c.X), LogC3ToLinear(c.Y), LogC3ToLinear(c.Z));
        return ToneMapToRec709(Awg3ToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalVLog(Vector3 c)
    {
        var lin = new Vector3(VLogToLinear(c.X), VLogToLinear(c.Y), VLogToLinear(c.Z));
        return ToneMapToRec709(VGamutToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalBmdGen5(Vector3 c)
    {
        var lin = new Vector3(BmdFilmGen5ToLinear(c.X), BmdFilmGen5ToLinear(c.Y), BmdFilmGen5ToLinear(c.Z));
        return ToneMapToRec709(BmdWgToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalPq709(Vector3 c)
    {
        // ST.2084 EOTF scaled to ITU-R BT.2408 SDR reference white (203 nits = 1.0).
        const float nitsToSdr = 10000f / 203f;
        var lin = new Vector3(
            PqToNormalized(c.X) * nitsToSdr,
            PqToNormalized(c.Y) * nitsToSdr,
            PqToNormalized(c.Z) * nitsToSdr);
        return ToneMapToRec709(Bt2020ToRec709.Transform(lin), knee: 0.55f);
    }

    private static Vector3 EvalHlg709(Vector3 c)
    {
        // ITU-R BT.2100 HLG inverse OETF + 1000-nit OOTF (gamma=1.2) scaled to 203-nit SDR white.
        var scene = new Vector3(HlgToScene(c.X), HlgToScene(c.Y), HlgToScene(c.Z));
        float yScene = 0.2627f * scene.X + 0.6780f * scene.Y + 0.0593f * scene.Z;
        float ootf = yScene > 0f ? MathF.Pow(yScene, 0.2f) * (1000f / 203f) : 0f;
        var lin = Bt2020ToRec709.Transform(scene * ootf);
        return ToneMapToRec709(lin, knee: 0.55f);
    }

    private static Vector3 EvalRawSrgb(Vector3 c)
    {
        // Mild normalized highlight shoulder mapping [0,1] → [0,1] exactly, then sRGB OETF.
        return new Vector3(
            LinearToSrgb(SoftRawShoulder(c.X)),
            LinearToSrgb(SoftRawShoulder(c.Y)),
            LinearToSrgb(SoftRawShoulder(c.Z)));
    }

    // Sony S-Log3 inverse OETF (10-bit normalized code value in [0,1]).
    private static float SLog3ToLinear(float x)
    {
        float cv = x * 1023f;
        if (cv >= 171.2102946929f)
            return MathF.Pow(10f, (cv - 420f) / 261.5f) * 0.19f - 0.01f;
        return (cv - 95f) * 0.01125f / (171.2102946929f - 95f);
    }

    // Sony S-Log2 inverse OETF (legal-normalized y in [0,1], 18% grey ≈ 0.323, 90% white ≈ 0.591).
    private static float SLog2ToLinear(float y)
    {
        if (y >= 0.030001222851889303f)
        {
            float t = (y - 0.03f - 0.616596f) / 0.432699f;
            return (MathF.Pow(10f, t) - 0.037584f) * (219f / 155f) * 0.9f;
        }
        return 0f;
    }

    // Canon C-Log3 inverse OETF (10-bit normalized code value in [0,1]).
    private static float CLog3ToLinear(float x)
    {
        const float cutLow = 0.097465473f;
        const float cutHigh = 0.15277891f;
        if (x < cutLow)
            return -(MathF.Pow(10f, (0.12783901f - x) / 0.36726845f) - 1f) / 14.98325f;
        if (x <= cutHigh)
            return (x - 0.12512219f) / 1.9754798f;
        return (MathF.Pow(10f, (x - 0.12240537f) / 0.36726845f) - 1f) / 14.98325f;
    }

    // ARRI LogC3 EI 800 inverse OETF.
    private static float LogC3ToLinear(float x)
    {
        const float cut = 0.010591f;
        const float a = 5.555556f;
        const float b = 0.052272f;
        const float c = 0.247190f;
        const float d = 0.385537f;
        const float e = 5.367655f;
        const float f = 0.092809f;
        if (x > e * cut + f)
            return (MathF.Pow(10f, (x - d) / c) - b) / a;
        return (x - f) / e;
    }

    // Panasonic V-Log inverse OETF.
    private static float VLogToLinear(float v)
    {
        if (v < 0.181f)
            return (v - 0.125f) / 5.6f;
        return MathF.Pow(10f, (v - 0.598206f) / 0.241514f) - 0.00873f;
    }

    // Blackmagic Film Gen 5 inverse OETF.
    private static float BmdFilmGen5ToLinear(float y)
    {
        const float a = 0.08692876065491224f;
        const float b = 0.005494072432257808f;
        const float c = 0.5300133392291939f;
        const float d = 8.283605932402494f;
        const float e = 0.09246575342465753f;
        const float logCut = d * 0.005f + e;
        if (y < logCut)
            return (y - e) / d;
        return MathF.Exp((y - c) / a) - b;
    }

    // SMPTE ST 2084 PQ EOTF returning normalized luminance (1.0 = 10,000 nits).
    private static float PqToNormalized(float v)
    {
        if (v <= 0f) return 0f;
        const float m1 = 2610f / 16384f;
        const float m2 = (2523f / 4096f) * 128f;
        const float c1 = 3424f / 4096f;
        const float c2 = (2413f / 4096f) * 32f;
        const float c3 = (2392f / 4096f) * 32f;

        float vp = MathF.Pow(Math.Clamp(v, 0f, 1f), 1f / m2);
        float num = MathF.Max(vp - c1, 0f);
        float den = MathF.Max(c2 - c3 * vp, 1e-6f);
        return MathF.Pow(num / den, 1f / m1);
    }

    // ITU-R BT.2100 HLG inverse OETF returning scene-linear light in [0,1].
    private static float HlgToScene(float v)
    {
        const float a = 0.17883277f;
        const float b = 0.28466892f;
        const float c = 0.55991073f;
        if (v <= 0f) return 0f;
        if (v <= 0.5f) return (v * v) / 3f;
        return (MathF.Exp((v - c) / a) + b) / 12f;
    }

    // Gamut-safe compression toward Rec.709 luminance + C1 highlight shoulder + Rec.709 OETF.
    private static Vector3 ToneMapToRec709(Vector3 rgb, float knee)
    {
        float luma = 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;
        if (luma <= 0f)
            return Vector3.Zero;

        float minC = MathF.Min(rgb.X, MathF.Min(rgb.Y, rgb.Z));
        if (minC < 0f)
        {
            float t = luma / (luma - minC);
            rgb = new Vector3(
                luma + (rgb.X - luma) * t,
                luma + (rgb.Y - luma) * t,
                luma + (rgb.Z - luma) * t);
        }

        return new Vector3(
            LinearToRec709(HighlightShoulder(rgb.X, knee)),
            LinearToRec709(HighlightShoulder(rgb.Y, knee)),
            LinearToRec709(HighlightShoulder(rgb.Z, knee)));
    }

    // C1-continuous rational highlight roll-off: identity up to knee, asymptotic to 1.0 above.
    private static float HighlightShoulder(float x, float knee)
    {
        if (x <= 0f) return 0f;
        if (x <= knee) return x;
        float t = x - knee;
        float s = 1f - knee;
        return knee + s * (t / (t + s));
    }

    // Mild rational shoulder preserving exact 0 → 0 and 1 → 1 endpoints.
    private static float SoftRawShoulder(float x)
    {
        const float s = 4f;
        if (x <= 0f) return 0f;
        if (x >= 1f) return 1f;
        return x * (1f + s) / (x + s);
    }

    // ITU-R BT.709 OETF.
    private static float LinearToRec709(float l)
    {
        if (l <= 0f) return 0f;
        if (l >= 1f) return 1f;
        return l < 0.018053968510807f
            ? 4.5f * l
            : 1.09929682680944f * MathF.Pow(l, 0.45f) - 0.09929682680944f;
    }

    // IEC 61966-2-1 sRGB OETF.
    private static float LinearToSrgb(float l)
    {
        if (l <= 0f) return 0f;
        if (l >= 1f) return 1f;
        return l <= 0.0031308f
            ? 12.92f * l
            : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f;
    }

    // --- Sony XML sidecar & filename detection ---

    private static bool TryDetectFromSonySidecar(string mediaPath, out string? lutId)
    {
        lutId = null;
        string? dir;
        string nameNoExt;
        try
        {
            string fullPath = Path.GetFullPath(mediaPath);
            dir = Path.GetDirectoryName(fullPath);
            nameNoExt = Path.GetFileNameWithoutExtension(fullPath);
        }
        catch
        {
            return false;
        }

        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(nameNoExt))
            return false;

        string[] candidates =
        [
            Path.Combine(dir, nameNoExt + "M01.XML"),
            Path.Combine(dir, nameNoExt + "M01.xml"),
            Path.Combine(dir, nameNoExt + ".xml"),
            Path.Combine(dir, nameNoExt + ".XML"),
        ];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in candidates)
        {
            if (!seen.Add(candidate))
                continue;

            try
            {
                var fileInfo = new FileInfo(candidate);
                if (!fileInfo.Exists || fileInfo.Length == 0 || fileInfo.Length > MaxSidecarXmlBytes)
                    continue;

                if (TryParseSonyXml(candidate, out string? gamma, out string? primaries))
                {
                    if (!string.IsNullOrWhiteSpace(gamma))
                    {
                        string g = gamma.Trim().ToLowerInvariant();
                        if (g.Contains("s-log3", StringComparison.Ordinal) || g.Contains("slog3", StringComparison.Ordinal))
                        {
                            lutId = "slog3";
                            return true;
                        }
                        if (g.Contains("s-log2", StringComparison.Ordinal) || g.Contains("slog2", StringComparison.Ordinal))
                        {
                            lutId = "slog2";
                            return true;
                        }
                        if (g.Contains("hlg", StringComparison.Ordinal) ||
                            g.Contains("std-b67", StringComparison.Ordinal) ||
                            g.Contains("stdb67", StringComparison.Ordinal))
                        {
                            lutId = "hlg709";
                            return true;
                        }
                        if (g.Contains("pq", StringComparison.Ordinal) ||
                            g.Contains("st2084", StringComparison.Ordinal) ||
                            g.Contains("st-2084", StringComparison.Ordinal))
                        {
                            lutId = "pq709";
                            return true;
                        }

                        // Explicit non-log SDR gamma in Sony XML (e.g. rec709-xvycc, s-cinetone).
                        lutId = null;
                        return true;
                    }

                    if (!string.IsNullOrWhiteSpace(primaries))
                    {
                        string p = primaries.Trim().ToLowerInvariant();
                        if (p.Contains("s-gamut3", StringComparison.Ordinal))
                        {
                            lutId = "slog3";
                            return true;
                        }
                        if (p.Contains("s-gamut", StringComparison.Ordinal))
                        {
                            lutId = "slog2";
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Ignore unreadable or malformed XML sidecars and continue.
            }
        }

        return false;
    }

    private static bool TryParseSonyXml(string xmlPath, out string? gamma, out string? primaries)
    {
        gamma = null;
        primaries = null;

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            CloseInput = true,
        };

        using var fs = new FileStream(xmlPath, FileMode.Open, FileAccess.Read, FileShare.Read, 16384);
        using var reader = XmlReader.Create(fs, settings);

        bool readNext = true;
        while (!readNext || reader.Read())
        {
            readNext = true;
            if (reader.NodeType != XmlNodeType.Element)
                continue;

            string local = reader.LocalName;
            if (string.Equals(local, "Item", StringComparison.OrdinalIgnoreCase))
            {
                string? itemName = reader.GetAttribute("name") ?? reader.GetAttribute("Name");
                string? itemVal = reader.GetAttribute("value") ?? reader.GetAttribute("Value");
                if (string.IsNullOrWhiteSpace(itemName) || string.IsNullOrWhiteSpace(itemVal))
                    continue;

                if (gamma is null && string.Equals(itemName, "CaptureGammaEquation", StringComparison.OrdinalIgnoreCase))
                    gamma = itemVal;
                else if (primaries is null && string.Equals(itemName, "CaptureColorPrimaries", StringComparison.OrdinalIgnoreCase))
                    primaries = itemVal;
            }
            else if (gamma is null && string.Equals(local, "CaptureGammaEquation", StringComparison.OrdinalIgnoreCase))
            {
                string text = reader.ReadElementContentAsString();
                if (!string.IsNullOrWhiteSpace(text))
                    gamma = text;
                readNext = false;
            }
            else if (primaries is null && string.Equals(local, "CaptureColorPrimaries", StringComparison.OrdinalIgnoreCase))
            {
                string text = reader.ReadElementContentAsString();
                if (!string.IsNullOrWhiteSpace(text))
                    primaries = text;
                readNext = false;
            }

            if (gamma is not null && primaries is not null)
                break;
        }

        return gamma is not null || primaries is not null;
    }

    private static string? DetectFromFilename(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        if (RegexSLog3().IsMatch(fileName)) return "slog3";
        if (RegexSLog2().IsMatch(fileName)) return "slog2";
        if (RegexCLog3().IsMatch(fileName)) return "clog3";
        if (RegexLogC3().IsMatch(fileName)) return "logc3";
        if (RegexVLog().IsMatch(fileName)) return "vlog";
        if (RegexBmdGen5().IsMatch(fileName)) return "bmd5";
        return null;
    }

    [GeneratedRegex(@"(^|[^a-zA-Z0-9])s[-_]?log[-_]?3([^a-zA-Z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegexSLog3();

    [GeneratedRegex(@"(^|[^a-zA-Z0-9])s[-_]?log[-_]?2([^a-zA-Z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegexSLog2();

    [GeneratedRegex(@"(^|[^a-zA-Z0-9])c[-_]?log[-_]?3([^a-zA-Z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegexCLog3();

    [GeneratedRegex(@"(^|[^a-zA-Z0-9])(arri[-_]?log[-_]?c|log[-_]?c[-_]?3?)([^a-zA-Z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegexLogC3();

    // Require hyphen/underscore or camera prefix so casual "travel_vlog.mp4" does not false-trigger.
    [GeneratedRegex(@"(^|[^a-zA-Z0-9])(v[-_]log|(panasonic|lumix)[-_]vlog)([^a-zA-Z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegexVLog();

    [GeneratedRegex(@"(^|[^a-zA-Z0-9])(bmd[-_]?5|bmd[-_]?film|film[-_]?gen[-_]?5)([^a-zA-Z0-9]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RegexBmdGen5();

    // --- .cube parsing helpers ---

    private static string StripCubeComment(string line)
    {
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"') inQuotes = !inQuotes;
            else if (c == '#' && !inQuotes) return line[..i];
        }
        return line;
    }

    private static bool TryMatchKeyword(string line, string keyword, out string argument)
    {
        if (line.StartsWith(keyword, StringComparison.OrdinalIgnoreCase) &&
            (line.Length == keyword.Length || char.IsWhiteSpace(line[keyword.Length])))
        {
            argument = line.Length == keyword.Length ? "" : line[keyword.Length..].Trim();
            return true;
        }
        argument = "";
        return false;
    }

    private static bool IsKnownHeaderKeyword(string line) =>
        TryMatchKeyword(line, "LUT_IN_VIDEO_RANGE", out _) ||
        TryMatchKeyword(line, "LUT_OUT_VIDEO_RANGE", out _) ||
        TryMatchKeyword(line, "LUT_3D_INPUT_RANGE", out _) ||
        TryMatchKeyword(line, "LUT_1D_INPUT_RANGE", out _);

    private static string Unquote(string value)
    {
        string s = value.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
            return s[1..^1].Trim();
        return s;
    }

    private static Vector3 ParseVector3(string arg, string directive, int lineNo)
    {
        string[] parts = arg.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 ||
            !TryParseFiniteFloat(parts[0], out float x) ||
            !TryParseFiniteFloat(parts[1], out float y) ||
            !TryParseFiniteFloat(parts[2], out float z))
        {
            throw new InvalidDataException($"Invalid {directive} values on line {lineNo}: '{arg}'.");
        }
        return new Vector3(x, y, z);
    }

    private static (float Min, float Max) ParseRangePair(string arg, int lineNo)
    {
        string[] parts = arg.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 ||
            !TryParseFiniteFloat(parts[0], out float min) ||
            !TryParseFiniteFloat(parts[1], out float max))
        {
            throw new InvalidDataException($"Invalid LUT input range on line {lineNo}: '{arg}'.");
        }
        return (min, max);
    }

    private static void ParseRgbTriplet(string line, int lineNo, out float r, out float g, out float b)
    {
        ReadOnlySpan<char> span = line.AsSpan().Trim();
        if (!ReadNextToken(ref span, out ReadOnlySpan<char> t0) ||
            !ReadNextToken(ref span, out ReadOnlySpan<char> t1) ||
            !ReadNextToken(ref span, out ReadOnlySpan<char> t2) ||
            ReadNextToken(ref span, out _) ||
            !TryParseFiniteFloat(t0, out r) ||
            !TryParseFiniteFloat(t1, out g) ||
            !TryParseFiniteFloat(t2, out b))
        {
            throw new InvalidDataException($"Invalid RGB triplet on line {lineNo}: '{line}'.");
        }
    }

    private static bool ReadNextToken(ref ReadOnlySpan<char> span, out ReadOnlySpan<char> token)
    {
        span = span.TrimStart();
        if (span.IsEmpty)
        {
            token = default;
            return false;
        }
        int end = 0;
        while (end < span.Length && !char.IsWhiteSpace(span[end]))
            end++;
        token = span[..end];
        span = span[end..];
        return true;
    }

    private static bool TryParseFiniteFloat(ReadOnlySpan<char> s, out float value)
    {
        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value))
            return true;
        value = 0f;
        return false;
    }

    private static bool TryParseFiniteFloat(string s, out float value) =>
        TryParseFiniteFloat(s.AsSpan(), out value);

    private static float[] Bake1DTo3D(float[] lut1D, int size1D, int size3D)
    {
        float[] data = new float[size3D * size3D * size3D * 4];
        float[] rCurve = new float[size3D];
        float[] gCurve = new float[size3D];
        float[] bCurve = new float[size3D];

        int max1D = size1D - 1;
        float inv3D = 1f / (size3D - 1);
        for (int i = 0; i < size3D; i++)
        {
            float pos = i * inv3D * max1D;
            int i0 = (int)pos;
            int i1 = i0 < max1D ? i0 + 1 : max1D;
            float f = pos - i0;
            rCurve[i] = lut1D[i0 * 3 + 0] + (lut1D[i1 * 3 + 0] - lut1D[i0 * 3 + 0]) * f;
            gCurve[i] = lut1D[i0 * 3 + 1] + (lut1D[i1 * 3 + 1] - lut1D[i0 * 3 + 1]) * f;
            bCurve[i] = lut1D[i0 * 3 + 2] + (lut1D[i1 * 3 + 2] - lut1D[i0 * 3 + 2]) * f;
        }

        int idx = 0;
        for (int b = 0; b < size3D; b++)
        {
            float vb = bCurve[b];
            for (int g = 0; g < size3D; g++)
            {
                float vg = gCurve[g];
                for (int r = 0; r < size3D; r++)
                {
                    data[idx++] = rCurve[r];
                    data[idx++] = vg;
                    data[idx++] = vb;
                    data[idx++] = 1.0f;
                }
            }
        }
        return data;
    }
}
