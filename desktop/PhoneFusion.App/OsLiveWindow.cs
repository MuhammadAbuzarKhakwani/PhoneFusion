using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Transfer;
using PhoneFusion.Transfer.Send;
using PhoneFusion.Transfer.Sync;
using Brush = System.Windows.Media.Brush;
using C = System.Windows.Controls;
using HAlign = System.Windows.HorizontalAlignment;

namespace PhoneFusion.App;

/// <summary>
/// The operating-system side of PhoneFusion, shown while it happens: four views that are drawn from the
/// running objects four times a second.
///
///   Scheduling  - the queue of files being sent to the phone: a Gantt chart drawn from real writes,
///                 measured waiting, turnaround and response time, and a comparison of every policy
///                 on the workload that was actually recorded.
///   In parallel - the threads and child processes doing that work, the bounded buffers filling and
///                 emptying, who is blocked, and the buffer pool.
///   Deadlock    - the transfer path's two ranked locks and their wait-for graph, and a provocation
///                 that makes two real threads deadlock, recorded and replayed slowly.
///   Processes   - PhoneFusion's children as Windows reports them, with controls that change a
///                 child's priority class and affinity, and one that kills a child and times the recovery.
///
/// The rule is the one the concept pages follow: everything here is read from the running product,
/// except the deadlock provocation, which is headed as a demonstration because the product itself
/// cannot deadlock. Text is kept short and large; this window is meant to be read from across a room.
/// </summary>
public sealed class OsLiveWindow : Window
{
    private const double Body = 15, Small = 13, Head = 19;
    public static readonly string[] Tabs = ["scheduling", "parallel", "deadlock", "processes"];
    private static readonly string[] TabTitles = ["Scheduling", "In parallel", "Deadlock", "Processes"];

    private readonly OsLive _live;
    private readonly Action _showConcepts;
    private readonly Func<string, string?> _saveReport;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly C.Primitives.ToggleButton[] _tabButtons = new C.Primitives.ToggleButton[4];
    private readonly C.ContentControl _page = new();
    private readonly C.Border _tourBar = new() { Visibility = Visibility.Collapsed };
    private readonly C.TextBlock _banner = new() { FontSize = Small, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private string _tab = "scheduling";
    private Action? _refresh;
    private int _tourStep = -1;

    public string CurrentTab => _tab;
    /// <summary>Everything the window shows, so the main window can show it as a page.</summary>
    public FrameworkElement Root { get; private set; } = null!;
    /// <summary>Raised when another of the four views is shown (by its button, a test or the guided tour).</summary>
    public event Action<string>? TabChanged;
    private C.Panel? _ownTabs;
    private readonly List<UIElement> _notAsPage = [];
    /// <summary>
    /// For when this is shown as a page of the main window: hides its own four tab buttons (the main
    /// window supplies the tabs) and the two buttons that lead to the concept pages and the guided
    /// tour, which the main window does not offer. "Save OS report" stays.
    /// </summary>
    public void HideOwnTabs()
    {
        if (_ownTabs is not null) _ownTabs.Visibility = Visibility.Collapsed;
        foreach (var element in _notAsPage) element.Visibility = Visibility.Collapsed;
    }
    /// <summary>The scrolling page of the tab that is showing; the preview draws it into a picture.</summary>
    public FrameworkElement PageContent => (FrameworkElement)((C.ScrollViewer)_page.Content).Content;

    public OsLiveWindow(OsLive live, Action showConcepts, Func<string, string?> saveReport)
    {
        _live = live;
        _showConcepts = showConcepts;
        _saveReport = saveReport;
        Theme.Apply(this);
        Title = "PhoneFusion: operating system, live";
        Width = 1240; Height = 860; MinWidth = 900; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        SetResourceReference(BackgroundProperty, "Page");
        SetResourceReference(ForegroundProperty, "Ink");
        AllowDrop = true;
        Drop += (_, e) => { if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths) { Show("scheduling"); AddFiles(paths); } };

        var root = new C.DockPanel { Margin = new Thickness(14) };
        if (live.PreviewNotice is { } notice)
        {
            _banner.Text = notice;
            var box = new C.Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 10), Child = _banner };
            box.SetResourceReference(C.Border.BorderBrushProperty, "Ink");
            C.DockPanel.SetDock(box, C.Dock.Top);
            root.Children.Add(box);
        }

        var strip = new C.DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var right = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        _notAsPage.Add(right.Children[right.Children.Add(Button("Guided tour", (_, _) => StartTour()))]);
        _notAsPage.Add(right.Children[right.Children.Add(Button("Concept pages", (_, _) => _showConcepts()))]);
        right.Children.Add(Button("Save OS report…", (_, _) => SaveReport()));
        C.DockPanel.SetDock(right, C.Dock.Right);
        strip.Children.Add(right);
        var left = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        for (var i = 0; i < Tabs.Length; i++)
        {
            var id = Tabs[i];
            var tab = new C.Primitives.ToggleButton { Content = TabTitles[i], FontSize = 16, Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 6, 0), MinWidth = 120 };
            tab.Click += (_, _) => Show(id);
            _tabButtons[i] = tab;
            left.Children.Add(tab);
        }
        strip.Children.Add(left);
        _ownTabs = left;
        C.DockPanel.SetDock(strip, C.Dock.Top);
        root.Children.Add(strip);

        _tourBar.CornerRadius = new CornerRadius(8); _tourBar.Padding = new Thickness(16, 10, 16, 10); _tourBar.Margin = new Thickness(0, 10, 0, 0); _tourBar.BorderThickness = new Thickness(1);
        _tourBar.SetResourceReference(C.Border.BackgroundProperty, "Surface");
        _tourBar.SetResourceReference(C.Border.BorderBrushProperty, "Axis");
        C.DockPanel.SetDock(_tourBar, C.Dock.Bottom);
        root.Children.Add(_tourBar);

        var card = new C.Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = _page };
        card.SetResourceReference(C.Border.BackgroundProperty, "Surface");
        card.SetResourceReference(C.Border.BorderBrushProperty, "Border");
        root.Children.Add(card);
        Content = root;
        Root = root;

        _timer.Tick += (_, _) => _refresh?.Invoke();
        // Asked of the content, not the window, so the timer also stops when this is a hidden page of the main window.
        root.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) _timer.Start(); else _timer.Stop(); };
        Show("scheduling");
    }

    /// <summary>Shows one of the four views.</summary>
    public void Show(string tab)
    {
        if (Array.IndexOf(Tabs, tab) < 0) tab = "scheduling";
        _tab = tab;
        TabChanged?.Invoke(tab);
        for (var i = 0; i < Tabs.Length; i++) _tabButtons[i].IsChecked = Tabs[i] == tab;
        _refresh = null;
        var panel = new C.StackPanel { Margin = new Thickness(24, 18, 24, 22) };
        _page.Content = new C.ScrollViewer { VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, Content = panel };
        switch (tab)
        {
            case "scheduling": BuildScheduling(panel); break;
            case "parallel": BuildParallel(panel); break;
            case "deadlock": BuildDeadlock(panel); break;
            default: BuildProcesses(panel); break;
        }
        _refresh?.Invoke();
    }

    // ---------- small pieces ----------

    private Brush Res(string key) => (Brush)FindResource(key);

    private static C.Button Button(string text, RoutedEventHandler onClick, bool primary = false)
    {
        var button = new C.Button { Content = text, FontSize = Body, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal };
        button.Click += onClick;
        return button;
    }

    /// <summary>
    /// A drop-down that ignores the mouse wheel unless it is open. Otherwise scrolling the page with
    /// the pointer resting on it would change the policy without anyone meaning to.
    /// </summary>
    private static C.ComboBox Choice(IEnumerable<string> items, int selected, double minWidth)
    {
        var box = new C.ComboBox { FontSize = Body, MinWidth = minWidth, ItemsSource = items.ToList(), SelectedIndex = selected, VerticalContentAlignment = VerticalAlignment.Center };
        box.PreviewMouseWheel += (_, e) =>
        {
            if (box.IsDropDownOpen) return;
            e.Handled = true;
            (box.Parent as UIElement)?.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        };
        return box;
    }

    private C.TextBlock Text(string text, double size = Body, bool strong = false, bool quiet = false, double bottom = 6) => new()
    {
        Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Res(quiet ? "Ink2" : "Ink"),
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom),
    };

    private C.TextBlock Heading(string text, double top = 18) => new() { Text = text, FontSize = Head, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 8), TextWrapping = TextWrapping.Wrap };

    private UIElement Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, int highlightRow = -1, int leftColumns = 1, IReadOnlyList<double>? wrapWidths = null) =>
        OsViews.Table(this, headers, rows, highlightRow, leftColumns, 0, wrapWidths, Body);

    private static string Seconds(double? s) => s is null ? "–" : s < 10 ? $"{s:0.00} s" : $"{s:0.0} s";
    private static string Rate(double? bytesPerSecond) => bytesPerSecond is null ? "–" : Figures.Bytes((long)bytesPerSecond) + "/s";

    /// <summary>A part of the page rebuilt on every tick.</summary>
    private C.ContentControl Live(Func<UIElement> build)
    {
        var holder = new C.ContentControl();
        var previous = _refresh;
        _refresh = () => { previous?.Invoke(); holder.Content = build(); };
        return holder;
    }

    private UIElement NoEngine() => Text("Files cannot be sent in this run: the engine files were not found, so there is no supervisor to start the ADB processes.", quiet: true);

    // ---------- scheduling ----------

    private int _priorityForNext = 1;
    private string _sendMessage = "";

    private void AddFiles(IEnumerable<string> paths)
    {
        if (_live.Send() is not { } engine) return;
        var refused = engine.Enqueue(paths, _priorityForNext);
        _sendMessage = refused.Count == 0 ? "" : "Not sent: " + string.Join("; ", refused);
    }

    private void BuildScheduling(C.StackPanel page)
    {
        page.Children.Add(Text("Sending files to the phone: the link is the processor, each file is a process", Head, strong: true, bottom: 2));
        page.Children.Add(Text($"Files go to {PhoneShell.Folder} on the phone in chunks of 256 KiB. After each chunk the scheduler decides which file gets the next one. Drop files on this window, or:", quiet: true, bottom: 10));
        if (_live.Send() is not { } engine) { page.Children.Add(NoEngine()); return; }

        var bar = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(Button("Add files…", (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Send files to the phone" };
            if (dialog.ShowDialog(Window.GetWindow(Root) ?? this) == true) AddFiles(dialog.FileNames);
        }, primary: true));
        bar.Children.Add(new C.TextBlock { Text = "Policy", FontSize = Body, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) });
        var policyBox = Choice(SendPolicies.All.Select(p => p.Label), SendPolicies.All.ToList().FindIndex(p => p.Key == engine.PolicyKey), 210);
        policyBox.SelectionChanged += (_, _) => { if (policyBox.SelectedIndex >= 0 && SendPolicies.All[policyBox.SelectedIndex].Key != engine.PolicyKey) engine.SetPolicy(SendPolicies.All[policyBox.SelectedIndex].Key); };
        bar.Children.Add(policyBox);
        bar.Children.Add(new C.TextBlock { Text = "Files added next are", FontSize = Body, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 8, 0) });
        var urgency = Choice(["Low priority", "Normal", "Urgent"], _priorityForNext, 110);
        urgency.SelectionChanged += (_, _) => _priorityForNext = urgency.SelectedIndex;
        bar.Children.Add(urgency);
        bar.Children.Add(new C.Border { Width = 18 });
        bar.Children.Add(Button("Cancel all", (_, _) => engine.CancelAll()));
        bar.Children.Add(Button("Clear finished", (_, _) => engine.ClearFinished()));
        page.Children.Add(bar);

        var meaning = Text("", Small, quiet: true, bottom: 12);
        page.Children.Add(meaning);
        // This button lives outside the part that is redrawn four times a second: a button replaced
        // between the press and the release of a click would never report the click.
        _useRecommended = Button("", (_, _) => { if (_recommendedKey is { } key) engine.SetPolicy(key); }, primary: true);
        _useRecommended.HorizontalAlignment = HAlign.Left; _useRecommended.Margin = new Thickness(0, 0, 0, 10); _useRecommended.Visibility = Visibility.Collapsed;

        page.Children.Add(Live(() =>
        {
            var s = engine.Snapshot();
            // The policy may have been changed from elsewhere (the recommendation's button, a test hook).
            var index = SendPolicies.All.ToList().FindIndex(p => p.Key == s.PolicyKey);
            if (policyBox.SelectedIndex != index && !policyBox.IsDropDownOpen) policyBox.SelectedIndex = index;
            meaning.Text = SendPolicies.Find(s.PolicyKey).Meaning + (_priorityForNext != 1 || s.PolicyKey == "priority" ? "  Priority only matters under 'Priority with ageing'." : "");

            var panel = new C.StackPanel();
            if (_sendMessage.Length > 0) panel.Children.Add(Text(_sendMessage, Small));
            panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Live, "measured at the pipe into each file's ADB process"));
            if (s.Items.Count == 0)
            {
                panel.Children.Add(Text(s.PhoneAvailable ? "Nothing queued. Add two or three files of different sizes to see the scheduler choose between them." : "No phone is connected. Files added now wait in the queue until it is.", quiet: true));
                return panel;
            }

            var names = s.Items.ToDictionary(i => i.Id, i => i.Name);
            var onLink = s.OnLink is { } id && names.TryGetValue(id, out var running) ? running : null;
            var waiting = s.Items.Where(i => i.State is SendState.Queued or SendState.Paused).Select(i => i.Name).ToList();
            var status = new C.TextBlock { FontSize = 17, Margin = new Thickness(0, 2, 0, 10), TextWrapping = TextWrapping.Wrap };
            status.Inlines.Add(new System.Windows.Documents.Run(!s.PhoneAvailable ? "Waiting for the phone" : onLink is null ? "The link is idle" : s.Yielding ? "Resting the link for the phone window. Next: " : "On the link now: ") { FontWeight = FontWeights.SemiBold });
            if (onLink is not null && s.PhoneAvailable) status.Inlines.Add(new System.Windows.Documents.Run(onLink));
            status.Inlines.Add(new System.Windows.Documents.Run(waiting.Count == 0 ? "      Ready queue: empty" : $"      Ready queue ({waiting.Count}): {string.Join(", ", waiting.Take(6))}{(waiting.Count > 6 ? ", …" : "")}") { Foreground = Res("Ink2") });
            panel.Children.Add(status);

            panel.Children.Add(GanttChart(s, Math.Max(560, ActualWidth - 110)));

            panel.Children.Add(Table(["File", "Size", "State", "Sent", "Arrived", "Response", "Waiting", "Turnaround", "On the link", "Rate", "Pre-empted", "Check"],
                s.Items.Select(i => (IReadOnlyList<string>)
                [
                    Trim(i.Name, 30), Figures.Bytes(i.Size), StateText(i), i.Size == 0 ? "–" : $"{i.BytesSent * 100 / i.Size}%",
                    i.ArrivedAt.ToString("HH:mm:ss"), Seconds(i.Response), Seconds(i.WaitingAt(s.Now)) + (i.Delivered is null && !i.Finished ? " …" : ""), Seconds(i.Turnaround),
                    Seconds(i.Active), Rate(i.Throughput), i.Preemptions == 0 ? "–" : $"{i.Preemptions}×",
                    i.HashMatched switch { true when i.State == SendState.Done => "SHA-256 matches", false => "SHA-256 differs", _ => i.State == SendState.Verifying ? "checking…" : "–" },
                ]), highlightRow: s.Items.ToList().FindIndex(i => i.Id == s.OnLink)));
            foreach (var failed in s.Items.Where(i => i.Error is not null))
                panel.Children.Add(Text($"{failed.Name}: {failed.Error}", Small));

            var delivered = s.Delivered;
            if (delivered.Count > 0)
                panel.Children.Add(Text($"Measured over {delivered.Count} delivered {(delivered.Count == 1 ? "file" : "files")}:  average waiting {Seconds(delivered.Average(i => i.Waiting!.Value))}   " +
                                        $"average turnaround {Seconds(delivered.Average(i => i.Turnaround!.Value))}   average response {Seconds(delivered.Average(i => i.Response!.Value))}   " +
                                        $"context switches {s.ContextSwitches}   pre-emptions {s.Preemptions}   link {Rate(s.LinkRate)}" +
                                        (s.Yields > 0 ? $"   rests for the phone window {s.Yields:N0}" : ""), bottom: 2));
            panel.Children.Add(Text("Response = first chunk − arrival.  Turnaround = last byte handed to the phone − arrival.  Waiting = turnaround − time on the link.  The SHA-256 check and the rename happen after that, off the link.", Small, quiet: true));

            panel.Children.Add(Recommendation(s));
            return panel;
        }));
        page.Children.Add(_useRecommended);
    }

    private C.Button _useRecommended = new();
    private string? _recommendedKey;
    private (string Key, long At, PolicyAdvice? Advice) _adviceCache;

    // Replaying a large workload seven times costs a few milliseconds; once a second is often enough.
    private PolicyAdvice? Advice(SendSnapshot s)
    {
        var workload = PolicyAdvisor.WorkloadOf(s);
        var key = s.PolicyKey + "|" + string.Join(",", workload.Select(j => $"{j.Id}:{j.SizeBytes}")) + "|" + s.Delivered.Count;
        if (key == _adviceCache.Key && Environment.TickCount64 - _adviceCache.At < 1000) return _adviceCache.Advice;
        var advice = s.LinkFit is { } link ? PolicyAdvisor.Compare(workload, link.BytesPerSecond, s.PolicyKey, link.SecondsPerFile) : null;
        _adviceCache = (key, Environment.TickCount64, advice);
        return advice;
    }

    private static string Trim(string name, int length) => name.Length <= length ? name : name[..(length - 1)] + "…";

    private static string StateText(SendView i) => i.State switch
    {
        SendState.Queued => "Ready (queued)",
        SendState.Sending => "Running",
        SendState.Paused => "Ready (paused)",
        SendState.Verifying => "Checking",
        SendState.Done => "Done",
        SendState.Failed => "Failed",
        _ => "Cancelled",
    };

    /// <summary>
    /// The measured Gantt chart: one bar, time left to right in seconds since the first file arrived,
    /// one block for each stretch a file held the link. A mark above the bar shows where a file was
    /// pre-empted. While files are in progress the right edge is "now".
    /// </summary>
    private UIElement GanttChart(SendSnapshot s, double width)
    {
        const double barTop = 22, barHeight = 46;
        var order = s.Items.Select(i => i.Id).ToList();
        var names = s.Items.ToDictionary(i => i.Id, i => i.Name);
        var slices = s.Gantt.Where(g => names.ContainsKey(g.JobId)).ToList();
        var active = s.Items.Any(i => !i.Finished && i.State != SendState.Verifying);
        var start = s.Items.Min(i => i.Arrival);
        var end = active ? s.Now : slices.Count > 0 ? slices.Max(g => g.End) : s.Now;
        if (end - start > 120) start = end - 120; // a long run: the last two minutes
        var span = Math.Max(1, end - start);
        var scale = width / span;
        var canvas = new C.Canvas { Width = width, Height = barTop + barHeight + 40, HorizontalAlignment = HAlign.Left, Margin = new Thickness(0, 0, 0, 4), ClipToBounds = true };

        var track = new C.Border { Width = width, Height = barHeight, CornerRadius = new CornerRadius(4), Background = Res("Grid") };
        C.Canvas.SetTop(track, barTop);
        canvas.Children.Add(track);

        var lastLabelAt = -1000.0;
        foreach (var g in slices)
        {
            if (g.End <= start) continue;
            var x = Math.Max(0, (g.Start - start) * scale);
            var w = Math.Max(1.5, (g.End - start) * scale - x - 1);
            var series = order.IndexOf(g.JobId);
            var name = names[g.JobId];
            var block = new C.Border
            {
                Width = w, Height = barHeight, CornerRadius = new CornerRadius(3), Background = Theme.Series(this, series),
                ToolTip = $"{name}: {g.Start - start:0.00} s to {g.End - start:0.00} s ({g.End - g.Start:0.00} s on the link){(g.Preempted ? ", then pre-empted" : "")}",
                Child = w >= Math.Min(name.Length, 18) * 8 + 12 ? new C.TextBlock
                {
                    Text = Trim(name, 18), FontSize = Small, Foreground = Theme.InkOn(series), HorizontalAlignment = HAlign.Center, VerticalAlignment = VerticalAlignment.Center,
                } : null,
            };
            C.Canvas.SetLeft(block, x); C.Canvas.SetTop(block, barTop);
            canvas.Children.Add(block);
            if (g.Preempted)
            {
                var at = (g.End - start) * scale;
                canvas.Children.Add(new Line { X1 = at, X2 = at, Y1 = 6, Y2 = barTop + barHeight, Stroke = Res("Ink"), StrokeThickness = 2 });
                if (at - lastLabelAt >= 80) // the word only where there is room for it; the line marks every one
                {
                    var mark = new C.TextBlock { Text = "pre-empted", FontSize = 11.5, Foreground = Res("Ink") };
                    C.Canvas.SetLeft(mark, Math.Min(width - 66, at + 4)); C.Canvas.SetTop(mark, 2);
                    canvas.Children.Add(mark);
                    lastLabelAt = at;
                }
            }
        }

        // Arrivals: a small tick under the bar at the moment each file joined the queue.
        foreach (var i in s.Items.Where(i => i.Arrival >= start))
        {
            var x = Math.Min(width - 1, (i.Arrival - start) * scale);
            canvas.Children.Add(new Polygon { Points = [new(x, barTop + barHeight + 1), new(x - 4, barTop + barHeight + 8), new(x + 4, barTop + barHeight + 8)], Fill = Theme.Series(this, order.IndexOf(i.Id)), ToolTip = $"{i.Name} arrived at {i.Arrival - start:0.00} s" });
        }

        var step = new[] { 0.5, 1, 2, 5, 10, 20, 30, 60 }.First(v => span / v <= 12 || v == 60);
        for (var t = 0.0; t <= span + 1e-6; t += step)
        {
            var label = new C.TextBlock { Text = $"{t:0.#}", FontSize = 12, Foreground = Res("Ink2"), Width = 40, TextAlignment = t == 0 ? TextAlignment.Left : TextAlignment.Center };
            C.Canvas.SetLeft(label, t == 0 ? 0 : Math.Min(width - 40, t * scale - 20)); C.Canvas.SetTop(label, barTop + barHeight + 10);
            canvas.Children.Add(label);
        }
        var axis = new C.TextBlock { Text = "seconds since the first file arrived   ▲ a file arrived   | a file pre-empted", FontSize = 12, Foreground = Res("Ink2"), Width = width, TextAlignment = TextAlignment.Right };
        C.Canvas.SetTop(axis, barTop + barHeight + 24);
        canvas.Children.Add(axis);

        var legend = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        for (var n = 0; n < s.Items.Count && n < 12; n++)
        {
            legend.Children.Add(new C.Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = Theme.Series(this, n), VerticalAlignment = VerticalAlignment.Center });
            legend.Children.Add(new C.TextBlock { Text = Trim(s.Items[n].Name, 26), FontSize = Small, Margin = new Thickness(6, 0, 16, 0) });
        }
        var panel = new C.StackPanel();
        panel.Children.Add(canvas);
        panel.Children.Add(legend);
        return panel;
    }

    private UIElement Recommendation(SendSnapshot s)
    {
        var panel = new C.StackPanel();
        panel.Children.Add(Heading("Which policy suits these files?"));
        var workload = PolicyAdvisor.WorkloadOf(s);
        var found = Advice(s);
        _recommendedKey = found is not null && found.Recommended.Key != s.PolicyKey ? found.Recommended.Key : null;
        _useRecommended.Visibility = _recommendedKey is null ? Visibility.Collapsed : Visibility.Visible;
        if (found is not null) _useRecommended.Content = $"Switch to {found.Recommended.Label} for what is queued and what comes next";
        if (found is not { } advice)
        {
            panel.Children.Add(Text("Shown once at least two files are in the queue and one has been delivered: the link's measured speed is needed to replay the workload.", quiet: true));
            return panel;
        }
        panel.Children.Add(Text(advice.Verdict, 16));

        var rows = new List<IReadOnlyList<string>>();
        var delivered = s.Delivered;
        var allDelivered = delivered.Count == workload.Count && delivered.Count > 0;
        if (allDelivered)
            rows.Add(["Measured: " + (delivered.Select(i => i.PolicyAtDelivery).Distinct().Count() == 1 ? delivered[0].PolicyAtDelivery : "more than one policy (clear finished files to compare one)"), Seconds(delivered.Average(i => i.Waiting!.Value)), Seconds(delivered.Average(i => i.Turnaround!.Value)),
                Seconds(delivered.Average(i => i.Response!.Value)), Seconds(delivered.Max(i => i.Waiting!.Value)), $"{s.ContextSwitches}"]);
        rows.AddRange(advice.Rows.Select(r => (IReadOnlyList<string>)
        [
            "Simulated: " + r.Label + (r.Key == advice.Recommended.Key ? "  ← recommended" : ""), Seconds(r.AvgWaiting), Seconds(r.AvgTurnaround), Seconds(r.AvgResponse), Seconds(r.MaxWaiting), $"{r.ContextSwitches}",
        ]));
        panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Replay, $"the same {advice.Files} arrivals and sizes, replayed on a link of {Rate(advice.LinkBytesPerSecond)}" + (advice.SecondsPerFile > 0 ? $" plus {advice.SecondsPerFile:0.00} s to start each file (both fitted to the measured runs)" : " (the measured speed)")));
        panel.Children.Add(Table(["Policy", "Avg waiting", "Avg turnaround", "Avg response", "Longest wait", "Context switches"], rows,
            highlightRow: advice.Rows.ToList().FindIndex(r => r.Key == advice.Recommended.Key) + (allDelivered ? 1 : 0)));
        panel.Children.Add(Text($"Best on each measure:  average waiting: {advice.LeastWaiting}   longest single wait: {advice.LeastWorstWait}   fewest switches: {advice.FewestSwitches}.", Small, bottom: 2));
        panel.Children.Add(Text("How the recommendation is made: it is this table and one rule, lowest average waiting time, then fewest context switches among policies within 1% of it. " +
                                "The replay is a model: one link speed and one start-up cost for every file, fitted to the files delivered so far. Real Wi-Fi speed changes from second to second, so a measured row and its simulated twin agree only roughly. The limit of four files in progress at once is not modelled. " +
                                (allDelivered ? "" : "The measured row appears when every file in the table has been delivered."), Small, quiet: true));
        return panel;
    }

    // ---------- in parallel ----------

    private readonly List<int> _depthHistory = [];
    private int _swipePeak;

    private void BuildParallel(C.StackPanel page)
    {
        page.Children.Add(Text("What runs at the same time while files are sent", Head, strong: true, bottom: 2));
        page.Children.Add(Text("Per file: a reader thread → buffer → hash thread → buffer → send stage → the link thread → that file's ADB process. Buffers hold two chunks each.", quiet: true, bottom: 10));
        if (_live.Send() is not { } engine) { page.Children.Add(NoEngine()); return; }

        var construction = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        construction.Children.Add(new C.TextBlock { Text = "Build the buffers of files opened next from", FontSize = Body, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        var kind = Choice(["a monitor (mutex and condition variable)", "two semaphores and a mutex"], engine.SemaphoreBuffers ? 1 : 0, 300);
        kind.SelectionChanged += (_, _) => engine.SemaphoreBuffers = kind.SelectedIndex == 1;
        construction.Children.Add(kind);
        page.Children.Add(construction);

        _depthHistory.Clear();
        page.Children.Add(Live(() =>
        {
            var s = engine.Snapshot();
            var panel = new C.StackPanel();
            panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Live, "read from the pipelines and from Windows' thread list, four times a second"));

            panel.Children.Add(Text("Files in progress", Body, strong: true));
            if (s.Open.Count == 0) panel.Children.Add(Text("None at the moment. Go to Scheduling and add files; this view then shows their buffers fill and empty.", quiet: true, bottom: 12));
            foreach (var open in s.Open) panel.Children.Add(PipelineRow(open, s.OnLink == open.JobId));

            var depth = s.Open.Sum(o => o.ReadToHash + o.HashToSend);
            _depthHistory.Add(depth);
            if (_depthHistory.Count > 240) _depthHistory.RemoveAt(0);
            panel.Children.Add(Text("Chunks waiting in bounded buffers, last 60 seconds", Body, strong: true));
            panel.Children.Add(DepthChart(_depthHistory, SendEngine.MaxOpen * SendEngine.StageCapacity * 2, Math.Max(520, ActualWidth - 130)));

            var b = s.Buffers;
            panel.Children.Add(Table(["Bounded buffers, this run", ""],
            [
                ["Chunks put in / taken out", $"{b.Puts:N0} / {b.Takes:N0}"],
                ["Times a producer found a buffer full and blocked (back-pressure)", $"{b.ProducerWaits:N0}"],
                ["Times a consumer found a buffer empty and blocked", $"{b.ConsumerWaits:N0}"],
                ["Blocked at this moment: producers / consumers", $"{b.ProducersWaiting} / {b.ConsumersWaiting}"],
            ], leftColumns: 1));

            panel.Children.Add(Text($"Buffer pool: {s.Pool.Buffers} blocks of {s.Pool.BufferBytes / 1024} KiB, created once ({Figures.Bytes((long)s.Pool.Buffers * s.Pool.BufferBytes)} in all)", Body, strong: true));
            panel.Children.Add(PoolSquares(s.Pool));
            panel.Children.Add(Text($"In use now {s.Pool.InUse}   most at once {s.Pool.Peak}   rented {s.Pool.Rents:N0} times ({Figures.Bytes(s.Pool.Rents * s.Pool.BufferBytes)} carried without a new allocation)   rents that had to wait {s.Pool.Waits:N0}", bottom: 14));

            panel.Children.Add(Text("Threads and processes doing this work now", Body, strong: true));
            var threads = ThreadList.Current().Where(t => t.Name.StartsWith("transfer-", StringComparison.Ordinal)).ToList();
            var rows = threads.GroupBy(t => Role(t.Name)).OrderBy(g => g.Key.Order)
                .Select(g => (IReadOnlyList<string>)[g.Key.Name, g.Key.What, $"{g.Count()}", $"{g.Sum(t => t.CpuTime.TotalSeconds):0.00} s"]).ToList();
            foreach (var child in _live.Children().Where(c => c.Name.StartsWith("send ", StringComparison.Ordinal)))
                rows.Add([$"process: adb exec-in, PID {child.ProcessId?.ToString() ?? "–"}", $"carries file {child.Name[5..]} to the phone; its standard input is our pipe", "1", Figures.Bytes(child.InputBytes) + " written"]);
            if (rows.Count == 0) panel.Children.Add(Text("No transfer threads exist at the moment: they are created when a file is added and end with it.", quiet: true, bottom: 12));
            else panel.Children.Add(Table(["Thread or process", "What it does", "Count", "Processor time / bytes"], rows, leftColumns: 2, wrapWidths: [0, 520, 0, 0]));

            if (_live.SwipeQueueDepth() is { } swipe)
            {
                _swipePeak = Math.Max(_swipePeak, swipe);
                panel.Children.Add(Text("The other producer and consumer: touchpad swipes", Body, strong: true));
                panel.Children.Add(Text($"Queue between the mouse-hook thread and the swipe worker: {swipe} waiting now, {_swipePeak} the most seen while this view was open, {_live.SwipeGestures() ?? 0} gestures completed. " +
                                        "This queue is unbounded on purpose: making the hook wait would freeze the pointer.", bottom: 4));
            }
            return panel;
        }));
    }

    private static (int Order, string Name, string What) Role(string threadName)
    {
        if (threadName == "transfer-link") return (0, "transfer-link", "the scheduler's thread: asks which file is next, writes that chunk to its pipe");
        if (threadName == "transfer-verify") return (5, "transfer-verify", "compares SHA-256 with the phone and renames a finished file");
        var stage = threadName[(threadName.LastIndexOf('-') + 1)..];
        return stage switch
        {
            "read" => (1, "transfer-N-read", "producer: reads the file into pool buffers, blocks when its buffer is full"),
            "hash" => (2, "transfer-N-hash", "consumer of the first buffer, producer for the second: SHA-256"),
            "send" => (3, "transfer-N-send", "consumer: hands each chunk to the link thread when the scheduler picks this file"),
            _ => (4, "transfer-N-pipeline", "starts the three stage threads of one file and joins them"),
        };
    }

    private UIElement PipelineRow(OpenView open, bool onLink)
    {
        var row = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        UIElement Stage(string text, bool blocked, string why)
        {
            var box = new C.Border { BorderThickness = new Thickness(blocked ? 2 : 1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), VerticalAlignment = VerticalAlignment.Center, MinWidth = 150 };
            box.SetResourceReference(C.Border.BorderBrushProperty, blocked ? "Ink" : "Axis");
            var stack = new C.StackPanel();
            stack.Children.Add(new C.TextBlock { Text = text, FontSize = Body, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(new C.TextBlock { Text = blocked ? why : "running", FontSize = 12.5, Foreground = Res(blocked ? "Ink" : "Ink2") });
            box.Child = stack;
            return box;
        }
        UIElement Slots(int filled)
        {
            var slots = new C.StackPanel { Orientation = C.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
            slots.Children.Add(new C.TextBlock { Text = "→", FontSize = 18, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            for (var i = 0; i < open.Capacity; i++)
            {
                var slot = new C.Border { Width = 22, Height = 30, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 3, 0), BorderThickness = new Thickness(1.5) };
                slot.SetResourceReference(C.Border.BorderBrushProperty, "Series1");
                if (i < filled) slot.SetResourceReference(C.Border.BackgroundProperty, "Series1");
                slots.Children.Add(slot);
            }
            slots.Children.Add(new C.TextBlock { Text = "→", FontSize = 18, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return slots;
        }
        row.Children.Add(new C.TextBlock { Text = Trim(open.Name, 22), FontSize = Body, Width = 190, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        row.Children.Add(Stage("reader", open.ReaderBlockedOnFull, "BLOCKED: buffer full"));
        row.Children.Add(Slots(open.ReadToHash));
        row.Children.Add(Stage("hash", open.HasherBlockedOnFull || open.HasherWaitingOnEmpty, open.HasherBlockedOnFull ? "BLOCKED: buffer full" : "waiting: buffer empty"));
        row.Children.Add(Slots(open.HashToSend));
        row.Children.Add(Stage("send", !onLink || open.SenderWaitingOnEmpty, open.SenderWaitingOnEmpty ? "waiting: buffer empty" : "WAITING for the link"));
        row.Children.Add(new C.TextBlock { Text = onLink ? $"→  on the link, ADB PID {open.ChildPid?.ToString() ?? "–"}" : $"   ADB PID {open.ChildPid?.ToString() ?? "–"}, idle", FontSize = Body, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = onLink ? FontWeights.SemiBold : FontWeights.Normal });
        return row;
    }

    private UIElement PoolSquares(PoolView pool)
    {
        var squares = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        for (var i = 0; i < pool.Buffers; i++)
        {
            var square = new C.Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 4), BorderThickness = new Thickness(1.5) };
            square.SetResourceReference(C.Border.BorderBrushProperty, "Series1");
            if (i < pool.InUse) square.SetResourceReference(C.Border.BackgroundProperty, "Series1");
            squares.Children.Add(square);
        }
        return squares;
    }

    /// <summary>One series against one axis: buffer occupancy from 0 to the most the buffers can hold, newest at the right.</summary>
    private UIElement DepthChart(IReadOnlyList<int> history, int max, double width)
    {
        const double height = 110, leftPad = 34;
        var canvas = new C.Canvas { Width = width, Height = height + 22, HorizontalAlignment = HAlign.Left, Margin = new Thickness(0, 2, 0, 10) };
        foreach (var tick in new[] { 0, max / 2, max })
        {
            var y = height - tick / (double)max * (height - 8);
            canvas.Children.Add(new Line { X1 = leftPad, X2 = width, Y1 = y, Y2 = y, Stroke = Res(tick == 0 ? "Axis" : "Grid"), StrokeThickness = 1 });
            var label = new C.TextBlock { Text = $"{tick}", FontSize = 12, Foreground = Res("Ink2"), Width = leftPad - 8, TextAlignment = TextAlignment.Right };
            C.Canvas.SetTop(label, y - 9);
            canvas.Children.Add(label);
        }
        var caption = new C.TextBlock { Text = "chunks   (full = every buffer of four files)        60 s ago  →  now", FontSize = 12, Foreground = Res("Ink2"), Width = width - leftPad, TextAlignment = TextAlignment.Right };
        C.Canvas.SetLeft(caption, leftPad); C.Canvas.SetTop(caption, height + 4);
        canvas.Children.Add(caption);
        if (history.Count >= 2)
        {
            var step = (width - leftPad) / 239.0;
            var line = new Polyline { Stroke = Res("Series1"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            for (var i = 0; i < history.Count; i++)
                line.Points.Add(new System.Windows.Point(width - (history.Count - 1 - i) * step, height - Math.Min(history[i], max) / (double)max * (height - 8)));
            canvas.Children.Add(line);
        }
        return canvas;
    }

    // ---------- deadlock ----------

    private IReadOnlyList<Demos.DeadlockStep> _demoSteps = [];
    private int _demoShown;
    private long _demoNextAt;
    private string _demoTitle = "";

    private void BuildDeadlock(C.StackPanel page)
    {
        page.Children.Add(Text("Deadlock: prevented in the product, provoked on purpose below", Head, strong: true, bottom: 2));
        page.Children.Add(Text("Rectangles are locks, circles are threads. A solid arrow means 'is held by'; a dashed arrow means 'waits for'. A closed loop of arrows is a deadlock.", quiet: true, bottom: 6));

        if (_live.Send() is { } engine)
        {
            page.Children.Add(Live(() =>
            {
                var panel = new C.StackPanel();
                panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Live, "the two locks of the transfer path, from the lock manager's own graph"));
                var graph = engine.Locks.Snapshot();
                panel.Children.Add(GraphPicture(graph, null, 620));
                panel.Children.Add(Table(["Lock", "Rank", "Held by, now", "Times taken", "Times a thread had to wait"],
                    graph.Locks.Select(l => (IReadOnlyList<string>)[l.Name, $"{l.Rank}", l.Holder is null ? "free" : ThreadLabel(l.Holder), $"{l.Acquisitions:N0}", $"{l.Contended:N0}"]), leftColumns: 1));
                panel.Children.Add(Text($"Rule in force: a thread may only take locks in rising rank. Requests refused for breaking it: {engine.Locks.OrderRefusals}.   Cycles found by the detector: {engine.Locks.DeadlocksDetected}.", bottom: 2));
                panel.Children.Add(Text("'transfer table' guards the list of files and the chart. 'phone folder' guards choosing a free name and renaming a finished file, which must not interleave. Send a few files and the counts rise; with the rank rule in force a cycle cannot form, so both figures above should stay at 0.", Small, quiet: true));
                return panel;
            }));
        }

        page.Children.Add(Heading("Provoke a deadlock"));
        var buttons = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var output = new C.ContentControl();
        async void Run(bool enforce, C.Button pressed)
        {
            pressed.IsEnabled = false;
            await RunDeadlockDemoAsync(enforce);
            pressed.IsEnabled = true;
        }
        C.Button off = null!, on = null!;
        off = Button("Provoke with ordering OFF  (detect and recover)", (_, _) => Run(false, off), primary: true);
        on = Button("Provoke with ordering ON  (prevent)", (_, _) => Run(true, on));
        buttons.Children.Add(off); buttons.Children.Add(on);
        page.Children.Add(buttons);
        page.Children.Add(output);
        page.Children.Add(Text("What runs: two real threads ('send 1', 'send 2') and a second lock manager of the same class, with locks of the same names and ranks, taking them in opposite orders. " +
                               "It is separate from the transfer path, which never takes its locks out of order. The run takes a few milliseconds; it is recorded and shown one step every 0.9 s, with the real times beside each step.", Small, quiet: true));

        var previous = _refresh;
        _refresh = () =>
        {
            previous?.Invoke();
            if (_demoSteps.Count == 0) return;
            if (_demoShown < _demoSteps.Count && Environment.TickCount64 >= _demoNextAt) { _demoShown++; _demoNextAt = Environment.TickCount64 + 900; }
            else if (output.Content is not null && _demoShown >= _demoSteps.Count && output.Tag is int done && done == _demoSteps.Count) return;
            var shown = _demoSteps.Take(_demoShown).ToList();
            var current = shown[^1];
            var panel = new C.StackPanel();
            panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Demonstration, "real threads and the real lock manager, recorded a moment ago and replayed slowly"));
            panel.Children.Add(Text(_demoTitle, 17, strong: true));
            panel.Children.Add(GraphPicture(current.Graph, current.Cycle, 620));
            panel.Children.Add(Text(current.Cycle is null ? current.Text : "CYCLE: " + string.Join("  →  ", current.Cycle), 16, strong: true, bottom: 10));
            panel.Children.Add(Table(["Time", "What happened"], shown.Select(st => (IReadOnlyList<string>)[$"{st.Milliseconds:0.00} ms", st.Text]), highlightRow: shown.Count - 1, leftColumns: 2));
            if (_demoShown >= _demoSteps.Count)
            {
                var detected = _demoSteps.FirstOrDefault(st => st.Cycle is not null);
                var recovered = _demoSteps.FirstOrDefault(st => st.Text.StartsWith("send 2 tries again", StringComparison.Ordinal));
                panel.Children.Add(Text(detected is not null && recovered is not null
                    ? $"Detected at {detected.Milliseconds:0.00} ms; the victim held both locks again at {recovered.Milliseconds:0.00} ms: {recovered.Milliseconds - detected.Milliseconds:0.0} ms from detection to recovery (30 ms of that is the victim's back-off)."
                    : "No thread ever waited for a lock held by a thread that was waiting for it: the refused request is the whole event.", 16));
            }
            output.Content = panel;
            output.Tag = _demoShown;
        };
    }

    private async Task RunDeadlockDemoAsync(bool enforceOrder)
    {
        var steps = await Task.Run(() => Demos.DeadlockTimeline(enforceOrder));
        _demoTitle = enforceOrder ? "Ordering ON: prevention" : "Ordering OFF: detection and recovery";
        _demoSteps = steps; _demoShown = 0; _demoNextAt = 0;
    }

    /// <summary>Runs the provocation as the two buttons do; used by the preview and the automated check.</summary>
    public void RunDeadlockDemo(bool enforceOrder) => _ = RunDeadlockDemoAsync(enforceOrder);

    private static string ThreadLabel(string name) => name.StartsWith("thread ", StringComparison.Ordinal) ? "the user-interface thread" : name;

    /// <summary>
    /// Draws a resource-allocation graph. Each lock shares a row with the thread that holds it, and
    /// the sides alternate from row to row, so that a two-lock cycle is drawn as a square of arrows
    /// with none crossing. Edges of a cycle are drawn heavier and in the critical colour, and the
    /// cycle is also written out in words under the picture, so it does not rest on colour alone.
    /// </summary>
    private UIElement GraphPicture(LockGraph graph, IReadOnlyList<string>? cycle, double width)
    {
        const double nodeW = 200, nodeH = 52, rowHeight = 120;
        double leftX = 20, rightX = width - nodeW - 20;
        var place = new Dictionary<string, (double X, double Y)>(); // threads and locks never share a name here
        var threadNames = new List<string>();
        var row = 0;
        for (var l = 0; l < graph.Locks.Count; l++, row++)
        {
            var lockOnRight = l % 2 == 0;
            place["lock:" + graph.Locks[l].Name] = (lockOnRight ? rightX : leftX, row * rowHeight + 8);
            if (graph.Locks[l].Holder is { } holder && !place.ContainsKey("thread:" + holder))
            {
                place["thread:" + holder] = (lockOnRight ? leftX : rightX, row * rowHeight + 8);
                threadNames.Add(holder);
            }
        }
        foreach (var wait in graph.Waits.Where(w => !place.ContainsKey("thread:" + w.Thread)))
        {
            place["thread:" + wait.Thread] = (leftX, row++ * rowHeight + 8);
            threadNames.Add(wait.Thread);
        }
        var height = Math.Max(row, 1) * rowHeight - (rowHeight - nodeH) + 16;
        var canvas = new C.Canvas { Width = width, Height = height, HorizontalAlignment = HAlign.Left, Margin = new Thickness(0, 4, 0, 10) };

        var inCycle = new HashSet<(string From, string To)>();
        if (cycle is not null) for (var i = 0; i + 1 < cycle.Count; i++) inCycle.Add((cycle[i], cycle[i + 1]));

        void Arrow((double X, double Y) from, (double X, double Y) to, bool dashed, bool critical, string label)
        {
            // From the side of one box to the facing side of the other: across for boxes in one row, down or up for boxes in one column.
            double x1, y1, x2, y2;
            if (Math.Abs(from.X - to.X) < 1) { x1 = x2 = from.X + nodeW / 2; y1 = from.Y < to.Y ? from.Y + nodeH : from.Y; y2 = from.Y < to.Y ? to.Y : to.Y + nodeH; }
            else
            {
                x1 = from.X < to.X ? from.X + nodeW : from.X; x2 = from.X < to.X ? to.X : to.X + nodeW;
                y1 = from.Y + nodeH / 2; y2 = to.Y + nodeH / 2;
            }
            var brush = Res(critical ? "Critical" : "Ink");
            var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = critical ? 3.5 : 2 };
            if (dashed) line.StrokeDashArray = [5, 4];
            canvas.Children.Add(line);
            var angle = Math.Atan2(y2 - y1, x2 - x1);
            System.Windows.Point Tip(double back, double side) => new(x2 - back * Math.Cos(angle) + side * Math.Sin(angle), y2 - back * Math.Sin(angle) - side * Math.Cos(angle));
            canvas.Children.Add(new Polygon { Points = [new(x2, y2), Tip(14, 7), Tip(14, -7)], Fill = brush });
            var text = new C.TextBlock { Text = label, FontSize = 13, Foreground = Res("Ink"), Background = Res("Surface"), Padding = new Thickness(5, 0, 5, 0), FontWeight = critical ? FontWeights.SemiBold : FontWeights.Normal };
            text.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            C.Canvas.SetLeft(text, (x1 + x2) / 2 - text.DesiredSize.Width / 2); C.Canvas.SetTop(text, (y1 + y2) / 2 - 10);
            canvas.Children.Add(text);
        }

        foreach (var node in graph.Locks.Where(l => l.Holder is not null))
            Arrow(place["lock:" + node.Name], place["thread:" + node.Holder!], false, inCycle.Contains((node.Name, node.Holder!)), "is held by");
        foreach (var wait in graph.Waits.Where(w => place.ContainsKey("lock:" + w.Lock)))
            Arrow(place["thread:" + wait.Thread], place["lock:" + wait.Lock], true, inCycle.Contains((wait.Thread, wait.Lock)), "waits for");

        foreach (var name in threadNames)
        {
            var node = new C.Border { Width = nodeW, Height = nodeH, CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(2), Background = Res("Surface"),
                Child = new C.TextBlock { Text = ThreadLabel(name), FontSize = Body, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HAlign.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } };
            node.SetResourceReference(C.Border.BorderBrushProperty, "Series2");
            C.Canvas.SetLeft(node, place["thread:" + name].X); C.Canvas.SetTop(node, place["thread:" + name].Y);
            canvas.Children.Add(node);
        }
        foreach (var l in graph.Locks)
        {
            var stack = new C.StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new C.TextBlock { Text = l.Name, FontSize = Body, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HAlign.Center });
            stack.Children.Add(new C.TextBlock { Text = l.Holder is null ? $"lock, rank {l.Rank}, free" : $"lock, rank {l.Rank}", FontSize = 12, Foreground = Res("Ink2"), HorizontalAlignment = HAlign.Center });
            var node = new C.Border { Width = nodeW, Height = nodeH, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2), Background = Res("Surface"), Child = stack };
            node.SetResourceReference(C.Border.BorderBrushProperty, "Series1");
            C.Canvas.SetLeft(node, place["lock:" + l.Name].X); C.Canvas.SetTop(node, place["lock:" + l.Name].Y);
            canvas.Children.Add(node);
        }
        return canvas;
    }

    // ---------- processes ----------

    private RecoveryWatch? _recovery;
    private string? _chosenChild;

    private static readonly (string Label, ProcessPriority Value)[] Priorities =
        [("Idle", ProcessPriority.Idle), ("Below normal", ProcessPriority.BelowNormal), ("Normal", ProcessPriority.Normal), ("Above normal", ProcessPriority.AboveNormal), ("High", ProcessPriority.High)];

    /// <summary>Ends the named child and times the recovery; used by the button and by the automated check.</summary>
    public bool KillAndWatch(string name)
    {
        var child = _live.Children().FirstOrDefault(c => c.Name == name);
        if (child is null || RecoveryWatch.Kill(child) is not { } watch) return false;
        _recovery = watch;
        return true;
    }

    private void BuildProcesses(C.StackPanel page)
    {
        page.Children.Add(Text("PhoneFusion's processes, as Windows reports them", Head, strong: true, bottom: 2));
        page.Children.Add(Text($"PhoneFusion (PID {Environment.ProcessId}) is the parent. Every child is created suspended, placed in one job object, then allowed to run: none can outlive the app.", quiet: true, bottom: 6));

        page.Children.Add(Live(() =>
        {
            var panel = new C.StackPanel();
            panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Live, "priority, affinity, processor time and memory are read back from Windows for each PID"));
            var rows = new List<IReadOnlyList<string>> { ProcessRow("PhoneFusion (parent)", Environment.ProcessId, "–", "Running", null) };
            foreach (var c in _live.Children())
                rows.Add(ProcessRow("   " + c.Name, c.ProcessId, $"{Environment.ProcessId}", OsViews.StateText(c.State), c));
            panel.Children.Add(Table(["Process", "PID", "Parent", "State", "Priority class", "Cores allowed", "CPU time", "Memory", "Restarts", "Last exit", "Pipe: read / written"], rows));
            panel.Children.Add(Text(OsViews.JobText(_live.Job()), Small, quiet: true));
            return panel;
        }));

        page.Children.Add(Heading("Change a child, or end it"));
        var controls = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var childBox = new C.ComboBox { FontSize = Body, MinWidth = 150, VerticalContentAlignment = VerticalAlignment.Center };
        void FillChildren()
        {
            var names = _live.Children().Where(c => c.ProcessId is not null).Select(c => c.Name).ToList();
            if (childBox.IsDropDownOpen || names.SequenceEqual(childBox.Items.Cast<string>())) return;
            childBox.ItemsSource = names;
            childBox.SelectedItem = names.Contains(_chosenChild ?? "") ? _chosenChild : names.FirstOrDefault(n => n == "mirror") ?? names.FirstOrDefault();
        }
        childBox.SelectionChanged += (_, _) => { if (childBox.SelectedItem is string name) _chosenChild = name; };
        SupervisedProcess? Chosen() => _live.Children().FirstOrDefault(c => c.Name == _chosenChild);
        var message = Text("", Small, bottom: 8);

        controls.Children.Add(new C.TextBlock { Text = "Child", FontSize = Body, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        controls.Children.Add(childBox);
        controls.Children.Add(new C.TextBlock { Text = "Priority class", FontSize = Body, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 8, 0) });
        var priorityBox = Choice(Priorities.Select(p => p.Label), 2, 140); priorityBox.Margin = new Thickness(0, 0, 8, 0);
        controls.Children.Add(priorityBox);
        controls.Children.Add(Button("Set", (_, _) =>
        {
            if (Chosen() is not { } child) return;
            var chosen = Priorities[priorityBox.SelectedIndex];
            message.Text = child.SetPriorityNow(chosen.Value) ? $"SetPriorityClass({child.Name}, {chosen.Label}) succeeded. The table shows what Windows now reports. It also applies to this child's restarts." : "Windows refused the change.";
        }));
        controls.Children.Add(new C.TextBlock { Text = "Cores", FontSize = Body, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) });
        var cores = Environment.ProcessorCount;
        var all = cores >= 64 ? ulong.MaxValue : (1UL << cores) - 1;
        (string Label, ulong Mask)[] masks = [($"All {cores}", all), ($"First half (0 to {Math.Max(1, cores / 2) - 1})", (1UL << Math.Max(1, cores / 2)) - 1), ("Core 0 only", 1)];
        var coreBox = Choice(masks.Select(m => m.Label), 0, 170); coreBox.Margin = new Thickness(0, 0, 8, 0);
        controls.Children.Add(coreBox);
        controls.Children.Add(Button("Set", (_, _) =>
        {
            if (Chosen() is not { } child) return;
            var chosen = masks[coreBox.SelectedIndex];
            message.Text = child.SetAffinityNow(chosen.Mask) ? $"SetProcessAffinityMask({child.Name}, 0x{chosen.Mask:X}) succeeded: {chosen.Label}." : "Windows refused the change.";
        }));
        page.Children.Add(controls);
        page.Children.Add(message);

        var kill = Button("End it and watch the supervisor bring it back", (_, _) =>
        {
            if (Chosen() is not { } child) { message.Text = "Choose a running child first."; return; }
            var what = child.Name == "mirror" ? "The phone window will close and reopen within a second or two." : child.Name == "adb" ? "Everything that talks to the phone stops for a few seconds and reconnects." : "It is restarted by the supervisor.";
            if (System.Windows.MessageBox.Show(this, $"End the process '{child.Name}' (PID {child.ProcessId}) now?\n\n{what}", "PhoneFusion", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            if (!KillAndWatch(child.Name)) message.Text = "That child has no running process at the moment.";
        }, primary: true);
        kill.HorizontalAlignment = HAlign.Left; kill.Margin = new Thickness(0, 4, 0, 10);
        page.Children.Add(kill);

        page.Children.Add(Live(() =>
        {
            FillChildren();
            var panel = new C.StackPanel();
            if (_recovery is not { } watch) return panel;
            panel.Children.Add(OsViews.KindHeader(this, EvidenceKind.Live, $"'{watch.Name}' was really terminated; times are measured from the kill"));
            panel.Children.Add(Text(watch.RecoveryTime is { } time
                    ? $"Recovered in {time.TotalSeconds:0.00} s:  exit code {watch.ExitCode},  restart delay {watch.BackoffDelay?.TotalMilliseconds:0} ms,  PID {watch.KilledPid} → {watch.NewPid}"
                    : watch.GaveUp ? "The supervisor gave up on this child: too many failures in a minute." : watch.Finished ? "The child ended and is not restarted." : "Waiting for the supervisor…", 17, strong: true));
            panel.Children.Add(Table(["Time since the kill", "What happened"], watch.Steps.Select(st => (IReadOnlyList<string>)[$"{st.Milliseconds:0} ms", st.What]), leftColumns: 2));
            if (watch.Name is "mirror" or "camera")
                panel.Children.Add(Text("The time is to the new process running; the picture returns about a second after that. Before restarting an engine the supervisor also waits until the phone is connected and until 1.2 s have passed since the last engine start; that wait is part of the time above.", Small, quiet: true));
            return panel;
        }));

        if (_live.Journal is { } journal)
            page.Children.Add(Live(() =>
            {
                var panel = new C.StackPanel();
                panel.Children.Add(Text($"This run: {journal.Starts} children started, {journal.UnexpectedExits} ended unexpectedly, {journal.Restarts} restarts, {journal.Completed} file-carrying processes finished, {journal.StoppedByParent} ended by PhoneFusion, {journal.GaveUp} given up on.", bottom: 4));
                var recent = journal.Recent.Reverse().Take(6).ToList();
                if (recent.Count > 0) panel.Children.Add(Table(["Time", "Process", "Latest events"], recent.Select(ev => (IReadOnlyList<string>)[ev.At.ToString("HH:mm:ss"), ev.Name, ev.Describe()]), leftColumns: 3));
                return panel;
            }));
    }

    private static IReadOnlyList<string> ProcessRow(string name, int? pid, string parent, string state, SupervisedProcess? child)
    {
        string priority = "–", affinity = "–", cpu = "–", memory = "–";
        if (pid is { } id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                priority = process.PriorityClass switch
                {
                    ProcessPriorityClass.Idle => "Idle", ProcessPriorityClass.BelowNormal => "Below normal", ProcessPriorityClass.Normal => "Normal",
                    ProcessPriorityClass.AboveNormal => "Above normal", ProcessPriorityClass.High => "High", var other => other.ToString(),
                };
                var mask = (ulong)process.ProcessorAffinity;
                var allowed = System.Numerics.BitOperations.PopCount(mask);
                affinity = allowed == Environment.ProcessorCount ? $"all {allowed}" : $"{allowed} of {Environment.ProcessorCount} (0x{mask:X})";
                cpu = $"{process.TotalProcessorTime.TotalSeconds:0.00} s";
                memory = Figures.Bytes(process.WorkingSet64);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { /* it ended between the list and the question */ }
        }
        return
        [
            name, pid?.ToString() ?? "–", parent, state, priority, affinity, cpu, memory,
            child is null ? "–" : $"{child.RestartCount}", child?.LastExitCode?.ToString() ?? "–",
            child is null ? "–" : $"{Figures.Bytes(child.OutputBytes)} / {(child.HasInputPipe || child.InputBytes > 0 ? Figures.Bytes(child.InputBytes) : "no pipe")}",
        ];
    }

    // ---------- tour and report ----------

    private void StartTour()
    {
        _tourStep = _tourStep < 0 ? 0 : -1;
        ShowTour();
    }

    private void ShowTour()
    {
        if (_tourStep < 0) { _tourBar.Visibility = Visibility.Collapsed; return; }
        var step = OsTour.Steps[_tourStep];
        if (_tab != step.Tab) Show(step.Tab);
        var grid = new C.DockPanel();
        var buttons = new C.StackPanel { Orientation = C.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var back = Button("Previous", (_, _) => { _tourStep--; ShowTour(); }); back.IsEnabled = _tourStep > 0;
        var next = Button(_tourStep == OsTour.Steps.Count - 1 ? "End tour" : "Next", (_, _) => { _tourStep = _tourStep == OsTour.Steps.Count - 1 ? -1 : _tourStep + 1; ShowTour(); }, primary: true);
        buttons.Children.Add(back); buttons.Children.Add(next);
        C.DockPanel.SetDock(buttons, C.Dock.Right);
        grid.Children.Add(buttons);
        var text = new C.StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(Text($"Step {_tourStep + 1} of {OsTour.Steps.Count}:  {step.Title}", 16, strong: true, bottom: 3));
        if (_tourStep == 0) text.Children.Add(Text(OsTour.Problem, Small, bottom: 4));
        text.Children.Add(Text("Say:  " + step.Say, Small, bottom: 3));
        text.Children.Add(Text("Do:  " + step.Do, Small, strong: true, bottom: 0));
        grid.Children.Add(text);
        _tourBar.Child = grid;
        _tourBar.Visibility = Visibility.Visible;
    }

    /// <summary>Shows one step of the tour (0-based); used by the preview to draw it.</summary>
    public void ShowTourStep(int index)
    {
        _tourStep = Math.Clamp(index, 0, OsTour.Steps.Count - 1);
        ShowTour();
    }

    private void SaveReport()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save the OS report", Filter = "HTML page (*.html)|*.html", FileName = $"PhoneFusion-OS-report-{DateTime.Now:yyyy-MM-dd-HHmm}.html" };
        if (dialog.ShowDialog(Window.GetWindow(Root) ?? this) != true) return;
        var problem = _saveReport(dialog.FileName);
        if (problem is not null) { System.Windows.MessageBox.Show(this, "The report could not be saved: " + problem, "PhoneFusion"); return; }
        try { Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true }); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { /* saved; opening it is a convenience */ }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
