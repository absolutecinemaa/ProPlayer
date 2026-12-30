using System.Runtime.InteropServices;

namespace ProPlayer.Media;

public enum MediaSourceKind
{
    Local = 0,
    Network = 1,
    Slow = 2,
}

public sealed record MediaSourceProfile(
    MediaSourceKind Kind,
    int VideoQueueFrames,
    int AudioTargetMs,
    int RebufferResumeFrames,
    int RebufferResumeAudioMs,
    int ThumbDebounceMs,
    int PhotoPrefetchRadius)
{
    public bool IsSlow => Kind != MediaSourceKind.Local;
}

/// <summary>
/// Fast, non-throwing Win32 classifier for local vs. network/optical media paths.
/// </summary>
public static class MediaSourceProbe
{
    private const uint DriveRemote = 4;
    private const uint DriveCdrom = 5;

    private static readonly MediaSourceProfile LocalProfile = new(
        MediaSourceKind.Local,
        VideoQueueFrames: 6,
        AudioTargetMs: 350,
        RebufferResumeFrames: 0,
        RebufferResumeAudioMs: 0,
        ThumbDebounceMs: 0,
        PhotoPrefetchRadius: 2);

    private static readonly MediaSourceProfile NetworkProfile = new(
        MediaSourceKind.Network,
        VideoQueueFrames: 24,
        AudioTargetMs: 1500,
        RebufferResumeFrames: 8,
        RebufferResumeAudioMs: 600,
        ThumbDebounceMs: 220,
        PhotoPrefetchRadius: 1);

    private static readonly MediaSourceProfile SlowProfile = new(
        MediaSourceKind.Slow,
        VideoQueueFrames: 24,
        AudioTargetMs: 1500,
        RebufferResumeFrames: 8,
        RebufferResumeAudioMs: 600,
        ThumbDebounceMs: 220,
        PhotoPrefetchRadius: 1);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveTypeW(string lpRootPathName);

    public static MediaSourceProfile Inspect(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return LocalProfile;

            string candidate = path.TrimStart();

            if (candidate.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith(@"\\.\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                return NetworkProfile;
            }

            if (candidate.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                candidate.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                candidate = candidate[4..];
            }
            else if (candidate.StartsWith(@"\\", StringComparison.Ordinal) ||
                     candidate.StartsWith("//", StringComparison.Ordinal))
            {
                return NetworkProfile;
            }

            string? root = Path.GetPathRoot(candidate);
            if (string.IsNullOrEmpty(root))
            {
                string fullPath = Path.GetFullPath(candidate);
                root = Path.GetPathRoot(fullPath);
            }
            else if (root.Length == 1 && (root[0] == '\\' || root[0] == '/'))
            {
                string fullPath = Path.GetFullPath(candidate);
                root = Path.GetPathRoot(fullPath);
            }

            if (string.IsNullOrEmpty(root))
                return LocalProfile;

            if (root.StartsWith(@"\\", StringComparison.Ordinal) ||
                root.StartsWith("//", StringComparison.Ordinal))
            {
                return NetworkProfile;
            }

            if (root.Length == 2 && root[1] == ':')
                root += "\\";

            return GetDriveTypeW(root) switch
            {
                DriveRemote => NetworkProfile,
                DriveCdrom => SlowProfile,
                _ => LocalProfile,
            };
        }
        catch
        {
            return LocalProfile;
        }
    }
}
