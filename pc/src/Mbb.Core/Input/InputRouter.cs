using System.Threading.Channels;
using Mbb.Core.Layout;
using Mbb.Core.Link;
using Mbb.Core.Protocol;

namespace Mbb.Core.Input;

public enum RouterMode { Pc, Phone }

/// <summary>
/// Decides, for every input event from the low-level hooks, whether it stays on the PC or goes to the phone.
/// Called on the hook thread: every method returns at once (true = swallow the event) and never waits on
/// the network. Messages go through a private queue whose own thread calls <see cref="IPhoneLink.Send"/>.
/// </summary>
public sealed class InputRouter : IDisposable
{
    private const int WheelNotch = 120;

    private readonly IPhoneLink _link;
    private EdgeZone _zone;
    private PhoneGate _phoneGate = PhoneGate.Whole;
    private readonly object _gate = new();
    private readonly Channel<Message> _outbox = Channel.CreateUnbounded<Message>(new() { SingleReader = true });
    private readonly KeyboardState _keyboard = new();
    private readonly HashSet<ScanCode> _keysOnPc = [];
    private readonly HashSet<ScanCode> _keysOnPhone = [];
    private int _buttonsOnPc;
    private int _buttonsOnPhone;
    private int _wheelV, _wheelH;
    private bool _ctrlHeld, _altHeld;

    public InputRouter(IPhoneLink link, EdgeZone zone)
    {
        _link = link;
        _zone = zone;
        _link.Disconnected += ForcePc;
        new Thread(DrainOutbox) { IsBackground = true, Name = "mbb-router-send" }.Start();
    }

    public RouterMode Mode { get; private set; } = RouterMode.Pc;

    /// <summary>The monitor stretch that leads to the phone; changes when the user moves the phone or the monitors change.</summary>
    public EdgeZone Zone
    {
        get { lock (_gate) return _zone; }
        set { lock (_gate) _zone = value; }
    }

    /// <summary>The stretch of the phone's edge the pointer comes out of, set independently of <see cref="Zone"/>.</summary>
    public PhoneGate Gate
    {
        get { lock (_gate) return _phoneGate; }
        set { lock (_gate) _phoneGate = value; }
    }

    /// <summary>While set the pointer stays on the PC: the ruler is dragged right at the edge that leads to the phone.</summary>
    public volatile bool Paused;

    public event Action<RouterMode>? ModeChanged;

    public bool HandleMouseMove(int x, int y, int dx, int dy)
    {
        bool entered;
        lock (_gate)
        {
            if (Mode == RouterMode.Phone)
            {
                Post(new MouseMove(ClampShort(dx), ClampShort(dy)));
                return true;
            }
            if (Paused || !_zone.Hits(x, y, dx, dy) || !_link.IsConnected) return false;
            Mode = RouterMode.Phone;
            Post(new Wake());
            Post(new EnterAt((byte)_zone.Side.Opposite(), _phoneGate.ToEdge(_zone.AlongPermille(x, y))));
            entered = true;
        }
        if (entered) ModeChanged?.Invoke(RouterMode.Phone);
        return true;
    }

    public bool HandleButton(int buttonBit, bool down)
    {
        lock (_gate)
        {
            if (down)
            {
                if (Mode == RouterMode.Pc)
                {
                    _buttonsOnPc |= buttonBit;
                    return false;
                }
                _buttonsOnPhone |= buttonBit;
                Post(new MouseButtons((byte)_buttonsOnPhone));
                return true;
            }

            if ((_buttonsOnPc & buttonBit) != 0)
            {
                _buttonsOnPc &= ~buttonBit;
                return false;
            }
            if ((_buttonsOnPhone & buttonBit) != 0)
            {
                _buttonsOnPhone &= ~buttonBit;
                Post(new MouseButtons((byte)_buttonsOnPhone));
                return true;
            }
            return Mode == RouterMode.Phone;
        }
    }

    public bool HandleWheel(int delta, bool horizontal)
    {
        lock (_gate)
        {
            if (Mode == RouterMode.Pc) return false;
            ref var acc = ref horizontal ? ref _wheelH : ref _wheelV;
            acc += delta;
            var notches = acc / WheelNotch;
            if (notches == 0) return true;
            acc -= notches * WheelNotch;
            var n = (sbyte)Math.Clamp(notches, sbyte.MinValue, sbyte.MaxValue);
            Post(horizontal ? new MouseWheel(0, n) : new MouseWheel(n, 0));
            return true;
        }
    }

    public bool HandleKey(ScanCode sc, bool down)
    {
        bool leftPhone = false;
        bool swallow;
        lock (_gate)
        {
            TrackHotkeyModifiers(sc, down);

            if (down && Mode == RouterMode.Phone && sc == HotkeyKey && _ctrlHeld && _altHeld)
            {
                leftPhone = LeavePhone();
                swallow = true;
            }
            else if (down)
            {
                if (Mode == RouterMode.Pc)
                {
                    _keysOnPc.Add(sc);
                    swallow = false;
                }
                else
                {
                    _keysOnPhone.Add(sc);
                    if (_keyboard.Apply(sc, true)) Post(_keyboard.ToReport());
                    swallow = true;
                }
            }
            else if (_keysOnPc.Remove(sc))
            {
                swallow = false;
            }
            else if (_keysOnPhone.Remove(sc))
            {
                if (_keyboard.Apply(sc, false)) Post(_keyboard.ToReport());
                swallow = true;
            }
            else
            {
                swallow = Mode == RouterMode.Phone;
            }
        }
        if (leftPhone) ModeChanged?.Invoke(RouterMode.Pc);
        return swallow;
    }

    /// <summary>Hands control back to the PC and releases everything held on the phone.</summary>
    public void ForcePc()
    {
        bool left;
        lock (_gate) left = LeavePhone();
        if (left) ModeChanged?.Invoke(RouterMode.Pc);
    }

    /// <summary>Ctrl+Alt+Home: the emergency way back to the PC.</summary>
    private static readonly ScanCode HotkeyKey = new(0x47, true);

    private void TrackHotkeyModifiers(ScanCode sc, bool down)
    {
        if (sc.Code == 0x1D) _ctrlHeld = down;      // left or right Ctrl
        else if (sc.Code == 0x38) _altHeld = down;  // left Alt or AltGr
    }

    /// <summary>Must hold _gate. Returns true when the mode actually changed.</summary>
    private bool LeavePhone()
    {
        if (Mode == RouterMode.Pc) return false;
        Mode = RouterMode.Pc;
        _keyboard.Clear();
        _keysOnPhone.Clear();
        _buttonsOnPhone = 0;
        _wheelV = _wheelH = 0;
        Post(new ReleaseAll());
        return true;
    }

    private void Post(Message m) => _outbox.Writer.TryWrite(m);

    private void DrainOutbox()
    {
        var reader = _outbox.Reader;
        while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
        {
            while (reader.TryRead(out var m))
            {
                try { _link.Send(m); }
                catch (Exception) { /* a dead link is reported through Disconnected */ }
            }
        }
    }

    private static short ClampShort(int v) => (short)Math.Clamp(v, short.MinValue, short.MaxValue);

    public void Dispose()
    {
        _link.Disconnected -= ForcePc;
        _outbox.Writer.TryComplete();
    }
}
