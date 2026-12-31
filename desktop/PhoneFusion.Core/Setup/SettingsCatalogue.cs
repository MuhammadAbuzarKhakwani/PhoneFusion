namespace PhoneFusion.Core.Setup;

/// <summary>When a changed setting starts to apply. Shown beside the setting, so nobody waits for a change that needs a restart.</summary>
public enum AppliesWhen
{
    /// <summary>At once.</summary>
    Now,
    /// <summary>The phone window is closed and opened again by the app, which takes a moment.</summary>
    ReopensPhoneWindow,
    /// <summary>The next time PhoneFusion starts: the feature is built once, at start.</summary>
    NextStart,
}

/// <summary>One line of the settings page: a plain title, one sentence of explanation, and when a change applies.</summary>
public sealed record SettingEntry(string Key, string Group, string Title, string Explanation, AppliesWhen Applies);

/// <summary>
/// The settings page as a list: what is on it, in which group and in what words.
///
/// The problem: the choices lived in two places, the tray menu and a settings file, and several could
/// only be changed by editing the file. The page shows them all. Keeping the words and the grouping
/// here, apart from the window, means they can be checked without a window: every entry explained in
/// one sentence, no key used twice, the experimental ones last.
/// </summary>
public static class SettingsCatalogue
{
    public const string PhoneWindow = "Phone window", Connection = "Connection", Convenience = "Convenience", Files = "Sending files", Experimental = "Experimental";

    public static IReadOnlyList<string> Groups { get; } = [PhoneWindow, Connection, Convenience, Files, Experimental];

    public static IReadOnlyList<SettingEntry> All { get; } =
    [
        new("sound", PhoneWindow, "Play the phone's sound on", "Choose where you hear the phone while its window is open.", AppliesWhen.ReopensPhoneWindow),
        new("quality", PhoneWindow, "Picture quality", "Sharper needs a faster connection; lighter is smoother on a slow one.", AppliesWhen.ReopensPhoneWindow),
        new("screen-dark", PhoneWindow, "Keep the phone's own screen dark", "While you use the phone from here, its screen stays off to save battery.", AppliesWhen.Now),
        new("click-ring", PhoneWindow, "Show a ring where you click", "A small ring appears at once under the pointer, before the phone reacts.", AppliesWhen.NextStart),

        new("wireless", Connection, "Connect over Wi-Fi", "After one connection by cable, the phone is reached over Wi-Fi with no cable.", AppliesWhen.NextStart),
        new("lighter-wifi", Connection, "Lighter picture over Wi-Fi", "Sends a smaller picture over Wi-Fi so touches stay quick.", AppliesWhen.ReopensPhoneWindow),

        new("fingerprint", Convenience, "Unlock the phone with this laptop's fingerprint", "Saves the phone's PIN behind Windows Hello and types it for you.", AppliesWhen.Now),
        new("swipes", Convenience, "Two-finger touchpad swipes", "Two fingers on the touchpad drag the phone's screen like a finger.", AppliesWhen.NextStart),
        new("autostart", Convenience, "Start with Windows", "PhoneFusion waits in the notification area after you sign in.", AppliesWhen.Now),
        new("shortcut", Convenience, "Shortcut on the desktop", "Adds a PhoneFusion icon to your desktop. Removing it deletes only that icon.", AppliesWhen.Now),

        new("policy", Files, "Order of sending", "Which file goes next when several are waiting.", AppliesWhen.Now),
        new("yield", Files, "Let the phone window go first", "Sending slows down while you are using the phone window, so it stays quick.", AppliesWhen.NextStart),

        new("calls", Experimental, "Phone calls through the laptop", "Uses the laptop's microphone and speakers during a call. Unfinished: you may hear echo.", AppliesWhen.NextStart),
    ];

    public static SettingEntry Find(string key) => All.First(e => e.Key == key);

    /// <summary>The note printed under a setting that does not apply at once; empty for one that does.</summary>
    public static string AppliesNote(AppliesWhen when) => when switch
    {
        AppliesWhen.ReopensPhoneWindow => "The phone window closes and opens again to apply this.",
        AppliesWhen.NextStart => "Applies the next time PhoneFusion starts.",
        _ => "",
    };
}
