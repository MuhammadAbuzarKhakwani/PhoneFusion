using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Setup;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.App;

/// <summary>
/// Runs the start-up checks (see <see cref="Preflight"/>) and keeps their result in the status window.
///
/// The problem it solves is the first run on someone else's computer with someone else's phone: the
/// app starts, shows "No phone connected" and nothing says why or what to do. Here the checks are run
/// once for the computer, then again each time the list of phones changes, and whatever stands in the
/// way is shown above the log with the step that removes it. When nothing does, the panel is hidden.
///
/// "No phone" is only reported after a pause. A phone that has just been plugged in takes four to six
/// seconds to appear (measured, compat/devices.md), and the list is briefly empty while a session moves
/// between cable and Wi-Fi; telling the user to switch on USB debugging in those seconds would be wrong.
///
/// "--preflight" writes the same checks to a text file and exits. It takes no one-copy lock and starts
/// no ADB server, so it can be run beside a working PhoneFusion, and it is how a packaged copy is
/// checked on a computer with no phone.
/// </summary>
public sealed class SetupChecks(MainWindow status, Action<string> log, Func<bool> wirelessKnown)
{
    private static readonly TimeSpan FirstLook = TimeSpan.FromSeconds(9), AfterChange = TimeSpan.FromSeconds(4);

    private readonly object _gate = new();
    private readonly HashSet<string> _logged = [];
    private IReadOnlyList<Finding> _computer = [];
    private IReadOnlyList<Finding> _phoneLimits = [];
    private Finding? _phone;
    private string? _askedSerial;
    private int _round;

    /// <summary>The checks that need no phone. Called once, before anything is started.</summary>
    public void CheckComputer()
    {
        var found = new List<Finding>(Preflight.Computer(AppContext.BaseDirectory, Environment.OSVersion.Version, Environment.Is64BitOperatingSystem));
        if (Preflight.OtherAdb(RunningAdbPaths(), EnginePaths.Find(AppContext.BaseDirectory)?.Adb) is { } other) found.Add(other);
        lock (_gate) _computer = found;
        Show();
    }

    /// <summary>Follows the supervisor's list of phones from now on.</summary>
    public void Watch(SessionSupervisor supervisor)
    {
        supervisor.DevicesChanged += devices => OnDevices(supervisor, devices);
        // The supervisor only speaks when the list changes. With no phone at all it never does, so the
        // first look is taken here.
        var round = Volatile.Read(ref _round);
        _ = Task.Run(async () =>
        {
            await Task.Delay(FirstLook);
            if (Volatile.Read(ref _round) == round) Judge(supervisor.Devices);
        });
    }

    private void OnDevices(SessionSupervisor supervisor, IReadOnlyList<AdbDevice> devices)
    {
        var round = Interlocked.Increment(ref _round);
        if (devices.FirstOrDefault(d => d.State == DeviceState.Device) is { } ready)
        {
            lock (_gate) _phone = null;
            Show();
            // Cable and Wi-Fi are two names for one phone; asking again on each move costs one short command.
            if (ready.Serial != _askedSerial) { _askedSerial = ready.Serial; _ = AskPhoneAsync(supervisor, ready.Serial); }
            return;
        }
        // A phone waiting for "Allow" is certain at once; an empty list may only be a phone on its way.
        if (devices.Count > 0) { Judge(devices); return; }
        _ = Task.Run(async () =>
        {
            await Task.Delay(AfterChange);
            if (Volatile.Read(ref _round) == round) Judge(supervisor.Devices);
        });
    }

    private void Judge(IReadOnlyList<AdbDevice> devices)
    {
        var finding = Preflight.Phone(devices, devices.Count == 0 ? UsbDevices.Look() : UsbPicture.Nothing, wirelessKnown());
        lock (_gate) { _phone = finding; if (finding is not null) { _phoneLimits = []; _askedSerial = null; } }
        Show();
    }

    /// <summary>Asks the phone its Android version and maker, and notes which features that rules out.</summary>
    private async Task AskPhoneAsync(SessionSupervisor supervisor, string serial)
    {
        try
        {
            var (_, output) = await supervisor.Adb.ShellAsync(serial, PhoneInfo.Query).ConfigureAwait(false);
            if (PhoneInfo.Parse(output) is not { } phone) return;
            log($"phone: {phone.Maker} {phone.Model}, Android {phone.AndroidVersion} (API {phone.ApiLevel})");
            var found = new List<Finding>(PhoneGuide.AndroidLimits(phone));
            if (PhoneGuide.MakerNote(phone.Maker) is { } note) found.Add(note);
            lock (_gate) _phoneLimits = found;
            Show();
        }
        catch (Exception)
        {
            // The phone went away while it was being asked, or did not answer in time. The next connection asks
            // again; a missing answer only means the version notes are not shown.
            _askedSerial = null;
        }
    }

    private void Show()
    {
        List<Finding> all;
        lock (_gate)
        {
            all = [.. _computer, .. _phoneLimits];
            if (_phone is not null) all.Add(_phone);
            foreach (var f in all)
                if (_logged.Add(f.Id + f.Problem)) log($"setup check, {f.Severity switch { Severity.Blocks => "needs attention", Severity.Limits => "limited", _ => "note" }}: {f.Problem} {f.WhatToDo.Replace('\n', ' ')}");
        }
        // Notes alone do not open the panel: they matter only next to something that is actually wrong
        // (another ADB running is worth reading when the phone is missing, not when it works).
        var shown = all.Any(f => f.Severity == Severity.Blocks) ? all : all.Where(f => f.Severity != Severity.Note).ToList();
        status.SetSetupNotes(shown.Count == 0 ? null : Preflight.Describe(shown));
    }

    /// <summary>Paths of every adb.exe running now. A process that cannot be looked at (another user's) is left out.</summary>
    private static List<string> RunningAdbPaths()
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcessesByName("adb"))
        {
            try { if (process.MainModule?.FileName is { } path) paths.Add(path); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            finally { process.Dispose(); }
        }
        return paths;
    }

    // ---- "--preflight": the same checks as a text file ----

    public static bool ReportRequested(string[] args) => args.Any(a => a == "--preflight" || a.StartsWith("--preflight="));

    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>
    /// Writes the report to the file named after "--preflight=", or to
    /// %LOCALAPPDATA%\PhoneFusion\preflight.txt. Returns 0 when nothing on this computer stands in the
    /// way, 2 when something does. Whether a phone is plugged in does not change the result.
    /// </summary>
    public static int WriteReport(string[] args)
    {
        var path = args.FirstOrDefault(a => a.StartsWith("--preflight="))?["--preflight=".Length..].Trim('"');
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneFusion", "preflight.txt");

        var directory = AppContext.BaseDirectory;
        var engine = EnginePaths.Find(directory);
        var packages = PhonePackages.Find(directory);
        var computer = new List<Finding>(Preflight.Computer(directory, Environment.OSVersion.Version, Environment.Is64BitOperatingSystem));
        if (Preflight.OtherAdb(RunningAdbPaths(), engine?.Adb) is { } other) computer.Add(other);
        // The number of USB devices looked at is printed too: "no phone seen" among twelve devices and
        // "no phone seen" because Windows could not be asked are different answers.
        var usb = UsbPicture.Nothing;
        var usbCount = -1;
        try { var nodes = UsbDevices.Present(); usbCount = nodes.Count; usb = UsbDevices.Judge(nodes); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException) { }

        var text = new StringBuilder();
        text.AppendLine("PhoneFusion pre-flight report");
        text.AppendLine($"Written:              {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine($"PhoneFusion version:  {Version}");
        text.AppendLine($"Program folder:       {directory}");
        text.AppendLine($"Windows:              {Environment.OSVersion.Version} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");
        text.AppendLine($"Mirroring engine:     {(engine is null ? "NOT FOUND" : engine.Directory + EngineVersion(engine))}");
        text.AppendLine($"Phone-side packages:  {(packages is null ? "NOT FOUND" : Path.GetDirectoryName(packages.Companion) + (Path.GetDirectoryName(packages.Agent) == Path.GetDirectoryName(packages.Companion) ? "" : " and " + Path.GetDirectoryName(packages.Agent)))}");
        text.AppendLine($"On the USB ports:     {(usb.DebugInterfaceReady ? "a phone with USB debugging on, driver working" : usb.DebugInterfaceWithoutDriver ? "a phone with USB debugging on, but NO DRIVER for it" : usb.PhoneWithoutDebugging ? "a phone or similar device, without a debugging connection" : "no phone seen")} ({(usbCount < 0 ? "Windows could not be asked" : $"{usbCount} USB devices and interfaces looked at")})");
        text.AppendLine($"Start with Windows:   {(new Autostart().IsEnabledFor(Environment.ProcessPath ?? "") ? "on" : "off")}");
        text.AppendLine();
        text.AppendLine("Not checked in this mode, because it would need the phone connection service (ADB), which this report never starts:");
        text.AppendLine("whether the phone has allowed this computer, and which Android version it runs. PhoneFusion checks both when it starts normally.");
        text.AppendLine();
        if (computer.Count == 0) text.AppendLine("Nothing on this computer stands in the way.");
        else text.AppendLine(Preflight.Describe(computer).Replace("\n", Environment.NewLine));
        if (Preflight.Phone([], usb) is { } phone && !usb.DebugInterfaceReady)
        {
            text.AppendLine();
            text.AppendLine("About the phone (from the USB ports only):");
            text.AppendLine(Preflight.Describe([phone]).Replace("\n", Environment.NewLine));
        }
        var blocking = computer.Count(f => f.Severity == Severity.Blocks);
        text.AppendLine();
        text.AppendLine($"Result: {(blocking == 0 ? "ready" : $"{blocking} thing(s) need attention")}");

        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllText(path, text.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return 3; }
        return blocking == 0 ? 0 : 2;
    }

    private static string EngineVersion(EnginePaths engine)
    {
        try
        {
            var file = Path.Combine(Path.GetDirectoryName(engine.Directory)!, "VERSION");
            return File.Exists(file) ? $" (scrcpy {File.ReadAllText(file).Trim()})" : "";
        }
        catch (IOException) { return ""; }
    }
}
