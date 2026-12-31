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
    void Exit();
}

/// <summary>The notification-area icon: the one place everything is reachable from.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Dictionary<AudioRoute, ToolStripMenuItem> _sound = [];
    private readonly Dictionary<string, ToolStripMenuItem> _quality = [];

    public TrayIcon(ITrayActions actions, Settings settings)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open phone\tCtrl+Alt+P", null, (_, _) => actions.OpenPhone());
        menu.Items.Add("Dashboard", null, (_, _) => actions.ShowDashboard());
        menu.Items.Add("Send files to phone…", null, (_, _) => actions.SendFiles());
        menu.Items.Add("OS live views", null, (_, _) => actions.ShowOsLive());
        menu.Items.Add("OS concepts", null, (_, _) => actions.ShowConcepts());

        var camera = new ToolStripMenuItem("Camera");
        camera.DropDownItems.Add("Phone camera, back", null, (_, _) => actions.OpenPhoneCamera("back"));
        camera.DropDownItems.Add("Phone camera, front", null, (_, _) => actions.OpenPhoneCamera("front"));
        camera.DropDownItems.Add(new ToolStripSeparator());
        camera.DropDownItems.Add("Laptop camera", null, (_, _) => actions.OpenLaptopCamera());
        menu.Items.Add(camera);

        var sound = new ToolStripMenuItem("Sound plays on");
        foreach (var (route, label) in new[]
                 {
                     (AudioRoute.Laptop, "Laptop speakers"),
                     (AudioRoute.Phone, "Phone speaker"),
                     (AudioRoute.Both, "Both (Android 13 and later)"),
                 })
        {
            var item = new ToolStripMenuItem(label, null, (_, _) => actions.SetSound(route));
            _sound[route] = item;
            sound.DropDownItems.Add(item);
        }
        menu.Items.Add(sound);

        var quality = new ToolStripMenuItem("Quality");
        foreach (var preset in QualityPreset.All)
        {
            var item = new ToolStripMenuItem(preset.Name, null, (_, _) => actions.SetQuality(preset)) { ToolTipText = preset.Description };
            _quality[preset.Name] = item;
            quality.DropDownItems.Add(item);
        }
        menu.Items.Add(quality);

        var unlock = new ToolStripMenuItem("Fingerprint unlock");
        unlock.DropDownItems.Add("Unlock phone now", null, (_, _) => actions.UnlockPhone());
        unlock.DropDownItems.Add("Set up or change PIN…", null, (_, _) => actions.SetUpFingerprintUnlock());
        unlock.DropDownItems.Add("Turn off and forget PIN", null, (_, _) => actions.TurnOffFingerprintUnlock());
        menu.Items.Add(unlock);

        // Start with Windows: off unless ticked. The tick is read back from Windows after every click, so
        // it always shows what will happen at the next sign-in (see Autostart).
        var autostart = new PhoneFusion.Core.Setup.Autostart();
        var program = Environment.ProcessPath ?? "";
        var startup = new ToolStripMenuItem("Start with Windows") { Checked = autostart.IsEnabledFor(program), Enabled = program.Length > 0 };
        startup.Click += (_, _) =>
        {
            try { if (autostart.IsEnabledFor(program)) autostart.Disable(); else autostart.Enable(program); }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { /* the tick below shows it did not change */ }
            startup.Checked = autostart.IsEnabledFor(program);
        };
        menu.Items.Add(startup);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Status and log", null, (_, _) => actions.ShowStatus());
        menu.Items.Add("Exit PhoneFusion", null, (_, _) => actions.Exit());

        _icon = new NotifyIcon { Icon = SystemIcons.Application, Text = "PhoneFusion", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) actions.OpenPhone(); };
        ShowChoices(settings);
    }

    /// <summary>Ticks the current sound and quality choices.</summary>
    public void ShowChoices(Settings settings)
    {
        foreach (var (route, item) in _sound) item.Checked = route == settings.Sound;
        foreach (var (name, item) in _quality) item.Checked = name == QualityPreset.ByName(settings.Quality).Name;
    }

    public void Notify(string message) => _icon.ShowBalloonTip(4000, "PhoneFusion", message, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
