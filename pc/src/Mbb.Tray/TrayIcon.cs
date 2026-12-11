using System.Drawing;
using System.Windows.Forms;

namespace Mbb.Tray;

internal enum LinkStatus { Connecting, Connected, Disconnected }

/// <summary>Notification-area icon showing the connection state, with a small menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIcon(Action backToPc, Action reconnect, Action exit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("PC'ye dön  (Ctrl+Alt+Home)", null, (_, _) => backToPc());
        menu.Items.Add("Yeniden bağlan", null, (_, _) => reconnect());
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
