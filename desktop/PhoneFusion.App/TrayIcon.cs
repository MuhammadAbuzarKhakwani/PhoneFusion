using System.Drawing;
using System.Windows.Forms;

namespace PhoneFusion.App;

/// <summary>The notification-area icon: the one place everything is reachable from.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIcon(Action openPhone, Action showStatus, Action exit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open phone\tCtrl+Alt+P", null, (_, _) => openPhone());
        menu.Items.Add("Status and log", null, (_, _) => showStatus());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit PhoneFusion", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PhoneFusion",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) openPhone(); };
    }

    public void Notify(string message) => _icon.ShowBalloonTip(4000, "PhoneFusion", message, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
