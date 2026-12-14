using Mbb.Core.Input;

namespace Mbb.Core.Layout;

/// <summary>
/// Turns a saved <see cref="PhonePlacement"/> into the zone the pointer crosses, and a dragged point into a
/// placement. The zone is a third of the side (the comfortable width the default has always had); a side
/// another monitor touches is never used, because the pointer would cross into that monitor instead.
/// </summary>
public static class PhoneLayout
{
    public static EdgeZone Zone(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement)
    {
        var monitor = Find(monitors, placement.Monitor);
        if (monitor is not null)
        {
            var zone = ZoneOn(monitor, placement.Side, placement.Center);
            if (IsFree(monitors, zone)) return zone;
        }
        // Fall back to a free side, the default one first; a side another monitor touches would send the pointer
        // to the phone instead of that monitor.
        var primary = Primary(monitors);
        foreach (var monitor2 in monitors.OrderBy(m => m == primary ? 0 : 1))
        {
            foreach (var side in FallbackSides)
            {
                var center = monitor2 == primary && side == PhonePlacement.Default.Side ? PhonePlacement.Default.Center : 0.5;
                var zone = ZoneOn(monitor2, side, center);
                if (IsFree(monitors, zone)) return zone;
            }
        }
        return ZoneOn(primary, PhonePlacement.Default.Side, PhonePlacement.Default.Center); // every side is touched
    }

    private static readonly ScreenSide[] FallbackSides = [ScreenSide.Bottom, ScreenSide.Top, ScreenSide.Right, ScreenSide.Left];

    /// <summary>
    /// The phone edge that returns control to the PC: the one facing the zone actually in use, which differs from the
    /// saved side when the saved monitor is gone or its side is taken.
    /// </summary>
    public static ScreenSide PhoneEdge(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement) =>
        Zone(monitors, placement).Side.Opposite();

    /// <summary>The free side nearest to the screen point (x, y), centred on the point's projection; null if none is free.</summary>
    public static PhonePlacement? Snap(IReadOnlyList<MonitorInfo> monitors, double x, double y)
    {
        PhonePlacement? best = null;
        var bestDistance = double.MaxValue;
        foreach (var monitor in monitors)
        {
            foreach (var side in Enum.GetValues<ScreenSide>())
            {
                var (start, length, line) = Geometry(monitor.Bounds, side);
                var along = side.IsHorizontal() ? x : y;
                var across = side.IsHorizontal() ? y : x;
                var center = Math.Clamp((along - start) / length, 0, 1);
                var nearest = start + center * length;
                var distance = Math.Sqrt(Math.Pow(along - nearest, 2) + Math.Pow(across - line, 2));
                if (distance >= bestDistance) continue;
                if (!IsFree(monitors, ZoneOn(monitor, side, center))) continue;
                bestDistance = distance;
                best = new PhonePlacement(monitor.Device, side, center);
            }
        }
        return best;
    }

    /// <summary>False when another monitor touches the zone's line anywhere inside the zone.</summary>
    public static bool IsFree(IReadOnlyList<MonitorInfo> monitors, EdgeZone zone) =>
        !monitors.Any(m => zone.Side switch
        {
            ScreenSide.Bottom => m.Bounds.Top == zone.Line && Overlaps(m.Bounds.Left, m.Bounds.Right, zone),
            ScreenSide.Top => m.Bounds.Bottom == zone.Line && Overlaps(m.Bounds.Left, m.Bounds.Right, zone),
            ScreenSide.Left => m.Bounds.Right == zone.Line && Overlaps(m.Bounds.Top, m.Bounds.Bottom, zone),
            _ => m.Bounds.Left == zone.Line && Overlaps(m.Bounds.Top, m.Bounds.Bottom, zone),
        });

    /// <summary>The monitor a placement refers to ("" = primary); null when it is not connected.</summary>
    public static MonitorInfo? Find(IReadOnlyList<MonitorInfo> monitors, string device) =>
        string.IsNullOrEmpty(device) ? Primary(monitors) : monitors.FirstOrDefault(m => m.Device == device);

    public static MonitorInfo Primary(IReadOnlyList<MonitorInfo> monitors) =>
        monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault()
        ?? throw new ArgumentException("No monitors.", nameof(monitors));

    private static EdgeZone ZoneOn(MonitorInfo monitor, ScreenSide side, double center)
    {
        var (start, length, line) = Geometry(monitor.Bounds, side);
        var zoneLength = length / 3;
        var from = start + Math.Clamp((int)Math.Round(center * length - zoneLength / 2.0), 0, length - zoneLength);
        return new EdgeZone(side, line, from, from + zoneLength);
    }

    /// <summary>Where a side starts along its axis, how long it is, and its line (as <see cref="EdgeZone.Line"/>).</summary>
    private static (int Start, int Length, int Line) Geometry(Rect b, ScreenSide side) => side switch
    {
        ScreenSide.Top => (b.Left, b.Width, b.Top),
        ScreenSide.Bottom => (b.Left, b.Width, b.Bottom),
        ScreenSide.Left => (b.Top, b.Height, b.Left),
        _ => (b.Top, b.Height, b.Right),
    };

    /// <summary>Does [start, end) overlap the zone's inclusive From..To?</summary>
    private static bool Overlaps(int start, int end, EdgeZone zone) => start <= zone.To && zone.From <= end - 1;
}
