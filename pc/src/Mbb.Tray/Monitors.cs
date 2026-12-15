using Mbb.Core.Layout;
using Mbb.Tray.Hooks;
using Screen = System.Windows.Forms.Screen;

namespace Mbb.Tray;

/// <summary>The monitors Windows has now, in physical pixels (the app is per-monitor DPI aware, like the hooks).</summary>
internal static class Monitors
{
    public static IReadOnlyList<MonitorInfo> Current() =>
        Screen.AllScreens
            .Select(s =>
            {
                var (width, height) = SizeMm(s.DeviceName);
                return new MonitorInfo(s.DeviceName,
                    new Rect(s.Bounds.Left, s.Bounds.Top, s.Bounds.Right, s.Bounds.Bottom), s.Primary, width, height);
            })
            .ToList();

    /// <summary>The size of the picture as the monitor itself reports it; (0, 0) when it does not.</summary>
    private static (int Width, int Height) SizeMm(string device)
    {
        var dc = Native.CreateDCW(null, device, 0, 0);
        if (dc == 0) return (0, 0);
        try { return (Native.GetDeviceCaps(dc, Native.HORZSIZE), Native.GetDeviceCaps(dc, Native.VERTSIZE)); }
        finally { Native.DeleteDC(dc); }
    }
}
