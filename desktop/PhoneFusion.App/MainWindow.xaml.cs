using System.ComponentModel;
using System.Windows;

namespace PhoneFusion.App;

/// <summary>Status and supervisor log. Closing it only hides it; PhoneFusion keeps running in the tray.</summary>
public partial class MainWindow : Window
{
    private const int MaxLines = 2000;

    public event Action? OpenPhoneRequested;

    public MainWindow() => InitializeComponent();

    public void SetDeviceStatus(string text) => Dispatcher.BeginInvoke(() => DeviceStatus.Text = text);

    public void AddLog(string source, string line) => Dispatcher.BeginInvoke(() =>
    {
        LogList.Items.Add($"{DateTime.Now:HH:mm:ss}  {source,-10}  {line}");
        while (LogList.Items.Count > MaxLines) LogList.Items.RemoveAt(0);
        LogList.ScrollIntoView(LogList.Items[^1]);
    });

    private void OnOpenPhone(object sender, RoutedEventArgs e) => OpenPhoneRequested?.Invoke();

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
