namespace Mbb.Core.Protocol;

/// <summary>Wire message type codes. 0x0_ and 0x1_ = PC to phone, 0x8_ = phone to PC; 0x09 and 0x0F travel both ways.</summary>
public enum MessageType : byte
{
    MouseMove = 0x01,
    MouseButtons = 0x02,
    MouseWheel = 0x03,
    Keyboard = 0x04,
    ReleaseAll = 0x05,
    Wake = 0x06,
    Ping = 0x07,
    PointerSpeed = 0x08,
    ClipboardChunk = 0x09,
    SetPhoneEdge = 0x0A,
    EnterAt = 0x0B,
    SetPhoneTurn = 0x0C,
    ShowRuler = 0x0D,
    HideRuler = 0x0E,
    SetGate = 0x0F,
    PointTo = 0x10,
    Pong = 0x81,
    ScreenInfo = 0x82,
    EdgeHit = 0x83,
}

public abstract record Message;

public sealed record MouseMove(short Dx, short Dy) : Message;

/// <summary>bit0 left, bit1 right, bit2 middle, bit3 back, bit4 forward.</summary>
public sealed record MouseButtons(byte Mask) : Message;

/// <summary>Vertical: + = up. Horizontal: + = right. In wheel notches.</summary>
public sealed record MouseWheel(sbyte Vertical, sbyte Horizontal) : Message;

/// <summary>HID boot keyboard report: modifier bits and up to six pressed usages (0 = empty).</summary>
public sealed record KeyboardReport(byte Modifiers, byte[] Usages) : Message
{
    public const int KeyCount = 6;
}

public sealed record ReleaseAll : Message;

public sealed record Wake : Message;

public sealed record Ping(uint Seq) : Message;

public sealed record Pong(uint Seq) : Message;

/// <summary>
/// Phone pixels per PC pixel, in thousandths: 1000 moves the phone cursor exactly as many pixels as the
/// PC cursor would have moved. The phone undoes its own acceleration, so this is the whole gain.
/// </summary>
public sealed record PointerSpeed(ushort Permille) : Message
{
    public const double Min = 0.1, Max = 10.0;

    public static PointerSpeed FromMultiplier(double multiplier) =>
        new((ushort)Math.Round(1000 * (double.IsNaN(multiplier) ? 1.0 : Math.Clamp(multiplier, Min, Max))));
}

/// <summary>Rotation 0..3 in quarter turns, as Android's Surface.ROTATION_*.</summary>
public sealed record ScreenInfo(ushort Width, ushort Height, byte Rotation) : Message;

/// <summary>
/// The phone's cursor was pushed out through its watched edge: hand control back to the PC.
/// <paramref name="Along"/> is the permille position along that edge, left to right or top to bottom.
/// </summary>
public sealed record EdgeHit(byte Edge, ushort Along) : Message
{
    public const byte Top = 0, Bottom = 1, Left = 2, Right = 3;
}

/// <summary>The phone edge that faces the monitor: pushing out through it returns to the PC.</summary>
public sealed record SetPhoneEdge(byte Edge) : Message;

/// <summary>Put the phone cursor on <paramref name="Edge"/> at <paramref name="Along"/> permille (as in <see cref="EdgeHit"/>).</summary>
public sealed record EnterAt(byte Edge, ushort Along) : Message;

/// <summary>
/// How the phone lies on the desk, in quarter turns counterclockwise (0 upright, 1 top pointing left, 2 upside
/// down, 3 top pointing right). <see cref="SetPhoneEdge"/>, <see cref="EnterAt"/>, <see cref="EdgeHit"/> and mouse
/// moves stay in desk terms; the phone turns them onto its screen.
/// </summary>
public sealed record SetPhoneTurn(byte Turn) : Message;

/// <summary>
/// Draw the phone's own ruler along its <paramref name="Edge"/>, which is <paramref name="LengthTenthMm"/> tenths of
/// a millimetre long, with a mark at <paramref name="Marker"/> permille: where the PC's pointer would come out.
/// While it is shown, the mouse drags its gate there (<see cref="SetGate"/>).
/// </summary>
public sealed record ShowRuler(byte Edge, ushort LengthTenthMm, ushort Marker) : Message
{
    public const ushort NoMarker = 0xFFFF;
}

public sealed record HideRuler : Message;

/// <summary>
/// The stretch of the phone's edge, in permille, through which the cursor comes and goes; the rest of the edge does
/// not return to the PC. From the PC: use it. From the phone: the user dragged it there.
/// </summary>
public sealed record SetGate(ushort From, ushort To) : Message;

/// <summary>
/// Put the phone's cursor at this point of its screen as the screen shows it: 0 is the left or top end,
/// <see cref="End"/> the right or bottom one. For controlling the phone from its picture in the window.
/// </summary>
public sealed record PointTo(ushort X, ushort Y) : Message
{
    public const ushort End = 0xFFFF;
}

/// <summary>
/// A piece of clipboard text (UTF-8), sent in either direction. A text longer than <see cref="MaxData"/> bytes
/// arrives as several chunks; the one with <paramref name="Last"/> set completes it.
/// </summary>
public sealed record ClipboardChunk(bool Last, byte[] Data) : Message
{
    public const int MaxData = 60_000;

    public bool Equals(ClipboardChunk? other) =>
        other is not null && other.Last == Last && other.Data.AsSpan().SequenceEqual(Data);

    public override int GetHashCode() => HashCode.Combine(Last, Data.Length);
}
