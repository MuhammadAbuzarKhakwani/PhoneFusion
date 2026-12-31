using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Setup;
using PhoneFusion.Transfer.Send;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using RadioButton = System.Windows.Controls.RadioButton;

namespace PhoneFusion.App;

/// <summary>
/// What the main window needs from the app: the actions it offers and the things it shows. The app
/// supplies its own handlers, the same ones the tray menu calls, so a choice made here does exactly
/// what it did there. The layout preview supplies harmless stand-ins.
/// </summary>
public sealed class ShellServices
{
    public required Settings Settings { get; init; }
    public Action OpenPhone { get; init; } = () => { };
    public Action<string> OpenPhoneCamera { get; init; } = _ => { };
    public Action UnlockPhone { get; init; } = () => { };
    /// <summary>Looks for the phone on Wi-Fi now; reports what it is doing through the callback and returns whether it connected.</summary>
    public Func<Action<string>, Task<bool>> FindPhoneOnWifi { get; init; } = _ => Task.FromResult(false);
    public Action SetUpFingerprint { get; init; } = () => { };
    public Action TurnOffFingerprint { get; init; } = () => { };
    public Func<bool> FingerprintIsSetUp { get; init; } = () => false;
    public Action<AudioRoute> SetSound { get; init; } = _ => { };
    public Action<QualityPreset> SetQuality { get; init; } = _ => { };
    /// <summary>Saves the settings and, if the phone window is open, reopens it so they apply.</summary>
    public Action ApplyToPhoneWindow { get; init; } = () => { };
    public Func<PhoneView?> Phone { get; init; } = () => null;
    public Func<bool> PhoneWindowOpen { get; init; } = () => false;
    /// <summary>The one next step when no phone is ready ("Tap Allow on the phone"); null when one is.</summary>
    public Func<string?> NextStep { get; init; } = () => null;
    public Func<SendEngine?> Send { get; init; } = () => null;
    /// <summary>The status, set-up notes and log the app keeps (shown on the Connection page).</summary>
    public MainWindow? Status { get; init; }
    public Func<DashboardWindow?> Dashboard { get; init; } = () => null;
    public Func<OsLiveWindow?> LiveViews { get; init; } = () => null;
    public Autostart Autostart { get; init; } = new();
    public DesktopShortcut Shortcut { get; init; } = DesktopShortcut.ForCurrentUser();
    public string? PreviewNotice { get; init; }
}

/// <summary>
/// The one window everything is reached from.
///
/// The problem: the app's features were spread over a tray menu and five separate windows, and several
/// choices could only be made by editing a settings file. Someone who had just installed it had no
/// obvious place to start.
///
/// How it is shaped, with "simple" as the rule that wins every argument:
///   - five destinations at the left, always named in words: Home, Send files, OS monitor, Connection, Settings;
///   - the top bar says in plain words how the phone is connected and always offers "Open phone";
///   - each page has one main action. Home is that action and little else;
///   - what an action did is said in the bar at the bottom, not in a pop-up;
///   - the dense, dark monitoring console is one page (OS monitor), not the face of the app.
///
/// The OS monitor's pages are the existing dashboard and live views. The concept pages are not part
/// of this window (they open only with the "--concepts" switch, in their own window). The pages are not
/// rewritten: each of those classes still builds its own content, and this window shows that content
/// as a page (see <see cref="Adopt"/>). Closing this window hides it; PhoneFusion keeps running in
/// the notification area.
/// </summary>
public partial class ShellWindow : Window
{
    public static readonly string[] PageIds = ["home", "send", "os", "connection", "settings"];
    private static readonly string[] PageNames = ["Home", "Send files", "OS monitor", "Connection", "Settings"];
    public static readonly string[] OsTabIds = ["dashboard", "scheduling", "parallel", "deadlock", "processes"];
    private static readonly string[] OsTabNames = ["Live dashboard", "Scheduling", "In parallel", "Deadlock", "Processes"];

    private readonly ShellServices _services;
    private readonly Dictionary<string, FrameworkElement> _pages = [];
    private readonly Dictionary<string, RadioButton> _nav = [], _osTabs = [];
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _clearFeedback = new() { Interval = TimeSpan.FromSeconds(10) };
    private Action? _refreshPage;
    private string _page = "", _osTab = "dashboard";

    // OS monitor: the two adopted contents, each made the first time its tab is opened.
    private readonly Grid _osBody = new();
    private FrameworkElement? _dashboardHost, _liveHost;

    public string CurrentPage => _page;
    public string CurrentOsTab => _osTab;

    public ShellWindow(ShellServices services)
    {
        _services = services;
        Theme.Apply(this);
        InitializeComponent();
        if (services.PreviewNotice is { } notice) { PreviewBanner.Visibility = Visibility.Visible; PreviewText.Text = "SAMPLE DATA. " + notice; }

        for (var i = 0; i < PageIds.Length; i++)
        {
            var id = PageIds[i];
            var button = new RadioButton { Content = PageNames[i], Style = (Style)FindResource("Nav"), GroupName = "pages" };
            button.Click += (_, _) => Navigate(id);
            _nav[id] = button;
            Nav.Children.Add(button);
        }
        _pages["home"] = BuildHome();
        _pages["send"] = BuildSend();
        _pages["os"] = BuildOs();
        _pages["connection"] = BuildConnection();
        _pages["settings"] = BuildSettings();
        foreach (var page in _pages.Values) { page.Visibility = Visibility.Collapsed; Pages.Children.Add(page); }

        _tick.Tick += (_, _) => { ShowState(); _refreshPage?.Invoke(); };
        _clearFeedback.Tick += (_, _) => { _clearFeedback.Stop(); FeedbackText.Text = "Ready."; FeedbackText.SetResourceReference(TextBlock.ForegroundProperty, "Ink2"); };
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) { ShowState(); _refreshPage?.Invoke(); _tick.Start(); } else _tick.Stop(); };
        Drop += (_, e) => { if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths) { Navigate("send"); AddFiles(paths); } };
        Navigate("home");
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
    }

    /// <summary>Shows one page; for the OS monitor, optionally one of its tabs.</summary>
    public void Navigate(string page, string? osTab = null)
    {
        if (!_pages.ContainsKey(page)) page = "home";
        if (page != "os" && _isFullView) SetFullView(false);
        _page = page;
        foreach (var (id, element) in _pages) element.Visibility = id == page ? Visibility.Visible : Visibility.Collapsed;
        _nav[page].IsChecked = true;
        _refreshPage = page switch { "home" => RefreshHome, "send" => RefreshSend, "connection" => RefreshConnection, _ => null };
        if (page == "settings") RefreshSettings(); // read once on arrival; the choices do not change behind the page
        if (page == "os") ShowOsTab(osTab ?? _osTab);
        _refreshPage?.Invoke();
    }

    /// <summary>Says what an action did, in the bar at the bottom of the window. A problem is written in the full ink and stays longer.</summary>
    public void Say(string message, bool problem = false)
    {
        FeedbackText.Text = message;
        FeedbackText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        FeedbackText.FontWeight = problem ? FontWeights.SemiBold : FontWeights.Normal;
        _clearFeedback.Stop();
        _clearFeedback.Interval = TimeSpan.FromSeconds(problem ? 20 : 10);
        _clearFeedback.Start();
    }

    // ---------- pieces every page is built from ----------

    private Brush Res(string key) => (Brush)FindResource(key);

    private TextBlock Heading(string text) => new() { Text = text, FontSize = 30, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };

    private TextBlock Quiet(string text, double size = 15) =>
        new() { Text = text, FontSize = size, Foreground = Res("Ink2"), TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.45 };

    private Button Primary(string text, Action act, bool large = false)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("Primary"), HorizontalAlignment = HorizontalAlignment.Left };
        if (large) { button.FontSize = 19; button.Padding = new Thickness(40, 16, 40, 16); }
        button.Click += (_, _) => act();
        return button;
    }

    private Button Secondary(string text, Action act)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("Secondary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 10, 0) };
        button.Click += (_, _) => act();
        return button;
    }

    private static FrameworkElement Page(UIElement content, double maxWidth = 820) =>
        new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border { Padding = new Thickness(48, 40, 48, 40), MaxWidth = maxWidth + 96, HorizontalAlignment = HorizontalAlignment.Left, Child = content },
        };

    // ---------- the top bar ----------

    private void OnOpenPhone(object sender, RoutedEventArgs e) => OpenPhone();

    private void OpenPhone()
    {
        if (_services.Phone() is null) { Say(_services.NextStep() ?? "No phone is connected yet. The Connection page says what to do.", problem: true); return; }
        if (_services.PhoneWindowOpen()) { Say("The phone window is already open. Look for the window called PhoneFusion on the taskbar."); return; }
        Say("Opening the phone window…");
        _services.OpenPhone();
    }

    private static string Describe(PhoneView phone) =>
        $"{phone.Model ?? "Your phone"} is connected over {phone.Transport}{(phone.Transport == "Wi-Fi" ? ", no cable needed" : "")}";

    private void ShowState()
    {
        var phone = _services.Phone();
        if (phone is not null)
        {
            StateDot.Fill = Res("Good"); StateDot.Stroke = Res("Good");
            StateText.Text = Describe(phone) + (_services.PhoneWindowOpen() ? " · phone window open" : "");
        }
        else
        {
            // Hollow, not just another colour, so "nothing connected" is told apart without relying on colour.
            StateDot.Fill = System.Windows.Media.Brushes.Transparent; StateDot.Stroke = Res("Ink2");
            StateText.Text = "No phone connected";
        }
    }

    // ---------- Home ----------

    private TextBlock _homeHeading = null!, _homeLine = null!, _homeHint = null!;
    private Button _homeMain = null!;
    private Panel _homeMore = null!;

    private FrameworkElement BuildHome()
    {
        var stack = new StackPanel();
        stack.Children.Add(_homeHeading = Heading(""));
        stack.Children.Add(_homeLine = Quiet("", 16));
        _homeMain = Primary("Open phone", HomeMain, large: true);
        _homeMain.Margin = new Thickness(0, 30, 0, 12);
        stack.Children.Add(_homeMain);
        stack.Children.Add(_homeHint = Quiet("Ctrl+Alt+P does the same from anywhere.", 13));

        _homeMore = new WrapPanel { Margin = new Thickness(0, 44, 0, 0) };
        _homeMore.Children.Add(Secondary("Send files", () => Navigate("send")));
        _homeMore.Children.Add(Secondary("Phone camera", () => { if (NeedPhone()) { Say("Opening the phone's back camera in a window…"); _services.OpenPhoneCamera("back"); } }));
        _homeMore.Children.Add(Secondary("Unlock phone", () => { if (NeedPhone()) { Say("Checking the phone's lock. If it is locked, Windows asks for your fingerprint."); _services.UnlockPhone(); } }));
        _homeMore.Children.Add(FindOnWifiButton());
        stack.Children.Add(_homeMore);
        return Page(stack);
    }

    /// <summary>
    /// "Find phone on Wi-Fi": for when the phone is on the network but PhoneFusion has not picked it up
    /// (its address changed, or the laptop moved to another network). One search at a time; what is
    /// happening and how it ended is shown in the bar at the bottom of the window.
    /// </summary>
    private Button FindOnWifiButton()
    {
        Button? button = null;
        button = Secondary("Find phone on Wi-Fi", async () =>
        {
            if (button is null || !button.IsEnabled) return;
            button.IsEnabled = false;
            Say("Looking for the phone on Wi-Fi\u2026");
            try
            {
                var found = await _services.FindPhoneOnWifi(message => Dispatcher.BeginInvoke(() => Say(message)));
                if (found) Say("The phone is connected over Wi-Fi.");
            }
            catch (Exception e) { Say($"The search could not finish: {e.Message}", problem: true); }
            finally { button.IsEnabled = true; }
        });
        return button;
    }

    private bool NeedPhone()
    {
        if (_services.Phone() is not null) return true;
        Say(_services.NextStep() ?? "No phone is connected yet. The Connection page says what to do.", problem: true);
        return false;
    }

    private void HomeMain()
    {
        if (_services.Phone() is null) Navigate("connection"); else OpenPhone();
    }

    private void RefreshHome()
    {
        var phone = _services.Phone();
        _homeHint.Visibility = phone is null ? Visibility.Collapsed : Visibility.Visible;
        if (phone is null)
        {
            _homeHeading.Text = "Connect your phone";
            _homeLine.Text = _services.NextStep() ?? "Plug the phone in with its cable. USB debugging must be switched on.";
            _homeMain.Content = "How to connect";
            _homeMain.IsEnabled = true;
            return;
        }
        var open = _services.PhoneWindowOpen();
        _homeHeading.Text = open ? "Your phone is open" : "Your phone is ready";
        _homeLine.Text = Describe(phone) + (phone.Android is { Length: > 0 } version ? $". Android {version}." : ".") +
                         (phone.Awake == false ? " Its screen is asleep; opening it wakes it." : "");
        _homeMain.Content = open ? "Phone window is open" : "Open phone";
        _homeMain.IsEnabled = !open;
    }

    // ---------- Send files ----------

    private StackPanel _sendList = null!;
    private TextBlock _sendSummary = null!;
    private Button _sendCancel = null!, _sendClear = null!;

    private FrameworkElement BuildSend()
    {
        var stack = new StackPanel();
        stack.Children.Add(Heading("Send files to your phone"));
        stack.Children.Add(Quiet("They arrive in the phone's Download folder, in a folder called PhoneFusion. You can also drop files anywhere on this window.", 15));
        var main = Primary("Choose files…", ChooseFiles, large: true);
        main.Margin = new Thickness(0, 26, 0, 30);
        stack.Children.Add(main);

        _sendSummary = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        stack.Children.Add(_sendSummary);
        stack.Children.Add(_sendList = new StackPanel());
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        row.Children.Add(_sendCancel = Secondary("Stop sending", () => { _services.Send()?.CancelAll(); Say("Stopping. Files that had not arrived are left out; nothing half-written stays on the phone."); }));
        row.Children.Add(_sendClear = Secondary("Clear the list", () => { _services.Send()?.ClearFinished(); RefreshSend(); }));
        stack.Children.Add(row);
        return Page(stack);
    }

    public void ChooseFiles()
    {
        if (_services.Send() is null) { Say("Files cannot be sent: the engine files were not found.", problem: true); return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Send files to the phone" };
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }

    /// <summary>Queues files and says what happened to them. Also used when files are dropped on the window.</summary>
    public void AddFiles(IReadOnlyList<string> paths)
    {
        if (_services.Send() is not { } send) { Say("Files cannot be sent: the engine files were not found.", problem: true); return; }
        var refused = send.Enqueue(paths);
        var queued = paths.Count - refused.Count;
        if (refused.Count > 0) Say($"{(queued > 0 ? $"{queued} added. " : "")}Not sent: {string.Join("; ", refused)}", problem: true);
        else if (_services.Phone() is null) Say($"{queued} {(queued == 1 ? "file" : "files")} added. They will go as soon as a phone is connected.");
        else Say($"{queued} {(queued == 1 ? "file" : "files")} added. Sending starts at once.");
        RefreshSend();
    }

    /// <summary>A file's state in plain words.</summary>
    internal static string DescribeFile(SendView item) => item.State switch
    {
        SendState.Queued => "waiting",
        SendState.Paused => $"waiting its turn, {Percent(item)} sent",
        SendState.Sending => $"sending, {Percent(item)}",
        SendState.Verifying => "checking that it arrived whole",
        SendState.Done => "arrived",
        SendState.Cancelled => "stopped",
        _ => "not sent: " + Telemetry.Scrub(item.Error ?? "unknown reason"),
    };

    private static string Percent(SendView item) => item.Size <= 0 ? "100%" : $"{Math.Clamp(item.BytesSent * 100 / item.Size, 0, 100)}%";

    private void RefreshSend()
    {
        var snapshot = _services.Send()?.Snapshot();
        var items = snapshot?.Items ?? [];
        var unfinished = items.Count(i => !i.Finished);
        _sendSummary.Text = items.Count == 0 ? "Nothing has been sent yet." : unfinished > 0 ? $"Sending: {unfinished} to go" : "All done";
        _sendCancel.Visibility = unfinished > 0 ? Visibility.Visible : Visibility.Collapsed;
        _sendClear.Visibility = unfinished == 0 && items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // One row for each file, newest first, at most twenty: a list that needs scrolling to find the file just added helps nobody.
        _sendList.Children.Clear();
        foreach (var item in items.Reverse().Take(20))
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            row.Children.Add(new TextBlock { Text = item.Name, FontSize = 14.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) });
            var size = new TextBlock { Text = Figures.Bytes(item.Size), FontSize = 13.5, Foreground = Res("Ink2"), TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 16, 0) };
            Grid.SetColumn(size, 1); row.Children.Add(size);
            var state = new StackPanel();
            state.Children.Add(new TextBlock { Text = DescribeFile(item), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, FontWeight = item.State == SendState.Failed ? FontWeights.SemiBold : FontWeights.Normal });
            if (item.State is SendState.Sending or SendState.Paused)
                state.Children.Add(new System.Windows.Controls.ProgressBar { Height = 4, Margin = new Thickness(0, 4, 0, 0), Maximum = Math.Max(1, item.Size), Value = item.BytesSent, Foreground = Res("Series1"), Background = Res("Grid"), BorderThickness = new Thickness(0) });
            Grid.SetColumn(state, 2); row.Children.Add(state);
            _sendList.Children.Add(row);
        }
        if (items.Count > 20) _sendList.Children.Add(Quiet($"and {items.Count - 20} earlier ones", 13));
    }

    // ---------- OS monitor ----------

    private FrameworkElement BuildOs()
    {
        var dock = new DockPanel();
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 6, 20, 0) };
        for (var i = 0; i < OsTabIds.Length; i++)
        {
            var id = OsTabIds[i];
            var tab = new RadioButton { Content = OsTabNames[i], Style = (Style)FindResource("Tab"), GroupName = "os" };
            tab.Click += (_, _) => ShowOsTab(id);
            _osTabs[id] = tab;
            tabs.Children.Add(tab);
        }
        // The monitor is the page that gets projected: one button gives it the whole window.
        _fullView = Secondary("Full view", () => SetFullView(!_isFullView));
        _fullView.Margin = new Thickness(0, 6, 20, 6);
        _fullView.ToolTip = "Hides the list at the left and the bars, so the monitor fills the window. Esc brings them back.";
        var tabRow = new DockPanel();
        DockPanel.SetDock(_fullView, Dock.Right);
        tabRow.Children.Add(_fullView);
        tabRow.Children.Add(tabs);
        var strip = new Border { Child = tabRow, BorderThickness = new Thickness(0, 0, 0, 1) };
        strip.SetResourceReference(Border.BorderBrushProperty, "Grid");
        DockPanel.SetDock(strip, Dock.Top);
        dock.Children.Add(strip);
        dock.Children.Add(_osBody);
        return dock;
    }

    /// <summary>
    /// Takes the content out of one of the existing windows and returns it wrapped for showing as a page.
    ///
    /// The problem: the dashboard and the live views are each a window class that
    /// builds its own content, with years of behaviour behind it. Copying that into pages would mean
    /// two of everything. A window's content is one element, though, and an element can be moved. So
    /// the window object stays alive, never shown, still owning its timers and its handlers, and its
    /// content is shown here. The wrapper carries the window's colours and text settings, which the
    /// content used to inherit from the window around it. Each of those classes starts and stops its
    /// timers on the visibility of its content, so a page that is not in front does no work.
    /// </summary>
    private static FrameworkElement Adopt(Window window, FrameworkElement content, Brush? background = null)
    {
        if (ReferenceEquals(window.Content, content)) window.Content = null;
        var host = new Border { Child = content };
        host.Resources.MergedDictionaries.Add(window.Resources);
        if (background is not null) host.Background = background; else host.SetResourceReference(Border.BackgroundProperty, "Page");
        TextElement.SetFontSize(host, 12);
        TextElement.SetFontFamily(host, window.FontFamily);
        return host;
    }

    private Button _fullView = null!;
    private bool _isFullView;

    /// <summary>Gives the OS monitor the whole window, or gives the window its list and bars back.</summary>
    public void SetFullView(bool on)
    {
        _isFullView = on;
        var chrome = on ? Visibility.Collapsed : Visibility.Visible;
        Rail.Visibility = chrome; TopBar.Visibility = chrome; FeedbackBar.Visibility = chrome;
        _fullView.Content = on ? "Exit full view" : "Full view";
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == System.Windows.Input.Key.Escape && _isFullView) { SetFullView(false); e.Handled = true; }
    }

    private void ShowOsTab(string tab)
    {
        if (Array.IndexOf(OsTabIds, tab) < 0) tab = "dashboard";
        _osTab = tab;
        _osTabs[tab].IsChecked = true;
        FrameworkElement? wanted;
        if (tab == "dashboard")
        {
            if (_dashboardHost is null && _services.Dashboard() is { } dashboard) _osBody.Children.Add(_dashboardHost = Adopt(dashboard, dashboard.View, Con.Bg));
            wanted = _dashboardHost;
        }
        else
        {
            var live = _services.LiveViews();
            if (_liveHost is null && live is not null)
            {
                live.HideOwnTabs(); // this window's row of tabs stands in for them
                _osBody.Children.Add(_liveHost = Adopt(live, live.Root));
                // The guided tour and the tests move between the views by themselves: the row follows.
                live.TabChanged += shown => { if (_osTab != "dashboard" && _osTabs.TryGetValue(shown, out var button)) { _osTab = shown; button.IsChecked = true; } };
            }
            if (live is not null && live.CurrentTab != tab) live.Show(tab);
            wanted = _liveHost;
        }
        foreach (FrameworkElement child in _osBody.Children) child.Visibility = ReferenceEquals(child, wanted) ? Visibility.Visible : Visibility.Collapsed;
        if (wanted is null) Say("This view is not available: the engine files were not found.", problem: true);
    }

    // ---------- Connection ----------

    private TextBlock _connectionHeading = null!, _connectionNotes = null!;
    private Border _connectionNotesBox = null!;

    private FrameworkElement BuildConnection()
    {
        var dock = new DockPanel { Margin = new Thickness(48, 40, 48, 28) };
        var top = new StackPanel();
        top.Children.Add(_connectionHeading = Heading(""));
        _connectionNotes = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        _connectionNotesBox = new Border { Child = new ScrollViewer { MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _connectionNotes }, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 10, 0, 0) };
        _connectionNotesBox.SetResourceReference(Border.BorderBrushProperty, "Ink");
        _connectionNotesBox.SetResourceReference(Border.BackgroundProperty, "Surface");
        top.Children.Add(_connectionNotesBox);
        var find = FindOnWifiButton();
        find.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        find.Margin = new Thickness(0, 16, 0, 0);
        top.Children.Add(find);
        var label = new TextBlock { Text = "What PhoneFusion has been doing", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 26, 0, 8) };
        top.Children.Add(label);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        var log = new System.Windows.Controls.ListBox { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5, BorderThickness = new Thickness(1) };
        log.SetResourceReference(BackgroundProperty, "Surface");
        log.SetResourceReference(ForegroundProperty, "Ink");
        log.SetResourceReference(BorderBrushProperty, "Grid");
        System.Windows.Automation.AutomationProperties.SetName(log, "Activity log");
        if (_services.Status is { } status)
        {
            log.ItemsSource = status.LogLines;
            status.Changed += () => { if (_page == "connection") RefreshConnection(); if (_page == "home") RefreshHome(); };
            // Keep the newest line in view while the page is the one in front.
            ((System.Collections.Specialized.INotifyCollectionChanged)status.LogLines).CollectionChanged += (_, _) =>
            {
                if (_page == "connection" && IsVisible && log.Items.Count > 0) log.ScrollIntoView(log.Items[^1]);
            };
        }
        dock.Children.Add(log);
        return dock;
    }

    private void RefreshConnection()
    {
        var phone = _services.Phone();
        // With no phone, the app's own status line is the heading when it says more than "nothing yet".
        var status = _services.Status?.DeviceStatusText;
        _connectionHeading.Text = phone is not null ? Describe(phone) : status is null or "Starting…" ? "No phone connected" : status;
        var notes = _services.Status?.SetupNotes;
        _connectionNotes.Text = notes ?? (phone is null ? "Plug the phone in with its cable and switch on USB debugging in the phone's developer options. Then tap Allow on the phone when it asks." : "");
        _connectionNotesBox.Visibility = _connectionNotes.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- Settings ----------

    private readonly List<Action> _settingReaders = [];

    /// <summary>The policies in words anyone can follow; the key is the engine's.</summary>
    private static readonly (string Key, string Words)[] Orders =
    [
        ("srtf", "Least left to send goes first (recommended)"),
        ("fcfs", "In the order you added them"),
        ("sjf", "Smallest file first"),
        ("rr", "Take turns, a little of each"),
        ("priority", "Most urgent first"),
        ("ljf", "Largest file first"),
        ("lrtf", "Most left to send goes first"),
    ];

    private FrameworkElement BuildSettings()
    {
        var settings = _services.Settings;
        var stack = new StackPanel();
        stack.Children.Add(Heading("Settings"));
        stack.Children.Add(Quiet("Changes are saved as you make them.", 15));

        string? group = null;
        foreach (var entry in SettingsCatalogue.All)
        {
            if (entry.Group != group)
            {
                group = entry.Group;
                stack.Children.Add(new TextBlock { Text = group, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 34, 0, 4) });
                if (group == SettingsCatalogue.Experimental) stack.Children.Add(Quiet("Not finished. Leave these off unless you want to try them.", 13.5));
            }
            var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var words = new StackPanel { Margin = new Thickness(0, 0, 28, 0) };
            words.Children.Add(new TextBlock { Text = entry.Title, FontSize = 15.5, TextWrapping = TextWrapping.Wrap });
            words.Children.Add(Quiet(entry.Explanation, 13.5));
            if (SettingsCatalogue.AppliesNote(entry.Applies) is { Length: > 0 } note) words.Children.Add(new TextBlock { Text = note, FontSize = 12.5, Foreground = Res("Ink2"), FontStyle = FontStyles.Italic, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(words);
            var control = ControlFor(entry, settings);
            control.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(control, entry.Title);
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            stack.Children.Add(row);
        }
        return Page(stack, 760);
    }

    private void Saved(SettingEntry entry, string what)
    {
        var note = SettingsCatalogue.AppliesNote(entry.Applies);
        Say($"Saved: {what}." + (note.Length > 0 ? " " + note : ""));
    }

    private FrameworkElement Toggle(SettingEntry entry, Func<bool> read, Action<bool> write)
    {
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = read() };
        var reading = false;
        box.Click += (_, _) =>
        {
            if (reading) return;
            try { write(box.IsChecked == true); Saved(entry, $"{entry.Title.ToLowerInvariant()} is {(box.IsChecked == true ? "on" : "off")}"); }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException or InvalidOperationException)
            {
                Say($"That could not be changed: {e.Message}", problem: true);
            }
            reading = true; box.IsChecked = read(); reading = false; // show what is true now, whether or not the change took
        };
        _settingReaders.Add(() => { reading = true; box.IsChecked = read(); reading = false; });
        return box;
    }

    private FrameworkElement Choice(SettingEntry entry, IReadOnlyList<string> labels, Func<int> read, Action<int> write)
    {
        var box = new ComboBox { ItemsSource = labels, SelectedIndex = read(), MinWidth = 250, FontSize = 14, Padding = new Thickness(10, 6, 10, 6) };
        var reading = false;
        box.SelectionChanged += (_, _) =>
        {
            if (reading || box.SelectedIndex < 0) return;
            write(box.SelectedIndex);
            Saved(entry, $"{entry.Title.ToLowerInvariant()}: {labels[box.SelectedIndex]}");
        };
        _settingReaders.Add(() => { if (box.IsDropDownOpen) return; reading = true; box.SelectedIndex = read(); reading = false; });
        return box;
    }

    private FrameworkElement ControlFor(SettingEntry entry, Settings s)
    {
        var program = Environment.ProcessPath ?? "";
        switch (entry.Key)
        {
            case "sound":
                AudioRoute[] routes = [AudioRoute.Laptop, AudioRoute.Phone, AudioRoute.Both];
                return Choice(entry, ["This laptop's speakers", "The phone's own speaker", "Both (Android 13 and later)"],
                    () => Array.IndexOf(routes, s.Sound), i => _services.SetSound(routes[i]));
            case "quality":
                var presets = QualityPreset.All;
                return Choice(entry, presets.Select(p => p.Name).ToList(),
                    () => presets.ToList().IndexOf(QualityPreset.ByName(s.Quality)), i => _services.SetQuality(presets[i]));
            case "screen-dark": return Toggle(entry, () => s.KeepPhoneScreenOff, v => { s.KeepPhoneScreenOff = v; s.Save(); });
            case "click-ring": return Toggle(entry, () => s.InstantTouchFeedback, v => { s.InstantTouchFeedback = v; s.Save(); });
            case "wireless": return Toggle(entry, () => s.Wireless, v => { s.Wireless = v; s.Save(); });
            case "lighter-wifi": return Toggle(entry, () => s.LighterOverWifi, v => { s.LighterOverWifi = v; _services.ApplyToPhoneWindow(); });
            case "swipes": return Toggle(entry, () => s.TouchpadSwipes, v => { s.TouchpadSwipes = v; s.Save(); });
            case "yield": return Toggle(entry, () => s.TransfersYieldToPhoneWindow, v => { s.TransfersYieldToPhoneWindow = v; s.Save(); });
            case "calls": return Toggle(entry, () => s.CallsThroughLaptop, v => { s.CallsThroughLaptop = v; s.Save(); });
            case "autostart":
                // Windows is asked each time, so the switch always shows what will happen at the next sign-in.
                return Toggle(entry, () => program.Length > 0 && _services.Autostart.IsEnabledFor(program),
                    v => { if (program.Length == 0) throw new InvalidOperationException("the program's own path is not known"); if (v) _services.Autostart.Enable(program); else _services.Autostart.Disable(); });
            case "policy":
                return Choice(entry, Orders.Select(o => o.Words).ToList(),
                    () => Math.Max(0, Array.FindIndex(Orders, o => o.Key == (_services.Send()?.PolicyKey ?? s.TransferPolicy))),
                    i => { if (_services.Send() is { } send) send.SetPolicy(Orders[i].Key); else { s.TransferPolicy = Orders[i].Key; s.Save(); } });
            case "fingerprint":
            {
                var button = Secondary("", () => { });
                button.Margin = new Thickness(0);
                void Label() => button.Content = _services.FingerprintIsSetUp() ? "Turn off and forget the PIN" : "Set up…";
                button.Click += (_, _) =>
                {
                    if (_services.FingerprintIsSetUp()) { _services.TurnOffFingerprint(); Say("Fingerprint unlock is being turned off and the saved PIN erased."); }
                    else if (NeedPhone()) { Say("A small window asks for the phone's PIN once; Windows Hello then guards it."); _services.SetUpFingerprint(); }
                };
                Label();
                _settingReaders.Add(Label);
                return button;
            }
            case "shortcut":
            {
                var button = Secondary("", () => { });
                button.Margin = new Thickness(0);
                void Label() => button.Content = _services.Shortcut.Exists ? "Remove the shortcut" : "Create a shortcut";
                button.Click += (_, _) =>
                {
                    try
                    {
                        if (_services.Shortcut.Exists) { _services.Shortcut.Remove(); Say("The desktop shortcut was removed."); }
                        else if (program.Length == 0) Say("The shortcut could not be made: the program's own path is not known.", problem: true);
                        else { _services.Shortcut.Create(program); Say("A PhoneFusion shortcut is now on your desktop."); }
                    }
                    catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
                    {
                        Say($"The shortcut could not be changed: {e.Message}", problem: true);
                    }
                    Label();
                };
                Label();
                _settingReaders.Add(Label);
                return button;
            }
            default:
                // A line in the list with nothing to change it would be a broken promise: fail at once, in testing.
                throw new InvalidOperationException($"The settings page has no control for '{entry.Key}'.");
        }
    }

    /// <summary>Re-reads every control from the real setting, so the page cannot show a stale choice.</summary>
    private void RefreshSettings()
    {
        foreach (var read in _settingReaders) read();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
