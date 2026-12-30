using System.Net.Http.Headers;
using System.Text.Json;

namespace ProPlayer.Media;

/// <summary>Details of an available ProPlayer update from GitHub Releases.</summary>
public sealed record UpdateInfo(
    string LatestVersion,
    string ReleaseNotes,
    string HtmlUrl,
    string? InstallerUrl);

/// <summary>
/// Non-blocking GitHub Releases update checker. Never throws on network,
/// rate-limit, offline, or malformed response errors.
/// </summary>
public static class UpdateService
{
    public const string CurrentVersion = "0.7.0 Beta";

    /// <summary>GitHub repository slug (<c>owner/repo</c>) queried for latest release.</summary>
    public const string RepoSlug = "absolutecinemaa/ProPlayer";

    private static readonly HttpClient Client = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5),
        };
        http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("ProPlayer", CurrentVersion));
        http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>
    /// Queries GitHub Releases for the latest release and returns <see cref="UpdateInfo"/>
    /// only when the remote SemVer tag is strictly greater than <see cref="CurrentVersion"/>.
    /// Returns <c>null</c> when up to date or if any error occurs.
    /// </summary>
    public static async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            string url = $"https://api.github.com/repos/{RepoSlug}/releases/latest";
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token)
                .ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token)
                .ConfigureAwait(false);

            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string rawTag = root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString() ?? ""
                : "";
            string cleanTag = StripVersionPrefix(rawTag);

            if (!TryParseSemVer(cleanTag, out var latestVer)) return null;
            if (!TryParseSemVer(CurrentVersion, out var currentVer)) return null;
            if (latestVer <= currentVer) return null;

            string notes = root.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.String
                ? bodyEl.GetString() ?? ""
                : "";
            string htmlUrl = root.TryGetProperty("html_url", out var htmlEl) && htmlEl.ValueKind == JsonValueKind.String
                ? htmlEl.GetString() ?? ""
                : $"https://github.com/{RepoSlug}/releases/latest";

            string? installerUrl = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object) continue;
                    string name = asset.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                        ? nameEl.GetString() ?? ""
                        : "";
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    string dl = asset.TryGetProperty("browser_download_url", out var dlEl) && dlEl.ValueKind == JsonValueKind.String
                        ? dlEl.GetString() ?? ""
                        : "";
                    if (!string.IsNullOrWhiteSpace(dl))
                    {
                        installerUrl = dl;
                        break;
                    }
                }
            }

            return new UpdateInfo(cleanTag, notes, htmlUrl, installerUrl);
        }
        catch
        {
            return null;
        }
    }

    private static string StripVersionPrefix(string raw)
    {
        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..];
        return s.Trim();
    }

    private static bool TryParseSemVer(string text, out Version normalized)
    {
        normalized = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;

        string core = text;
        int dash = core.IndexOfAny(new[] { '-', ' ' });
        if (dash >= 0) core = core[..dash];
        int plus = core.IndexOf('+');
        if (plus >= 0) core = core[..plus];

        if (!Version.TryParse(core, out var parsed)) return false;
        normalized = new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }
}
