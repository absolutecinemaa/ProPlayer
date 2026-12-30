using System.Runtime.InteropServices;
using System.Text;

namespace ProPlayer.Media;

/// <summary>
/// Thread-safe, best-effort diagnostic logger for bug reports.
/// Writes to <c>%LOCALAPPDATA%\ProPlayer\proplayer.log</c> and rotates automatically at 256 KB.
/// </summary>
public static class DiagnosticsLog
{
    private const long MaxFileBytes = 256 * 1024;
    private const int RotateKeepBytes = 128 * 1024;

    private static readonly object Gate = new();
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPlayer");
    private static readonly string CrashLogPath = Path.Combine(LogDirectory, "crash.log");

    public static string LogPath { get; } = Path.Combine(LogDirectory, "proplayer.log");

    public static void Info(string category, string message) => Write("INFO", category, message);

    public static void Warn(string category, string message) => Write("WARN", category, message);

    public static void Error(string category, string message, Exception? ex = null)
    {
        string text = ex is null ? message : $"{message} | {ex}";
        Write("ERROR", category, text);
    }

    public static string ReadTail(int maxLines = 120)
    {
        if (maxLines <= 0) return "";
        lock (Gate)
        {
            return ReadTailUnsafe(LogPath, maxLines);
        }
    }

    public static string BuildBugReportText()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine($"ProPlayer {UpdateService.CurrentVersion}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({Environment.OSVersion.Version})");
        sb.AppendLine("Arch: x64");
        sb.AppendLine($"Time: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine();
        sb.AppendLine("--- proplayer.log ---");

        lock (Gate)
        {
            string logTail = ReadTailUnsafe(LogPath, 200);
            sb.AppendLine(string.IsNullOrEmpty(logTail) ? "(empty)" : logTail);

            string crashTail = ReadTailUnsafe(CrashLogPath, 80);
            if (!string.IsNullOrEmpty(crashTail))
            {
                sb.AppendLine();
                sb.AppendLine("--- crash.log ---");
                sb.AppendLine(crashTail);
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static void Clear()
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                File.WriteAllText(LogPath, "", Utf8NoBom);
                if (File.Exists(CrashLogPath))
                    File.WriteAllText(CrashLogPath, "", Utf8NoBom);
            }
            catch
            {
                // Best-effort only.
            }

            WriteUnsafe("INFO", "Log", "Log cleared");
        }
    }

    private static void Write(string level, string category, string message)
    {
        lock (Gate)
        {
            WriteUnsafe(level, category, message);
        }
    }

    private static void WriteUnsafe(string level, string category, string message)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            RotateIfNeededUnsafe();

            string cat = string.IsNullOrWhiteSpace(category) ? "App" : category.Trim();
            string cleanMsg = (message ?? "").Replace("\r\n", "\n").Replace('\n', ' ');
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{cat}] {cleanMsg}\r\n";
            File.AppendAllText(LogPath, line, Utf8NoBom);
        }
        catch
        {
            // Never throw from logging.
        }
    }

    private static void RotateIfNeededUnsafe()
    {
        try
        {
            var info = new FileInfo(LogPath);
            if (!info.Exists || info.Length <= MaxFileBytes)
                return;

            byte[] bytes = File.ReadAllBytes(LogPath);
            if (bytes.Length <= RotateKeepBytes)
                return;

            int start = bytes.Length - RotateKeepBytes;
            // Advance to next newline so we do not leave a broken UTF-8 character or partial line at the top.
            while (start < bytes.Length && bytes[start] != (byte)'\n')
                start++;
            if (start < bytes.Length)
                start++;

            string tempPath = LogPath + ".rot.tmp";
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, start, bytes.Length - start);
            }
            File.Move(tempPath, LogPath, overwrite: true);
        }
        catch
        {
            // Best-effort only.
        }
    }

    private static string ReadTailUnsafe(string path, int maxLines)
    {
        try
        {
            if (!File.Exists(path)) return "";
            string content = File.ReadAllText(path, Utf8NoBom);
            if (string.IsNullOrEmpty(content)) return "";

            var lines = content.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return "";

            int skip = Math.Max(0, lines.Length - maxLines);
            return string.Join(Environment.NewLine, lines, skip, lines.Length - skip);
        }
        catch
        {
            return "";
        }
    }
}
