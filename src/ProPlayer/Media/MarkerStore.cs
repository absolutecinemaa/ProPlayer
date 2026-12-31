using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ProPlayer.Media;

/// <summary>Color of a timeline marker.</summary>
public enum MarkerColor
{
    Red,
    Orange,
    Yellow,
    Green,
    Blue,
    Purple,
    Pink,
    White,
}

/// <summary>Geometric shape drawn on the video frame for a marker.</summary>
public enum AnnotationShape
{
    Rect = 0,
    Ellipse = 1,
}

/// <summary>Single normalized (0..1) on-screen annotation attached to a marker.</summary>
public sealed class MarkerAnnotation
{
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
    public AnnotationShape Shape { get; set; } = AnnotationShape.Rect;
    public float X { get; set; }
    public float Y { get; set; }
    public float W { get; set; }
    public float H { get; set; }
    /// <summary>Stroke thickness preset: 1 = thin, 2 = medium (default), 3 = thick.</summary>
    public int Thickness { get; set; } = 2;
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
    public MarkerColor Color { get; set; } = MarkerColor.Red;
}

/// <summary>A single marker on a media file's timeline (point or duration range).</summary>
public sealed class Marker
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public long TimeUs { get; set; }
    /// <summary>Duration in microseconds (0 = single-frame point marker; &gt;0 = range marker).</summary>
    public long DurationUs { get; set; }
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))] public MarkerColor Color { get; set; }
    public string Note { get; set; } = "";
    public List<MarkerAnnotation> Annotations { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>Contents of a <c>.proplayer.json</c> marker sidecar file.</summary>
public sealed class MarkerFile
{
    public int Version { get; set; } = 1;
    public string MediaFile { get; set; } = "";
    public long MediaSize { get; set; }
    public long MediaMtimeTicks { get; set; }
    public List<Marker> Markers { get; set; } = new();
}

/// <summary>
/// Reads and writes marker sidecar files next to media files, plus a CSV export.
/// All file operations are best-effort and never throw.
/// </summary>
public static class MarkerStore
{
    private const string SidecarSuffix = ".proplayer.json";
    private const string CsvSuffix = ".markers.csv";

    private static readonly HashSet<string> EmbeddableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".mkv", ".mka", ".m4a", ".mp3", ".flac", ".ogg", ".opus", ".wav", ".webm",
    };

    private static readonly HashSet<string> ChapterCapableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".mkv", ".mka", ".m4a", ".mp3", ".webm",
    };

    public static bool CanEmbed(string? mediaPath) =>
        !string.IsNullOrWhiteSpace(mediaPath) &&
        EmbeddableExtensions.Contains(System.IO.Path.GetExtension(mediaPath));

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Returns <c>dir\name.ext.proplayer.json</c> for <c>dir\name.ext</c>.</summary>
    public static string GetSidecarPath(string mediaPath) => (mediaPath ?? "") + SidecarSuffix;

    /// <summary>
    /// Loads the sidecar for <paramref name="mediaPath"/>. If it does not exist or cannot be
    /// parsed, a fresh in-memory <see cref="MarkerFile"/> with current media metadata is returned.
    /// </summary>
    public static MarkerFile Load(string mediaPath)
    {
        var media = GetMediaMetadata(mediaPath);
        var fresh = new MarkerFile
        {
            MediaFile = media.Name,
            MediaSize = media.Size,
            MediaMtimeTicks = media.MtimeTicks,
        };

        try
        {
            string sidecarPath = GetSidecarPath(mediaPath);
            if (System.IO.File.Exists(sidecarPath))
            {
                string json = System.IO.File.ReadAllText(sidecarPath);
                var file = JsonSerializer.Deserialize<MarkerFile>(json, JsonOptions);
                if (file is not null)
                {
                    NormalizeLoadedFile(file, media.Name);
                    return file;
                }
            }

            // Fallback: read markers or standard container chapters embedded directly inside the media file.
            if (CanEmbed(mediaPath))
            {
                string? embedded = FfShim.ReadEmbeddedMarkers(mediaPath);
                if (!string.IsNullOrWhiteSpace(embedded))
                {
                    if (embedded.StartsWith("CHAPTERS\n", StringComparison.Ordinal))
                    {
                        var parsed = ParseChaptersPayload(embedded, fresh);
                        if (parsed.Markers.Count > 0) return parsed;
                    }
                    else
                    {
                        var file = JsonSerializer.Deserialize<MarkerFile>(embedded, JsonOptions);
                        if (file is not null)
                        {
                            NormalizeLoadedFile(file, media.Name);
                            return file;
                        }
                    }
                }
            }
            return fresh;
        }
        catch
        {
            // Missing, unreadable or corrupt sidecar: leave any corrupt file untouched.
            return fresh;
        }
    }

    private static void NormalizeLoadedFile(MarkerFile file, string mediaName)
    {
        file.Markers ??= new List<Marker>();
        var markers = new List<Marker>(file.Markers.Count);
        foreach (var marker in file.Markers)
        {
            if (marker is null) continue;
            if (string.IsNullOrEmpty(marker.Id)) marker.Id = Guid.NewGuid().ToString("N");
            marker.Note ??= "";
            if (marker.DurationUs < 0) marker.DurationUs = 0;
            marker.Annotations ??= new List<MarkerAnnotation>();
            markers.Add(marker);
        }
        file.Markers = markers;
        file.MediaFile ??= "";
        if (file.MediaFile.Length == 0) file.MediaFile = mediaName;
    }

    private static MarkerFile ParseChaptersPayload(string payload, MarkerFile target)
    {
        var lines = payload.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 1; i < lines.Length; i++)
        {
            int tab = lines[i].IndexOf('\t');
            if (tab <= 0) continue;
            if (!long.TryParse(lines[i][..tab], NumberStyles.Integer, CultureInfo.InvariantCulture, out long startUs))
                continue;
            string title = lines[i][(tab + 1)..].Trim();
            var color = MarkerColor.Blue;
            long durationUs = 0;
            var annotations = new List<MarkerAnnotation>();

            // Extract optional trailing ProPlayer metadata suffix: "... [pp:c=Red;d=4000000;r(...);e(...)]"
            int ppIdx = title.LastIndexOf("[pp:", StringComparison.Ordinal);
            if (ppIdx >= 0 && title.EndsWith("]", StringComparison.Ordinal))
            {
                string metaBody = title[(ppIdx + 4)..^1];
                title = title[..ppIdx].Trim();
                ParseCompactMetadata(metaBody, ref color, ref durationUs, annotations);
            }
            else if (title.StartsWith("[", StringComparison.Ordinal))
            {
                int close = title.IndexOf(']');
                if (close > 1 && Enum.TryParse<MarkerColor>(title[1..close], ignoreCase: true, out var parsedColor))
                {
                    color = parsedColor;
                    title = title[(close + 1)..].Trim();
                }
            }
            target.Markers.Add(new Marker
            {
                TimeUs = Math.Max(0, startUs),
                DurationUs = Math.Max(0, durationUs),
                Color = color,
                Note = title,
                Annotations = annotations,
            });
        }
        return target;
    }

    public static string EncodeCompactMetadata(Marker m)
    {
        var sb = new StringBuilder();
        sb.Append("[pp:c=").Append(m.Color);
        if (m.DurationUs > 0)
            sb.Append(";d=").Append(m.DurationUs.ToString(CultureInfo.InvariantCulture));
        if (m.Annotations is { Count: > 0 })
        {
            foreach (var a in m.Annotations)
            {
                sb.Append(';').Append(a.Shape == AnnotationShape.Ellipse ? 'e' : 'r').Append('(')
                  .Append(a.X.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(a.Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(a.W.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(a.H.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .Append(Math.Clamp(a.Thickness, 1, 3)).Append(',')
                  .Append(a.Color)
                  .Append(')');
            }
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static void ParseCompactMetadata(string body, ref MarkerColor color, ref long durationUs, List<MarkerAnnotation> annotations)
    {
        foreach (string token in body.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("c=", StringComparison.Ordinal) &&
                Enum.TryParse<MarkerColor>(token[2..], ignoreCase: true, out var c))
            {
                color = c;
            }
            else if (token.StartsWith("d=", StringComparison.Ordinal) &&
                     long.TryParse(token[2..], NumberStyles.Integer, CultureInfo.InvariantCulture, out long d) && d > 0)
            {
                durationUs = d;
            }
            else if ((token.StartsWith("r(", StringComparison.Ordinal) || token.StartsWith("e(", StringComparison.Ordinal)) &&
                     token.EndsWith(")", StringComparison.Ordinal))
            {
                var shape = token[0] == 'e' ? AnnotationShape.Ellipse : AnnotationShape.Rect;
                var parts = token[2..^1].Split(',');
                if (parts.Length >= 5 &&
                    float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
                    float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float w) &&
                    float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float h) &&
                    int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t))
                {
                    var ac = color;
                    if (parts.Length >= 6 && Enum.TryParse<MarkerColor>(parts[5], ignoreCase: true, out var parsedAc))
                        ac = parsedAc;
                    annotations.Add(new MarkerAnnotation
                    {
                        Shape = shape,
                        X = Math.Clamp(x, 0f, 1f),
                        Y = Math.Clamp(y, 0f, 1f),
                        W = Math.Clamp(w, 0.002f, 1f),
                        H = Math.Clamp(h, 0.002f, 1f),
                        Thickness = Math.Clamp(t, 1, 3),
                        Color = ac,
                    });
                }
            }
        }
    }

    /// <summary>
    /// Stream-copy embeds markers (ProPlayer JSON tag + standard container chapters) into the media file
    /// without re-encoding. On success, removes the temporary sidecar JSON so no extra files remain.
    /// </summary>
    public static bool EmbedIntoMedia(string mediaPath, MarkerFile file, long durationUs)
    {
        if (!CanEmbed(mediaPath) || !System.IO.File.Exists(mediaPath) || file is null)
            return false;

        string ext = System.IO.Path.GetExtension(mediaPath);
        string dir = System.IO.Path.GetDirectoryName(mediaPath) ?? "";
        string baseName = System.IO.Path.GetFileNameWithoutExtension(mediaPath);
        string tmpPath = System.IO.Path.Combine(dir, $"{baseName}.proplayer_embed_{Guid.NewGuid():N}{ext}");

        try
        {
            file.Markers ??= new List<Marker>();
            file.Markers.RemoveAll(m => m is null);
            file.Markers.Sort(static (a, b) => a.TimeUs.CompareTo(b.TimeUs));

            string markersJson = file.Markers.Count > 0
                ? JsonSerializer.Serialize(file, CompactJsonOptions)
                : "";

            var chSb = new StringBuilder();
            if (file.Markers.Count > 0 && ChapterCapableExtensions.Contains(ext))
            {
                for (int i = 0; i < file.Markers.Count; i++)
                {
                    var m = file.Markers[i];
                    long startUs = Math.Max(0, m.TimeUs);
                    long endUs = m.DurationUs > 0
                        ? startUs + m.DurationUs
                        : (i + 1 < file.Markers.Count
                            ? Math.Max(startUs + 1_000_000, file.Markers[i + 1].TimeUs)
                            : Math.Max(startUs + 1_000_000, durationUs));
                    string cleanNote = (m.Note ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
                    // Put user's clean text first for NLEs (Resolve/Premiere/VLC), compact ProPlayer metadata at the very end.
                    string suffix = EncodeCompactMetadata(m);
                    string title = string.IsNullOrEmpty(cleanNote) ? suffix : $"{cleanNote} {suffix}";
                    chSb.Append(startUs.ToString(CultureInfo.InvariantCulture))
                        .Append('\t')
                        .Append(endUs.ToString(CultureInfo.InvariantCulture))
                        .Append('\t')
                        .Append(title)
                        .Append('\n');
                }
            }

            bool ok = FfShim.EmbedMarkers(mediaPath, tmpPath, markersJson, chSb.ToString());
            if (!ok || !System.IO.File.Exists(tmpPath) || new FileInfo(tmpPath).Length < 64)
                return false;

            System.IO.File.Move(tmpPath, mediaPath, overwrite: true);
            tmpPath = "";

            // Remove temporary sidecar now that markers live inside the media file itself.
            string sidecar = GetSidecarPath(mediaPath);
            if (System.IO.File.Exists(sidecar))
            {
                try { System.IO.File.Delete(sidecar); } catch { }
            }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (!string.IsNullOrEmpty(tmpPath) && System.IO.File.Exists(tmpPath))
            {
                try { System.IO.File.Delete(tmpPath); } catch { }
            }
        }
    }

    /// <summary>
    /// Saves <paramref name="file"/> atomically to the sidecar, refreshing media size/mtime
    /// and sorting markers by time.
    /// </summary>
    public static bool Save(string mediaPath, MarkerFile file)
    {
        if (string.IsNullOrWhiteSpace(mediaPath) || file is null) return false;

        string sidecarPath = GetSidecarPath(mediaPath);
        string? tempPath = null;
        try
        {
            var media = GetMediaMetadata(mediaPath);
            file.MediaFile = media.Name;
            file.MediaSize = media.Size;
            file.MediaMtimeTicks = media.MtimeTicks;

            file.Markers ??= new List<Marker>();
            file.Markers.RemoveAll(m => m is null);
            foreach (var marker in file.Markers)
            {
                if (string.IsNullOrEmpty(marker.Id)) marker.Id = Guid.NewGuid().ToString("N");
                marker.Note ??= "";
            }
            file.Markers.Sort(static (a, b) => a.TimeUs.CompareTo(b.TimeUs));

            string? directory = System.IO.Path.GetDirectoryName(sidecarPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string json = JsonSerializer.Serialize(file, JsonOptions);
            tempPath = sidecarPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            System.IO.File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            System.IO.File.Move(tempPath, sidecarPath, overwrite: true);
            tempPath = null;
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (tempPath is not null)
            {
                try { System.IO.File.Delete(tempPath); }
                catch { }
            }
        }
    }

    /// <summary>
    /// Exports markers to <c>name.ext.markers.csv</c> with columns
    /// <c>timecode,timeUs,color,note,createdAt</c>.
    /// </summary>
    public static bool ExportCsv(string mediaPath, MarkerFile file)
    {
        if (string.IsNullOrWhiteSpace(mediaPath) || file is null) return false;

        string csvPath = mediaPath + CsvSuffix;
        try
        {
            var markers = new List<Marker>();
            if (file.Markers is not null)
            {
                foreach (var marker in file.Markers)
                    if (marker is not null) markers.Add(marker);
            }
            markers.Sort(static (a, b) => a.TimeUs.CompareTo(b.TimeUs));

            var sb = new StringBuilder();
            sb.Append("timecode,timeUs,color,note,createdAt\r\n");
            foreach (var marker in markers)
            {
                sb.Append((marker.TimeUs / 1_000_000m).ToString("0.000", CultureInfo.InvariantCulture));
                sb.Append(',');
                sb.Append(marker.TimeUs.ToString(CultureInfo.InvariantCulture));
                sb.Append(',');
                sb.Append(marker.Color.ToString());
                sb.Append(',');
                sb.Append(EscapeCsv(marker.Note ?? ""));
                sb.Append(',');
                sb.Append(ToRfc3339(marker.CreatedAt));
                sb.Append("\r\n");
            }

            System.IO.File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (string Name, long Size, long MtimeTicks) GetMediaMetadata(string? mediaPath)
    {
        string name = "";
        long size = 0;
        long mtimeTicks = 0;

        if (string.IsNullOrWhiteSpace(mediaPath)) return (name, size, mtimeTicks);

        try { name = System.IO.Path.GetFileName(mediaPath) ?? ""; }
        catch { }

        try
        {
            var info = new FileInfo(mediaPath);
            if (info.Exists)
            {
                size = info.Length;
                mtimeTicks = info.LastWriteTimeUtc.Ticks;
            }
        }
        catch
        {
            // Missing or inaccessible media file: keep zeroed metadata.
        }

        return (name, size, mtimeTicks);
    }

    private static string ToRfc3339(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            try { value = value.ToUniversalTime(); }
            catch { value = DateTime.SpecifyKind(value, DateTimeKind.Utc); }
        }
        return value.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    private static string EscapeCsv(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
