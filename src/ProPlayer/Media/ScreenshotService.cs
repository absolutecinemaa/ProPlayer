using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ProPlayer.Media;

/// <summary>Encodes captured video frames to PNG screenshots on disk.</summary>
public static class ScreenshotService
{
    /// <summary>
    /// Encodes opaque BGRA8 pixels as a full-resolution PNG next to the source media file
    /// (<c>&lt;medianame&gt;_yyyyMMdd_HHmmss.png</c>). If that folder cannot be written,
    /// falls back to <c>MyPictures\ProPlayer\Screenshots</c>. Returns the written path or null.
    /// </summary>
    public static async Task<string?> SavePngAsync(byte[] bgra, int width, int height, string sourceMediaPath)
    {
        if (bgra is null || width <= 0 || height <= 0) return null;

        long expectedLong = (long)width * height * 4;
        if (expectedLong <= 0 || expectedLong > int.MaxValue || bgra.Length < expectedLong) return null;
        byte[] pixels = bgra.Length == expectedLong ? bgra : bgra[..(int)expectedLong];

        try
        {
            string mediaName = GetMediaBaseName(sourceMediaPath);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

            string? primaryDirectory = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(sourceMediaPath))
                {
                    string fullMediaPath = Path.GetFullPath(sourceMediaPath);
                    primaryDirectory = Path.GetDirectoryName(fullMediaPath);
                }
            }
            catch
            {
                primaryDirectory = null;
            }

            if (!string.IsNullOrEmpty(primaryDirectory) && Directory.Exists(primaryDirectory))
            {
                string candidate = BuildUniquePath(primaryDirectory, mediaName, stamp);
                if (await TryEncodeAsync(candidate, pixels, width, height))
                    return candidate;
            }

            string fallbackDirectory = GetFallbackDirectory();
            try { Directory.CreateDirectory(fallbackDirectory); }
            catch { return null; }

            string fallbackCandidate = BuildUniquePath(fallbackDirectory, mediaName, stamp);
            return await TryEncodeAsync(fallbackCandidate, pixels, width, height) ? fallbackCandidate : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> TryEncodeAsync(string path, byte[] pixels, int width, int height)
    {
        bool created = false;
        try
        {
            using var fileStream = new FileStream(
                path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous);
            created = true;
            using IRandomAccessStream stream = fileStream.AsRandomAccessStream();
            BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                (uint)width,
                (uint)height,
                96,
                96,
                pixels);
            await encoder.FlushAsync();
            await stream.FlushAsync();
            return true;
        }
        catch
        {
            if (created)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                }
                catch
                {
                    // Ignore cleanup failures.
                }
            }
            return false;
        }
    }

    private static string GetMediaBaseName(string? sourceMediaPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(sourceMediaPath))
            {
                string name = Path.GetFileNameWithoutExtension(sourceMediaPath);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    foreach (char invalid in Path.GetInvalidFileNameChars())
                        name = name.Replace(invalid, '_');
                    name = name.TrimEnd('.', ' ');
                    if (name.Length > 0) return name;
                }
            }
        }
        catch
        {
            // Fall through to the default name.
        }
        return "screenshot";
    }

    private static string GetFallbackDirectory()
    {
        string pictures = "";
        try { pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); }
        catch { }
        if (string.IsNullOrWhiteSpace(pictures))
        {
            try { pictures = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
            catch { }
        }
        if (string.IsNullOrWhiteSpace(pictures))
        {
            try { pictures = Path.GetTempPath(); }
            catch { pictures = "."; }
        }
        return Path.Combine(pictures, "ProPlayer", "Screenshots");
    }

    private static string BuildUniquePath(string directory, string mediaName, string stamp)
    {
        string baseName = mediaName + "_" + stamp;
        string path = Path.Combine(directory, baseName + ".png");
        for (int i = 2; i < 1000 && File.Exists(path); i++)
            path = Path.Combine(directory, baseName + "_" + i.ToString(CultureInfo.InvariantCulture) + ".png");
        return path;
    }
}
