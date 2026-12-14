using System.Runtime.InteropServices;
using System.Windows.Interop;
using WpfClipboard = System.Windows.Clipboard;

namespace Mbb.Tray;

/// <summary>
/// Tells when the Windows clipboard changes (WM_CLIPBOARDUPDATE to a message-only window), and reads or writes
/// its text. Windows lets one process open the clipboard at a time, so a busy clipboard is retried briefly.
/// Create and use on the UI thread.
/// </summary>
internal sealed class ClipboardWatcher : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private const int HwndMessage = -3;
    private const int Tries = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(30);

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

    /// <summary>The clipboard's text, or null when it holds no text or stays busy.</summary>
    public static string? ReadText() =>
        Retry(() => WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null);

    public static void WriteText(string text) =>
        Retry<object?>(() => { WpfClipboard.SetDataObject(text, copy: true); return null; });

    private static T? Retry<T>(Func<T> action)
    {
        for (var i = 1; ; i++)
        {
            try { return action(); }
            catch (COMException) when (i < Tries) { Thread.Sleep(Pause); }
            catch (COMException) { return default; } // another app keeps it open; skip this change
        }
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
