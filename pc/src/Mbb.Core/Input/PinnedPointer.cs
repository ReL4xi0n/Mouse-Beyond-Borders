namespace Mbb.Core.Input;

/// <summary>
/// While the phone has control the PC pointer is pinned at one point. When control comes back it is put at the
/// monitor's edge, but a move already on its way through the hook was still counted from the pinned point: let
/// through, it would pull the pointer back there. This recognises such moves so they can be dropped.
/// Used from the hook thread only.
/// </summary>
public sealed class PinnedPointer(int x, int y)
{
    /// <summary>Stop dropping after this long, whatever happens: the pointer must never be stuck.</summary>
    public const long GiveUpMs = 300;

    private bool _pinned;
    private long? _since; // the first move after control came back

    /// <summary>The phone has control: the pointer is at the pinned point.</summary>
    public void Pin()
    {
        _pinned = true;
        _since = null;
    }

    /// <summary>
    /// With control back on the PC: was the move to (toX, toY) still counted from the pinned point, when the
    /// pointer is at (atX, atY)? The first move that was not ends the check until the next <see cref="Pin"/>.
    /// </summary>
    public bool IsStale(int toX, int toY, int atX, int atY, long nowMs)
    {
        if (!_pinned) return false;
        _since ??= nowMs;
        var notMovedYet = atX == x && atY == y;
        if (nowMs - _since < GiveUpMs && (notMovedYet || Distance(toX, toY, x, y) < Distance(toX, toY, atX, atY)))
            return true;
        _pinned = false;
        return false;
    }

    private static double Distance(int x1, int y1, int x2, int y2) => Math.Sqrt(Math.Pow(x1 - x2, 2) + Math.Pow(y1 - y2, 2));
}
