using Mbb.Core.Layout;
using Screen = System.Windows.Forms.Screen;

namespace Mbb.Tray;

/// <summary>The monitors Windows has now, in physical pixels (the app is per-monitor DPI aware, like the hooks).</summary>
internal static class Monitors
{
    public static IReadOnlyList<MonitorInfo> Current() =>
        Screen.AllScreens
            .Select(s => new MonitorInfo(s.DeviceName,
                new Rect(s.Bounds.Left, s.Bounds.Top, s.Bounds.Right, s.Bounds.Bottom), s.Primary))
            .ToList();
}
