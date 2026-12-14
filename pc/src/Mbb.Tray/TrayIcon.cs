using System.Drawing;
using System.Windows.Forms;

namespace Mbb.Tray;

internal enum LinkStatus { Connecting, Connected, Disconnected }

/// <summary>Notification-area icon showing the connection state, with a small menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    /// <summary>Phone pixels per PC pixel offered in the menu; 1 = the same as on the PC.</summary>
    private static readonly double[] Speeds = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0];

    public TrayIcon(Action backToPc, Action reconnect, Action exit, double pointerSpeed, Action<double> setPointerSpeed)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("PC'ye dön  (Ctrl+Alt+Home)", null, (_, _) => backToPc());
        menu.Items.Add("Yeniden bağlan", null, (_, _) => reconnect());
        menu.Items.Add(SpeedMenu(pointerSpeed, setPointerSpeed));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true,
        };
        SetStatus(LinkStatus.Connecting);
    }

    private static ToolStripMenuItem SpeedMenu(double current, Action<double> set)
    {
        var menu = new ToolStripMenuItem("Telefonda imleç hızı");
        foreach (var speed in Speeds)
        {
            var label = speed == 1.0 ? "1×  (PC ile aynı)" : $"{speed:0.##}×";
            var item = new ToolStripMenuItem(label) { Checked = Math.Abs(speed - current) < 0.001 };
            item.Click += (_, _) =>
            {
                foreach (ToolStripMenuItem other in menu.DropDownItems) other.Checked = other == item;
                set(speed);
            };
            menu.DropDownItems.Add(item);
        }
        return menu;
    }

    public void SetStatus(LinkStatus status, string? detail = null)
    {
        var text = status switch
        {
            LinkStatus.Connected => "Mouse Beyond Borders: bağlı",
            LinkStatus.Connecting => "Mouse Beyond Borders: bağlanıyor…",
            _ => "Mouse Beyond Borders: bağlantı yok",
        };
        // NotifyIcon.Text is limited to 127 characters.
        _icon.Text = (detail is null ? text : $"{text}\n{detail}") is var t && t.Length > 127 ? t[..127] : t;
    }

    public void Notify(string title, string message) =>
        _icon.ShowBalloonTip(5000, title, message, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
