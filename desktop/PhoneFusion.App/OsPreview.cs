using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.App;

/// <summary>
/// Opens the dashboard and the concepts window by themselves, to check their layout.
///
/// The problem: the two windows normally need the tray host, a phone and the private ADB server, and a
/// second copy of PhoneFusion must never start a second ADB server (it would take the phone away from
/// the first). So the windows could not be looked at while the real app was in use.
///
/// The preview starts none of that: no supervisor, no ADB, no engine, no hooks, no settings written,
/// and it does not take the one-copy lock. What it shows instead is of two kinds, and both windows say
/// so in a banner:
///   - laptop-side figures are real but local: three harmless stand-in children (cmd and findstr) run
///     under a job object of the preview's own, so the process, pipe and thread tables have something
///     true to show;
///   - the phone's figures are sample values written in this file.
///
/// "--os-preview" shows the windows. "--os-preview-shots=folder" draws every page into PNG files in
/// that folder without putting anything on screen, then exits.
/// </summary>
public static class OsPreview
{
    private const string Notice =
        "Layout preview, not the product. The phone's figures, the frame rate, the round trips and the events marked (sample) are sample values. " +
        "The child processes are stand-ins started by this preview (cmd, findstr), not the engine or ADB. " +
        "Files 'sent' here go through the real scheduler, buffers and pool, but into a temporary folder on this computer at a limited speed, not to a phone.";

    public static bool Requested(string[] args) => args.Any(a => a == "--os-preview" || a.StartsWith("--os-preview-shots="));

    public static void Run(System.Windows.Application app, string[] args)
    {
        var shots = args.FirstOrDefault(a => a.StartsWith("--os-preview-shots="))?["--os-preview-shots=".Length..];
        var job = new JobObject();
        var journal = new ProcessJournal();
        var system = Environment.SystemDirectory;
        var cmd = Path.Combine(system, "cmd.exe");

        // A child that writes a line a second, one that echoes whatever is written to it, and one that
        // exits with code 3 at once so the restart and give-up paths have something to show.
        var writer = new SupervisedProcess("sample-writer",
            () => new ProcessSpec(cmd, ["/c", "for /l %i in (1,1,100000) do @(echo sample line %i & ping -n 2 127.0.0.1 >nul)"]), job);
        var echo = new SupervisedProcess("sample-echo",
            () => new ProcessSpec(Path.Combine(system, "findstr.exe"), ["/r", "^"]) { StdinPipe = true }, job);
        var failing = new SupervisedProcess("sample-failing",
            () => new ProcessSpec(cmd, ["/c", "exit 3"]), job, ExitHandling.AlwaysRestart,
            new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(200), MaxFailures = 3 });
        // A fourth that only waits, standing where the ADB server stands, so the system map can be drawn whole.
        var server = new SupervisedProcess("sample-adb", () => new ProcessSpec(cmd, ["/c", "ping -n 100000 127.0.0.1 >nul"]), job);
        SupervisedProcess[] children = [server, writer, echo, failing];
        foreach (var child in children) { journal.Watch(child); child.Start(); }

        var feed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        feed.Tick += (_, _) =>
        {
            try { if (echo.Input is { } input) { input.Write("sample command\r\n"u8); input.Flush(); } }
            catch (IOException) { /* the stand-in is restarting */ }
        };
        feed.Start();

        // The send engine itself, with a folder standing in for the phone, so its views can be looked at offline.
        var scratch = Directory.CreateTempSubdirectory("pf-preview-").FullName;
        var send = new PhoneFusion.Transfer.Send.SendEngine(new PreviewSink(Path.Combine(scratch, "phone")), "srtf");
        OsLiveWindow? osLive = null;

        var sample = SampleFromPhone(0);
        var second = 0;
        var events = new PhoneFusion.Core.Concepts.EventFeed();
        events.Add("session", "(sample) phone connected over USB");
        events.Add("phone", "(sample) woke, unlocked");
        DashboardWindow? dashboard = null;
        ConceptsWindow? concepts = null;
        var live = new OsLive
        {
            Children = () => children,
            Job = job.Query,
            Journal = journal,
            LatestSample = () => sample,
            KillChild = _ => { writer.KillCurrent(); return true; },
            OpenDashboard = () => dashboard?.Show(),
            Send = () => send,
            OpenLiveView = tab => { osLive?.Show(); osLive?.Show(tab); },
            PreviewNotice = Notice,
            AdbServerName = "sample-adb",
            Phone = () => new PhoneView("Sample phone", "15", "USB", true, false),
            Events = events,
            PingTouch = () => Task.FromResult<double?>(3.0 + second % 5 * 0.4),
        };
        osLive = new OsLiveWindow(live, () => concepts?.Show(), path => OsReportGather.Save(live, path));
        concepts = new ConceptsWindow(live);
        dashboard = new DashboardWindow();
        dashboard.SetDevice("Sample phone (preview)");
        dashboard.SetLink("Phone app: not connected (preview)");
        dashboard.Attach(live, id => { concepts.Show(); concepts.ShowConcept(id); });

        // The phone's sample figures move a little every second, so the charts have a shape to check.
        void NextSample()
        {
            second++;
            sample = SampleFromPhone(second);
            dashboard.Show(sample);
            dashboard.SetFrameRate(55 + second % 6, second % 17 == 0 ? 2 : 0);
        }
        var phoneFeed = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        phoneFeed.Tick += (_, _) => { if (dashboard.Showing) NextSample(); };
        phoneFeed.Start();

        // The main window, with the same stand-ins. Its switches change nothing real: the settings are
        // never saved, "start with Windows" writes under a key of the preview's own, and the shortcut
        // goes into the preview's temporary folder.
        var status = new MainWindow();
        status.SetDeviceStatus("Connected over USB (sample)");
        status.AddLog("preview", "(sample) this is where the app's own log lines appear");
        ShellWindow? shell = null;
        ShellWindow MakeShell() => shell ??= new ShellWindow(new ShellServices
        {
            Settings = new Settings { NeverSave = true },
            Phone = live.Phone,
            Send = () => send,
            Status = status,
            Dashboard = () => dashboard,
            LiveViews = () => osLive,
            Autostart = new PhoneFusion.Core.Setup.Autostart(@"Software\PhoneFusion\PreviewOnly"),
            Shortcut = new PhoneFusion.Core.Setup.DesktopShortcut(Path.Combine(scratch, "desktop")),
            PreviewNotice = Notice,
        });

        async Task Finish()
        {
            feed.Stop();
            phoneFeed.Stop();
            foreach (var child in children) await child.DisposeAsync();
            job.Dispose();
            send.Dispose();
            try { Directory.Delete(scratch, true); } catch (IOException) { /* a file is still being written; the system's temp cleanup takes it */ }
            app.Shutdown();
        }

        if (shots is null)
        {
            // Closing either window only hides it (as in the product), so the preview ends when both are hidden.
            void EndWhenBothHidden(object sender, DependencyPropertyChangedEventArgs e)
            {
                if (!dashboard.IsVisible && !concepts.IsVisible && !osLive.IsVisible) _ = Finish();
            }
            // "--only-dashboard" leaves the other two windows closed; "--offscreen" keeps the dashboard off
            // the screen and out of the taskbar, for measuring what it costs without covering anyone's work.
            if (args.Contains("--shell"))
            {
                // The main window alone; the other three are its pages and are never shown as windows.
                var main = MakeShell();
                main.IsVisibleChanged += (_, _) => { if (!main.IsVisible) _ = Finish(); };
                main.Show();
                return;
            }
            var alone = args.Contains("--only-dashboard");
            if (args.Contains("--offscreen"))
            {
                dashboard.WindowStartupLocation = WindowStartupLocation.Manual;
                dashboard.Left = -30000; dashboard.Top = 0;
                dashboard.ShowActivated = false; dashboard.ShowInTaskbar = false;
            }
            if (!alone) osLive.Show();
            osLive.IsVisibleChanged += EndWhenBothHidden;
            dashboard.Show();
            dashboard.Show(sample);
            if (!alone) concepts.Show();
            dashboard.IsVisibleChanged += EndWhenBothHidden;
            concepts.IsVisibleChanged += EndWhenBothHidden;
            return;
        }

        _ = app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                Directory.CreateDirectory(shots);
                if (args.Contains("--only-shell"))
                {
                    await ShellShots(MakeShell(), dashboard, NextSample, send, scratch, shots);
                    await Finish();
                    return;
                }
                // Off the screen and never activated: drawing the pictures must not take the focus from
                // whatever the user is doing.
                foreach (var window in new Window[] { dashboard, concepts, osLive })
                {
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = -30000; window.Top = 0;
                    window.ShowActivated = false; window.ShowInTaskbar = false;
                }
                dashboard.Width = 1616; dashboard.Height = 939; // a 1600 by 900 picture inside the window's frame
                concepts.Width = 1180; concepts.Height = 800;
                dashboard.Show();
                dashboard.Show(sample);
                concepts.Show();
                // Two minutes of sample readings at once, so the charts are full when the picture is taken.
                for (var i = 0; i < 100; i++) { NextSample(); dashboard.RefreshNow(); }
                await Task.Delay(4500); // long enough for the stand-ins to write, fail and be restarted
                dashboard.RefreshNow();
                await Task.Delay(300);
                Save((FrameworkElement)dashboard.Content, dashboard.Background, Path.Combine(shots, "dashboard-window.png"));
                // The same at a laptop's size and at a projector's.
                foreach (var (w, h, name) in new[] { (1296, 759, "dashboard-1280x720.png"), (1936, 1119, "dashboard-1920x1080.png"), (1116, 679, "dashboard-smallest.png") })
                {
                    dashboard.Width = w; dashboard.Height = h;
                    await Task.Delay(1300);
                    Save((FrameworkElement)dashboard.Content, dashboard.Background, Path.Combine(shots, name));
                }
                dashboard.Width = 1616; dashboard.Height = 939;
                if (args.Contains("--only-dashboard"))
                {
                    // The dashboard alone, while three generated files really move through the engine.
                    await DashboardSending(dashboard, send, scratch, shots);
                    await Finish();
                    return;
                }
                // The live views first, so that the concept pages drawn after them have transfers to report.
                await LiveShots(osLive, send, scratch, shots);
                var entries = concepts.ConceptList;
                for (var i = 0; i < entries.Items.Count; i++)
                {
                    entries.SelectedIndex = i;
                    await Task.Delay(1300); // one refresh, so rates have a previous reading to compare with
                    var name = $"concept-{i:00}-{((ConceptsWindow.Entry)entries.Items[i]).Id}";
                    if (i == 0) Save((FrameworkElement)concepts.Content, concepts.Background, Path.Combine(shots, "concepts-window.png"));
                    Save(concepts.Body, (System.Windows.Media.Brush)concepts.FindResource("Surface"), Path.Combine(shots, name + ".png"));
                }
                File.WriteAllText(Path.Combine(shots, "os-report-preview.html"), PhoneFusion.Core.Concepts.OsReport.Build(OsReportGather.Read(live)));
                // Last, because the main window takes the other windows' content for its pages.
                foreach (var window in new Window[] { dashboard, concepts, osLive }) window.Hide();
                await ShellShots(MakeShell(), dashboard, NextSample, send, scratch, shots);
            }
            catch (Exception e)
            {
                File.WriteAllText(Path.Combine(shots, "error.txt"), e.ToString());
            }
            await Finish();
        });
    }

    /// <summary>
    /// Draws one element, whole, into a PNG file. A page inside a scrolling area is drawn at its full
    /// height, not only the part that would be visible, because it is painted through a brush of the
    /// element itself and not copied from the window.
    /// </summary>
    /// <summary>
    /// Pictures of the four live views while the preview's own engine is really moving generated files
    /// into the temporary folder: one large file first, two small ones a moment later, so the chart has
    /// a pre-emption to show.
    /// </summary>
    private static async Task LiveShots(OsLiveWindow osLive, PhoneFusion.Transfer.Send.SendEngine send, string scratch, string shots)
    {
        string Make(string name, int bytes)
        {
            var data = new byte[bytes];
            new Random(bytes).NextBytes(data);
            var path = Path.Combine(scratch, name);
            File.WriteAllBytes(path, data);
            return path;
        }
        osLive.Width = 1240; osLive.Height = 900;
        osLive.Show();
        void Shot(string name) { Save((FrameworkElement)osLive.Content, osLive.Background, Path.Combine(shots, name + "-window.png")); Save(osLive.PageContent, (System.Windows.Media.Brush)osLive.FindResource("Surface"), Path.Combine(shots, name + "-page.png")); }

        send.Enqueue([Make("holiday-video.mp4", 9_000_000)]);
        await Task.Delay(1500);
        send.Enqueue([Make("notes.txt", 300_000), Make("photo.jpg", 1_500_000)]);
        await Task.Delay(700);
        osLive.Show("parallel"); await Task.Delay(1800); Shot("live-2-parallel");
        osLive.Show("scheduling"); await Task.Delay(700); Shot("live-1-scheduling-running");
        for (var i = 0; i < 200 && !send.Snapshot().Items.All(x => x.Finished); i++) await Task.Delay(100);
        await Task.Delay(1200); Shot("live-1-scheduling-done");
        send.SetPolicy("rr");
        send.Enqueue([Make("a.bin", 3_000_000), Make("b.bin", 3_000_000), Make("c.bin", 3_000_000)]);
        for (var i = 0; i < 300 && !send.Snapshot().Items.All(x => x.Finished); i++) await Task.Delay(100);
        await Task.Delay(1200); Shot("live-1-scheduling-round-robin");
        osLive.Show("deadlock"); await Task.Delay(600);
        osLive.RunDeadlockDemo(false); await Task.Delay(6200); Shot("live-3-deadlock-cycle");
        await Task.Delay(7000); Shot("live-3-deadlock-recovered");
        osLive.RunDeadlockDemo(true); await Task.Delay(9000); Shot("live-3-deadlock-prevented");
        // The dashboard while files are moving, so its live strip has something to show.
        send.ClearFinished(); send.SetPolicy("srtf");
        send.Enqueue([Make("film.mp4", 8_000_000), Make("slides.pdf", 2_500_000), Make("song.mp3", 3_000_000)]);
        await Task.Delay(2600);
        if (Window.GetWindow(osLive) is not null && System.Windows.Application.Current.Windows.OfType<DashboardWindow>().FirstOrDefault() is { } board)
        {
            await Task.Delay(1100);
            Save((FrameworkElement)board.Content, board.Background, Path.Combine(shots, "dashboard-sending.png"));
        }
        for (var i = 0; i < 200 && !send.Snapshot().Items.All(x => x.Finished); i++) await Task.Delay(100);
        osLive.Show("processes"); await Task.Delay(800);
        osLive.KillAndWatch("sample-writer"); await Task.Delay(2500); Shot("live-4-processes-recovery");
        osLive.ShowTourStep(0); await Task.Delay(500); Shot("live-5-tour");
    }

    /// <summary>One picture of every page of the main window, drawn off the screen.</summary>
    private static async Task ShellShots(ShellWindow shell, DashboardWindow dashboard, Action nextSample, PhoneFusion.Transfer.Send.SendEngine send, string scratch, string shots)
    {
        string Make(string name, int bytes)
        {
            var data = new byte[bytes];
            new Random(bytes).NextBytes(data);
            var path = Path.Combine(scratch, "shell-" + name);
            File.WriteAllBytes(path, data);
            return path;
        }
        shell.WindowStartupLocation = WindowStartupLocation.Manual;
        shell.Left = -30000; shell.Top = 0;
        shell.ShowActivated = false; shell.ShowInTaskbar = false;
        shell.Width = 1500; shell.Height = 900;
        shell.Show();
        async Task Shot(string page, string? tab, string name, int wait = 900)
        {
            shell.Navigate(page, tab);
            await Task.Delay(wait);
            Save((FrameworkElement)shell.Content, shell.Background, Path.Combine(shots, name + ".png"));
        }
        send.ClearFinished();
        await Shot("home", null, "shell-1-home");
        await Shot("os", "dashboard", "shell-3-os-dashboard-idle", 600);
        for (var i = 0; i < 100; i++) { nextSample(); dashboard.RefreshNow(); }
        await Shot("os", "dashboard", "shell-3-os-dashboard-idle", 1500);
        shell.AddFiles([Make("film.mp4", 9_000_000)]);
        await Task.Delay(1500);
        shell.AddFiles([Make("slides.pdf", 2_500_000), Make("song.mp3", 3_000_000), Make("notes.txt", 400_000)]);
        await Shot("os", "dashboard", "shell-3-os-dashboard-sending", 1300);
        await Shot("send", null, "shell-2-send-files", 700);
        await Shot("os", "scheduling", "shell-4-os-scheduling", 900);
        await Shot("os", "parallel", "shell-5-os-parallel", 1200);
        await Shot("os", "deadlock", "shell-6-os-deadlock");
        await Shot("os", "processes", "shell-7-os-processes", 1300);
        await Shot("connection", null, "shell-9-connection");
        await Shot("settings", null, "shell-10-settings");
        for (var i = 0; i < 200 && !send.Snapshot().Items.All(x => x.Finished); i++) await Task.Delay(100);
    }

    private static async Task DashboardSending(DashboardWindow dashboard, PhoneFusion.Transfer.Send.SendEngine send, string scratch, string shots)
    {
        string Make(string name, int bytes)
        {
            var data = new byte[bytes];
            new Random(bytes).NextBytes(data);
            var path = Path.Combine(scratch, name);
            File.WriteAllBytes(path, data);
            return path;
        }
        send.Enqueue([Make("film.mp4", 9_000_000)]);
        await Task.Delay(1800);
        send.Enqueue([Make("slides.pdf", 2_500_000), Make("song.mp3", 3_000_000), Make("notes.txt", 400_000)]);
        await Task.Delay(1500);
        Save((FrameworkElement)dashboard.Content, dashboard.Background, Path.Combine(shots, "dashboard-sending.png"));
        for (var i = 0; i < 200 && !send.Snapshot().Items.All(x => x.Finished); i++) await Task.Delay(100);
        await Task.Delay(1500);
        Save((FrameworkElement)dashboard.Content, dashboard.Background, Path.Combine(shots, "dashboard-sent.png"));
    }

    /// <summary>Draws a window's content, as it is now, into a PNG file.</summary>
    public static void SaveWindow(Window window, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Save((FrameworkElement)window.Content, window.Background, path);
    }

    private static void Save(FrameworkElement element, System.Windows.Media.Brush background, string path)
    {
        element.UpdateLayout();
        var scale = VisualTreeHelper.GetDpi(element);
        double width = element.ActualWidth, height = element.ActualHeight;
        if (width < 1 || height < 1) return;
        var picture = new DrawingVisual();
        using (var context = picture.RenderOpen())
        {
            context.DrawRectangle(background, null, new Rect(0, 0, width, height));
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale.DpiScaleX), (int)Math.Ceiling(height * scale.DpiScaleY),
            scale.PixelsPerInchX, scale.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>Sample values for the phone's panels. Not measurements.</summary>
    private static StatsSample SampleFromPhone(int second)
    {
        // The same figures every run: a slow wave, so a chart drawn from them has a shape.
        float Wave(int core) => (float)(12 * Math.Sin((second + core * 7) / 9.0) + 5 * Math.Sin((second + core * 3) / 2.3));
        var sample = new StatsSample
        {
            TakenAtMs = 1000 + (ulong)second * 1000, MemTotalKb = 7_600_000, MemFreeKb = 900_000, MemCachedKb = 2_700_000, SwapUsedKb = 600_000,
            PressureCpuAvg10 = -1, PressureMemoryAvg10 = -1, PressureIoAvg10 = -1,
            BatteryPercent = 80, BatteryTempC = 30, NetRxBytes = (ulong)second * 42_000, NetTxBytes = (ulong)second * 9_000,
        };
        float[] busy = [30, 25, 20, 20, 15, 10, 45, 40];
        for (var i = 0; i < busy.Length; i++) sample.Cores.Add(new CpuCore { Index = (uint)i, BusyPercent = Math.Clamp(busy[i] + Wave(i), 1, 100), FrequencyKhz = i < 6 ? 1_800_000u : 2_400_000u });
        (string Name, string Group, float Cpu, int Nice, int Priority)[] processes =
        [
            ("sample.app.on.screen", "top-app", 40, -10, 10), ("sample.video.encoder", "foreground", 25, -2, 18),
            ("sample.system.server", "foreground", 12, -2, 18), ("sample.surface.composer", "system", 9, -8, 12),
            ("sample.agent", "", 6, 0, 20), ("sample.kernel.worker", "root", 3, 0, 20),
            ("sample.sync.service", "background", 2, 10, 30), ("sample.mail", "background", 1, 10, 30),
            ("sample.launcher", "system-background", 1, 0, 20),
        ];
        uint pid = 1000;
        foreach (var p in processes)
            sample.Processes.Add(new ProcessInfo { Pid = pid += 37, Name = p.Name, State = p.Cpu > 20 ? "running" : "sleeping", Priority = p.Priority, Nice = p.Nice, SchedulingGroup = p.Group, RssKb = 150_000, CpuPercent = p.Cpu });
        return sample;
    }
}

/// <summary>
/// Stands in for the phone in the layout preview: a temporary folder, written at about 2 MB a second so
/// that the link is the slow stage, as it is over Wi-Fi. Same rules as the real one: a temporary name
/// first, no overwriting, rename only after the check.
/// </summary>
internal sealed class PreviewSink(string folder) : PhoneFusion.Transfer.Send.IPhoneSink
{
    private const string Part = PhoneFusion.Transfer.Send.PhoneShell.PartSuffix;
    private readonly object _gate = new();
    public bool Available => true;

    public string Reserve(string name)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(folder);
            var chosen = name;
            for (var n = 1; File.Exists(Path.Combine(folder, chosen)) || File.Exists(Path.Combine(folder, chosen + Part)); n++)
                chosen = PhoneFusion.Transfer.Send.PhoneShell.Numbered(name, n);
            File.WriteAllBytes(Path.Combine(folder, chosen + Part), []);
            return chosen;
        }
    }

    public PhoneFusion.Transfer.Send.IPhoneWriter OpenWriter(string remoteName, string label) => new Writer(Path.Combine(folder, remoteName + Part));
    public string Hash(string remoteName, long size) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, remoteName + Part))));
    public void Commit(string remoteName) { lock (_gate) File.Move(Path.Combine(folder, remoteName + Part), Path.Combine(folder, remoteName), false); }
    public bool Discard(string remoteName) { try { File.Delete(Path.Combine(folder, remoteName + Part)); return true; } catch (IOException) { return false; } }

    private sealed class Writer(string path) : PhoneFusion.Transfer.Send.IPhoneWriter
    {
        private readonly FileStream _file = new(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        private volatile bool _aborted;
        public int? ProcessId => null;
        public void Write(ReadOnlySpan<byte> data)
        {
            Thread.Sleep(data.Length / 2000); // about 2 MB a second
            if (_aborted) throw new IOException("ended");
            _file.Write(data);
        }
        public void Finish() => _file.Dispose();
        public void Abort() { _aborted = true; try { _file.Dispose(); } catch (IOException) { } }
    }
}
