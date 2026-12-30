using System.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace ProPlayer.Media;

public sealed class MediaItem : INotifyPropertyChanged
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";

    private ImageSource? _thumb;
    public ImageSource? Thumb
    {
        get => _thumb;
        set
        {
            if (ReferenceEquals(_thumb, value)) return;
            _thumb = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static MediaItem FromPath(string path) => new()
    {
        Path = path,
        Name = System.IO.Path.GetFileNameWithoutExtension(path),
    };
}

public static class MediaLibrary
{
    private static readonly string[] Extensions =
    {
        ".mp4", ".mov", ".mkv", ".avi", ".mxf", ".m4v", ".webm",
        ".wmv", ".ts", ".m2ts", ".mpg", ".mpeg", ".3gp", ".mts",
    };

    private static readonly string StorePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ProPlayer", "recent.json");

    public static List<string> LoadRecent()
    {
        try
        {
            if (!System.IO.File.Exists(StorePath)) return new List<string>();
            var json = System.IO.File.ReadAllText(StorePath);
            return System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static void SaveRecent(IEnumerable<string> paths)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(StorePath)!;
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(StorePath, System.Text.Json.JsonSerializer.Serialize(paths.Take(24)));
        }
        catch { }
    }

    public static List<string> ScanVideos(int max = 300)
    {
        var result = new List<string>();
        var roots = new List<string>();

        void TryAdd(Environment.SpecialFolder folder)
        {
            try
            {
                var p = Environment.GetFolderPath(folder);
                if (!string.IsNullOrEmpty(p) && System.IO.Directory.Exists(p) && !roots.Contains(p))
                    roots.Add(p);
            }
            catch { }
        }

        TryAdd(Environment.SpecialFolder.MyVideos);
        TryAdd(Environment.SpecialFolder.MyDocuments);
        TryAdd(Environment.SpecialFolder.UserProfile);

        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AppData", "Windows", "ProgramData", "node_modules", ".git",
            "packages", "bin", "obj", "$Recycle.Bin", "System Volume Information",
        };

        foreach (var root in roots)
        {
            var stack = new Stack<(string Path, int Depth)>();
            stack.Push((root, 0));

            while (stack.Count > 0 && result.Count < max)
            {
                var (dir, depth) = stack.Pop();
                try
                {
                    foreach (var file in System.IO.Directory.EnumerateFiles(dir))
                    {
                        if (result.Count >= max) return result;
                        if (Extensions.Contains(System.IO.Path.GetExtension(file).ToLowerInvariant()))
                            result.Add(file);
                    }

                    if (depth >= 4) continue;
                    foreach (var sub in System.IO.Directory.EnumerateDirectories(dir))
                    {
                        var name = System.IO.Path.GetFileName(sub);
                        if (skip.Contains(name)) continue;
                        try
                        {
                            var attrs = System.IO.File.GetAttributes(sub);
                            if (attrs.HasFlag(System.IO.FileAttributes.Hidden)) continue;
                        }
                        catch { }
                        stack.Push((sub, depth + 1));
                    }
                }
                catch { }
            }
        }

        return result;
    }
}
