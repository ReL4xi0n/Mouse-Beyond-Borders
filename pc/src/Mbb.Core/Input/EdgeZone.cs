using Mbb.Core.Layout;

namespace Mbb.Core.Input;

/// <summary>
/// The stretch of a monitor side that leads to the phone, in screen pixels.
/// <paramref name="Line"/> is the side's coordinate: for Top/Left the first pixel row/column, for Bottom/Right
/// the exclusive end (the last row/column is Line - 1). <paramref name="From"/>..<paramref name="To"/> is the
/// inclusive range along the side.
/// </summary>
public readonly record struct EdgeZone(ScreenSide Side, int Line, int From, int To)
{
    /// <summary>
    /// True when the pointer is on (or, as the hook may report, past) the side inside the zone and moving out
    /// through it.
    /// </summary>
    public bool Hits(int x, int y, int dx, int dy) => Side switch
    {
        ScreenSide.Bottom => dy > 0 && y >= Line - 1 && Within(x),
        ScreenSide.Top => dy < 0 && y <= Line && Within(x),
        ScreenSide.Left => dx < 0 && x <= Line && Within(y),
        _ => dx > 0 && x >= Line - 1 && Within(y),
    };

    /// <summary>Position along the zone in permille, as the wire's EdgeHit/EnterAt carry it.</summary>
    public ushort AlongPermille(int x, int y)
    {
        var at = Side.IsHorizontal() ? x : y;
        var span = Math.Max(1, To - From);
        return (ushort)Math.Clamp((int)Math.Round((at - From) * 1000.0 / span), 0, 1000);
    }

    /// <summary>The screen point <paramref name="along"/> permille into the zone, <paramref name="inset"/> px inside the monitor.</summary>
    public (int X, int Y) PointAt(ushort along, int inset)
    {
        var at = From + (int)Math.Round(Math.Min(along, (ushort)1000) * (To - From) / 1000.0);
        return Side switch
        {
            ScreenSide.Bottom => (at, Line - 1 - inset),
            ScreenSide.Top => (at, Line + inset),
            ScreenSide.Left => (Line + inset, at),
            _ => (Line - 1 - inset, at),
        };
    }

    private bool Within(int v) => From <= v && v <= To;
}
