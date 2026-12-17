using Mbb.Core.Link;
using Mbb.Core.Protocol;

namespace Mbb.Core.Input;

/// <summary>
/// Controls the phone from its picture in the window: the phone's cursor follows the pointer over the picture, and
/// clicks, the wheel and keys go to the phone. The PC keeps its pointer; crossing over a monitor's edge
/// (<see cref="InputRouter"/>) works beside it. Used from the window's thread.
/// </summary>
/// <param name="crossed">
/// True while the mouse is on the phone by crossing. The PC's pointer is then parked in the middle of the monitor,
/// and if the picture happens to be there, that place must not pull the phone's cursor to it.
/// </param>
public sealed class ScreenControl(IPhoneLink link, Func<long>? nowMs = null, Func<bool>? crossed = null)
{
    private const int WheelNotch = 120;
    private const long WakeAfterMs = 5000;

    private readonly Func<long> _nowMs = nowMs ?? (() => Environment.TickCount64);
    private readonly KeyboardState _keyboard = new();
    private readonly HashSet<ScanCode> _keys = [];
    private int _buttons;
    private int _wheelV, _wheelH;
    private long? _pressedAt;

    /// <summary>Puts the phone's cursor at this place on the picture, 0..1 from the left and from the top.</summary>
    public void PointAt(double x, double y)
    {
        if (crossed?.Invoke() != true) link.Send(new PointTo(Wire(x), Wire(y)));
    }

    public void Button(int bit, bool down)
    {
        if (down)
        {
            // The picture stays black while the phone's screen is off; a click on it is how one would turn it on.
            if (_pressedAt is not { } at || _nowMs() - at > WakeAfterMs) link.Send(new Wake());
            _pressedAt = _nowMs();
        }
        else if ((_buttons & bit) == 0) return; // pressed elsewhere
        _buttons = down ? _buttons | bit : _buttons & ~bit;
        link.Send(new MouseButtons((byte)_buttons));
    }

    public void Wheel(int delta, bool horizontal)
    {
        ref var acc = ref horizontal ? ref _wheelH : ref _wheelV;
        acc += delta;
        var notches = acc / WheelNotch;
        if (notches == 0) return;
        acc -= notches * WheelNotch;
        var n = (sbyte)Math.Clamp(notches, sbyte.MinValue, sbyte.MaxValue);
        link.Send(horizontal ? new MouseWheel(0, n) : new MouseWheel(n, 0));
    }

    /// <summary>False when the phone has no such key, or a key comes up that was not pressed here.</summary>
    public bool Key(ScanCode key, bool down)
    {
        if (down ? !ScanCodeMap.TryGetUsage(key, out _, out _) : !_keys.Contains(key)) return false;
        if (down) _keys.Add(key);
        else _keys.Remove(key);
        if (_keyboard.Apply(key, down)) link.Send(_keyboard.ToReport());
        return true;
    }

    /// <summary>Lifts everything still held on the phone, when the picture loses the keyboard or goes away.</summary>
    public void Release()
    {
        _wheelV = _wheelH = 0;
        if (_buttons == 0 && _keys.Count == 0) return;
        _buttons = 0;
        _keys.Clear();
        _keyboard.Clear();
        link.Send(new ReleaseAll());
    }

    private static ushort Wire(double at) => (ushort)Math.Round(Math.Clamp(at, 0, 1) * PointTo.End, MidpointRounding.AwayFromZero);
}
