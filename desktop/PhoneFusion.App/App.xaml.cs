using System.Windows;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.App;

/// <summary>
/// The tray host. PhoneFusion has no main window: it lives in the notification area, owns the
/// supervisor, and opens phone windows on the hotkey (Ctrl+Alt+P) or from the tray menu.
/// </summary>
public partial class App : System.Windows.Application
{
    private Mutex? _singleInstance;
    private SessionSupervisor? _supervisor;
    private TrayIcon? _tray;
    private GlobalHotkey? _hotkey;
    private MainWindow? _status;
    private LogFile? _log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, "PhoneFusion.TrayHost", out var first);
        if (!first) { Shutdown(); return; }

        _status = new MainWindow();
        _status.OpenPhoneRequested += OpenPhone;
        _log = new LogFile();
        _status.AddLog("supervisor", $"log file: {_log.Path}");

        var paths = EnginePaths.Find(AppContext.BaseDirectory);
        if (paths is null)
        {
            _status.AddLog("supervisor", "Engine files not found. Run scripts\\fetch-engine.ps1, then start PhoneFusion again.");
            _status.SetDeviceStatus("Engine files are missing");
        }
        else
        {
            _supervisor = new SessionSupervisor(paths);
            _supervisor.Log += (source, line) => { _status.AddLog(source, line); _log.Write(source, line); };
            _supervisor.DevicesChanged += devices => _status.SetDeviceStatus(Describe(devices));
            if (e.Args.Contains("--open"))
            {
                // Open the phone as soon as one is ready: used by shortcuts and by automated checks.
                var opened = 0;
                _supervisor.DevicesChanged += devices =>
                {
                    if (devices.Any(d => d.State == DeviceState.Device) && Interlocked.Exchange(ref opened, 1) == 0)
                    {
                        _log.Write("app", "phone ready: queueing open");
                        Dispatcher.BeginInvoke(OpenPhone);
                    }
                };
            }
            _supervisor.Start();
        }

        _log.Write("app", "creating tray icon");
        _tray = new TrayIcon(OpenPhone, ShowStatus, ExitApp, line => _log.Write("app", line));
        _log.Write("app", "registering hotkey");
        _hotkey = new GlobalHotkey(GlobalHotkey.ControlAlt, System.Windows.Input.Key.P, OpenPhone);
        _log.Write("app", $"startup complete (hotkey registered: {_hotkey.Registered})");
        if (!_hotkey.Registered) _status.AddLog("supervisor", "Ctrl+Alt+P is taken by another program; use the tray icon.");

        if (!e.Args.Contains("--background")) ShowStatus();
    }

    private void OpenPhone()
    {
        _log?.Write("app", "open phone requested");
        if (_supervisor is null) { ShowStatus(); return; }

        var devices = _supervisor.Devices;
        var ready = devices.FirstOrDefault(d => d.State == DeviceState.Device);
        if (ready is null)
        {
            _tray?.Notify(devices.Any(d => d.State == DeviceState.Unauthorized)
                ? "Tap Allow on the phone's USB debugging prompt."
                : "No phone found. Plug it in with USB debugging switched on.");
            ShowStatus();
            return;
        }
        if (_supervisor.Engines.Count > 0) return; // one window in this milestone

        _supervisor.OpenWindow(new EngineOptions { Serial = ready.Serial });
    }

    private static string Describe(IReadOnlyList<AdbDevice> devices)
    {
        if (devices.Count == 0) return "No phone connected";
        var d = devices.FirstOrDefault(x => x.State == DeviceState.Device) ?? devices[0];
        var link = d.IsWireless ? "Wi-Fi" : "USB";
        return d.State switch
        {
            DeviceState.Device => $"Connected over {link}: {d.Serial}",
            DeviceState.Unauthorized => "Waiting for you to tap Allow on the phone",
            DeviceState.Offline => $"Phone is offline: {d.Serial}",
            _ => $"Phone state unknown: {d.Serial}",
        };
    }

    private void ShowStatus()
    {
        if (_status is null) return;
        _status.Show();
        if (_status.WindowState == WindowState.Minimized) _status.WindowState = WindowState.Normal;
        _status.Activate();
    }

    private async void ExitApp()
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        if (_supervisor is not null) await _supervisor.DisposeAsync();
        Shutdown();
    }
}
