using System.Globalization;

namespace PhoneFusion.Core.Engine;

/// <summary>
/// Everything PhoneFusion asks of one engine process, translated to engine command-line flags in one
/// place. When the engine is upgraded, this file and docs/engine-flags.md are the only things to check.
/// </summary>
public sealed record EngineOptions
{
    public required string Serial { get; init; }
    public string WindowTitle { get; init; } = "PhoneFusion";

    /// <summary>Package to start on a new virtual display. Null mirrors the phone's main screen.</summary>
    public string? AppPackage { get; init; }
    /// <summary>Virtual display size such as "1080x1920"; null lets the engine copy the phone's.</summary>
    public string? VirtualDisplaySize { get; init; }

    /// <summary>
    /// "front" or "back": show the phone's camera instead of its screen (Android 12+). A camera window
    /// has no input control and does not touch the phone's screen or audio.
    /// </summary>
    public string? CameraFacing { get; init; }

    public bool Video { get; init; } = true;
    /// <summary>Only one engine process per phone may own audio, or it plays twice.</summary>
    public bool Audio { get; init; } = true;
    /// <summary>Keep the sound playing on the phone as well as on the laptop (Android 13+).</summary>
    public bool AudioAlsoOnPhone { get; init; }
    public bool Window { get; init; } = true;
    public bool Borderless { get; init; }
    public bool TurnPhoneScreenOff { get; init; } = true;
    public bool StayAwake { get; init; } = true;
    public bool UhidKeyboard { get; init; } = true;
    public bool UhidMouse { get; init; }

    public int? MaxFps { get; init; }
    public int? MaxSize { get; init; }
    public string? VideoBitRate { get; init; }
    public string? VideoCodec { get; init; }
    public bool PrintFps { get; init; } = true;
    /// <summary>
    /// How much sound the engine holds before playing it, in milliseconds (the engine's own default is 50).
    /// Sound that arrives later than this is heard as a break, so a link with stalls needs more.
    /// </summary>
    public int? AudioBufferMs { get; init; }
    /// <summary>Encoder settings passed to the phone's video encoder, as "key:type=value,..." (engine syntax).</summary>
    public string? VideoCodecOptions { get; init; }
    /// <summary>Further engine flags, for experiments.</summary>
    public IReadOnlyList<string> Extra { get; init; } = [];

    public (int X, int Y, int Width, int Height)? WindowBounds { get; init; }

    public IReadOnlyList<string> ToArguments()
    {
        var a = new List<string> { $"--serial={Serial}", $"--window-title={WindowTitle}" };

        if (CameraFacing is not null)
        {
            a.Add("--video-source=camera");
            a.Add($"--camera-facing={CameraFacing}");
            a.Add("--no-audio");
            if (MaxFps is { } cameraFps) a.Add($"--camera-fps={cameraFps}");
            if (MaxSize is { } cameraSize) a.Add($"--max-size={cameraSize}");
            if (PrintFps) a.Add("--print-fps");
            return a;
        }

        if (!Video) a.Add("--no-video");
        if (Audio && AudioAlsoOnPhone)
        {
            // Duplication needs the playback capture source; the default source takes the sound away from the phone.
            a.Add("--audio-source=playback");
            a.Add("--audio-dup");
        }
        if (!Audio) a.Add("--no-audio");
        else if (AudioBufferMs is { } hold) a.Add($"--audio-buffer={hold.ToString(CultureInfo.InvariantCulture)}");
        if (!Window) a.Add("--no-window");

        if (Video && AppPackage is not null)
        {
            a.Add(VirtualDisplaySize is null ? "--new-display" : $"--new-display={VirtualDisplaySize}");
            a.Add($"--start-app={AppPackage}");
        }

        if (TurnPhoneScreenOff) a.Add("--turn-screen-off");
        if (StayAwake) a.Add("--stay-awake");
        if (UhidKeyboard) a.Add("--keyboard=uhid");
        if (UhidMouse) a.Add("--mouse=uhid");

        if (Video)
        {
            if (MaxFps is { } fps) a.Add($"--max-fps={fps}");
            if (MaxSize is { } size) a.Add($"--max-size={size}");
            if (VideoBitRate is not null) a.Add($"--video-bit-rate={VideoBitRate}");
            if (VideoCodec is not null) a.Add($"--video-codec={VideoCodec}");
            if (VideoCodecOptions is not null) a.Add($"--video-codec-options={VideoCodecOptions}");
            if (PrintFps) a.Add("--print-fps");
        }

        a.AddRange(Extra);
        if (Window)
        {
            if (Borderless) a.Add("--window-borderless");
            if (WindowBounds is { } b)
            {
                a.Add($"--window-x={b.X.ToString(CultureInfo.InvariantCulture)}");
                a.Add($"--window-y={b.Y.ToString(CultureInfo.InvariantCulture)}");
                a.Add($"--window-width={b.Width.ToString(CultureInfo.InvariantCulture)}");
                a.Add($"--window-height={b.Height.ToString(CultureInfo.InvariantCulture)}");
            }
        }
        return a;
    }
}
