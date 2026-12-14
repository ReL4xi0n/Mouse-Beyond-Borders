using System.Runtime.InteropServices;
using System.Windows.Interop;
using WpfClipboard = System.Windows.Clipboard;

namespace Mbb.Tray;

/// <summary>
/// Tells when the Windows clipboard changes (WM_CLIPBOARDUPDATE to a message-only window), and reads or writes
/// its text. Windows lets one process open the clipboard at a time; WPF already retries a busy clipboard for
/// about a second, so a clipboard still busy after that is skipped. Create and use on the UI thread.
/// </summary>
internal sealed class ClipboardWatcher : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private const int HwndMessage = -3;
    /// <summary>Set by password managers: the copy must not be watched, kept in history or synced.</summary>
    private const string Exclude = "ExcludeClipboardContentFromMonitorProcessing";
    private const string HistoryAllowed = "CanIncludeInClipboardHistory";

    private readonly HwndSource _window;

    /// <summary>Raised on the UI thread after the clipboard changed (also after our own writes).</summary>
    public event Action? Changed;

    public ClipboardWatcher()
    {
        _window = new HwndSource(new HwndSourceParameters("MouseBeyondBorders.Clipboard")
        {
            ParentWindow = new IntPtr(HwndMessage),
            WindowStyle = 0,
        });
        _window.AddHook(WndProc);
        if (!AddClipboardFormatListener(_window.Handle))
            throw new InvalidOperationException($"clipboard listener refused (error {Marshal.GetLastWin32Error()})");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate)
        {
            handled = true;
            Changed?.Invoke();
        }
        return IntPtr.Zero;
    }

    /// <summary>The clipboard's text, or null when it holds no text, is marked sensitive, or stays busy.</summary>
    public static string? ReadText()
    {
        try
        {
            var data = WpfClipboard.GetDataObject();
            if (data is null || !data.GetDataPresent(System.Windows.DataFormats.UnicodeText)) return null;
            if (IsSensitive(data)) return null;
            return data.GetData(System.Windows.DataFormats.UnicodeText) as string;
        }
        catch (COMException) { return null; } // another app keeps it open; skip this change
        catch (ExternalException) { return null; }
    }

    private static bool IsSensitive(System.Windows.IDataObject data)
    {
        if (data.GetDataPresent(Exclude)) return true;
        // A DWORD 0 means "keep out of clipboard history": a password, for instance.
        return data.GetDataPresent(HistoryAllowed)
               && data.GetData(HistoryAllowed) is System.IO.MemoryStream { Length: >= 4 } s
               && BitConverter.ToInt32(s.ToArray(), 0) == 0;
    }

    public static void WriteText(string text)
    {
        try { WpfClipboard.SetDataObject(text, copy: true); }
        catch (ExternalException) { /* busy for over a second: this one text is not synced */ }
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(_window.Handle);
        _window.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
