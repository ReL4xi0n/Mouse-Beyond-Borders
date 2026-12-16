using System.Buffers.Binary;

namespace Mbb.Core.Protocol;

/// <summary>Frame = u16 length (of type + payload) | u8 type | payload. Big-endian.</summary>
public static class FrameWriter
{
    public static byte[] Encode(Message message)
    {
        var (type, payloadLength) = Describe(message);
        var frame = new byte[3 + payloadLength];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)(1 + payloadLength));
        frame[2] = (byte)type;
        var p = frame.AsSpan(3);

        switch (message)
        {
            case MouseMove m:
                BinaryPrimitives.WriteInt16BigEndian(p, m.Dx);
                BinaryPrimitives.WriteInt16BigEndian(p[2..], m.Dy);
                break;
            case MouseButtons b:
                p[0] = b.Mask;
                break;
            case MouseWheel w:
                p[0] = unchecked((byte)w.Vertical);
                p[1] = unchecked((byte)w.Horizontal);
                break;
            case KeyboardReport k:
                if (k.Usages.Length != KeyboardReport.KeyCount)
                    throw new ArgumentException($"Keyboard report needs {KeyboardReport.KeyCount} usages.", nameof(message));
                p[0] = k.Modifiers;
                k.Usages.CopyTo(p[1..]);
                break;
            case Ping ping:
                BinaryPrimitives.WriteUInt32BigEndian(p, ping.Seq);
                break;
            case Pong pong:
                BinaryPrimitives.WriteUInt32BigEndian(p, pong.Seq);
                break;
            case PointerSpeed speed:
                BinaryPrimitives.WriteUInt16BigEndian(p, speed.Permille);
                break;
            case ScreenInfo s:
                BinaryPrimitives.WriteUInt16BigEndian(p, s.Width);
                BinaryPrimitives.WriteUInt16BigEndian(p[2..], s.Height);
                p[4] = s.Rotation;
                break;
            case EdgeHit e:
                p[0] = e.Edge;
                BinaryPrimitives.WriteUInt16BigEndian(p[1..], e.Along);
                break;
            case SetPhoneEdge s:
                p[0] = s.Edge;
                break;
            case SetPhoneTurn t:
                p[0] = t.Turn;
                break;
            case ShowRuler r:
                p[0] = r.Edge;
                BinaryPrimitives.WriteUInt16BigEndian(p[1..], r.LengthTenthMm);
                BinaryPrimitives.WriteUInt16BigEndian(p[3..], r.Marker);
                break;
            case SetGate g:
                BinaryPrimitives.WriteUInt16BigEndian(p, g.From);
                BinaryPrimitives.WriteUInt16BigEndian(p[2..], g.To);
                break;
            case PointTo t:
                BinaryPrimitives.WriteUInt16BigEndian(p, t.X);
                BinaryPrimitives.WriteUInt16BigEndian(p[2..], t.Y);
                break;
            case EnterAt a:
                p[0] = a.Edge;
                BinaryPrimitives.WriteUInt16BigEndian(p[1..], a.Along);
                break;
            case ClipboardChunk c:
                p[0] = c.Last ? (byte)1 : (byte)0;
                c.Data.CopyTo(p[1..]);
                break;
        }
        return frame;
    }

    private static (MessageType Type, int PayloadLength) Describe(Message message) => message switch
    {
        MouseMove => (MessageType.MouseMove, 4),
        MouseButtons => (MessageType.MouseButtons, 1),
        MouseWheel => (MessageType.MouseWheel, 2),
        KeyboardReport => (MessageType.Keyboard, 1 + KeyboardReport.KeyCount),
        ReleaseAll => (MessageType.ReleaseAll, 0),
        Wake => (MessageType.Wake, 0),
        Ping => (MessageType.Ping, 4),
        Pong => (MessageType.Pong, 4),
        PointerSpeed => (MessageType.PointerSpeed, 2),
        ScreenInfo => (MessageType.ScreenInfo, 5),
        EdgeHit => (MessageType.EdgeHit, 3),
        SetPhoneEdge => (MessageType.SetPhoneEdge, 1),
        SetPhoneTurn => (MessageType.SetPhoneTurn, 1),
        ShowRuler => (MessageType.ShowRuler, 5),
        HideRuler => (MessageType.HideRuler, 0),
        SetGate => (MessageType.SetGate, 4),
        EnterAt => (MessageType.EnterAt, 3),
        PointTo => (MessageType.PointTo, 4),
        ClipboardChunk c when c.Data.Length <= ClipboardChunk.MaxData => (MessageType.ClipboardChunk, 1 + c.Data.Length),
        ClipboardChunk => throw new ArgumentException($"Clipboard chunk over {ClipboardChunk.MaxData} bytes.", nameof(message)),
        _ => throw new ArgumentException($"Unknown message {message.GetType().Name}", nameof(message)),
    };
}
