using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Mbb.Tray.Hooks;

namespace Mbb.Tray;

/// <summary>
/// A borderless window on top of everything that stays out of other apps' way: it never takes the focus, is not in
/// the taskbar or Alt+Tab, and with clickThrough the mouse works on whatever is under it.
/// </summary>
internal sealed class OverlayWindow : Window
{
    private readonly nint _handle;

    public OverlayWindow(FrameworkElement content, bool clickThrough)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Width, Height) = (1, 1);
        Content = content;

        _handle = new WindowInteropHelper(this).EnsureHandle();
        var style = Native.GetWindowLongPtrW(_handle, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        if (clickThrough) style |= Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtrW(_handle, Native.GWL_EXSTYLE, style);
    }

    /// <summary>Physical pixels per WPF unit on the monitor the window is on now.</summary>
    public double Scale => Native.GetDpiForWindow(_handle) / 96.0;

    /// <summary>Puts the window exactly there, in physical pixels.</summary>
    public void Place(Mbb.Core.Layout.Rect r)
    {
        Set();
        Set(); // moving to a monitor with another scale makes WPF resize the window once; this undoes that

        void Set() => Native.SetWindowPos(_handle, Native.HWND_TOPMOST, r.Left, r.Top, Math.Max(1, r.Width),
            Math.Max(1, r.Height), Native.SWP_NOACTIVATE);
    }

    /// <summary>Back above windows that became topmost later, such as a taskbar that was clicked.</summary>
    public void Raise() => Native.SetWindowPos(_handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
        Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
}
