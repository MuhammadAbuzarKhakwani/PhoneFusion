namespace PhoneFusion.Core.Setup;

/// <summary>What a connected phone said about itself.</summary>
public sealed record PhoneInfo(int ApiLevel, string AndroidVersion, string Maker, string Model)
{
    /// <summary>The four "getprop" values PhoneFusion asks for, in the order <see cref="Parse"/> expects them.</summary>
    public const string Query =
        "getprop ro.build.version.sdk; getprop ro.build.version.release; getprop ro.product.manufacturer; getprop ro.product.model";

    /// <summary>Reads the answer to <see cref="Query"/>: four lines. Null if the phone answered something else.</summary>
    public static PhoneInfo? Parse(string output)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).ToArray();
        if (lines.Length < 4 || !int.TryParse(lines[0], out var api) || api <= 0) return null;
        return new PhoneInfo(api, lines[1], lines[2], lines[3]);
    }
}

/// <summary>
/// What differs from phone to phone: which features an Android version allows, where each maker hides
/// the USB debugging switch, and the extra switches some makers add.
///
/// The Android version limits for the screen, sound and camera are the engine's own (scrcpy 5.2
/// documentation); those for the phone-side programs come from this project's code (they are built
/// for Android 8.0 and later; call audio uses a function that exists since Android 13). Only Android 15
/// on one Motorola phone has been run by this project: everything else here is expected, not tested,
/// and docs/COMPATIBILITY.md says so.
/// </summary>
public static class PhoneGuide
{
    /// <summary>Features this phone's Android version does not allow, oldest limit first. Empty for Android 13 and later.</summary>
    public static IReadOnlyList<Finding> AndroidLimits(PhoneInfo phone)
    {
        var api = phone.ApiLevel;
        var found = new List<Finding>();
        var name = $"Android {phone.AndroidVersion}";

        if (api < 21)
        {
            found.Add(new("android-too-old", Severity.Blocks,
                $"This phone runs {name}. The mirroring engine needs Android 5.0 or later, so PhoneFusion cannot show this phone.",
                "Use a phone with Android 5.0 or later (Android 13 or later for every feature)."));
            return found;
        }
        if (api < 26)
            found.Add(new("android-no-phone-side", Severity.Limits,
                $"This phone runs {name}. The screen can be shown and controlled, but PhoneFusion's phone-side programs need Android 8.0 or later: " +
                "the dashboard, two-finger touchpad swipes, lock detection and fingerprint unlock will not work, and the log will show the phone app failing to install.",
                "Nothing to do on this phone. A phone with Android 8.0 or later has these features."));
        if (api < 30)
            found.Add(new("android-no-sound", Severity.Limits,
                $"This phone runs {name}. Phone sound cannot be played on the laptop: Android allows that from version 11.",
                "Sound keeps playing on the phone. In the tray menu choose Sound plays on, Phone speaker."));
        else if (api == 30)
            found.Add(new("android-11-sound", Severity.Note,
                "This phone runs Android 11. Sound reaches the laptop only if the phone is unlocked at the moment the phone window opens.",
                "Unlock the phone before opening the phone window."));
        if (api < 31)
            found.Add(new("android-no-camera", Severity.Limits,
                $"This phone runs {name}. Showing the phone's camera in a laptop window needs Android 12 or later.",
                "The Camera entries in the tray menu will not work with this phone."));
        if (api < 33)
            found.Add(new("android-no-calls", Severity.Limits,
                $"This phone runs {name}. Two things need Android 13 or later: calls through the laptop's microphone and speakers, and sound on the laptop and the phone at once.",
                "Calls stay on the phone. For sound, choose Laptop speakers or Phone speaker in the tray menu."));
        return found;
    }

    /// <summary>
    /// Extra switches some makers put next to USB debugging. Without them the phone shows on the laptop
    /// but ignores clicks, or refuses the phone app. From the makers' and the engine's documentation.
    /// </summary>
    public static Finding? MakerNote(string maker)
    {
        var steps = MakerExtras(Normalise(maker));
        return steps is null ? null : new("maker-extra-switch", Severity.Note,
            $"{Display(maker)} phones have extra switches beside USB debugging. If the phone shows on the laptop but does not react to clicks, or the phone app will not install, one of them is off.",
            steps);
    }

    /// <summary>
    /// How to switch on USB debugging. With a known maker: that maker's path. With none (no phone has
    /// been seen yet): the usual path, then where the common makes differ.
    /// </summary>
    public static string EnableUsbDebugging(string? maker)
    {
        var key = maker is null ? null : Normalise(maker);
        var lines = new List<string>
        {
            $"1. On the phone open Settings, {AboutPath(key)} seven times, until the phone says you are a developer. It may ask for your PIN.",
            $"2. Open {DeveloperOptionsPath(key)} and switch on \"USB debugging\".",
            "3. Plug the phone into this computer. Unlock it, and tap Allow on \"Allow USB debugging?\" (tick \"Always allow from this computer\").",
        };
        if (key is not null && MakerExtras(key) is { } extras) lines.Add("4. " + extras);
        if (key is null)
        {
            lines.Add("Where the common makes differ:");
            lines.Add("- Samsung: the number to tap is under About phone, Software information. If the USB debugging switch is grey, first switch off Auto Blocker (Settings, Security and privacy).");
            lines.Add("- Xiaomi, Redmi, POCO: tap \"OS version\" (or \"MIUI version\") instead. Developer options are under Additional settings. Also switch on \"USB debugging (Security settings)\" and \"Install via USB\", then restart the phone.");
            lines.Add("- OPPO, realme, OnePlus: the number is under About device, Version. Developer options are under System settings (or Additional settings). Also switch on \"Disable permission monitoring\".");
            lines.Add("- vivo, iQOO: tap \"Software version\" under About phone. Developer options are under System (or More settings).");
            lines.Add("- Huawei, Honor: Developer options are under System and updates. Also switch on \"Allow ADB debugging in charge only mode\".");
            lines.Add("- Pixel, Motorola, Nokia, Sony and most others: as in steps 1 to 3.");
        }
        return string.Join("\n", lines);
    }

    private static string AboutPath(string? maker) => maker switch
    {
        "samsung" => "About phone, Software information, and tap \"Build number\"",
        "xiaomi" => "About phone, and tap \"OS version\" (on older phones \"MIUI version\")",
        "oppo" => "About device, Version, and tap \"Build number\"",
        "vivo" => "About phone, and tap \"Software version\"",
        _ => "About phone, and tap \"Build number\"",
    };

    private static string DeveloperOptionsPath(string? maker) => maker switch
    {
        "samsung" => "Settings, Developer options (it appears at the very bottom of Settings)",
        "xiaomi" => "Settings, Additional settings, Developer options",
        "oppo" => "Settings, System settings (or Additional settings), Developer options",
        "vivo" => "Settings, System (or More settings), Developer options",
        "huawei" => "Settings, System and updates, Developer options",
        _ => "Settings, System, Developer options",
    };

    private static string? MakerExtras(string maker) => maker switch
    {
        "samsung" => "If the USB debugging switch is grey, switch off Auto Blocker first (Settings, Security and privacy, Auto Blocker).",
        "xiaomi" => "In Developer options also switch on \"USB debugging (Security settings)\" and \"Install via USB\" (the phone may ask for a Xiaomi account and a SIM card), then restart the phone.",
        "oppo" => "In Developer options also switch on \"Disable permission monitoring\".",
        "huawei" => "In Developer options also switch on \"Allow ADB debugging in charge only mode\".",
        _ => null,
    };

    /// <summary>Groups brand names that share one settings layout.</summary>
    private static string Normalise(string maker) => maker.Trim().ToLowerInvariant() switch
    {
        "samsung" => "samsung",
        "xiaomi" or "redmi" or "poco" => "xiaomi",
        "oppo" or "realme" or "oneplus" => "oppo",
        "vivo" or "iqoo" => "vivo",
        "huawei" or "honor" => "huawei",
        var other => other,
    };

    private static string Display(string maker) => maker.Trim() is { Length: > 0 } m ? char.ToUpperInvariant(m[0]) + m[1..] : "These";
}
