using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Protocol.V1;
// Windows Forms (referenced for the tray icon) has types with the same names; these are the WPF ones.
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;

namespace PhoneFusion.App;

/// <summary>
/// The live dashboard (F17). It only displays: samples arrive from the statistics agent (OS2) and
/// frame-rate figures from the engine's log. Closing it hides it, and the app stops the agent while
/// it is hidden so the phone pays nothing for a dashboard nobody is looking at.
///
/// Below the phone's figures it shows the laptop's side of the session: PhoneFusion's own child
/// processes, read from the supervisor and from Windows. Panels that rest on an operating-system
/// concept carry a link to the page of the concepts window that explains it and names the lab it
/// matches. The links are footnotes; nothing on the dashboard is there to stand for a lab.
/// </summary>
public partial class DashboardWindow : Window
{
    private const int History = 60;
    private readonly List<double> _cpuHistory = [];
    private StatsSample? _previous;
    private double _hoverX = -1;

    public sealed record CoreRow(string Name, double BarWidth, string Figure, string Tip);
    public sealed record ProcessRow(string Name, uint Pid, float CpuPercent, ulong MemoryMb, string State, int Priority, int Nice, string Group);

    private OsLive? _live;
    private Action<string>? _openConcept;
    private readonly System.Windows.Threading.DispatcherTimer _laptopRefresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<GroupShare> _groups = [];

    /// <summary>The newest sample shown; the concepts window reads the same one, so the two always agree.</summary>
    public StatsSample? LastSample => _previous;

    public DashboardWindow()
    {
        InitializeComponent();
        ApplyTheme();
        _laptopRefresh.Tick += (_, _) => ShowLaptopSide();
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue && _live is not null) { ShowLaptopSide(); _laptopRefresh.Start(); } else _laptopRefresh.Stop(); };
    }

    /// <summary>
    /// Connects the laptop-side panel to the running supervisor and the concept links to the concepts
    /// window. Until this is called the panel stays hidden and the links do nothing.
    /// </summary>
    public void Attach(OsLive live, Action<string> openConcept)
    {
        _live = live;
        _openConcept = openConcept;
        PreviewBanner.Visibility = live.PreviewNotice is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewText.Text = live.PreviewNotice ?? "";
        LaptopCard.Visibility = Visibility.Visible;
        ShowLaptopSide();
        if (IsVisible) _laptopRefresh.Start();
    }

    private void OnConceptLink(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Documents.Hyperlink { Tag: string id }) _openConcept?.Invoke(id);
    }

    private void ShowLaptopSide()
    {
        if (_live is null) return;
        var children = _live.Children();
        ChildrenHost.Content = OsViews.ChildrenTable(this, children, withPipes: true);
        JobText.Text = OsViews.JobText(_live.Job());
        if (_live.Journal is { } journal)
        {
            var latest = journal.Recent.LastOrDefault(ev => ev.Kind is Core.Supervision.ProcessEventKind.Exited or Core.Supervision.ProcessEventKind.GaveUp);
            EventsText.Text = $"Children this run: {journal.Starts} started, {journal.UnexpectedExits} ended unexpectedly, {journal.Restarts} restarts scheduled." +
                              (latest is null ? "" : $" Latest: {latest.Name}, {latest.Describe()}, at {latest.At:HH:mm:ss}.");
        }
        else EventsText.Text = "";
    }

    private void OnGroupChartResized(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) DrawGroups();
    }

    private void DrawGroups()
    {
        if (_groups.Count == 0) { GroupChartHost.Content = null; return; }
        GroupChartHost.Content = OsViews.GroupChart(this, _groups, Math.Max(360, Math.Min(760, GroupChartHost.ActualWidth)));
    }

    /// <summary>Dark mode uses the palette's own dark steps, chosen for the dark surface, not an inverted light theme.</summary>
    private void ApplyTheme()
    {
        Theme.Apply(this);
    }

    public void SetDevice(string name) => DeviceText.Text = name;
    public void SetLink(string text) => LinkText.Text = text;

    public void SetFrameRate(int fps, int skipped)
    {
        FpsValue.Text = $"{fps} fps";
        FpsNote.Text = skipped == 0 ? "no frames skipped" : $"{skipped} frames skipped this second";
    }

    public void ClearFrameRate()
    {
        FpsValue.Text = "–";
        FpsNote.Text = "phone window closed";
    }

    public void Show(StatsSample s)
    {
        // Headline numbers
        BatteryValue.Text = $"{s.BatteryPercent}%";
        BatteryNote.Text = $"{s.BatteryTempC:0.0} °C";

        var overall = s.Cores.Count == 0 ? 0 : s.Cores.Average(c => c.BusyPercent);
        CpuValue.Text = $"{overall:0}%";
        CpuNote.Text = $"{s.Cores.Count} cores";

        var total = Math.Max(1UL, s.MemTotalKb);
        var free = Math.Min(s.MemFreeKb, total);
        var cached = Math.Min(s.MemCachedKb, total - free);
        var used = total - free - cached;
        MemoryValue.Text = $"{used * 100 / total}%";
        MemoryNote.Text = $"{used / 1024:N0} of {total / 1024:N0} MB";

        if (_previous is { } p && s.TakenAtMs > p.TakenAtMs)
        {
            var seconds = (s.TakenAtMs - p.TakenAtMs) / 1000.0;
            var down = (s.NetRxBytes - Math.Min(p.NetRxBytes, s.NetRxBytes)) / seconds;
            var up = (s.NetTxBytes - Math.Min(p.NetTxBytes, s.NetTxBytes)) / seconds;
            NetValue.Text = Rate(down);
            NetNote.Text = $"down; {Rate(up)} up";
        }
        _previous = s;

        // Each core: a meter on a track of the same hue
        CoreList.ItemsSource = s.Cores.Select(c => new CoreRow(
            $"Core {c.Index}", Math.Max(0, Math.Min(100, c.BusyPercent)) / 100 * Math.Max(40, CoreList.ActualWidth - 164),
            $"{c.BusyPercent,3:0}%   {c.FrequencyKhz / 1000:N0} MHz",
            $"Core {c.Index}: {c.BusyPercent:0.0}% busy at {c.FrequencyKhz / 1000:N0} MHz")).ToList();

        // Memory split
        MemoryTitle.Text = $"Memory ({total / 1024:N0} MB)";
        MemUsedCol.Width = new GridLength(Math.Max(1, used), GridUnitType.Star);
        MemCachedCol.Width = new GridLength(Math.Max(1, cached), GridUnitType.Star);
        MemFreeCol.Width = new GridLength(Math.Max(1, free), GridUnitType.Star);
        MemUsedText.Text = $"In use by apps  {used / 1024:N0} MB";
        MemCachedText.Text = $"Cached files  {cached / 1024:N0} MB";
        MemFreeText.Text = $"Free  {free / 1024:N0} MB";
        SwapText.Text = $"Swapped out to compressed memory: {s.SwapUsedKb / 1024:N0} MB";

        // A negative value means the phone's kernel refused the agent that file; never show that as zero.
        static string Pressure(float value) => value < 0 ? "not allowed" : $"{value:0.0}%";
        PressureCpu.Text = Pressure(s.PressureCpuAvg10);
        PressureMemory.Text = Pressure(s.PressureMemoryAvg10);
        PressureIo.Text = Pressure(s.PressureIoAvg10);
        PressureNote.Visibility = s.PressureCpuAvg10 < 0 && s.PressureMemoryAvg10 < 0 && s.PressureIoAvg10 < 0
            ? Visibility.Visible : Visibility.Collapsed;

        // Process table: keep the row the user selected, if it is still there
        var selected = (ProcessGrid.SelectedItem as ProcessRow)?.Pid;
        var rows = s.Processes.Select(x => new ProcessRow(x.Name, x.Pid, x.CpuPercent, x.RssKb / 1024, x.State, x.Priority, x.Nice, x.SchedulingGroup)).ToList();
        ProcessGrid.ItemsSource = rows;
        if (selected is not null) ProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Pid == selected);
        ProcessTitle.Text = $"Busiest processes ({rows.Count} shown)";
        GroupTitle.Text = $"Processor time by Android scheduling group (the {rows.Count} busiest processes, % of one core)";
        _groups = SchedulingGroups.Summarise(s.Processes);
        DrawGroups();

        _cpuHistory.Add(overall);
        if (_cpuHistory.Count > History) _cpuHistory.RemoveAt(0);
        DrawChart();
    }

    private static string Rate(double bytesPerSecond) => bytesPerSecond switch
    {
        >= 1e6 => $"{bytesPerSecond / 1e6:0.0} MB/s",
        >= 1e3 => $"{bytesPerSecond / 1e3:0} KB/s",
        _ => $"{bytesPerSecond:0} B/s",
    };

    // ---- line chart: one series, 0 to 100 %, newest sample at the right edge ----

    private void OnChartResized(object sender, SizeChangedEventArgs e) => DrawChart();

    private void DrawChart()
    {
        double w = ChartCanvas.ActualWidth, h = ChartCanvas.ActualHeight;
        if (w < 10 || h < 10) return;
        ChartCanvas.Children.Clear();
        AxisCanvas.Children.Clear();
        var ink2 = (Brush)FindResource("Ink2");

        foreach (var tick in new[] { 0, 50, 100 })
        {
            var y = h - 1 - tick / 100.0 * (h - 10);
            ChartCanvas.Children.Add(new Line
            {
                X1 = 0, X2 = w, Y1 = y, Y2 = y, StrokeThickness = 1,
                Stroke = (Brush)FindResource(tick == 0 ? "Axis" : "Grid"),
            });
            var label = new TextBlock { Text = tick.ToString(), FontSize = 11, Foreground = ink2, Width = 28, TextAlignment = TextAlignment.Right };
            Canvas.SetTop(label, y - 8);
            AxisCanvas.Children.Add(label);
        }
        if (_cpuHistory.Count < 2) return;

        var step = w / (History - 1);
        Point At(int i) => new(w - (_cpuHistory.Count - 1 - i) * step, h - 1 - Math.Clamp(_cpuHistory[i], 0, 100) / 100.0 * (h - 10));
        var line = new Polyline { Stroke = (Brush)FindResource("Series1"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        for (var i = 0; i < _cpuHistory.Count; i++) line.Points.Add(At(i));
        ChartCanvas.Children.Add(line);

        if (_hoverX < 0) return;
        var index = Math.Clamp(_cpuHistory.Count - 1 - (int)Math.Round((w - _hoverX) / step), 0, _cpuHistory.Count - 1);
        var point = At(index);
        ChartCanvas.Children.Add(new Line { X1 = point.X, X2 = point.X, Y1 = 0, Y2 = h, Stroke = (Brush)FindResource("Axis"), StrokeThickness = 1 });
        var dot = new Ellipse { Width = 9, Height = 9, Fill = (Brush)FindResource("Series1"), Stroke = (Brush)FindResource("Surface"), StrokeThickness = 2 };
        Canvas.SetLeft(dot, point.X - 4.5);
        Canvas.SetTop(dot, point.Y - 4.5);
        ChartCanvas.Children.Add(dot);
        var ago = _cpuHistory.Count - 1 - index;
        ChartHoverText.Text = $"{_cpuHistory[index]:0.0}% in use, {(ago == 0 ? "now" : $"{ago} s ago")}";
    }

    private void OnChartHover(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverX = e.GetPosition(ChartCanvas).X;
        DrawChart();
    }

    private void OnChartLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverX = -1;
        ChartHoverText.Text = "Point at the chart to read a value";
        DrawChart();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
