using PhoneFusion.Core.Engine;

namespace PhoneFusion.Core.Setup;

/// <summary>How much a finding matters: it stops the app working, it switches a feature off, or it is only worth knowing.</summary>
public enum Severity { Blocks, Limits, Note }

/// <summary>One thing found by the start-up checks: what is wrong in plain words, and what the user can do about it.</summary>
public sealed record Finding(string Id, Severity Severity, string Problem, string WhatToDo);

/// <summary>What Windows itself reports about phones on the cable (see <see cref="Native.UsbDevices"/>).</summary>
public sealed record UsbPicture(bool DebugInterfaceReady, bool DebugInterfaceWithoutDriver, bool PhoneWithoutDebugging)
{
    public static readonly UsbPicture Nothing = new(false, false, false);
}

/// <summary>
/// The start-up checks.
///
/// The problem: on a computer or phone that PhoneFusion has never met, the things that stop it working
/// are almost all outside the program (a folder that was not fully unpacked, a phone that has not been
/// told to trust this computer, a cable that only charges), and each of them used to show up only as
/// "No phone connected" or a line in the log. A person who did not write the program cannot act on that.
///
/// So every precondition is checked by name and reported with the step that fixes it. The checks are
/// plain functions of what was observed (folders, the device list, what Windows sees on the cable), so
/// each message can be tested without a phone, and the same functions serve the status window and the
/// "--preflight" report.
/// </summary>
public static class Preflight
{
    /// <summary>The oldest Windows 10 build the app is built for (version 2004).</summary>
    public const int OldestWindowsBuild = 19041;

    /// <summary>Engine files the app cannot run a session without. A star stands for the library's version number.</summary>
    internal static readonly string[] EngineFiles =
    [
        "scrcpy.exe", "scrcpy-server", "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll",
        "SDL3.dll", "avcodec-*.dll", "avformat-*.dll", "avutil-*.dll", "swresample-*.dll", "libusb-1.0.dll",
    ];

    /// <summary>Checks that need no phone and start nothing: Windows, the engine files, the phone-side packages.</summary>
    public static IReadOnlyList<Finding> Computer(string baseDirectory, Version windows, bool is64BitWindows = true)
    {
        var found = new List<Finding>();

        if (!is64BitWindows)
            found.Add(new("windows-32bit", Severity.Blocks,
                "This is 32-bit Windows. PhoneFusion and its mirroring engine are 64-bit programs.",
                "Use a computer with 64-bit Windows 10 or 11."));
        else if (windows.Major < 10 || windows.Build < OldestWindowsBuild)
            found.Add(new("windows-old", Severity.Limits,
                $"This Windows (build {windows.Build}) is older than Windows 10 version 2004. PhoneFusion was built for version 2004 or later; fingerprint unlock and other parts may not work here.",
                "Install the pending Windows updates, or use a computer with Windows 10 version 2004 or later, or Windows 11."));

        var insideZip = LooksLikeInsideZip(baseDirectory);
        var engine = EnginePaths.Find(baseDirectory);
        if (engine is null)
        {
            found.Add(new("engine-missing", Severity.Blocks,
                "The mirroring engine was not found (the folder engine\\win64 with scrcpy.exe and adb.exe). Without it the phone cannot be shown.",
                insideZip
                    ? "PhoneFusion seems to be running from inside the zip file. Close it, right-click the zip, choose Extract All, and start PhoneFusion from the extracted folder."
                    : "Extract the whole PhoneFusion zip again and keep its folders together. If the files disappear again, look in your antivirus program's quarantine. Working from the source code: run scripts\\fetch-engine.ps1."));
        }
        else if (MissingEngineFiles(engine.Directory) is { Count: > 0 } missing)
        {
            found.Add(new("engine-incomplete", Severity.Blocks,
                $"The mirroring engine is incomplete. Missing from {engine.Directory}: {string.Join(", ", missing)}.",
                "Extract the whole PhoneFusion zip again. If the same files go missing, your antivirus program may be removing them: look in its quarantine and allow the PhoneFusion folder."));
        }

        if (PhonePackages.Find(baseDirectory) is null)
            found.Add(new("phone-packages-missing", Severity.Limits,
                "The two phone-side files were not found (the folder phone with companion.apk and agent.apk). The phone's screen can still be shown and controlled, but the dashboard, two-finger touchpad swipes, lock detection and calls through the laptop are switched off.",
                insideZip
                    ? "Extract the whole zip first, then start PhoneFusion from the extracted folder."
                    : "Extract the whole PhoneFusion zip again and keep its folders together. Working from the source code: build the android folder."));

        return found;
    }

    /// <summary>
    /// Another ADB server on this computer. Only one server can hold a phone on the cable, so Android
    /// Studio or another mirroring tool can keep the phone away from PhoneFusion (seen during development).
    /// </summary>
    public static Finding? OtherAdb(IEnumerable<string> runningAdbPaths, string? ownAdbPath)
    {
        var others = runningAdbPaths
            .Where(p => ownAdbPath is null || !string.Equals(Path.GetFullPath(p), Path.GetFullPath(ownAdbPath), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (others.Count == 0) return null;
        return new("other-adb", Severity.Note,
            $"Another program is running its own phone connection service (ADB): {string.Join(", ", others)}. Only one such service can hold a phone on the cable at a time.",
            "If the phone does not appear in PhoneFusion, close that program (Android Studio, another screen-mirroring tool, or another copy of PhoneFusion), then unplug the phone and plug it in again.");
    }

    /// <summary>
    /// What the list of phones says, read together with what Windows sees on the cable. Returns nothing
    /// when a phone is ready. <paramref name="wirelessKnown"/>: a phone was set up for Wi-Fi earlier.
    /// </summary>
    public static Finding? Phone(IReadOnlyList<AdbDevice> devices, UsbPicture usb, bool wirelessKnown = false)
    {
        if (devices.Any(d => d.State == DeviceState.Device)) return null;

        if (devices.Any(d => d.State == DeviceState.Unauthorized))
            return new("phone-unauthorised", Severity.Blocks,
                "The phone is connected, but it has not yet allowed this computer.",
                "Unlock the phone and look at its screen: tap Allow on the question \"Allow USB debugging?\", and tick \"Always allow from this computer\" so it is not asked again. " +
                "No question on the phone? Unplug the cable and plug it in again. Still none: on the phone open Developer options, tap \"Revoke USB debugging authorisations\", then plug it in again.");

        if (devices.Any(d => d.State == DeviceState.Offline))
            return new("phone-offline", Severity.Blocks,
                "The phone is connected, but it is not answering.",
                "Unplug the cable and plug it in again. If that does not help, switch USB debugging off and on again in the phone's Developer options, or restart the phone.");

        if (devices.Count > 0)
            return new("phone-unknown-state", Severity.Blocks,
                "The phone is connected in a state PhoneFusion cannot use (for example its recovery screen or a locked-down work profile).",
                "Start the phone normally, unlock it, then unplug the cable and plug it in again.");

        if (usb.DebugInterfaceWithoutDriver)
            return new("usb-driver", Severity.Blocks,
                "Windows sees the phone and its debugging connection, but has no driver for it, so PhoneFusion cannot talk to the phone.",
                "Let Windows Update finish (Settings, Windows Update, Advanced options, Optional updates, Driver updates), or install the USB driver from the phone maker's website " +
                "(Samsung, Xiaomi, Huawei, OPPO and others each publish one; for Pixel and many others it is the \"Google USB Driver\"). Then unplug the phone and plug it in again.");

        if (usb.DebugInterfaceReady)
            return new("usb-held", Severity.Blocks,
                "Windows sees the phone's debugging connection, but PhoneFusion cannot open it yet.",
                "Wait a few seconds: a freshly plugged-in phone takes up to ten seconds to appear. If nothing changes, close other programs that talk to phones " +
                "(Android Studio, other screen-mirroring tools), try another USB port, then unplug the phone and plug it in again.");

        if (usb.PhoneWithoutDebugging)
            return new("usb-debugging-off", Severity.Blocks,
                "A phone (or a similar device) is plugged in, but its debugging connection is not there. USB debugging is switched off on the phone, or the phone is not an Android phone.",
                "Switch on USB debugging on the phone:\n" + PhoneGuide.EnableUsbDebugging(null));

        return new("no-phone", Severity.Blocks,
            wirelessKnown
                ? "No phone found, on the cable or on Wi-Fi."
                : "No phone found.",
            (wirelessKnown
                ? "Check that the phone and this computer are on the same Wi-Fi network, or plug the phone in once with the cable: after a phone restart the cable is needed again.\n"
                : "") +
            "Plug the phone in with a USB cable that carries data (many cables that come with chargers, lamps or earphones only charge). " +
            "If the phone asks what the USB connection is for, choose \"File transfer\".\n" +
            "First time with this phone? Switch on USB debugging:\n" + PhoneGuide.EnableUsbDebugging(null));
    }

    /// <summary>Names of required engine files that are absent from the folder.</summary>
    internal static IReadOnlyList<string> MissingEngineFiles(string directory) =>
        [.. EngineFiles.Where(pattern => !System.IO.Directory.EnumerateFiles(directory, pattern).Any())];

    /// <summary>
    /// Double-clicking a program inside a zip in File Explorer runs it from a temporary folder holding
    /// that one file, so everything beside it looks missing. The folder name gives it away.
    /// </summary>
    internal static bool LooksLikeInsideZip(string baseDirectory)
    {
        var temp = Path.GetTempPath().TrimEnd('\\', '/');
        return baseDirectory.StartsWith(temp, StringComparison.OrdinalIgnoreCase)
               // File Explorer: "Temp1_name.zip"; 7-Zip: "7zO" and a number; WinRAR: "Rar$" and a number.
               && new[] { @"\Temp1_", @".zip\", @"\7zO", @"\Rar$" }.Any(mark => baseDirectory.Contains(mark, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The findings as text for the status window or a report: worst first, each with its remedy.</summary>
    public static string Describe(IEnumerable<Finding> findings)
    {
        var lines = new List<string>();
        foreach (var f in findings.OrderBy(f => f.Severity))
        {
            var label = f.Severity switch { Severity.Blocks => "Needs attention", Severity.Limits => "Limited", _ => "Note" };
            lines.Add($"{label}: {f.Problem}\nWhat to do: {f.WhatToDo}");
        }
        return string.Join("\n\n", lines);
    }
}
