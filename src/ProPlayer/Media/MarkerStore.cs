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

/// <summary>A single marker on a media file's timeline.</summary>
public sealed class Marker
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public long TimeUs { get; set; }
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))] public MarkerColor Color { get; set; }
    public string Note { get; set; } = "";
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
            if (!System.IO.File.Exists(sidecarPath)) return fresh;

            string json = System.IO.File.ReadAllText(sidecarPath);
            var file = JsonSerializer.Deserialize<MarkerFile>(json, JsonOptions);
            if (file is null) return fresh;

            file.Markers ??= new List<Marker>();
            var markers = new List<Marker>(file.Markers.Count);
            foreach (var marker in file.Markers)
            {
                if (marker is null) continue;
                if (string.IsNullOrEmpty(marker.Id)) marker.Id = Guid.NewGuid().ToString("N");
                marker.Note ??= "";
                markers.Add(marker);
            }
            file.Markers = markers;
            file.MediaFile ??= "";
            if (file.MediaFile.Length == 0) file.MediaFile = media.Name;

            return file;
        }
        catch
        {
            // Missing, unreadable or corrupt sidecar: leave any corrupt file untouched.
            return fresh;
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
