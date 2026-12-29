namespace PhoneFusion.Core.Engine;

/// <summary>Where the phone's sound is heard during a session.</summary>
public enum AudioRoute
{
    /// <summary>Through the laptop's speakers; the phone is silent.</summary>
    Laptop,
    /// <summary>The phone keeps its own sound; nothing is sent to the laptop.</summary>
    Phone,
    /// <summary>Both at once (Android 13 and later).</summary>
    Both,
}

/// <summary>
/// A named set of engine parameters. The values are first settings taken from a quick comparison on
/// one phone (experiments/tune-engine.ps1); experiments E3 and E4 replace them with measured choices.
/// </summary>
public sealed record QualityPreset(string Name, string Description, int? MaxSize, int? MaxFps, string? BitRate)
{
    public static readonly QualityPreset BatterySaver =
        new("Battery saver", "Smaller picture, 30 frames a second", 1024, 30, "2M");
    public static readonly QualityPreset Balanced =
        new("Balanced", "Full detail on a laptop screen, 60 frames a second", 1920, 60, "8M");
    public static readonly QualityPreset Game =
        new("Game", "Phone's full resolution and frame rate", null, null, "12M");

    public static readonly IReadOnlyList<QualityPreset> All = [BatterySaver, Balanced, Game];

    public static QualityPreset ByName(string? name) => All.FirstOrDefault(p => p.Name == name) ?? Balanced;

    public EngineOptions Apply(EngineOptions options) =>
        options with { MaxSize = MaxSize, MaxFps = MaxFps, VideoBitRate = BitRate };
}

public static class AudioRouteExtensions
{
    public static EngineOptions Apply(this AudioRoute route, EngineOptions options) => route switch
    {
        AudioRoute.Phone => options with { Audio = false },
        AudioRoute.Both => options with { Audio = true, AudioAlsoOnPhone = true },
        _ => options with { Audio = true, AudioAlsoOnPhone = false },
    };
}
