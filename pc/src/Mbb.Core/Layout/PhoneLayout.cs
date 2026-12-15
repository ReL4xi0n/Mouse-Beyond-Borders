using Mbb.Core.Input;

namespace Mbb.Core.Layout;

/// <summary>
/// Turns a saved <see cref="PhonePlacement"/> into the zone the pointer crosses, and a dragged point into a
/// placement. The zone is as long as the phone's edge when its size is known, else a third of the side; a side
/// another monitor touches is never used, because the pointer would cross into that monitor instead.
/// </summary>
public static class PhoneLayout
{
    public static EdgeZone Zone(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement)
    {
        var monitor = Find(monitors, placement.Monitor);
        if (monitor is not null)
        {
            var zone = ZoneOn(monitor, placement.Side, placement.Center, placement.Turn, placement.Size);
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
                var zone = ZoneOn(monitor2, side, center, placement.Turn, placement.Size);
                if (IsFree(monitors, zone)) return zone;
            }
        }
        return ZoneOn(primary, PhonePlacement.Default.Side, PhonePlacement.Default.Center, placement.Turn, placement.Size); // every side is touched
    }

    private static readonly ScreenSide[] FallbackSides = [ScreenSide.Bottom, ScreenSide.Top, ScreenSide.Right, ScreenSide.Left];

    /// <summary>
    /// The phone edge that returns control to the PC: the one facing the zone actually in use, which differs from the
    /// saved side when the saved monitor is gone or its side is taken.
    /// </summary>
    public static ScreenSide PhoneEdge(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement) =>
        Zone(monitors, placement).Side.Opposite();

    /// <summary>
    /// The phone as drawn next to a monitor, in fractions of the monitor's shorter side (so it is the same size on
    /// every side): its long and short sides, and the gap between it and the monitor.
    /// </summary>
    public const double PhoneLong = 0.45, PhoneShort = PhoneLong * 0.46, PhoneGap = 0.03;

    /// <summary>
    /// How far out from the monitor (same unit) a drop lays the phone along the side, and from where on it stands
    /// across: either side of halfway between the middles of the two drawn shapes. In between, and on the monitor
    /// itself, the phone keeps its shape, so nudging it along the side never turns it by accident.
    /// </summary>
    public const double AlongUpTo = (PhoneGap + (PhoneShort + PhoneLong) / 4) - 0.03,
        AcrossFrom = (PhoneGap + (PhoneShort + PhoneLong) / 4) + 0.03;

    /// <summary>The unit the phone and the bands are measured in: the monitor's shorter side, in pixels.</summary>
    public static int PhoneUnit(MonitorInfo monitor) => Math.Min(monitor.Bounds.Width, monitor.Bounds.Height);

    /// <summary>Does the phone's long side run along the monitor side it sits at?</summary>
    public static bool LiesAlong(ScreenSide side, int turn) => side.IsHorizontal() == (turn % 2 == 1);

    /// <summary>
    /// The free side nearest to the screen point (x, y), centred on the point's projection; null if none is free.
    /// Dropped close to the monitor the phone lies along that side, pulled further out it stands across it
    /// (<see cref="AlongUpTo"/>, <see cref="AcrossFrom"/>), starting from <paramref name="turn"/>.
    /// </summary>
    public static PhonePlacement? Snap(IReadOnlyList<MonitorInfo> monitors, double x, double y, int turn = 0, PhoneSize? size = null)
    {
        double bestOut = 0;
        MonitorInfo? bestMonitor = null;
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
                if (!IsFree(monitors, ZoneOn(monitor, side, center, turn, size))) continue;
                bestDistance = distance;
                best = new PhonePlacement(monitor.Device, side, center, turn, size);
                bestMonitor = monitor;
                bestOut = side is ScreenSide.Bottom or ScreenSide.Right ? across - line : line - across;
            }
        }
        if (best is null || bestMonitor is null) return best;

        var outward = bestOut / PhoneUnit(bestMonitor);
        bool? lieAlong = outward <= 0 ? null : outward <= AlongUpTo ? true : outward >= AcrossFrom ? false : null;
        return lieAlong is null || LiesAlong(best.Side, turn) == lieAlong ? best : best with { Turn = Quarter(turn) };
    }

    /// <summary>The other shape, keeping which way the top points as near as can be: 0 and 1 pair up, so do 2 and 3.</summary>
    private static int Quarter(int turn) => turn % 2 == 0 ? turn + 1 : turn - 1;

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

    /// <summary>The monitor whose side holds the zone (which may have fallen back to another monitor).</summary>
    public static MonitorInfo? MonitorOf(IReadOnlyList<MonitorInfo> monitors, EdgeZone zone) => monitors.FirstOrDefault(m =>
    {
        var (start, length, line) = Geometry(m.Bounds, zone.Side);
        return line == zone.Line && start <= zone.From && zone.To <= start + length;
    });

    private static EdgeZone ZoneOn(MonitorInfo monitor, ScreenSide side, double center, int turn, PhoneSize? size)
    {
        var (start, length, line) = Geometry(monitor.Bounds, side);
        var zoneLength = size is null
            ? length / 3
            : Math.Clamp((int)Math.Round((LiesAlong(side, turn) ? size.Long : size.Short) * monitor.PxPerMm(side)), 1, length);
        var from = start + Math.Clamp((int)Math.Round(center * length - zoneLength / 2.0), 0, length - zoneLength);
        return new EdgeZone(side, line, from, from + zoneLength);
    }

    /// <summary>Where a side starts along its axis, how long it is, and its line (as <see cref="EdgeZone.Line"/>).</summary>
    internal static (int Start, int Length, int Line) Geometry(Rect b, ScreenSide side) => side switch
    {
        ScreenSide.Top => (b.Left, b.Width, b.Top),
        ScreenSide.Bottom => (b.Left, b.Width, b.Bottom),
        ScreenSide.Left => (b.Top, b.Height, b.Left),
        _ => (b.Top, b.Height, b.Right),
    };

    /// <summary>Does [start, end) overlap the zone's inclusive From..To?</summary>
    private static bool Overlaps(int start, int end, EdgeZone zone) => start <= zone.To && zone.From <= end - 1;
}
