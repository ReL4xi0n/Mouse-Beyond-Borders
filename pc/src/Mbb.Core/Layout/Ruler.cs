using Mbb.Core.Input;
using Mbb.Core.Protocol;

namespace Mbb.Core.Layout;

/// <summary>
/// Moves and measures the monitor's ruler in real millimetres: what it shows on the monitor's side is exactly the
/// stretch the pointer crosses. The phone has a ruler of its own (<see cref="PhoneGate"/>), dragged on the phone.
/// </summary>
public static class Ruler
{
    /// <summary>The shortest stretch the ruler can be set to.</summary>
    public const double MinMm = 5;

    private const double NearEdgeMm = 40; // how near the monitor's edge the pointer is marked on the phone

    private const double CatchMm = 2; // how near the monitor's middle the phone jumps onto it

    /// <summary>The phone's middle dragged to the screen point (x, y): onto the nearest free side, never turning it.</summary>
    public static PhonePlacement Move(IReadOnlyList<MonitorInfo> monitors, PhonePlacement from, double x, double y)
    {
        if (PhoneLayout.Snap(monitors, x, y, from.Turn, from.Size) is not { } to) return from;
        to = to with { Turn = from.Turn, Gate = from.Gate };
        var monitor = PhoneLayout.Find(monitors, to.Monitor)!;
        var (_, length, _) = PhoneLayout.Geometry(monitor.Bounds, to.Side);
        if (Math.Abs(to.Center - 0.5) * length <= CatchMm * monitor.PxPerMm(to.Side)) to = to with { Center = 0.5 };
        return Settled(monitors, to) ?? from;
    }

    /// <summary>One end of the phone dragged to <paramref name="at"/> (pixels along the side); the other end stays.</summary>
    public static PhonePlacement Resize(IReadOnlyList<MonitorInfo> monitors, PhonePlacement from, bool atStart, double at)
    {
        var zone = PhoneLayout.Zone(monitors, from);
        if (PhoneLayout.MonitorOf(monitors, zone) is not { } monitor) return from;
        var (start, length, _) = PhoneLayout.Geometry(monitor.Bounds, zone.Side);
        var pxPerMm = monitor.PxPerMm(zone.Side);
        var min = Math.Min(MinMm * pxPerMm, length);
        double first = zone.From, last = zone.To;
        if (atStart) first = Math.Clamp(at, start, Math.Max(start, last - min));
        else last = Math.Clamp(at, Math.Min(start + length, first + min), start + length);

        var mm = (last - first) / pxPerMm;
        var size = from.Size ?? PhoneSize.Ordinary;
        size = PhoneLayout.LiesAlong(zone.Side, from.Turn) ? size with { Long = mm } : size with { Short = mm };
        var to = @from with { Monitor = monitor.Device, Side = zone.Side, Center = ((first + last) / 2 - start) / length, Size = size };
        return Settled(monitors, to) ?? from;
    }

    /// <summary>How far the phone's middle is from the monitor's, in millimetres: negative is left or up.</summary>
    public static double OffsetMm(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement)
    {
        var zone = PhoneLayout.Zone(monitors, placement);
        if (PhoneLayout.MonitorOf(monitors, zone) is not { } monitor) return 0;
        var (start, length, _) = PhoneLayout.Geometry(monitor.Bounds, zone.Side);
        return (Middle(zone) - start - length / 2.0) / monitor.PxPerMm(zone.Side);
    }

    /// <summary>The ruler's two ends on the monitor's own scale, in millimetres from the middle of the side.</summary>
    public static (double Start, double End)? StretchMm(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement)
    {
        var zone = PhoneLayout.Zone(monitors, placement);
        if (PhoneLayout.MonitorOf(monitors, zone) is not { } monitor) return null;
        var (start, length, _) = PhoneLayout.Geometry(monitor.Bounds, zone.Side);
        double Mm(int at) => (at - start - length / 2.0) / monitor.PxPerMm(zone.Side);
        return (Mm(zone.From), Mm(zone.To));
    }

    /// <summary>
    /// The phone's own ruler: the length of its edge facing the monitor, and, with the pointer at
    /// <paramref name="pointer"/> on the monitor's ruler, where it would come out on the phone.
    /// </summary>
    public static ShowRuler? ForPhone(
        IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement, PhoneSize phone, (int X, int Y)? pointer)
    {
        var zone = PhoneLayout.Zone(monitors, placement);
        if (PhoneLayout.MonitorOf(monitors, zone) is not { } monitor) return null;
        var mm = PhoneLayout.LiesAlong(zone.Side, placement.Turn) ? phone.Long : phone.Short;
        var marker = ShowRuler.NoMarker;
        if (pointer is var (x, y))
        {
            var (along, across) = zone.Side.IsHorizontal() ? (x, y) : (y, x);
            var near = NearEdgeMm * monitor.PxPerMm(zone.Side);
            if (zone.From <= along && along <= zone.To && Math.Abs(across - zone.Line) <= near)
                marker = (placement.Gate ?? PhoneGate.Whole).ToEdge(zone.AlongPermille(x, y));
        }
        return new ShowRuler((byte)zone.Side.Opposite(), (ushort)Math.Clamp(Math.Round(mm * 10), 1, ushort.MaxValue), marker);
    }

    private static double Middle(EdgeZone zone) => (zone.From + zone.To) / 2.0;

    /// <summary>The placement with its middle where the zone really ends up (clear of the corners); null if it does not fit.</summary>
    private static PhonePlacement? Settled(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement)
    {
        var zone = PhoneLayout.Zone(monitors, placement);
        var monitor = PhoneLayout.Find(monitors, placement.Monitor);
        if (monitor is null || zone.Side != placement.Side || PhoneLayout.MonitorOf(monitors, zone) != monitor) return null;
        var (start, length, _) = PhoneLayout.Geometry(monitor.Bounds, zone.Side);
        return placement with { Center = (Middle(zone) - start) / length };
    }
}
