using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ProPlayer.Media;

/// <summary>
/// Reads and writes standard UTF-8 SRT sidecar subtitle files.
/// </summary>
public static partial class SubtitleStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"</?[a-zA-Z][^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"^\s*(\d+):(\d{1,2}):(\d{1,2})[,.](\d{1,3})\s*-->\s*(\d+):(\d{1,2}):(\d{1,2})[,.](\d{1,3})(?:\s.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TimeRangeRegex();

    /// <summary>
    /// Returns the sidecar SRT path for <paramref name="mediaPath"/>:
    /// replaces its extension with <c>.srt</c>, or appends <c>.srt</c> when it has no extension.
    /// </summary>
    public static string GetSidecarPath(string mediaPath)
    {
        if (string.IsNullOrEmpty(mediaPath)) return "";
        return Path.ChangeExtension(mediaPath, ".srt");
    }

    /// <summary>
    /// Parses a UTF-8 SRT file into subtitle events sorted by <see cref="SubtitleEvent.StartUs"/>.
    /// Returns an empty list if the file is missing, unreadable, or malformed; never throws.
    /// </summary>
    public static List<SubtitleEvent> LoadSrt(string srtPath)
    {
        var result = new List<SubtitleEvent>();
        if (string.IsNullOrWhiteSpace(srtPath)) return result;

        try
        {
            if (!File.Exists(srtPath)) return result;

            string content = File.ReadAllText(srtPath, Utf8NoBom);
            if (content.Length > 0 && content[0] == '\uFEFF')
                content = content[1..];

            var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal)
                               .Replace('\r', '\n')
                               .Split('\n');

            int i = 0;
            while (i < lines.Length)
            {
                // Skip blank lines separating cue blocks.
                while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i])) i++;
                if (i >= lines.Length) break;

                // Optional numeric sequence index line before the timestamp line.
                int timeLineIdx = i;
                if (!TryParseTimeRange(lines[timeLineIdx], out long startUs, out long endUs))
                {
                    if (IsSequenceNumber(lines[i]) && i + 1 < lines.Length &&
                        TryParseTimeRange(lines[i + 1], out startUs, out endUs))
                    {
                        timeLineIdx = i + 1;
                    }
                    else
                    {
                        i++;
                        continue;
                    }
                }

                // Collect cue text lines until the next blank line (or EOF).
                var textBuilder = new StringBuilder();
                i = timeLineIdx + 1;
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
                {
                    if (textBuilder.Length > 0) textBuilder.Append('\n');
                    textBuilder.Append(lines[i]);
                    i++;
                }

                if (endUs < startUs) continue;

                string text = CleanCueText(textBuilder.ToString());
                if (text.Length == 0) continue;

                result.Add(new SubtitleEvent(startUs, endUs, text));
            }

            result.Sort(static (a, b) =>
            {
                int cmp = a.StartUs.CompareTo(b.StartUs);
                return cmp != 0 ? cmp : a.EndUs.CompareTo(b.EndUs);
            });
        }
        catch
        {
            return new List<SubtitleEvent>();
        }

        return result;
    }

    /// <summary>
    /// Writes <paramref name="events"/> as standard UTF-8 (no BOM) SRT atomically via a temp file
    /// in the same directory followed by <see cref="File.Move(string, string, bool)"/>.
    /// </summary>
    public static void SaveSrt(string srtPath, IReadOnlyList<SubtitleEvent> events)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(srtPath);
        ArgumentNullException.ThrowIfNull(events);

        string? directory = Path.GetDirectoryName(srtPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var ordered = new List<SubtitleEvent>(events.Count);
        foreach (var ev in events)
        {
            if (ev is null) continue;
            string text = (ev.Text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal)
                                         .Replace('\r', '\n')
                                         .Trim();
            if (text.Length == 0) continue;
            long start = Math.Max(0, ev.StartUs);
            long end = Math.Max(start, ev.EndUs);
            ordered.Add(new SubtitleEvent(start, end, text));
        }

        ordered.Sort(static (a, b) =>
        {
            int cmp = a.StartUs.CompareTo(b.StartUs);
            return cmp != 0 ? cmp : a.EndUs.CompareTo(b.EndUs);
        });

        var sb = new StringBuilder(ordered.Count * 64);
        for (int i = 0; i < ordered.Count; i++)
        {
            var ev = ordered[i];
            sb.Append(i + 1).Append("\r\n");
            sb.Append(FormatTimestamp(ev.StartUs))
              .Append(" --> ")
              .Append(FormatTimestamp(ev.EndUs))
              .Append("\r\n");
            sb.Append(ev.Text.Replace("\n", "\r\n", StringComparison.Ordinal))
              .Append("\r\n\r\n");
        }

        string tempPath = srtPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tempPath, sb.ToString(), Utf8NoBom);
            File.Move(tempPath, srtPath, overwrite: true);
            tempPath = "";
        }
        finally
        {
            if (tempPath.Length > 0)
            {
                try { File.Delete(tempPath); }
                catch { }
            }
        }
    }

    private static bool IsSequenceNumber(string line)
    {
        var span = line.AsSpan().Trim();
        if (span.IsEmpty) return false;
        foreach (char c in span)
        {
            if (c is < '0' or > '9') return false;
        }
        return true;
    }

    private static bool TryParseTimeRange(string line, out long startUs, out long endUs)
    {
        startUs = 0;
        endUs = 0;
        var m = TimeRangeRegex().Match(line);
        if (!m.Success) return false;

        startUs = ToMicroseconds(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
        endUs = ToMicroseconds(m.Groups[5].Value, m.Groups[6].Value, m.Groups[7].Value, m.Groups[8].Value);
        return true;
    }

    private static long ToMicroseconds(string hours, string minutes, string seconds, string fraction)
    {
        long h = long.Parse(hours, CultureInfo.InvariantCulture);
        long m = long.Parse(minutes, CultureInfo.InvariantCulture);
        long s = long.Parse(seconds, CultureInfo.InvariantCulture);
        long ms = fraction.Length switch
        {
            1 => long.Parse(fraction, CultureInfo.InvariantCulture) * 100,
            2 => long.Parse(fraction, CultureInfo.InvariantCulture) * 10,
            _ => long.Parse(fraction, CultureInfo.InvariantCulture),
        };
        return ((h * 3600 + m * 60 + s) * 1000 + ms) * 1000;
    }

    private static string FormatTimestamp(long us)
    {
        long totalMs = (Math.Max(0, us) + 500) / 1000;
        long ms = totalMs % 1000;
        long totalSec = totalMs / 1000;
        long s = totalSec % 60;
        long totalMin = totalSec / 60;
        long m = totalMin % 60;
        long h = totalMin / 60;
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00},{ms:000}");
    }

    private static string CleanCueText(string raw)
    {
        if (raw.Length == 0) return "";
        string text = BrTagRegex().Replace(raw, "\n");
        text = HtmlTagRegex().Replace(text, "");
        if (text.Contains('&', StringComparison.Ordinal))
            text = WebUtility.HtmlDecode(text);
        return text.Trim();
    }
}
