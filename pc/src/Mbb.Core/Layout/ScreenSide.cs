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

/// <summary>
/// A monitor as Windows reports it. <see cref="Device"/> is its name, e.g. <c>\\.\DISPLAY1</c>; the size of its
/// picture in millimetres is 0 when the monitor does not tell (projectors, virtual screens).
/// </summary>
public sealed record MonitorInfo(string Device, Rect Bounds, bool Primary, int WidthMm = 0, int HeightMm = 0)
{
    private const double OrdinaryPxPerMm = 96 / 25.4;

    /// <summary>Pixels per real millimetre along <paramref name="side"/>.</summary>
    public double PxPerMm(ScreenSide side)
    {
        if (WidthMm <= 0 || HeightMm <= 0) return OrdinaryPxPerMm;
        // Some drivers keep reporting the unturned size after the picture is turned to portrait.
        var turned = Bounds.Width > Bounds.Height != WidthMm > HeightMm;
        var (width, height) = turned ? (HeightMm, WidthMm) : (WidthMm, HeightMm);
        return side.IsHorizontal() ? Bounds.Width / (double)width : Bounds.Height / (double)height;
    }
}

/// <summary>The phone's screen in millimetres.</summary>
public sealed record PhoneSize(double Long, double Short)
{
    /// <summary>A common size, until the phone tells its own.</summary>
    public static PhoneSize Ordinary { get; } = new(148, 68);
}

/// <summary>
/// The stretch of the phone's own edge the cursor comes and goes through, as fractions of that edge seen from the
/// desk (left to right, top to bottom). It is set on the phone's ruler, independently of the monitor's: the pointer
/// passes from the one stretch to the other in proportion.
/// </summary>
public sealed record PhoneGate(double From, double To)
{
    public static PhoneGate Whole { get; } = new(0, 1);

    private (double From, double Length) Permille
    {
        get
        {
            var (from, to) = (Math.Clamp(From, 0, 1) * 1000, Math.Clamp(To, 0, 1) * 1000);
            return (from, Math.Max(0, to - from));
        }
    }

    /// <summary>A position along the monitor's stretch (permille) as a position along the phone's whole edge.</summary>
    public ushort ToEdge(ushort alongZone)
    {
        var (from, length) = Permille;
        return (ushort)Math.Round(from + Math.Min(alongZone, (ushort)1000) * length / 1000);
    }

    /// <summary>And back; what lies beside the gate counts as its nearest end.</summary>
    public ushort ToZone(ushort alongEdge)
    {
        var (from, length) = Permille;
        return length <= 0 ? (ushort)0 : (ushort)Math.Clamp(Math.Round((alongEdge - from) * 1000 / length), 0, 1000);
    }
}

/// <summary>
/// Where the phone sits: against <see cref="Side"/> of monitor <see cref="Monitor"/> ("" = the primary), its
/// middle at <see cref="Center"/> (0..1) along that side, lying <see cref="Turn"/> quarter turns counterclockwise
/// on the desk (0 upright, 1 top pointing left, 2 upside down, 3 top pointing right). <see cref="Size"/> is how long
/// the stretch on the monitor is (set by the monitor's ruler, the phone's own size at first); without one it is a
/// third of the side. <see cref="Gate"/> is the stretch on the phone (set by the phone's ruler, null = all of it).
/// </summary>
public sealed record PhonePlacement(
    string Monitor, ScreenSide Side, double Center, int Turn = 0, PhoneSize? Size = null, PhoneGate? Gate = null)
{
    /// <summary>Spec §7.2: under the middle of the primary monitor's bottom edge.</summary>
    public static PhonePlacement Default { get; } = new("", ScreenSide.Bottom, 0.5);
}
