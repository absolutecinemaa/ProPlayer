using System.Text;
using System.Text.Json;

namespace ProPlayer.Media;

/// <summary>Describes a recently opened media file.</summary>
public sealed class RecentEntry
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime OpenedAt { get; set; }
}

/// <summary>
/// Stores the list of recently opened files as JSON under the user's local application data folder.
/// All operations are best-effort and never throw for missing or corrupt storage.
/// </summary>
public static class RecentStore
{
    private const int MaxEntries = 20;

    private static readonly object Gate = new();
    private static readonly string StoreDirectory = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPlayer");
    private static readonly string StorePath = System.IO.Path.Combine(StoreDirectory, "recent.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Loads recent entries, newest first, keeping only files that still exist (at most 20).</summary>
    public static List<RecentEntry> Load()
    {
        lock (Gate)
        {
            try
            {
                if (!System.IO.File.Exists(StorePath)) return new List<RecentEntry>();

                string json = System.IO.File.ReadAllText(StorePath);
                var entries = JsonSerializer.Deserialize<List<RecentEntry>>(json, JsonOptions);
                if (entries is null) return new List<RecentEntry>();

                var result = new List<RecentEntry>();
                foreach (var entry in entries)
                {
                    if (entry is null || string.IsNullOrWhiteSpace(entry.Path)) continue;

                    bool exists;
                    try { exists = System.IO.File.Exists(entry.Path); }
                    catch { exists = false; }
                    if (!exists) continue;

                    string name = entry.Name ?? "";
                    if (name.Length == 0)
                    {
                        try { name = System.IO.Path.GetFileName(entry.Path) ?? ""; }
                        catch { name = ""; }
                    }

                    result.Add(new RecentEntry
                    {
                        Path = entry.Path,
                        Name = name,
                        OpenedAt = entry.OpenedAt,
                    });
                }

                return result
                    .OrderByDescending(e => e.OpenedAt)
                    .Take(MaxEntries)
                    .ToList();
            }
            catch
            {
                return new List<RecentEntry>();
            }
        }
    }

    /// <summary>Adds or moves <paramref name="path"/> to the top of the recent list and persists it.</summary>
    public static void Add(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        lock (Gate)
        {
            try
            {
                var entries = Load();
                entries.RemoveAll(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));

                string name;
                try { name = System.IO.Path.GetFileName(path) ?? ""; }
                catch { name = ""; }

                entries.Insert(0, new RecentEntry
                {
                    Path = path,
                    Name = name,
                    OpenedAt = DateTime.Now,
                });

                if (entries.Count > MaxEntries)
                    entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);

                Save(entries);
            }
            catch
            {
                // Best-effort only.
            }
        }
    }

    /// <summary>Empties the stored recent list (writes an empty list to recent.json).</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            try { Save(new List<RecentEntry>()); }
            catch { /* Best-effort only. */ }
        }
    }

    private static void Save(List<RecentEntry> entries)
    {
        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(StoreDirectory);
            string json = JsonSerializer.Serialize(entries, JsonOptions);
            tempPath = StorePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            System.IO.File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            System.IO.File.Move(tempPath, StorePath, overwrite: true);
            tempPath = null;
        }
        catch
        {
            // Best-effort only.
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
}
