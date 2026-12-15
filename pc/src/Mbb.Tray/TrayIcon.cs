using System.Drawing;
using System.Windows.Forms;

namespace Mbb.Tray;

internal enum LinkStatus { Connecting, Connected, Disconnected }

/// <summary>Notification-area icon showing the connection state, with a small menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _speedMenu;

    /// <summary>Phone pixels per PC pixel offered in the menu and the window; 1 = the same as on the PC.</summary>
    internal static readonly double[] Speeds = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0];

    internal static string SpeedLabel(double speed) => speed == 1.0 ? "1×  (PC ile aynı)" : $"{speed:0.##}×";

    public TrayIcon(Action open, Action backToPc, Action reconnect, Action exit, double pointerSpeed, Action<double> setPointerSpeed)
    {
        var menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Aç", null, (_, _) => open());
        openItem.Font = new Font(openItem.Font, FontStyle.Bold); // the default action, as on double-click
        menu.Items.Add(openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("PC'ye dön  (Ctrl+Alt+Home)", null, (_, _) => backToPc());
        menu.Items.Add("Yeniden bağlan", null, (_, _) => reconnect());
        _speedMenu = SpeedMenu(pointerSpeed, setPointerSpeed);
        menu.Items.Add(_speedMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
        SetStatus(LinkStatus.Connecting);
    }

    /// <summary>The app icon at the size the notification area draws, so Windows does not scale a larger one down.</summary>
    private static Icon LoadIcon()
    {
        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    private static ToolStripMenuItem SpeedMenu(double current, Action<double> set)
    {
        var menu = new ToolStripMenuItem("Telefonda imleç hızı");
        foreach (var speed in Speeds)
        {
            var item = new ToolStripMenuItem(SpeedLabel(speed)) { Checked = Math.Abs(speed - current) < 0.001, Tag = speed };
            item.Click += (_, _) => set(speed); // the app calls ShowSpeed back
            menu.DropDownItems.Add(item);
        }
        return menu;
    }

    /// <summary>Ticks <paramref name="speed"/> in the menu (it may have been chosen in the window).</summary>
    public void ShowSpeed(double speed)
    {
        foreach (ToolStripMenuItem item in _speedMenu.DropDownItems)
            item.Checked = Math.Abs((double)item.Tag! - speed) < 0.001;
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
