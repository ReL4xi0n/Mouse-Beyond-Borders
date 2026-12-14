namespace Mbb.Core.Layout;

/// <summary>A side of a monitor or of the phone. Values match the wire edges (<c>EdgeHit.Top</c> etc.).</summary>
public enum ScreenSide : byte { Top = 0, Bottom = 1, Left = 2, Right = 3 }

public static class ScreenSideExtensions
{
    /// <summary>The facing side: a phone under a monitor's bottom faces it with its top.</summary>
    public static ScreenSide Opposite(this ScreenSide side) => side switch
    {
        ScreenSide.Top => ScreenSide.Bottom,
        ScreenSide.Bottom => ScreenSide.Top,
        ScreenSide.Left => ScreenSide.Right,
        _ => ScreenSide.Left,
    };

    public static bool IsHorizontal(this ScreenSide side) => side is ScreenSide.Top or ScreenSide.Bottom;
}

/// <summary>Screen rectangle in physical pixels; <see cref="Right"/> and <see cref="Bottom"/> are exclusive.</summary>
public readonly record struct Rect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>A monitor as Windows reports it. <see cref="Device"/> is its name, e.g. <c>\\.\DISPLAY1</c>.</summary>
public sealed record MonitorInfo(string Device, Rect Bounds, bool Primary);

/// <summary>
/// Where the phone sits: against <see cref="Side"/> of monitor <see cref="Monitor"/> ("" = the primary), its
/// middle at <see cref="Center"/> (0..1) along that side, lying <see cref="Turn"/> quarter turns counterclockwise
/// on the desk (0 upright, 1 top pointing left, 2 upside down, 3 top pointing right).
/// </summary>
public sealed record PhonePlacement(string Monitor, ScreenSide Side, double Center, int Turn = 0)
{
    /// <summary>Spec §7.2: under the middle of the primary monitor's bottom edge.</summary>
    public static PhonePlacement Default { get; } = new("", ScreenSide.Bottom, 0.5);
}
