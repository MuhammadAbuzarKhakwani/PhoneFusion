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
        "Layout preview, not the product. Phone figures are sample values. The child processes are stand-ins started by this preview (cmd, findstr), not the engine or ADB.";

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
        SupervisedProcess[] children = [writer, echo, failing];
        foreach (var child in children) { journal.Watch(child); child.Start(); }

        var feed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        feed.Tick += (_, _) =>
        {
            try { if (echo.Input is { } input) { input.Write("sample command\r\n"u8); input.Flush(); } }
            catch (IOException) { /* the stand-in is restarting */ }
        };
        feed.Start();

        var sample = SampleFromPhone();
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
            PreviewNotice = Notice,
        };
        concepts = new ConceptsWindow(live);
        dashboard = new DashboardWindow();
        dashboard.SetDevice("Sample phone (preview)");
        dashboard.SetLink("Phone app: not connected (preview)");
        dashboard.Attach(live, id => { concepts.Show(); concepts.ShowConcept(id); });

        async Task Finish()
        {
            feed.Stop();
            foreach (var child in children) await child.DisposeAsync();
            job.Dispose();
            app.Shutdown();
        }

        if (shots is null)
        {
            // Closing either window only hides it (as in the product), so the preview ends when both are hidden.
            void EndWhenBothHidden(object sender, DependencyPropertyChangedEventArgs e)
            {
                if (!dashboard.IsVisible && !concepts.IsVisible) _ = Finish();
            }
            dashboard.Show();
            dashboard.Show(sample);
            concepts.Show();
            dashboard.IsVisibleChanged += EndWhenBothHidden;
            concepts.IsVisibleChanged += EndWhenBothHidden;
            return;
        }

        _ = app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                Directory.CreateDirectory(shots);
                // Off the screen and never activated: drawing the pictures must not take the focus from
                // whatever the user is doing.
                foreach (var window in new Window[] { dashboard, concepts })
                {
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = -30000; window.Top = 0;
                    window.ShowActivated = false; window.ShowInTaskbar = false;
                }
                dashboard.Width = 1100; dashboard.Height = 800;
                concepts.Width = 1180; concepts.Height = 800;
                dashboard.Show();
                dashboard.Show(sample);
                concepts.Show();
                await Task.Delay(3500); // long enough for the stand-ins to write, fail and be restarted
                dashboard.Show(sample);
                await Task.Delay(1200);
                // The window as it opens (with the banner), then the whole page however long it is.
                Save((FrameworkElement)dashboard.Content, dashboard.Background, Path.Combine(shots, "dashboard-window.png"));
                Save((FrameworkElement)((System.Windows.Controls.ScrollViewer)dashboard.Content).Content, dashboard.Background, Path.Combine(shots, "dashboard-page.png"));
                var entries = concepts.ConceptList;
                for (var i = 0; i < entries.Items.Count; i++)
                {
                    entries.SelectedIndex = i;
                    await Task.Delay(1300); // one refresh, so rates have a previous reading to compare with
                    var name = $"concept-{i:00}-{((ConceptsWindow.Entry)entries.Items[i]).Id}";
                    if (i == 0) Save((FrameworkElement)concepts.Content, concepts.Background, Path.Combine(shots, "concepts-window.png"));
                    Save(concepts.Body, (System.Windows.Media.Brush)concepts.FindResource("Surface"), Path.Combine(shots, name + ".png"));
                }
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
    private static StatsSample SampleFromPhone()
    {
        var sample = new StatsSample
        {
            TakenAtMs = 1000, MemTotalKb = 7_600_000, MemFreeKb = 900_000, MemCachedKb = 2_700_000, SwapUsedKb = 600_000,
            PressureCpuAvg10 = -1, PressureMemoryAvg10 = -1, PressureIoAvg10 = -1,
            BatteryPercent = 80, BatteryTempC = 30, NetRxBytes = 0, NetTxBytes = 0,
        };
        float[] busy = [30, 25, 20, 20, 15, 10, 45, 40];
        for (var i = 0; i < busy.Length; i++) sample.Cores.Add(new CpuCore { Index = (uint)i, BusyPercent = busy[i], FrequencyKhz = i < 6 ? 1_800_000u : 2_400_000u });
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
