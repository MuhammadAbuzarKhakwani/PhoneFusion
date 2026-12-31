using System.ComponentModel;
using System.Windows;

namespace PhoneFusion.App;

/// <summary>Status and supervisor log. Closing it only hides it; PhoneFusion keeps running in the tray.</summary>
public partial class MainWindow : Window
{
    private const int MaxLines = 2000;

    public event Action? OpenPhoneRequested;

    public MainWindow() => InitializeComponent();

    /// <summary>The same three things the main window's Connection page shows: it reads them from here.</summary>
    public string DeviceStatusText { get; private set; } = "Starting…";
    public string? SetupNotes { get; private set; }
    public System.Collections.IEnumerable LogLines => LogList.Items;
    public event Action? Changed;
    /// <summary>
    /// The phone's serial numbers. They, and any network address, are left out of what is shown in the
    /// window, which may be on a projector; the log file on disk keeps every line whole.
    /// </summary>
    public Func<IEnumerable<string?>>? Secrets { get; set; }
    private string Shown(string text) => PhoneFusion.Core.Concepts.Telemetry.Scrub(text, Secrets?.Invoke());

    public void SetDeviceStatus(string text) => Dispatcher.BeginInvoke(() => { text = Shown(text); DeviceStatus.Text = text; DeviceStatusText = text; Changed?.Invoke(); });

    public void AddLog(string source, string line) => Dispatcher.BeginInvoke(() =>
    {
        LogList.Items.Add($"{DateTime.Now:HH:mm:ss}  {source,-10}  {Shown(line)}");
        while (LogList.Items.Count > MaxLines) LogList.Items.RemoveAt(0);
        LogList.ScrollIntoView(LogList.Items[^1]);
    });

    /// <summary>Shows what the start-up checks found, or hides the panel when given nothing.</summary>
    public void SetSetupNotes(string? text) => Dispatcher.BeginInvoke(() =>
    {
        SetupText.Text = text ?? "";
        SetupPanel.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        SetupNotes = string.IsNullOrEmpty(text) ? null : text;
        Changed?.Invoke();
    });

    private void OnOpenPhone(object sender, RoutedEventArgs e) => OpenPhoneRequested?.Invoke();

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
