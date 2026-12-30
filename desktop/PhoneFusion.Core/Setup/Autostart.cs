using Microsoft.Win32;

namespace PhoneFusion.Core.Setup;

/// <summary>
/// "Start with Windows", off unless the user asks for it.
///
/// It is one value under the current user's own Run key: no service, no scheduled task, nothing that
/// needs administrator rights, and deleting the value undoes it completely. The value is the truth:
/// nothing is copied into the settings file, so the tray menu cannot disagree with what Windows will do.
///
/// The value names the program by its full path. If the PhoneFusion folder is moved, the old path stops
/// working (Windows silently skips it); <see cref="IsEnabledFor"/> then reports "off" and switching it
/// on again writes the new path.
/// </summary>
public sealed class Autostart(string keyPath = Autostart.RunKey, string valueName = "PhoneFusion")
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>"--background": start in the notification area without opening the status window.</summary>
    public static string CommandFor(string executable) => $"\"{executable}\" --background";

    /// <summary>The command Windows will run at sign-in, or null when the entry is absent.</summary>
    public string? Command
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return key?.GetValue(valueName) as string;
        }
    }

    /// <summary>True when the entry exists and starts this very program.</summary>
    public bool IsEnabledFor(string executable) =>
        string.Equals(Command, CommandFor(executable), StringComparison.OrdinalIgnoreCase);

    public void Enable(string executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue(valueName, CommandFor(executable), RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}
