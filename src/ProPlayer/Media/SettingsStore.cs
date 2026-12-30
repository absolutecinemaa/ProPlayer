using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProPlayer.Media;

/// <summary>Visual layout style for the player control bar.</summary>
public enum PlayerBarStyle
{
    Floating = 0,
    FullWidth = 1,
}

/// <summary>Format used for the right-hand time indicator.</summary>
public enum TimeDisplayMode
{
    Duration = 0,
    Remaining = 1,
    Timecode = 2,
}

/// <summary>Saved window position and size in physical pixels.</summary>
public sealed class SavedWindowBounds
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>Persistent user preferences stored in settings.json.</summary>
public sealed class AppSettings
{
    public PlayerBarStyle BarStyle { get; set; } = PlayerBarStyle.Floating;
    public bool HardwareDecode { get; set; } = true;
    public bool Checkerboard { get; set; } = true;
    public float Volume { get; set; } = 1f;
    public float LoudnessNormStrength { get; set; } = 0f;
    public string AudioOutputDeviceId { get; set; } = "";
    public TimeDisplayMode TimeMode { get; set; } = TimeDisplayMode.Duration;
    public bool SaveProjectorsOnExit { get; set; } = false;
    public List<string> SavedProjectorDisplays { get; set; } = new();
    public string Language { get; set; } = "auto";
    public bool AutoApplyLut { get; set; } = true;
    public bool CheckUpdatesOnStart { get; set; } = true;
    public bool ShowStepButtons { get; set; } = true;
    public bool ShowLoopButton { get; set; } = true;
    public bool ShowSpeedButton { get; set; } = true;
    public bool ShowMarkerButton { get; set; } = true;
    public bool ShowScreenshotButton { get; set; } = true;
    public bool ShowFullscreenButton { get; set; } = true;
    public bool ShowAudioWaveform { get; set; } = true;
    public bool SolidFillUi { get; set; } = false;
    public SavedWindowBounds? AudioWindowBounds { get; set; }
    public SavedWindowBounds? PhotoWindowBounds { get; set; }
}

/// <summary>
/// Persists application settings as JSON under the user's local application data folder.
/// All operations are best-effort and never throw for missing or corrupt storage.
/// </summary>
public static class SettingsStore
{
    private static readonly object Gate = new();
    private static readonly string StoreDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProPlayer");
    private static readonly string StorePath = Path.Combine(StoreDirectory, "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: true) },
    };

    /// <summary>Loads persisted settings, returning defaults on missing or corrupt files.</summary>
    public static AppSettings Load()
    {
        lock (Gate)
        {
            try
            {
                if (!File.Exists(StorePath)) return new AppSettings();

                string json = File.ReadAllText(StorePath, Encoding.UTF8);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings is null) return new AppSettings();

                if (!Enum.IsDefined(settings.BarStyle))
                    settings.BarStyle = PlayerBarStyle.Floating;
                if (!Enum.IsDefined(settings.TimeMode))
                    settings.TimeMode = TimeDisplayMode.Duration;
                if (float.IsNaN(settings.Volume) || float.IsInfinity(settings.Volume))
                    settings.Volume = 1f;
                else
                    settings.Volume = Math.Clamp(settings.Volume, 0f, 3f);
                if (float.IsNaN(settings.LoudnessNormStrength) || float.IsInfinity(settings.LoudnessNormStrength))
                    settings.LoudnessNormStrength = 0f;
                else
                    settings.LoudnessNormStrength = Math.Clamp(settings.LoudnessNormStrength, 0f, 1f);
                settings.AudioOutputDeviceId ??= "";
                settings.SavedProjectorDisplays ??= new();
                if (string.IsNullOrWhiteSpace(settings.Language))
                    settings.Language = "auto";

                return settings;
            }
            catch
            {
                return new AppSettings();
            }
        }
    }

    /// <summary>Writes <paramref name="settings"/> atomically to settings.json (UTF-8, indented).</summary>
    public static void Save(AppSettings settings)
    {
        if (settings is null) return;

        lock (Gate)
        {
            string? tempPath = null;
            try
            {
                Directory.CreateDirectory(StoreDirectory);
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                tempPath = StorePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tempPath, StorePath, overwrite: true);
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
                    try { File.Delete(tempPath); }
                    catch { }
                }
            }
        }
    }
}
