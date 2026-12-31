using System.Drawing;
using System.Windows.Forms;
using PhoneFusion.Core.Engine;

namespace PhoneFusion.App;

/// <summary>What the tray menu can ask the app to do.</summary>
public interface ITrayActions
{
    void OpenPhone();
    void OpenPhoneCamera(string facing);
    void OpenLaptopCamera();
    void SetSound(AudioRoute route);
    void SetQuality(QualityPreset preset);
    void UnlockPhone();
    void SetUpFingerprintUnlock();
    void TurnOffFingerprintUnlock();
    void ShowDashboard();
    void ShowConcepts();
    void SendFiles();
    void ShowOsLive();
    void ShowStatus();
    void ShowShell(string page = "home", string? osTab = null);
    void Exit();
}

/// <summary>The notification-area icon: a way back to the main window, and the few actions worth having one click away.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIcon(ITrayActions actions)
    {
        // A short menu: the main window, the two things done most often, the cameras and the way out.
        // Everything else (sound, quality, fingerprint unlock, start with Windows, the OS views, the
        // status and log) is in the main window, where it is explained.
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open PhoneFusion", null, (_, _) => actions.ShowShell());
        menu.Items.Add("Open phone\tCtrl+Alt+P", null, (_, _) => actions.OpenPhone());
        menu.Items.Add("Send files to phone…", null, (_, _) => actions.SendFiles());

        var camera = new ToolStripMenuItem("Camera");
        camera.DropDownItems.Add("Phone camera, back", null, (_, _) => actions.OpenPhoneCamera("back"));
        camera.DropDownItems.Add("Phone camera, front", null, (_, _) => actions.OpenPhoneCamera("front"));
        camera.DropDownItems.Add(new ToolStripSeparator());
        camera.DropDownItems.Add("Laptop camera", null, (_, _) => actions.OpenLaptopCamera());
        menu.Items.Add(camera);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit PhoneFusion", null, (_, _) => actions.Exit());

        _icon = new NotifyIcon { Icon = SystemIcons.Application, Text = "PhoneFusion", ContextMenuStrip = menu, Visible = true };
        // A click or a double click on the icon opens the main window.
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) actions.ShowShell(); };
    }

    public void Notify(string message) => _icon.ShowBalloonTip(4000, "PhoneFusion", message, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
