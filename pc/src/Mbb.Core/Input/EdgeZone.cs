namespace Mbb.Core.Input;

/// <summary>
/// The stretch of the monitor's bottom edge that leads to the phone, in screen pixels.
/// <paramref name="BottomY"/> is the exclusive bottom (top + height): the last pixel row is BottomY - 1.
/// </summary>
public readonly record struct EdgeZone(int Left, int Right, int BottomY)
{
    public bool Hits(int x, int y) => y >= BottomY - 1 && Left <= x && x <= Right;

    /// <summary>Default placement: the phone sits under the middle third of the monitor.</summary>
    public static EdgeZone BottomCenterThird(int left, int top, int width, int height) =>
        new(left + width / 3, left + width * 2 / 3, top + height);
}
