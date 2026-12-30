using System.IO;
using System.Runtime.InteropServices;

namespace ProPlayer.Media;

/// <summary>
/// Reads the active Windows Explorer window's sort column/direction for a given directory
/// (e.g. Date Modified descending, Date Created, Size, Type, or Name) via Shell.Application
/// SortColumns in &lt;2 ms, and sorts file lists to match Explorer's exact visual order.
/// Falls back to Windows natural name sorting (StrCmpLogicalW) when no Explorer window is open.
/// </summary>
public static class ExplorerOrderHelper
{
    public enum SortKey
    {
        Name,
        DateModified,
        DateCreated,
        Size,
        Extension,
    }

    public readonly record struct FolderSortSpec(SortKey Key, bool Descending);

    private static readonly FolderSortSpec DefaultSort = new(SortKey.Name, Descending: false);

    /// <summary>
    /// Queries open Windows Explorer windows for one viewing <paramref name="directory"/>
    /// and returns its active primary sort key and direction.
    /// </summary>
    public static FolderSortSpec GetExplorerSortForDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return DefaultSort;

        string target;
        try { target = NormalizeDir(directory); }
        catch { return DefaultSort; }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return QueryExplorerSortOnSta(target);

        FolderSortSpec result = DefaultSort;
        var t = new Thread(() => result = QueryExplorerSortOnSta(target))
        {
            IsBackground = true,
            Name = "ProPlayer.ExplorerSortQuery",
        };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(400);
        return result;
    }

    private static FolderSortSpec QueryExplorerSortOnSta(string normalizedDir)
    {
        object? shellObj = null;
        object? windowsObj = null;
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return DefaultSort;

            shellObj = Activator.CreateInstance(shellType);
            if (shellObj is null) return DefaultSort;

            dynamic shell = shellObj;
            windowsObj = shell.Windows();
            if (windowsObj is null) return DefaultSort;

            dynamic windows = windowsObj;
            int count = (int)windows.Count;
            for (int i = 0; i < count; i++)
            {
                object? winObj = null;
                object? docObj = null;
                object? folderObj = null;
                object? selfObj = null;
                try
                {
                    winObj = windows.Item(i);
                    if (winObj is null) continue;
                    dynamic win = winObj;
                    docObj = win.Document;
                    if (docObj is null) continue;
                    dynamic doc = docObj;
                    folderObj = doc.Folder;
                    if (folderObj is null) continue;
                    dynamic folder = folderObj;
                    selfObj = folder.Self;
                    if (selfObj is null) continue;
                    string? folderPath = (string?)((dynamic)selfObj).Path;
                    if (string.IsNullOrWhiteSpace(folderPath)) continue;

                    if (!string.Equals(NormalizeDir(folderPath), normalizedDir, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string? sortColumns = (string?)doc.SortColumns;
                    if (!string.IsNullOrWhiteSpace(sortColumns))
                        return ParseSortColumns(sortColumns);
                }
                catch
                {
                    // Skip non-Explorer shell windows (e.g., IE/control panel frames).
                }
                finally
                {
                    ReleaseCom(selfObj);
                    ReleaseCom(folderObj);
                    ReleaseCom(docObj);
                    ReleaseCom(winObj);
                }
            }
        }
        catch
        {
        }
        finally
        {
            ReleaseCom(windowsObj);
            ReleaseCom(shellObj);
        }
        return DefaultSort;
    }

    /// <summary>
    /// Parses Explorer's SortColumns string, e.g. "prop:-System.DateModified;" or "prop:System.ItemNameDisplay;".
    /// </summary>
    public static FolderSortSpec ParseSortColumns(string sortColumns)
    {
        if (string.IsNullOrWhiteSpace(sortColumns)) return DefaultSort;

        string s = sortColumns.Trim();
        if (s.StartsWith("prop:", StringComparison.OrdinalIgnoreCase))
            s = s[5..];

        int semi = s.IndexOf(';');
        string primary = (semi >= 0 ? s[..semi] : s).Trim();
        if (primary.Length == 0) return DefaultSort;

        bool descending = false;
        if (primary[0] == '-')
        {
            descending = true;
            primary = primary[1..];
        }
        else if (primary[0] == '+')
        {
            primary = primary[1..];
        }

        SortKey key = primary.ToLowerInvariant() switch
        {
            "system.datemodified" or "system.itemdate" or "system.photo.datetaken" or "system.media.dateencoded" => SortKey.DateModified,
            "system.datecreated" => SortKey.DateCreated,
            "system.size" => SortKey.Size,
            "system.itemtypetext" or "system.fileextension" or "system.itemtype" => SortKey.Extension,
            _ => SortKey.Name,
        };

        return new FolderSortSpec(key, descending);
    }

    /// <summary>
    /// Sorts <paramref name="files"/> in place to match the open Explorer window's sort order for
    /// <paramref name="directory"/> (or natural name order if Explorer isn't open to that folder).
    /// </summary>
    public static void SortLikeExplorer(string directory, List<string> files)
    {
        if (files.Count < 2) return;

        FolderSortSpec spec = GetExplorerSortForDirectory(directory);
        if (spec.Key == SortKey.Name)
        {
            files.Sort((a, b) =>
            {
                int cmp = StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b));
                return spec.Descending ? -cmp : cmp;
            });
            return;
        }

        // Pre-fetch metadata once per file (O(N) instead of O(N log N) Win32 calls during Sort).
        var keyed = new (string Path, string Name, long Metric, string Ext)[files.Count];
        for (int i = 0; i < files.Count; i++)
        {
            string p = files[i];
            string name = Path.GetFileName(p);
            long metric = 0;
            string ext = "";
            try
            {
                switch (spec.Key)
                {
                    case SortKey.DateModified:
                        metric = File.GetLastWriteTimeUtc(p).Ticks;
                        break;
                    case SortKey.DateCreated:
                        metric = File.GetCreationTimeUtc(p).Ticks;
                        break;
                    case SortKey.Size:
                        metric = new FileInfo(p).Length;
                        break;
                    case SortKey.Extension:
                        ext = Path.GetExtension(p);
                        break;
                }
            }
            catch
            {
            }
            keyed[i] = (p, name, metric, ext);
        }

        Array.Sort(keyed, (a, b) =>
        {
            int cmp = spec.Key == SortKey.Extension
                ? StringComparer.OrdinalIgnoreCase.Compare(a.Ext, b.Ext)
                : a.Metric.CompareTo(b.Metric);

            if (cmp != 0)
                return spec.Descending ? -cmp : cmp;

            int nameCmp = StrCmpLogicalW(a.Name, b.Name);
            return spec.Descending ? -nameCmp : nameCmp;
        });

        for (int i = 0; i < keyed.Length; i++)
            files[i] = keyed[i].Path;
    }

    private static string NormalizeDir(string dir)
    {
        string full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Length == 2 && full[1] == ':')
            full += Path.DirectorySeparatorChar;
        return full;
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try { Marshal.FinalReleaseComObject(obj); } catch { }
        }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string x, string y);
}
