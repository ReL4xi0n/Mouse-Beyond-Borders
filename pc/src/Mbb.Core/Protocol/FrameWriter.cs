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
                BinaryPrimitives.WriteUInt16BigEndian(p[1..], e.X);
                BinaryPrimitives.WriteUInt16BigEndian(p[3..], e.Y);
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
        EdgeHit => (MessageType.EdgeHit, 5),
        _ => throw new ArgumentException($"Unknown message {message.GetType().Name}", nameof(message)),
    };
}
