using System.IO;
using System.Text.Json;
using PhoneFusion.Core.Engine;

namespace PhoneFusion.App;

/// <summary>User choices, remembered between runs in %LOCALAPPDATA%\PhoneFusion\settings.json.</summary>
public sealed class Settings
{
    public AudioRoute Sound { get; set; } = AudioRoute.Laptop;
    public string Quality { get; set; } = QualityPreset.Balanced.Name;
    /// <summary>While the phone window is open, switch the phone's own screen off again whenever it wakes.</summary>
    public bool KeepPhoneScreenOff { get; set; } = true;
    /// <summary>Turn two-finger touchpad movement into a finger drag on the phone, instead of mouse-wheel scrolling.</summary>
    /// Off by default: the present implementation moves the real pointer, and an automated test of it
    /// (wheel events injected by another program) deadlocked inside Windows' input system twice, leaving
    /// processes that could not be ended. It stays off until swipes are injected on the phone instead.
    public bool TouchpadSwipes { get; set; } = false;
    /// <summary>Window pixels the virtual finger moves per unit of touchpad movement.</summary>
    public double SwipeSensitivity { get; set; } = 0.5;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneFusion", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception e) when (e is JsonException or IOException) { /* fall back to defaults */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (IOException) { /* a setting that cannot be saved still applies to this run */ }
    }
}
