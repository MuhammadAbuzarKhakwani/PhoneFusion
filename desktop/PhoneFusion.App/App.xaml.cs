using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.App;

/// <summary>
/// The tray host. PhoneFusion has no main window: it lives in the notification area, owns the
/// supervisor, and opens phone windows on the hotkey (Ctrl+Alt+P) or from the tray menu.
/// </summary>
public partial class App : System.Windows.Application, ITrayActions
{
    private const string SecondStartName = "PhoneFusion.TrayHost.Show";
    private Mutex? _singleInstance;
    private PhoneFusion.Core.Setup.SecondStart? _secondStart;
    private ShellWindow? _shell;
    private SessionSupervisor? _supervisor;
    private TrayIcon? _tray;
    private GlobalHotkey? _hotkey;
    private MainWindow? _status;
    private LogFile? _log;
    private SetupChecks? _setup;
    private Settings _settings = new();
    private SupervisedProcess? _mirror, _camera;
    private PhoneFusion.Core.Security.PinVault? _vault;
    private PhoneLock? _phoneLock;
    private int _unlocking;
    private ClickWatcher? _clicks;
    private TouchpadSwipe? _swipe;
    private PhoneTouch? _touch;
    private PhoneStats? _stats;
    private CompanionLink? _link;
    private DashboardWindow? _dashboard;
    private TouchRipple? _ripple;
    private CallBridge? _calls;
    private PhoneFusion.Transfer.Send.SendEngine? _send;
    private OsLiveWindow? _osLiveWindow;
    private long _nextSwipeWake, _nextLockCheck;
    private WirelessLink? _wireless;
    private string? _activeSerial; // the connection the phone-side pieces are running over
    private readonly SemaphoreSlim _moving = new(1, 1);

    /// <summary>The name the phone is known by however it is connected (for the saved PIN).</summary>
    private string Known(string serial) => _wireless?.StableName(serial) ?? serial;
    private long _nextClickCheck;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Layout preview of the dashboard and concepts windows: starts no supervisor, no ADB and no hooks,
        // and does not take the one-copy lock, so it can run beside a working PhoneFusion (see OsPreview).
        if (OsPreview.Requested(e.Args)) { OsPreview.Run(this, e.Args); return; }
        // "--preflight": write the start-up checks to a text file and exit. Like the preview it takes no lock
        // and starts no ADB, so a packaged copy can be checked beside a working PhoneFusion (see SetupChecks).
        if (SetupChecks.ReportRequested(e.Args)) { Shutdown(SetupChecks.WriteReport(e.Args)); return; }

        // One copy per user. If the previous copy died without releasing the lock (seen once: a process
        // left half-exited), Windows reports the lock as abandoned and this copy takes over instead of
        // refusing to start for ever.
        _singleInstance = new Mutex(false, "PhoneFusion.TrayHost");
        bool first;
        try { first = _singleInstance.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        // A second start does not run: it asks the copy that is running to show its window, and ends.
        if (!first)
        {
            using (var running = new PhoneFusion.Core.Setup.SecondStart(SecondStartName)) running.Signal();
            Shutdown();
            return;
        }
        _secondStart = new PhoneFusion.Core.Setup.SecondStart(SecondStartName);
        _secondStart.Listen(() => Dispatcher.BeginInvoke(() => ShowShell()));

        _settings = Settings.Load();
        _status = new MainWindow();
        _status.OpenPhoneRequested += OpenPhone;
        _status.Secrets = () => [_activeSerial, _settings.WirelessPhoneSerial, .. _supervisor?.Devices.Select(d => d.Serial) ?? []];
        _log = new LogFile();
        _status.AddLog("supervisor", $"log file: {_log.Path}");
        // What stands in the way on this computer is shown above the log, each with what to do about it.
        _setup = new SetupChecks(_status, Log, () => _settings.WirelessAddress is not null);
        _setup.CheckComputer();

        var paths = EnginePaths.Find(AppContext.BaseDirectory);
        if (paths is null)
        {
            _status.AddLog("supervisor", "Engine files not found. Run scripts\\fetch-engine.ps1, then start PhoneFusion again.");
            _status.SetDeviceStatus("Engine files are missing");
        }
        else
        {
            _supervisor = new SessionSupervisor(paths);
            _phoneLock = new PhoneLock(_supervisor.Adb);
            _vault = new PhoneFusion.Core.Security.PinVault(
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneFusion", "unlock.json"),
                HelloKey.SignAsync);
            _supervisor.Log += (source, line) =>
            {
                // Frame-rate lines arrive every second: they feed the dashboard and stay out of the log.
                if (source == "mirror" && EngineLog.TryParseFps(line, out var fps, out var skipped))
                {
                    Dispatcher.BeginInvoke(() => _dashboard?.SetFrameRate(fps, skipped));
                    if (e.Args.Contains("--test-hooks")) _log.Write("fps", $"{fps} shown, {skipped} skipped");
                    return;
                }
                _status.AddLog(source, line);
                _log.Write(source, line);
            };
            if (_settings.Wireless)
            {
                _wireless = new WirelessLink(_supervisor.Adb) { Address = _settings.WirelessAddress, PhoneSerial = _settings.WirelessPhoneSerial, KnownAddresses = [.. _settings.WirelessKnownAddresses] };
                if (_wireless.Address is { } saved && !_wireless.KnownAddresses.Contains(saved)) _wireless.KnownAddresses.Add(saved);
                _wireless.Log += Log;
                _wireless.Changed += () =>
                {
                    _settings.WirelessAddress = _wireless.Address;
                    _settings.WirelessPhoneSerial = _wireless.PhoneSerial;
                    _settings.WirelessKnownAddresses = [.. _wireless.KnownAddresses];
                    _settings.Save();
                };
                _supervisor.DeviceHook = _wireless.UpdateAsync;
            }
            _supervisor.DevicesChanged += devices => _status.SetDeviceStatus(Describe(devices));

            // Sending files to the phone. The engine starts no thread and no process until a file is added.
            _send = new PhoneFusion.Transfer.Send.SendEngine(
                new AdbFileSink(_supervisor, () => _supervisor.Devices.FirstOrDefault(d => d.State == DeviceState.Device)?.Serial), _settings.TransferPolicy);
            _send.Log += line =>
            {
                Log(line);
                if (line.StartsWith("transfer policy: ")) _events.Add("scheduler", "policy changed to " + line["transfer policy: ".Length..]);
                if (line.StartsWith("transfer policy: ") && _send.PolicyKey != _settings.TransferPolicy) { _settings.TransferPolicy = _send.PolicyKey; _settings.Save(); }
            };
            if (_settings.TransfersYieldToPhoneWindow)
                _send.YieldToInteractive = () => IsOpen(_mirror) && _mirror!.ProcessId is { } engine && EngineWindow.PointerIsOver(engine);
            _send.Finished += item => { if (item.State == PhoneFusion.Transfer.Send.SendState.Failed) Tell($"{item.Name} was not sent: {item.Error}"); };
            _send.Finished += item => _events.Add("transfer", DescribeSent(item),
                item.State == PhoneFusion.Transfer.Send.SendState.Failed ? PhoneFusion.Core.Concepts.HealthLevel.Degraded : PhoneFusion.Core.Concepts.HealthLevel.Ok);

            // The phone-side pieces: the companion app's control link and the statistics agent.
            if (PhonePackages.Find(AppContext.BaseDirectory) is { } packages)
            {
                _stats = new PhoneStats(_supervisor, packages);
                _touch = new PhoneTouch(_supervisor, packages);
                _touch.Log += Log;
                if (_settings.CallsThroughLaptop)
                {
                    _calls = new CallBridge(_supervisor, () => _activeSerial, Log) { EchoGate = _settings.CallEchoGate, MutePhoneMicrophone = _settings.CallMutePhoneMicrophone, Ready = () => _touch?.Ready == true };
                    _calls.Ringing += () => { Log("the phone is ringing"); Tell("Incoming call. Answer it in the phone window; the laptop's microphone and speakers take over."); };
                    _calls.Start();
                }
                _stats.Sample += sample => Dispatcher.BeginInvoke(() => _dashboard?.Show(sample));
                using var identity = PhoneFusion.Core.Security.DeviceIdentity.LoadOrCreate(
                    System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneFusion"));
                _link = new CompanionLink(_supervisor.Adb, packages, new PhoneFusion.Protocol.V1.Hello
                {
                    DeviceId = identity.DeviceId, DeviceName = Environment.MachineName, AppVersion = "0.1",
                });
                _link.StateChanged += state =>
                {
                    Log($"phone app: {state}");
                    var down = state.StartsWith("link ", StringComparison.Ordinal);
                    _events.Add("control link", PhoneFusion.Core.Concepts.Telemetry.Scrub(state, [_activeSerial]), down ? PhoneFusion.Core.Concepts.HealthLevel.Degraded : PhoneFusion.Core.Concepts.HealthLevel.Ok);
                    Dispatcher.BeginInvoke(RefreshLinkText);
                };
                _link.MessageReceived += message =>
                {
                    if (message.Type != PhoneFusion.Protocol.V1.MessageType.DeviceState) return;
                    var state = message.Parse(PhoneFusion.Protocol.V1.DeviceState.Parser);
                    Dispatcher.BeginInvoke(() => OnPhoneState(state.ScreenOn, state.Locked));
                };
                _supervisor.DevicesChanged += devices =>
                {
                    // The phone-side pieces run over one connection. When that changes (first start, cable
                    // to Wi-Fi, Wi-Fi lost with the cable in), they are moved to the new one.
                    if (devices.FirstOrDefault(d => d.State == DeviceState.Device) is { } ready && ready.Serial != _activeSerial)
                    {
                        _ = Task.Run(async () =>
                        {
                            await _moving.WaitAsync();
                            try
                            {
                                if (ready.Serial == _activeSerial) return;
                                var previous = _activeSerial;
                                _activeSerial = ready.Serial;
                                if (previous is not null) Log($"moving the session from {previous} to {ready.Serial}");
                                _events.Add("session", previous is null ? $"phone connected over {(ready.IsWireless ? "Wi-Fi" : "USB")}" : $"session moved to {(ready.IsWireless ? "Wi-Fi" : "USB")}");
                                _link.Start(ready.Serial);
                                await _touch.StopAsync();
                                if (previous is not null)
                                {
                                    if (_stats.Running) { await _stats.StopAsync(); await _stats.StartAsync(ready.Serial); }
                                    await Dispatcher.InvokeAsync(async () =>
                                    {
                                        if (!IsOpen(_mirror)) return;
                                        await _supervisor.CloseWindowAsync(_mirror!);
                                        _mirror = null;
                                        OpenPhone();
                                    }).Task.Unwrap();
                                }
                                _touch.Verbose = e.Args.Contains("--test-hooks");
                                await _touch.StartAsync(ready.Serial);
                                // Time the command path to the phone, so swipe lag can be attributed.
                                for (var wait = 0; wait < 50 && !_touch.Ready; wait++) await Task.Delay(200);
                                var times = new List<double>();
                                for (var i = 0; i < 20; i++) { if (await _touch.PingAsync() is { } ms) times.Add(ms); await Task.Delay(30); }
                                times.Sort();
                                if (times.Count > 0) Log($"touch command path: median {times[times.Count / 2]:0.0} ms, worst {times[^1]:0.0} ms over {times.Count} round trips");
                            }
                            catch (Exception error) { Log($"touch injector could not start: {error.Message}"); }
                            finally { _moving.Release(); }
                        });
                    }
                };
            }
            else Log("Phone-side packages not found. Build the android folder to enable the dashboard and the phone app.");
            if (e.Args.Contains("--os-live")) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ShowOsLive);
            if (e.Args.Contains("--concepts")) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, ShowConcepts);
            if (e.Args.Contains("--dashboard"))
            {
                var shown = 0;
                _supervisor.DevicesChanged += devices =>
                {
                    if (devices.Any(d => d.State == DeviceState.Device) && Interlocked.Exchange(ref shown, 1) == 0) Dispatcher.BeginInvoke(ShowDashboard);
                };
            }
            // "--open" and "--camera=back|front" act as soon as a phone is ready: used by shortcuts and
            // by automated checks.
            var camera = e.Args.FirstOrDefault(a => a.StartsWith("--camera="))?["--camera=".Length..];
            if (e.Args.Contains("--open") || camera is not null)
            {
                var done = 0;
                _supervisor.DevicesChanged += devices =>
                {
                    if (!devices.Any(d => d.State == DeviceState.Device) || Interlocked.Exchange(ref done, 1) != 0) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (e.Args.Contains("--open")) OpenPhone();
                        if (camera is "back" or "front") OpenPhoneCamera(camera);
                    });
                };
            }
            _setup.Watch(_supervisor); // the same for the phone: not allowed yet, no driver, debugging off
            _supervisor.Start();
        }

        // The hotkey is cheap and registered at once. Building the tray menu loads Windows Forms, which
        // takes a few seconds the first time, so it waits until the app is otherwise idle and can never
        // delay opening the phone.
        _hotkey = new GlobalHotkey(GlobalHotkey.ControlAlt, System.Windows.Input.Key.P, OpenPhone);
        // A click on the phone window while the phone is locked offers the laptop's fingerprint prompt.
        _clicks = new ClickWatcher(() => _mirror is { } m && m.State == SupervisedState.Running ? m.ProcessId : null,
            () => Dispatcher.BeginInvoke(OnPhoneWindowClicked));
        if (_settings.InstantTouchFeedback)
        {
            _ripple = new TouchRipple();
            _clicks.Pressed = (window, x, y) =>
            {
                // Only inside the picture, not on the title bar or the window edge.
                if (!EngineWindow.IsInsideClient(window, x, y)) return;
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () => _ripple.ShowAt(x, y));
            };
        }
        // Over Wi-Fi, keep the link awake while the pointer is over the phone window, so the first touch
        // after a pause is not the slow one. Checked four times a second; costs nothing when the pointer is elsewhere.
        var hover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        hover.Tick += (_, _) =>
        {
            if (_touch is null) return;
            var over = _activeSerial?.Contains(':') == true && IsOpen(_mirror) && _mirror!.ProcessId is { } pid && EngineWindow.PointerIsOver(pid);
            if (_touch.KeepWarm != over) _touch.KeepWarm = over;
        };
        hover.Start();
        // Two-finger touchpad movement becomes a real finger drag, injected on the phone (see TouchpadSwipe).
        _swipe = new TouchpadSwipe(() => _touch?.Ready == true ? _touch.Screen : null, (action, x, y, ms) => _touch?.Send(action, x, y, ms))
        {
            Sensitivity = _settings.SwipeGain,
            Trace = line => _log?.Write("swipe", line),
        };
        // Wheel movement over the phone window that is NOT converted (notched steps) is recorded too, so
        // the log shows everything the touchpad driver sends.
        var passed = 0;
        if (_settings.TouchpadSwipes) _clicks.Wheel = (window, point, delta, horizontal) =>
        {
            // A swipe on a sleeping or locked phone does what a click there does: wake it and offer the
            // fingerprint prompt.
            if ((_phoneScreenOn == false || _phoneLocked == true) && Environment.TickCount64 >= _nextSwipeWake)
            {
                _nextSwipeWake = Environment.TickCount64 + 1500;
                Dispatcher.BeginInvoke(OnPhoneWindowClicked);
            }
            // On the lock screen a swipe up brings the phone's PIN pad, and Android hides that pad from
            // any screen capture: the window goes black (reported by the user, reproduced). When the
            // laptop can unlock the phone itself, the swipe is therefore not passed on; the fingerprint
            // prompt above is the way in. Without a saved PIN it is passed on, as the pad is then needed.
            if (_phoneLocked == true && _activeSerial is { } locked && _vault?.Has(Known(locked)) == true)
            {
                // "Locked" is what the phone last reported, and it does not always report being unlocked
                // (seen: after an unlock from the laptop no report came, and every swipe was then kept
                // back). So the belief is checked against the phone itself, at most once a second; a
                // wrong belief costs one swipe, not all of them.
                if (Environment.TickCount64 >= _nextLockCheck)
                {
                    _nextLockCheck = Environment.TickCount64 + 1000;
                    _ = Task.Run(async () =>
                    {
                        try { if (!await _phoneLock!.IsLockedAsync(locked)) { _phoneLocked = false; Log("the phone turned out to be unlocked: swipes go through again"); } }
                        catch (Exception) { /* the phone went away; the next swipe asks again */ }
                    });
                }
                return true;
            }
            var taken = _swipe.OnWheel(window, point, delta, horizontal);
            if (!taken && Interlocked.Increment(ref passed) <= 200)
                _log?.Write("swipe", $"left to the engine: {(horizontal ? "sideways" : "vertical")} wheel delta {delta} (injector ready: {_touch?.Ready})");
            return taken;
        };

        // "--test-hooks": lets an automated check ask for a swipe by writing its direction to a file.
        if (e.Args.Contains("--test-hooks"))
        {
            var trigger = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneFusion", "test-swipe.txt");
            var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            poll.Tick += (_, _) =>
            {
                if (!System.IO.File.Exists(trigger)) return;
                string[] request;
                string whole;
                try { whole = System.IO.File.ReadAllText(trigger).Trim(); request = whole.Split(' '); System.IO.File.Delete(trigger); } catch (System.IO.IOException) { return; }
                if (request[0] == "os") { OsTestHook(whole); return; } // the OS views need no phone window
                if (request[0] == "find-wifi")
                {
                    // The same search the "Find phone on Wi-Fi" button runs, for testing without a click.
                    Task.Run(async () =>
                    {
                        var watch = Stopwatch.StartNew();
                        var found = _wireless is not null && await _wireless.FindNowAsync(message => Log("find: " + message));
                        Log($"find: finished in {watch.Elapsed.TotalSeconds:0.0} s, connected over Wi-Fi: {found}");
                    });
                    return;
                }
                if (!IsOpen(_mirror) || _mirror!.ProcessId is not { } pid) { Log("test swipe: the phone window is not open"); return; }
                IntPtr window;
                try { using var engine = Process.GetProcessById(pid); window = engine.MainWindowHandle; } catch (ArgumentException) { return; }
                if (request[0] == "ripple")
                {
                    var (cx, cy) = EngineWindow.Centre(window);
                    _ripple?.ShowAt(cx, cy);
                    Log($"test ripple at {cx},{cy}");
                    return;
                }
                if (request[0] == "quick-dry")
                {
                    // The quick unlock sequence with three harmless digits and no Enter, then a look at the PIN field.
                    Task.Run(async () =>
                    {
                        var serial = _activeSerial!;
                        var watch = Stopwatch.StartNew();
                        _touch!.Key(224);
                        if (_phoneScreenOn == false) await Task.Delay(250);
                        await _touch.SwipeAsync(0.5, 0.85, 0.5, 0.25, 120);
                        await Task.Delay(300);
                        foreach (var code in new[] { 8, 9, 10 }) { _touch.Key(code); await Task.Delay(25); }
                        var typed = watch.ElapsedMilliseconds;
                        await Task.Delay(300);
                        var (_, xml) = await _supervisor!.Adb.ShellAsync(serial, "uiautomator dump /data/local/tmp/ui.xml >/dev/null 2>&1; cat /data/local/tmp/ui.xml");
                        var field = System.Text.RegularExpressions.Regex.Match(xml, "text=\"([^\"]*)\"[^>]*resource-id=\"com.android.systemui:id/pinEntry\"");
                        foreach (var _ in new[] { 1, 2, 3 }) { _touch.Key(67); await Task.Delay(60); }
                        Log($"quick dry run: screen was {(_phoneScreenOn == false ? "off" : "on")}, typed at {typed} ms, PIN field {(field.Success ? $"holds {field.Groups[1].Value.Length} characters" : "not found (no PIN pad)")}; digits deleted again");
                    });
                    return;
                }
                if (request[0] == "ping")
                {
                    Task.Run(async () =>
                    {
                        var times = new List<double>(); var lost = 0;
                        var gap = request.Length > 1 && int.TryParse(request[1], out var g) ? g : 15;
                        var count = request.Length > 2 && int.TryParse(request[2], out var c) ? c : 200;
                        for (var i = 0; i < count; i++) { if (await _touch!.PingAsync() is { } ms) times.Add(ms); else lost++; await Task.Delay(gap); }
                        times.Sort();
                        if (times.Count > 0) Log($"ping every {gap} ms over {_activeSerial}: median {times[times.Count / 2]:0.0} ms, p95 {times[(int)(0.95 * (times.Count - 1))]:0.0} ms, worst {times[^1]:0.0} ms, lost {lost}, n={times.Count}");
                    });
                    return;
                }
                if (request[0] == "tap-latency")
                {
                    var samples = request.Length > 1 && int.TryParse(request[1], out var n) ? n : 25;
                    var pause = request.Length > 2 && int.TryParse(request[2], out var p) ? p : 250;
                    var warm = request.Length > 3 && request[3] == "warm";
                    Task.Run(() =>
                    {
                        hover.Stop();
                        _touch!.KeepWarm = warm;
                        Thread.Sleep(500);
                        Log($"pause {pause} ms, keep-warm {(warm ? "on" : "off")}: " + EngineWindow.MeasureInjectedTouch(window, samples, (a, x, y) => _touch?.Send(a, x, y), pause));
                        _touch.KeepWarm = false;
                        Dispatcher.BeginInvoke(hover.Start);
                    });
                    return;
                }
                var kind = request.Length > 1 ? request[1] : "strong";
                var total = request.Length > 2 && int.TryParse(request[2], out var t) ? t : 500;
                var duration = request.Length > 3 && int.TryParse(request[3], out var d) ? d : 600;
                Log($"test swipe {request[0]} {kind} (total {total}, {duration} ms), injector ready: {_touch?.Ready}");
                Task.Run(() => _swipe.Simulate(window, request[0], kind, total, duration));
            };
            poll.Start();
        }
        if (!_hotkey.Registered) Log("Ctrl+Alt+P is taken by another program; use the tray icon.");
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            _tray = new TrayIcon(this);
            Log("tray icon ready");
        });

        if (!e.Args.Contains("--background")) ShowShell();
    }

    private void Log(string line)
    {
        _status?.AddLog("app", line);
        _log?.Write("app", line);
    }

    private AdbDevice? ReadyPhone()
    {
        if (_supervisor is null) { ShowStatus(); return null; }
        var devices = _supervisor.Devices;
        var ready = devices.FirstOrDefault(d => d.State == DeviceState.Device);
        if (ready is not null) return ready;

        Tell(devices.Any(d => d.State == DeviceState.Unauthorized)
            ? "Tap Allow on the phone's USB debugging prompt."
            : _settings.WirelessAddress is null ? "No phone found. Plug it in with USB debugging switched on." : "Phone not found on Wi-Fi. Check that it is on the same network, or plug it in once.");
        ShowStatus();
        return null;
    }

    private static bool IsOpen(SupervisedProcess? engine) =>
        engine is not null && engine.State is not (SupervisedState.Stopped or SupervisedState.CrashLoop);

    public void OpenPhone()
    {
        if (IsOpen(_mirror) || ReadyPhone() is not { } phone) return;
        var options = new EngineOptions { Serial = phone.Serial };
        options = QualityPreset.ByName(_settings.Quality).Apply(options);
        options = _settings.Sound.Apply(options);
        var lighter = "";
        if (phone.IsWireless && _settings.LighterOverWifi)
        {
            // Over the air, every megabit competes for airtime with the touches going the other way.
            options = options with { MaxSize = Math.Min(options.MaxSize ?? 1280, 1280), VideoBitRate = "4M" };
            // Sound breaks whenever the link stalls for longer than the engine holds sound (50 ms by
            // default). Measured on a home Wi-Fi extender: 1.4% of probes took over 150 ms. Over Wi-Fi the
            // sound is therefore held longer; it plays that much later, which is not noticeable for video
            // but would be for the pointer, so the picture is not delayed with it.
            if (options.Audio && _settings.WifiSoundHoldMs > 0) options = options with { AudioBufferMs = _settings.WifiSoundHoldMs };
            lighter = ", lightened for Wi-Fi (1280 px, 4 Mbps)";
        }
        // Experiments only: PHONEFUSION_TRY="fps=0;size=1024;rate=4M;codec=...;extra=--flag --flag"
        if (Environment.GetEnvironmentVariable("PHONEFUSION_TRY") is { Length: > 0 } trial)
        {
            foreach (var part in trial.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                if (pair.Length != 2) continue;
                options = pair[0] switch
                {
                    "fps" => options with { MaxFps = int.Parse(pair[1]) is > 0 and var f ? f : null },
                    "size" => options with { MaxSize = int.Parse(pair[1]) },
                    "rate" => options with { VideoBitRate = pair[1] },
                    "codec" => options with { VideoCodecOptions = pair[1] },
                    "extra" => options with { Extra = pair[1].Split(' ', StringSplitOptions.RemoveEmptyEntries) },
                    _ => options,
                };
            }
            lighter += $", trial [{trial}]";
        }
        Log($"opening phone: quality {_settings.Quality}, sound on {_settings.Sound}{lighter}");
        _mirror = _supervisor!.OpenWindow(options);
        _panelDark = options.TurnPhoneScreenOff; // the engine switches the panel off once, when it starts
        // If the phone is locked and fingerprint unlock is set up, offer the Hello prompt straight away.
        if (_vault!.Has(Known(phone.Serial))) _ = UnlockAsync(phone.Serial, askIfNotLocked: false);
    }

    /// <summary>
    /// A click landed in the phone window. If fingerprint unlock is set up and the phone is locked, ask
    /// Windows Hello. Checked at most once every three seconds, so ordinary clicking costs nothing and a
    /// cancelled prompt is not immediately shown again.
    /// </summary>
    private void OnPhoneWindowClicked()
    {
        var phone = _supervisor?.Devices.FirstOrDefault(d => d.State == DeviceState.Device);
        if (phone is null) return;

        // A sleeping phone ignores taps on its screen, so the first click in the window wakes it.
        // (Reported by the user: after the phone's own double-tap-to-sleep, clicking did nothing.)
        if (_phoneScreenOn == false && Environment.TickCount64 >= _nextWake)
        {
            _nextWake = Environment.TickCount64 + 1500;
            Log("click on a sleeping phone: waking it");
            LaptopWakes();
            if (_touch?.Ready == true) _touch.Key(224); else _ = _supervisor!.Adb.ShellAsync(phone.Serial, "input keyevent KEYCODE_WAKEUP");
        }

        if (_vault is null || Volatile.Read(ref _unlocking) != 0 || Environment.TickCount64 < _nextClickCheck) return;
        if (!_vault.Has(Known(phone.Serial)) || _phoneLocked == false) return; // known to be unlocked: nothing to ask
        _nextClickCheck = Environment.TickCount64 + 3000;
        _ = UnlockAsync(phone.Serial, askIfNotLocked: false);
    }

    private bool? _phoneScreenOn, _phoneLocked; // null until the phone app has reported
    private long _nextWake;

    // Who the phone's screen belongs to at any moment.
    //
    // The problem: while the phone is used from the laptop its own screen is dark (less battery, no
    // glow on the desk). The first version re-darkened it after EVERY wake. So when the owner picked
    // the phone up and pressed the power button, the screen came on and went dark again 0.6 s later;
    // a second press put the phone to sleep; a third woke it, and it went dark again. The phone could
    // not be used by hand at all (reproduced with the power key).
    //
    // The rule now: the laptop darkens the screen only after a wake that the laptop itself caused.
    // A wake it did not cause is the owner (power button, tap, lifting the phone, fingerprint) or the
    // phone (an alarm, a call), and the screen is then left alone for as long as it stays on.
    //
    // One more case: with the panel dark but the phone awake, a press of the power button means
    // "show me my phone", yet to Android it means "go to sleep", because Android believes the screen
    // is on. So when the phone falls asleep by the power button while the laptop had its panel dark,
    // the laptop wakes it again and leaves the screen on: one press, screen on, as on any phone.
    private long _laptopWakeUntil;  // a wake reported before this tick is the laptop's own
    private bool _panelDark;        // the laptop (or the engine at start) has switched the panel off

    /// <summary>Called just before the laptop wakes the phone, so the wake is recognised as its own.</summary>
    private void LaptopWakes() => Volatile.Write(ref _laptopWakeUntil, Environment.TickCount64 + 4000);

    /// <summary>The phone reported that it woke, slept, locked or unlocked.</summary>
    private void OnPhoneState(bool screenOn, bool locked)
    {
        var woke = screenOn && _phoneScreenOn == false;
        var slept = !screenOn && _phoneScreenOn == true;
        _phoneScreenOn = screenOn;
        _phoneLocked = locked;
        Log($"phone: {(screenOn ? "awake" : "asleep")}, {(locked ? "locked" : "unlocked")}");
        _events.Add("phone", $"{(woke ? "woke" : slept ? "went to sleep" : screenOn ? "awake" : "asleep")}, {(locked ? "locked" : "unlocked")}");
        if (!IsOpen(_mirror) || _mirror!.ProcessId is not { } engine) return;

        if (woke)
        {
            var byLaptop = Environment.TickCount64 <= Volatile.Read(ref _laptopWakeUntil);
            if (!byLaptop)
            {
                _panelDark = false;
                Log("phone woken from the phone itself: its screen is left on");
                return;
            }
            if (!_settings.KeepPhoneScreenOff) { _panelDark = false; return; }
            _ = Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(600); // let the wake finish, or the phone turns the panel straight back on
                if (IsOpen(_mirror) && EngineWindow.TurnPhoneScreenOff(engine)) { _panelDark = true; Log("phone woken from the laptop: its screen switched off again"); }
            });
        }
        else if (slept && _panelDark && _activeSerial is { } serial)
        {
            _panelDark = false; // asleep: the panel state starts afresh at the next wake
            _ = Task.Run(async () =>
            {
                try
                {
                    var (_, reason) = await _supervisor!.Adb.ShellAsync(serial, "dumpsys power | grep -m1 mLastSleepReason", TimeSpan.FromSeconds(5));
                    if (!reason.Contains("power_button")) return;
                    // Not marked as the laptop's wake, so the screen is left on when the phone reports it.
                    Log("power button pressed while the screen was dark: waking the phone with its screen on");
                    if (_touch?.Ready == true) _touch.Key(224); else await _supervisor.Adb.ShellAsync(serial, "input keyevent KEYCODE_WAKEUP");
                }
                catch (Exception) { /* the phone went away */ }
            });
        }
    }
    public void UnlockPhone()
    {
        if (ReadyPhone() is not { } phone) return;
        if (!_vault!.Has(Known(phone.Serial))) { SetUpFingerprintUnlock(); return; }
        _ = UnlockAsync(phone.Serial, askIfNotLocked: true);
    }

    private async Task UnlockAsync(string serial, bool askIfNotLocked)
    {
        if (Interlocked.Exchange(ref _unlocking, 1) != 0) return; // one Hello prompt at a time
        try
        {
            if (!await _phoneLock!.IsLockedAsync(serial))
            {
                if (askIfNotLocked) Tell("The phone is already unlocked.");
                return;
            }
            Log("phone is locked: asking Windows Hello");
            // While the fingerprint prompt is on screen, bring the phone to its PIN pad. Nothing is typed
            // until the fingerprint is accepted, and by then the pad is usually already waiting.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            // With the touch injector running, nothing needs preparing: it can swipe and type in a few
            // milliseconds once the fingerprint is accepted. Without it, the slower commands start now.
            var quick = _touch?.Ready == true;
            if (quick) { LaptopWakes(); _touch!.Key(224); } // wake the phone, so the lock screen is visible behind the prompt
            if (!quick) LaptopWakes(); // the step-by-step way wakes the phone with a command of its own
            var preparing = quick ? null : _phoneLock.PrepareAsync(serial);
            var pin = await _vault!.RevealAsync(Known(serial));
            var helloMs = watch.ElapsedMilliseconds;
            if (pin is null)
            {
                Log("unlock cancelled, or the saved PIN can no longer be read");
                Tell("Unlock cancelled. If Windows Hello was reset, set up fingerprint unlock again.");
                return;
            }
            if (_touch?.Ready == true) // checked now, not at the prompt: at start-up the injector comes up a moment after the prompt
            {
                // The quick way. Measured on the phone: one swipe up brings the PIN pad within 120 ms,
                // while merely asking the phone whether the pad is showing takes a full second. So the
                // pad is not asked about: swipe, a short pause for it to settle, type, then check the
                // result (that check takes under 0.1 s). If the phone is still locked, the slower,
                // step-by-step way below takes over.
                LaptopWakes();
                _touch.Key(224);
                if (_phoneScreenOn == false) await Task.Delay(250);
                await _touch.SwipeAsync(0.5, 0.85, 0.5, 0.25, 120);
                await Task.Delay(220); // digits typed 300 ms after the swipe were all accepted in tests; 220 keeps a margin
                foreach (var digit in pin) { _touch.Key(7 + (digit - '0')); await Task.Delay(25); }
                _touch.Key(66); // Enter
                var typedMs = watch.ElapsedMilliseconds;
                for (var i = 0; i < 12; i++)
                {
                    if (!await _phoneLock.IsLockedAsync(serial))
                    {
                        _phoneLocked = false; // known at first hand; the phone's own report may never come
                        Log($"phone unlocked the quick way (fingerprint accepted at {helloMs} ms, PIN typed at {typedMs} ms, done at {watch.ElapsedMilliseconds} ms)");
                        return;
                    }
                    await Task.Delay(60);
                }
                Log("the quick unlock did not open the phone; trying step by step");
            }
            var pad = preparing is null ? await _phoneLock.PrepareAsync(serial) : await preparing;
            // If the fingerprint took a while, the phone has put its PIN pad away again (seen after 26 s).
            // Bring it back before typing; when the pad is still up this returns at the first check.
            if (preparing is not null && helloMs > 3000) pad = await _phoneLock.PrepareAsync(serial);
            var padMs = watch.ElapsedMilliseconds;
            if (pad == PhoneLock.PinPad.NotShowing)
            {
                Log("could not reach the phone's PIN pad; nothing was typed");
                Tell("Could not reach the phone's PIN pad. Unlock it on the phone this time.");
                return;
            }
            var unlocked = await _phoneLock.EnterPinAsync(serial, pin);
            if (unlocked) _phoneLocked = false;
            Log($"{(unlocked ? "phone unlocked" : "the phone did not accept the saved PIN")} " +
                $"(fingerprint accepted at {helloMs} ms, PIN pad ready at {padMs} ms, done at {watch.ElapsedMilliseconds} ms)");
            if (!unlocked) Tell("The phone did not accept the saved PIN. Has it changed?");
        }
        catch (Exception e) { Log($"unlock failed: {e.Message}"); }
        finally
        {
            _nextClickCheck = Environment.TickCount64 + 3000; // a cancelled prompt is not re-shown by the very next click
            Interlocked.Exchange(ref _unlocking, 0);
        }
    }

    public async void SetUpFingerprintUnlock()
    {
        if (ReadyPhone() is not { } phone) return;
        if (!await HelloKey.IsAvailableAsync())
        {
            Tell("Windows Hello is not set up on this laptop. Set it up in Windows Settings, Accounts, Sign-in options.");
            return;
        }
        var saved = new PinSetupWindow(pin => _vault!.StoreAsync(Known(phone.Serial), pin)).ShowDialog() == true;
        Log(saved ? "fingerprint unlock set up for this phone" : "fingerprint unlock setup cancelled");
        if (saved) Tell("Fingerprint unlock is on. It will ask when the phone is locked.");
    }

    public async void TurnOffFingerprintUnlock()
    {
        foreach (var device in _supervisor?.Devices ?? []) _vault?.Forget(Known(device.Serial));
        await HelloKey.DeleteAsync();
        Log("fingerprint unlock turned off; saved PIN erased");
        Tell("Fingerprint unlock is off and the saved PIN has been erased.");
    }

    public void OpenPhoneCamera(string facing)
    {
        if (ReadyPhone() is not { } phone) return;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            if (IsOpen(_camera)) await _supervisor!.CloseWindowAsync(_camera!); // switching front and back
            Log($"opening phone camera ({facing})");
            _camera = _supervisor!.OpenWindow(new EngineOptions
            {
                Serial = phone.Serial, CameraFacing = facing, WindowTitle = $"PhoneFusion camera ({facing})", MaxSize = 1920,
            });
        });
    }

    public void OpenLaptopCamera()
    {
        try
        {
            Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true });
            Log("opened the laptop's camera app");
        }
        catch (Exception e)
        {
            Log($"could not open the laptop camera: {e.Message}");
            Tell("The Windows Camera app could not be opened.");
        }
    }

    public void SetSound(AudioRoute route)
    {
        _settings.Sound = route;
        ApplySettings();
    }

    public void SetQuality(QualityPreset preset)
    {
        _settings.Quality = preset.Name;
        ApplySettings();
    }

    /// <summary>Saves the choice and, if the phone window is open, reopens it with the new settings.</summary>
    private void ApplySettings()
    {
        _settings.Save();
        if (!IsOpen(_mirror)) return;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await _supervisor!.CloseWindowAsync(_mirror!);
            _mirror = null;
            OpenPhone();
        });
    }

    private static string Describe(IReadOnlyList<AdbDevice> devices)
    {
        if (devices.Count == 0) return "No phone connected";
        var d = devices.FirstOrDefault(x => x.State == DeviceState.Device) ?? devices[0];
        var link = d.IsWireless ? "Wi-Fi" : "USB";
        return d.State switch
        {
            // No serial number here: this line is shown in the main window, which may be on a projector.
            DeviceState.Device => d.IsWireless ? "Connected over Wi-Fi, no cable needed" : $"Connected over {link}",
            DeviceState.Unauthorized => "Waiting for you to tap Allow on the phone",
            DeviceState.Offline => "The phone is offline",
            _ => "The phone's state is unknown",
        };
    }

    private void RefreshLinkText()
    {
        if (_dashboard is null || _link is null) return;
        var trip = _link.RoundTrip is { } t ? $", round trip {Math.Max(1, t.TotalMilliseconds):0} ms" : "";
        _dashboard.SetLink($"Phone app: {_link.State}{trip}");
        if (_link.Peer is { } peer) _dashboard.SetDevice(peer.DeviceName);
    }

    /// <summary>
    /// The dashboard, made the first time it is asked for. The statistics agent on the phone runs only
    /// while the dashboard can be seen: when its page is left or the window hidden the agent is
    /// stopped, so an unwatched dashboard costs the phone nothing.
    /// </summary>
    private DashboardWindow EnsureDashboard()
    {
        if (_dashboard is not null) return _dashboard;
        var dashboard = _dashboard = new DashboardWindow();
        dashboard.Attach(LiveSources(), ShowConcept);
        async Task StartAgent()
        {
            if (_stats is null || _stats.Running || !dashboard.Showing) return;
            var device = _supervisor?.Devices.FirstOrDefault(d => d.State == DeviceState.Device);
            if (device is null) return;
            _ = Task.Run(() => AskPhoneWhatItIs(device.Serial));
            await _stats.StartAsync(device.Serial);
            Log("dashboard shown: statistics agent started");
        }
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        refresh.Tick += async (_, _) =>
        {
            RefreshLinkText();
            if (!IsOpen(_mirror)) dashboard.ClearFrameRate();
            // A phone that was plugged in after the dashboard was opened gets its agent now.
            try { await StartAgent(); } catch (Exception error) { Log($"dashboard: {error.Message}"); }
        };
        dashboard.ShowingChanged += async showing =>
        {
            try
            {
                if (showing) { refresh.Start(); await StartAgent(); }
                else
                {
                    refresh.Stop();
                    if (_stats is { Running: true }) { await _stats.StopAsync(); Log("dashboard hidden: statistics agent stopped"); }
                }
            }
            catch (Exception error) { Log($"dashboard: {error.Message}"); }
        };
        return dashboard;
    }

    /// <summary>Opens the main window on the OS monitor's dashboard.</summary>
    public void ShowDashboard()
    {
        ShowShell("os", "dashboard");
        RefreshLinkText();
    }

    /// <summary>
    /// Opens the one main window, on the page asked for. Everything that used to open a window of its
    /// own (dashboard, live views, concept pages, status and log) now opens a page here.
    /// </summary>
    public void ShowShell(string page = "home", string? osTab = null)
    {
        _shell ??= new ShellWindow(new ShellServices
        {
            Settings = _settings,
            OpenPhone = OpenPhone,
            OpenPhoneCamera = OpenPhoneCamera,
            FindPhoneOnWifi = progress => _wireless is null
                ? Task.Run(() => { progress("Wi-Fi connection is switched off in Settings."); return false; })
                : Task.Run(() => _wireless.FindNowAsync(message => { Log(message); progress(message); })),
            UnlockPhone = UnlockPhone,
            SetUpFingerprint = SetUpFingerprintUnlock,
            TurnOffFingerprint = TurnOffFingerprintUnlock,
            FingerprintIsSetUp = () => _vault is not null && (_supervisor?.Devices.Any(d => _vault.Has(Known(d.Serial))) ?? false),
            SetSound = SetSound,
            SetQuality = SetQuality,
            ApplyToPhoneWindow = ApplySettings,
            Phone = PhoneNow,
            PhoneWindowOpen = () => IsOpen(_mirror),
            NextStep = NextStep,
            Send = () => _send,
            Status = _status,
            Dashboard = () => _supervisor is null ? null : EnsureDashboard(),
            LiveViews = () => _supervisor is null ? null : _osLiveWindow ??= new OsLiveWindow(LiveSources(), ShowConcepts, path => OsReportGather.Save(LiveSources(), path)),
        });
        _shell.Navigate(page, osTab);
        _shell.Show();
        if (_shell.WindowState == WindowState.Minimized) _shell.WindowState = WindowState.Normal;
        _shell.Activate();
    }

    /// <summary>The single next thing to do when no phone is ready; null when one is.</summary>
    private string? NextStep()
    {
        var devices = _supervisor?.Devices ?? [];
        if (_supervisor is null) return "The engine files are missing. The Connection page says how to get them.";
        if (devices.Any(d => d.State == DeviceState.Device)) return null;
        if (devices.Any(d => d.State == DeviceState.Unauthorized)) return "Tap Allow on the phone's USB debugging prompt.";
        return _settings.WirelessAddress is null
            ? "Plug the phone in with its cable. USB debugging must be switched on."
            : "The phone was not found on Wi-Fi. Check that it is on the same network, or plug it in once.";
    }

    /// <summary>
    /// Tells the user something: in the main window if it is in front of them, otherwise as a
    /// notification from the tray icon. Never a pop-up that has to be dismissed.
    /// </summary>
    private void Tell(string message)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Tell(message)); return; }
        if (_shell is { IsVisible: true, WindowState: not WindowState.Minimized }) _shell.Say(message, problem: true);
        else _tray?.Notify(message);
    }

    /// <summary>
    /// Commands for the automated checks of the OS views, so that nothing has to press real keys or
    /// move the real pointer. First line "os &lt;verb&gt; [arguments]"; "os send" takes one path per further line.
    /// </summary>
    private void OsTestHook(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var words = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var verb = words.Length > 1 ? words[1] : "";
        var argument = words.Length > 2 ? words[2] : "";
        try
        {
            switch (verb)
            {
                case "show": ShowShell("os", argument); break;
                case "page": ShowShell(argument, words.Length > 3 ? words[3] : null); Log($"test: page {argument}"); break;
                case "fullview": _shell?.SetFullView(argument != "off"); break;
                case "shellhide": _shell?.Hide(); Log("test: main window hidden"); break;
                case "shellshot":
                    if (_shell is { IsVisible: true }) { OsPreview.SaveWindow(_shell, lines[1]); Log("test: main window picture saved"); }
                    else Log("test: the main window is not open");
                    break;
                case "send":
                    var priority = int.TryParse(argument, out var p) ? p : 1;
                    var refused = _send?.Enqueue(lines.Skip(1), priority) ?? ["no engine"];
                    Log($"test: queued {lines.Length - 1 - refused.Count} files{(refused.Count > 0 ? "; refused: " + string.Join("; ", refused) : "")}");
                    break;
                case "policy": _send?.SetPolicy(argument); break;
                case "buffers": if (_send is not null) _send.SemaphoreBuffers = argument == "semaphore"; Log($"test: stage buffers built from {argument}"); break;
                case "cancel": _send?.CancelAll(); break;
                case "clear": _send?.ClearFinished(); break;
                case "kill": ShowShell("os", "processes"); Log($"test: kill {argument}: {_osLiveWindow.KillAndWatch(argument)}"); break;
                case "priority":
                    var child = _supervisor is null ? null : OsLive.ChildrenOf(_supervisor).FirstOrDefault(c => c.Name == argument);
                    var wanted = Enum.Parse<PhoneFusion.Core.Native.ProcessPriority>(words[3]);
                    Log($"test: priority of {argument} to {wanted}: {child?.SetPriorityNow(wanted)}");
                    break;
                case "affinity":
                    var pinned = _supervisor is null ? null : OsLive.ChildrenOf(_supervisor).FirstOrDefault(c => c.Name == argument);
                    Log($"test: affinity of {argument} to {words[3]}: {pinned?.SetAffinityNow(Convert.ToUInt64(words[3], 16))}");
                    break;
                case "report": Log($"test: report: {OsReportGather.Save(LiveSources(), lines[1]) ?? "saved"}"); break;
                case "dump":
                    if (_send is null) break;
                    System.IO.File.WriteAllText(lines[1], System.Text.Json.JsonSerializer.Serialize(_send.Snapshot(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    break;
                case "shot":
                    ShowOsLive();
                    OsPreview.SaveWindow(_shell!, lines[1]);
                    Log($"test: picture saved");
                    break;
                default: Log($"test: unknown os command '{verb}'"); break;
            }
        }
        catch (Exception e) { Log($"test: os {verb} failed: {e.Message}"); }
    }

    /// <summary>One finished file as a line of the event log: what arrived, how fast, and what the checksum said.</summary>
    private static string DescribeSent(PhoneFusion.Transfer.Send.SendView item) => item.State switch
    {
        PhoneFusion.Transfer.Send.SendState.Done =>
            $"{item.Name} delivered, {PhoneFusion.Core.Concepts.Figures.Bytes(item.Size)}" +
            (item.Turnaround is { } turnaround ? $" in {turnaround:0.0} s" : "") +
            (item.HashMatched == true ? ", SHA-256 matched" : item.HashMatched == false ? ", SHA-256 DID NOT MATCH" : ""),
        PhoneFusion.Transfer.Send.SendState.Cancelled => $"{item.Name} cancelled",
        _ => $"{item.Name} not sent: {PhoneFusion.Core.Concepts.Telemetry.Scrub(item.Error ?? "unknown reason")}",
    };

    public void SendFiles()
    {
        if (_send is null) { Tell("Files cannot be sent: the engine files were not found."); return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Send files to the phone" };
        ShowShell("send");
        _shell!.ChooseFiles();
    }

    /// <summary>Opens the main window on the OS monitor's live views, on the one last looked at.</summary>
    public void ShowOsLive() => ShowShell("os", _osLiveWindow?.CurrentTab ?? "scheduling");

    private ConceptsWindow? _concepts;

    /// <summary>
    /// The concept pages, in a window of their own. They are not part of the main window and have no
    /// menu entry: only the "--concepts" switch opens them.
    /// </summary>
    public void ShowConcepts()
    {
        _concepts ??= new ConceptsWindow(_supervisor);
        _concepts.Use(LiveSources());
        _concepts.Show();
        if (_concepts.WindowState == WindowState.Minimized) _concepts.WindowState = WindowState.Normal;
        _concepts.Activate();
    }

    /// <summary>Opens the concepts window at one page; used by the links on the dashboard.</summary>
    public void ShowConcept(string id)
    {
        ShowConcepts();
        _concepts!.ShowConcept(id);
    }

    private OsLive? _osLive;

    // Short, dated lines for the dashboard's event log. They repeat what the log window is told, without
    // the phone's serial number or address, because the dashboard is shown on a projector.
    private readonly PhoneFusion.Core.Concepts.EventFeed _events = new();
    private string? _phoneModel, _phoneAndroid, _phoneAskedFor;

    /// <summary>
    /// Asks the phone, once for each connection, what model it is and which Android it runs, for the
    /// dashboard's status bar. Two property reads; nothing on the phone changes.
    /// </summary>
    private async Task AskPhoneWhatItIs(string serial)
    {
        if (_supervisor is null || _phoneAskedFor == serial) return;
        _phoneAskedFor = serial;
        try
        {
            var (code, output) = await _supervisor.Adb.ShellAsync(serial, "getprop ro.product.model; getprop ro.build.version.release", TimeSpan.FromSeconds(5));
            var lines = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (code == 0 && lines.Length >= 2) { _phoneModel = lines[0]; _phoneAndroid = lines[1]; }
            else _phoneAskedFor = null;
        }
        catch (Exception) { _phoneAskedFor = null; /* asked again the next time the dashboard is shown */ }
    }

    private PhoneView? PhoneNow()
    {
        var device = _supervisor?.Devices.FirstOrDefault(d => d.State == DeviceState.Device);
        if (device is null) return null;
        return new PhoneView(_link?.Peer?.DeviceName ?? _phoneModel, _phoneAndroid, device.IsWireless ? "Wi-Fi" : "USB", _phoneScreenOn, _phoneLocked);
    }

    /// <summary>
    /// Where the dashboard and the concepts window read their live figures. Each entry asks the running
    /// object at the moment of the call, so objects that appear later (the link, the dashboard) are picked up.
    /// </summary>
    private OsLive LiveSources() => _osLive ??= new OsLive
    {
        Children = () => _supervisor is null ? [] : OsLive.ChildrenOf(_supervisor),
        Job = () => _supervisor?.JobAccounting,
        Journal = _supervisor?.Journal,
        AdbCommands = () => _supervisor is null ? null : (_supervisor.Adb.CommandsRun, _supervisor.Adb.CommandsTimedOut),
        EngineStartsHeldBack = () => _supervisor?.EngineStartsHeldBack,
        LatestSample = () => _dashboard is { Showing: true } ? _dashboard.LastSample : null,
        Link = () => _link,
        SwipeGestures = () => _settings.TouchpadSwipes ? _swipe?.Gestures : null,
        InCall = () => _calls?.InCall,
        HoldsSingleInstanceLock = () => _singleInstance is not null,
        OpenDashboard = ShowDashboard,
        KillChild = name => _supervisor is not null && OsLive.Kill(_supervisor, name),
        Send = () => _send,
        SwipeQueueDepth = () => _settings.TouchpadSwipes ? _swipe?.QueueDepth : null,
        OpenLiveView = tab => ShowShell("os", tab),
        Phone = PhoneNow,
        Events = _events,
        PingTouch = async () => _touch is { Ready: true } touch ? await touch.PingAsync().ConfigureAwait(false) : null,
    };

    /// <summary>Opens the main window on its Connection page: the status, what stands in the way, and the log.</summary>
    public void ShowStatus() => ShowShell("connection");

    public async void Exit()
    {
        _hotkey?.Dispose();
        _clicks?.Dispose();
        _tray?.Dispose();
        _secondStart?.Dispose();
        _send?.Dispose();
        if (_link is not null) await _link.DisposeAsync();
        if (_supervisor is not null) await _supervisor.DisposeAsync();
        Shutdown();
    }
}
