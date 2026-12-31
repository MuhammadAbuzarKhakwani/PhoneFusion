using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.App;

/// <summary>
/// The live dashboard (F17): one window that shows what the system is doing, as an operating system
/// would describe it. It only monitors. A click on a panel opens the matching live view, where there is one.
///
/// Where the figures come from:
///   - the phone's (processor, memory, battery, processes) from the statistics agent, which runs on the
///     phone only while this window is visible, so an unwatched dashboard costs the phone nothing;
///   - the laptop's (children, pipes, threads, the file queue, buffers, locks) from the running objects
///     through <see cref="OsLive"/>, read by two timers: once a second for everything, and four times a
///     second for the transfer panels and the pipe marks, only while something is moving.
/// Nothing is drawn that was not read; a panel with nothing to report says that it is idle.
///
/// It is laid out for 1600 by 900 and scaled as a whole to the window, so the same picture fills a
/// projector and fits a laptop. It is dark only (see <see cref="Con"/>).
/// </summary>
public partial class DashboardWindow : Window
{
    private const double DesignWidth = 1600, DesignHeight = 900;

    private readonly DashState _state = new();
    private readonly HostSampler _sampler = new();
    private readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _fast = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly List<FrameworkElement> _all = [];
    private readonly List<ConsolePanel> _phonePanels = [], _transferPanels = [];
    private readonly StatusBar _status = new() { Height = 54 };
    private SystemMapPanel? _map;
    private readonly PipeMarks _marks = new();
    private long _phoneDrawnAt;
    private SchedulerPanel? _scheduler;
    private readonly TextBlock _previewText = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Con.Ink };
    private readonly Border _previewBanner;
    private bool _wasBusy;

    /// <summary>True while the dashboard can be seen, in its own window or as a page of the main one.</summary>
    public bool Showing => Host.IsVisible;
    /// <summary>Raised when the dashboard comes into view or leaves it. The app starts and stops the phone's agent on it.</summary>
    public event Action<bool>? ShowingChanged;
    /// <summary>The whole picture, so the main window can show it as a page.</summary>
    public FrameworkElement View => Host;

    /// <summary>The newest sample shown; the concepts window reads the same one, so the two always agree.</summary>
    public StatsSample? LastSample => _state.Sample;

    public DashboardWindow()
    {
        InitializeComponent();
        _previewBanner = new Border
        {
            Child = _previewText, Visibility = Visibility.Collapsed, BorderBrush = Con.Warn, BorderThickness = new Thickness(1),
            Background = Con.Surface, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 8, 8, 0),
        };
        Build();
        _slow.Tick += (_, _) => TickSlow();
        _fast.Tick += (_, _) => TickFast();
        // "Visible" is asked of the picture, not of this window: the main window shows the same picture
        // as one of its pages, and there it is visible only while that page is the one in front.
        Host.IsVisibleChanged += (_, e) =>
        {
            ShowingChanged?.Invoke((bool)e.NewValue);
            if ((bool)e.NewValue) { _sampler.Start(); TickSlow(); _slow.Start(); _fast.Start(); }
            else
            {
                // Hidden: nothing is read and nothing is drawn. The agent on the phone is stopped by the
                // app at the same moment, so the phone's figures are forgotten and not shown stale later.
                _slow.Stop(); _fast.Stop(); _sampler.Stop();
                _state.ForgetPhone();
            }
        };
    }

    /// <summary>
    /// Connects the panels to the running app. A click on a panel opens the matching live view; no
    /// panel leads to a concept page (the second argument is kept for callers and is not used).
    /// </summary>
    public void Attach(OsLive live, Action<string>? openConcept = null)
    {
        _state.Live = live;
        _sampler.PingTouch = live.PingTouch;
        _previewBanner.Visibility = live.PreviewNotice is null ? Visibility.Collapsed : Visibility.Visible;
        _previewText.Text = live.PreviewNotice is null ? "" : "SAMPLE DATA. " + live.PreviewNotice;
        if (Showing) TickSlow();
    }

    private void Build()
    {
        T Add<T>(T panel, Grid grid, int row, int column, string? live = null, string hint = "") where T : FrameworkElement
        {
            if (panel is ConsolePanel console)
            {
                console.State = _state;
                if (live is not null) console.Open = () => _state.Live.OpenLiveView?.Invoke(live);
                if (hint.Length > 0) console.ToolTip = "Click to open " + hint;
            }
            Grid.SetRow(panel, row); Grid.SetColumn(panel, column);
            grid.Children.Add(panel);
            _all.Add(panel);
            return panel;
        }
        static Grid Rows(params double[] stars)
        {
            var grid = new Grid();
            foreach (var star in stars) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(star, GridUnitType.Star) });
            return grid;
        }

        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(124) });
        Root.Children.Add(_previewBanner);
        _status.State = _state;
        Grid.SetRow(_status, 1);
        Root.Children.Add(_status);
        _all.Add(_status);

        var body = new Grid { Margin = new Thickness(4, 4, 4, 0) };
        foreach (var star in new[] { 0.245, 0.49, 0.265 }) body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(star, GridUnitType.Star) });
        Grid.SetRow(body, 2);
        Root.Children.Add(body);

        // Left: the phone, as its kernel reports it.
        var left = Rows(2.3, 1.42, 2.3);
        body.Children.Add(left);
        // The three phone panels lead nowhere: there is no live view of the phone beyond this one.
        _phonePanels.Add(Add(new PhoneCpuPanel { Idea = "KERNEL INTERFACE", Title = "Phone processor", Source = "/proc/stat · 1 s" }, left, 0, 0));
        _phonePanels.Add(Add(new PhoneMemoryPanel { Idea = "MEMORY", Title = "Phone memory and vitals", Source = "/proc/meminfo" }, left, 1, 0));
        _phonePanels.Add(Add(new PhoneProcessesPanel { Idea = "CPU SCHEDULING", Title = "Phone processes", Source = "/proc/<pid>" }, left, 2, 0));

        // Centre: the architecture, then the transfer path.
        var centre = Rows(2.55, 1.2, 1.3);
        Grid.SetColumn(centre, 1);
        body.Children.Add(centre);
        _map = Add(new SystemMapPanel { Idea = "PROCESSES · IPC / PIPES", Title = "System map", Source = "supervisor · pipe counters" }, centre, 0, 0, live: "processes", hint: "the live view: processes");
        _marks.Map = _map; _marks.State = _state;
        centre.Children.Add(_marks);
        _scheduler = Add(new SchedulerPanel { Idea = "SCHEDULER", Title = "File queue on the link" }, centre, 1, 0, live: "scheduling", hint: "the live view: scheduling");
        var lower = new Grid();
        foreach (var star in new[] { 1.3, 0.72, 1.0 }) lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(star, GridUnitType.Star) });
        Grid.SetRow(lower, 2);
        centre.Children.Add(lower);
        var buffers = Add(new BuffersPanel { Idea = "SYNCHRONISATION", Title = "Bounded buffers", Source = "per file" }, lower, 0, 0, live: "parallel", hint: "the live view: in parallel");
        var pool = Add(new PoolPanel { Idea = "MEMORY", Title = "Buffer pool" }, lower, 0, 1, live: "parallel", hint: "the live view: in parallel");
        var locks = Add(new LocksPanel { Idea = "DEADLOCK", Title = "Ranked locks" }, lower, 0, 2, live: "deadlock", hint: "the live view: deadlock");
        _transferPanels.AddRange([_scheduler, buffers, pool, locks]);

        // Right: the laptop's side of the session.
        var right = Rows(2.0, 1.55, 1.9);
        Grid.SetColumn(right, 2);
        body.Children.Add(right);
        Add(new ChildrenPanel { Idea = "PROCESS CONTROL", Title = "Child processes", Source = "Windows · 1 s" }, right, 0, 0, live: "processes", hint: "the live view: processes");
        Add(new ThreadsPanel { Idea = "THREADS", Title = "Inside PhoneFusion", Source = "Windows · 2 s" }, right, 1, 0, live: "parallel", hint: "the live view: in parallel");
        Add(new LinkPanel { Idea = "LIVENESS", Title = "Link and mirror", Source = "last 120 s" }, right, 2, 0);

        var events = new Grid { Margin = new Thickness(4, 0, 4, 4) };
        Grid.SetRow(events, 3);
        Root.Children.Add(events);
        Add(new EventsPanel { Idea = "EVENTS", Title = "What happened, newest first", Source = "supervisor journal · session" }, events, 0, 0, live: "processes", hint: "the live view: processes");
    }

    /// <summary>
    /// Scales the whole picture to the window. The layout itself adapts to the window's shape (the
    /// columns are shares of the width); the scale only makes everything larger on a large screen and
    /// smaller in a small window, down to a floor below which text would be too small to read.
    /// </summary>
    private void OnHostResized(object sender, SizeChangedEventArgs e)
    {
        double w = Host.ActualWidth, h = Host.ActualHeight;
        if (w < 50 || h < 50) return;
        var scale = Math.Clamp(Math.Min(w / DesignWidth, h / DesignHeight), 0.72, 2.5);
        Root.LayoutTransform = new ScaleTransform(scale, scale);
        Root.Width = w / scale;
        Root.Height = h / scale;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Con.PixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Con.PixelsPerDip = newDpi.PixelsPerDip;
        Con.ForgetText();
        foreach (var element in _all) element.InvalidateVisual();
    }

    private void TickSlow()
    {
        _state.ReadSlow(_sampler.Latest);
        _sampler.Watch(_state.ProcessIds());
        if (_scheduler is not null && _state.Send is { } send) _scheduler.Source = "policy: " + send.PolicyName;
        // The phone's panels are redrawn when a reading arrives. Here they are only redrawn if none has
        // for a while, so that they can say so, and not a second time each second for nothing.
        var phoneIsCurrent = Environment.TickCount64 - _phoneDrawnAt < 1500;
        foreach (var element in _all)
            if (!phoneIsCurrent || element is not ConsolePanel panel || !_phonePanels.Contains(panel)) element.InvalidateVisual();
        _marks.InvalidateVisual();
    }

    /// <summary>
    /// Four times a second, and only for what is moving: the transfer panels while a file is in
    /// progress (and once more after the last one finishes, to show the end state), and the map while
    /// bytes are passing through a pipe. With nothing moving this does nothing at all.
    /// </summary>
    private void TickFast()
    {
        if (_state.SendBusy || _wasBusy)
        {
            _state.ReadSend();
            foreach (var panel in _transferPanels) panel.InvalidateVisual();
        }
        _wasBusy = _state.SendBusy;
        if (_state.AnyPipeMoving) { _state.Phase++; _marks.InvalidateVisual(); }
    }

    /// <summary>The phone's name as the control link reported it; used until the app says more.</summary>
    public void SetDevice(string name) => _state.FallbackDeviceName = name;

    /// <summary>Kept for callers; the link's state is read from the link itself every second.</summary>
    public void SetLink(string text) { }

    public void SetFrameRate(int fps, int skipped) => _state.TakeFrameRate(fps, skipped);

    public void ClearFrameRate() => _state.ClearFrameRate();

    /// <summary>One reading from the phone's agent: the three phone panels are redrawn from it.</summary>
    public void Show(StatsSample sample)
    {
        if (!Showing) return; // a reading that was on its way when the window was hidden
        _state.Take(sample);
        _phoneDrawnAt = Environment.TickCount64;
        foreach (var panel in _phonePanels) panel.InvalidateVisual();
    }

    /// <summary>For the layout preview's pictures: one round of both timers now.</summary>
    internal void RefreshNow()
    {
        _sampler.Watch(_state.ProcessIds());
        TickSlow();
        TickFast();
    }

    internal void StartSampling() => _sampler.Start();

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
