using System.Windows;
using PhoneFusion.Core.Security;

namespace PhoneFusion.App;

/// <summary>Asks for the phone's PIN once and stores it behind Windows Hello.</summary>
public partial class PinSetupWindow : Window
{
    private readonly Func<string, Task<bool>> _store;

    /// <param name="store">Stores the PIN; returns false if the Windows Hello check was cancelled.</param>
    public PinSetupWindow(Func<string, Task<bool>> store)
    {
        InitializeComponent();
        _store = store;
        Loaded += (_, _) => Pin.Focus();
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (!PinVault.IsValidPin(Pin.Password))
        {
            Message.Text = "Enter the phone's PIN: 4 to 16 digits. Patterns and passwords are not supported.";
            return;
        }
        SaveButton.IsEnabled = false;
        Message.Text = "";
        try
        {
            if (await _store(Pin.Password)) { DialogResult = true; return; }
            Message.Text = "Windows Hello was cancelled or is not set up. Nothing was saved.";
        }
        catch (Exception error) { Message.Text = $"Could not save: {error.Message}"; }
        finally { Pin.Clear(); SaveButton.IsEnabled = true; }
    }
}
