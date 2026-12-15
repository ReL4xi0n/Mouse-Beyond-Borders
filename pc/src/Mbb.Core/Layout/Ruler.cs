using Mbb.Core.Input;
using Mbb.Core.Protocol;

namespace Mbb.Core.Layout;

/// <summary>
/// Moves and measures the phone with the on-screen ruler, in real millimetres: what the ruler shows on the
/// monitor's side is exactly the stretch the pointer crosses.
/// </summary>
public static class Ruler
{
    /// <summary>The shortest phone edge the ruler can be set to.</summary>
    public const double MinMm = 40;

    private const double CatchMm = 2; // how near the monitor's middle the phone jumps onto it

    /// <summary>The phone's middle dragged to the screen point (x, y): onto the nearest free side, never turning it.</summary>
    public static PhonePlacement Move(IReadOnlyList<MonitorInfo> monitors, PhonePlacement from, double x, double y)
    {
        if (PhoneLayout.Snap(monitors, x, y, from.Turn, from.Size) is not { } to) return from;
        to = to with { Turn = from.Turn };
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
        var to = new PhonePlacement(monitor.Device, zone.Side, ((first + last) / 2 - start) / length, from.Turn, size);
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

    /// <summary>
    /// The same ruler for the phone's screen: which stretch of the monitor's scale its edge faces. With the same
    /// numbers opposite each other on both screens, the phone is where the pointer crosses.
    /// </summary>
    public static ShowRuler? ForPhone(IReadOnlyList<MonitorInfo> monitors, PhonePlacement placement)
    {
        var zone = PhoneLayout.Zone(monitors, placement);
        if (PhoneLayout.MonitorOf(monitors, zone) is not { } monitor) return null;
        var (start, length, _) = PhoneLayout.Geometry(monitor.Bounds, zone.Side);
        short Tenths(int at) => (short)Math.Clamp(
            Math.Round((at - start - length / 2.0) / monitor.PxPerMm(zone.Side) * 10), short.MinValue, short.MaxValue);
        return new ShowRuler((byte)zone.Side.Opposite(), Tenths(zone.From), Tenths(zone.To));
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
