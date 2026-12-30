using System.IO;
using Windows.Storage;

namespace ProPlayer.Media;

public enum MediaMetadataKind
{
    Audio,
    Video,
    Image,
}

public sealed class EditableMediaMetadata
{
    public MediaMetadataKind Kind { get; init; }
    public int RatingStars { get; set; } // 0..5
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; init; } = "";
    public uint Year { get; init; }
    public string Genre { get; init; } = "";
    public uint BitrateBps { get; init; }
    public string CameraModel { get; init; } = "";
    public DateTimeOffset? DateTaken { get; init; }
    public DateTime? CreatedTime { get; init; }
    public DateTime? ModifiedTime { get; init; }
    public bool CanEdit { get; init; } = true;
}

/// <summary>
/// Reads and writes Windows Shell media properties (rating 1-5 stars, title, artist/author,
/// plus read-only tags such as album, year, genre, bitrate, camera, dates).
/// </summary>
public static class MediaMetadataService
{
    private static readonly string[] ExtraPropertyKeys = new[]
    {
        "System.Author",
        "System.Music.Artist",
        "System.Title",
        "System.Rating",
    };

    public static int ShellRatingToStars(uint rating) => rating switch
    {
        0 => 0,
        <= 12 => 1,
        <= 37 => 2,
        <= 62 => 3,
        <= 87 => 4,
        _ => 5,
    };

    public static uint StarsToShellRating(int stars) => Math.Clamp(stars, 0, 5) switch
    {
        1 => 1,
        2 => 25,
        3 => 50,
        4 => 75,
        5 => 99,
        _ => 0,
    };

    public static async Task<EditableMediaMetadata> LoadAsync(string path, MediaMetadataKind kind)
    {
        DateTime? created = null;
        DateTime? modified = null;
        try
        {
            var fi = new FileInfo(path);
            if (fi.Exists)
            {
                created = fi.CreationTime;
                modified = fi.LastWriteTime;
            }
        }
        catch { }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            if (kind == MediaMetadataKind.Audio)
            {
                var mp = await file.Properties.GetMusicPropertiesAsync();
                string genre = mp.Genre is { Count: > 0 } ? string.Join(", ", mp.Genre) : "";
                return new EditableMediaMetadata
                {
                    Kind = kind,
                    RatingStars = ShellRatingToStars(mp.Rating),
                    Title = mp.Title ?? "",
                    Artist = mp.Artist ?? "",
                    Album = mp.Album ?? "",
                    Year = mp.Year,
                    Genre = genre,
                    BitrateBps = mp.Bitrate,
                    CreatedTime = created,
                    ModifiedTime = modified,
                    CanEdit = true,
                };
            }
            if (kind == MediaMetadataKind.Video)
            {
                var vp = await file.Properties.GetVideoPropertiesAsync();
                var extra = await file.Properties.RetrievePropertiesAsync(ExtraPropertyKeys);
                string artist = ExtractStringProp(extra, "System.Author");
                if (string.IsNullOrWhiteSpace(artist) && vp.Directors is { Count: > 0 })
                    artist = string.Join(", ", vp.Directors);
                return new EditableMediaMetadata
                {
                    Kind = kind,
                    RatingStars = ShellRatingToStars(vp.Rating),
                    Title = vp.Title ?? "",
                    Artist = artist,
                    Year = vp.Year,
                    BitrateBps = vp.Bitrate,
                    CreatedTime = created,
                    ModifiedTime = modified,
                    CanEdit = true,
                };
            }
            else
            {
                var ip = await file.Properties.GetImagePropertiesAsync();
                var extra = await file.Properties.RetrievePropertiesAsync(ExtraPropertyKeys);
                string artist = ExtractStringProp(extra, "System.Author");
                string cam = string.Join(" ", new[] { ip.CameraManufacturer, ip.CameraModel }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
                DateTimeOffset? taken = ip.DateTaken.Year > 1900 ? ip.DateTaken : null;
                return new EditableMediaMetadata
                {
                    Kind = kind,
                    RatingStars = ShellRatingToStars(ip.Rating),
                    Title = ip.Title ?? "",
                    Artist = artist,
                    CameraModel = cam,
                    DateTaken = taken,
                    CreatedTime = created,
                    ModifiedTime = modified,
                    CanEdit = true,
                };
            }
        }
        catch
        {
            return new EditableMediaMetadata
            {
                Kind = kind,
                CreatedTime = created,
                ModifiedTime = modified,
                CanEdit = false,
            };
        }
    }

    public static async Task<(bool Ok, string? Error)> SaveAsync(
        string path,
        MediaMetadataKind kind,
        int ratingStars,
        string title,
        string artist)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            uint shellRating = StarsToShellRating(ratingStars);
            string cleanTitle = (title ?? "").Trim();
            string cleanArtist = (artist ?? "").Trim();

            if (kind == MediaMetadataKind.Audio)
            {
                var mp = await file.Properties.GetMusicPropertiesAsync();
                mp.Rating = shellRating;
                mp.Title = cleanTitle;
                mp.Artist = cleanArtist;
                await mp.SavePropertiesAsync();
                return (true, null);
            }

            if (kind == MediaMetadataKind.Video)
            {
                var vp = await file.Properties.GetVideoPropertiesAsync();
                vp.Rating = shellRating;
                vp.Title = cleanTitle;
                await vp.SavePropertiesAsync();

                var authorProps = new Dictionary<string, object>
                {
                    ["System.Author"] = string.IsNullOrEmpty(cleanArtist)
                        ? Array.Empty<string>()
                        : new[] { cleanArtist },
                };
                try { await file.Properties.SavePropertiesAsync(authorProps); } catch { }
                return (true, null);
            }
            else
            {
                var ip = await file.Properties.GetImagePropertiesAsync();
                ip.Rating = shellRating;
                ip.Title = cleanTitle;
                await ip.SavePropertiesAsync();

                var authorProps = new Dictionary<string, object>
                {
                    ["System.Author"] = string.IsNullOrEmpty(cleanArtist)
                        ? Array.Empty<string>()
                        : new[] { cleanArtist },
                };
                try { await file.Properties.SavePropertiesAsync(authorProps); } catch { }
                return (true, null);
            }
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static string ExtractStringProp(IDictionary<string, object> props, string key)
    {
        if (!props.TryGetValue(key, out var val) || val is null) return "";
        if (val is string s) return s;
        if (val is string[] arr) return string.Join(", ", arr.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (val is IEnumerable<string> list) return string.Join(", ", list.Where(x => !string.IsNullOrWhiteSpace(x)));
        return val.ToString() ?? "";
    }
}
