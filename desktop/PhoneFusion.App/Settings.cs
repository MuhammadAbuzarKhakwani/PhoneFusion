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
    /// The drag is injected on the phone; nothing on the laptop's own pointer is moved.
    public bool TouchpadSwipes { get; set; } = true;
    /// <summary>Fraction of the phone's screen the virtual finger travels per 1000 units of touchpad movement.</summary>
    public double SwipeGain { get; set; } = 1.0;

    /// <summary>Connect to the phone over Wi-Fi once it has been set up over the cable.</summary>
    public bool Wireless { get; set; } = true;
    /// <summary>Where the phone was last reached over Wi-Fi, and which phone that is.</summary>
    /// <summary>
    /// During a SIM call, use the laptop's microphone and speakers. Work in progress and off by default:
    /// both directions are clear in a real call on the test phone, but echo is not solved on a laptop
    /// whose sound driver offers no echo cancellation, and it depends on the phone's audio hardware.
    /// While off, calls use the phone's own microphone and speaker as usual.
    /// </summary>
    public bool CallsThroughLaptop { get; set; }
    /// <summary>Close the laptop microphone while the caller speaks, so they do not hear themselves. Off for headphones.</summary>
    public bool CallEchoGate { get; set; } = true;
    /// <summary>Switch the phone's own microphone off while the laptop handles a call.</summary>
    public bool CallMutePhoneMicrophone { get; set; } = true;
    /// <summary>Draw a ring under the pointer the instant a click lands on the phone window.</summary>
    public bool InstantTouchFeedback { get; set; } = true;
    /// <summary>Over Wi-Fi, how long sound is held before it is played, in milliseconds, to ride out stalls (0 = the engine's 50).</summary>
    public int WifiSoundHoldMs { get; set; } = 200;
    /// <summary>Over Wi-Fi, send a smaller, lighter picture than the chosen quality asks for.</summary>
    public bool LighterOverWifi { get; set; } = true;
    /// <summary>The scheduling policy for files sent to the phone (a key from SendPolicies). SRTF: a small file is not kept waiting behind a large one.</summary>
    /// <summary>File sending rests after every chunk while the pointer is over the phone window, so touches and video come first.</summary>
    public bool TransfersYieldToPhoneWindow { get; set; } = true;
    public string TransferPolicy { get; set; } = "srtf";
    public string? WirelessAddress { get; set; }
    public string? WirelessPhoneSerial { get; set; }
    public List<string> WirelessKnownAddresses { get; set; } = [];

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

    /// <summary>Set by the layout preview, whose switches must never change the real settings file.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeverSave { get; set; }

    public void Save()
    {
        if (NeverSave) return;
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
