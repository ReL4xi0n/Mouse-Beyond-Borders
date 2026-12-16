using System.Buffers.Binary;

namespace Mbb.Core.Protocol;

/// <summary>Reads frames written by <see cref="FrameWriter"/>. Frames of unknown type are skipped.</summary>
public sealed class FrameReader(Stream stream)
{
    private readonly byte[] _header = new byte[2];

    /// <summary>Returns the next known message, or null when the stream ends.</summary>
    public Message? ReadNext()
    {
        while (true)
        {
            if (!ReadExactly(_header)) return null;
            int length = BinaryPrimitives.ReadUInt16BigEndian(_header);
            if (length == 0) continue;

            var body = new byte[length];
            if (!ReadExactly(body)) return null;

            var message = Decode((MessageType)body[0], body.AsSpan(1));
            if (message is not null) return message;
        }
    }

    private static Message? Decode(MessageType type, ReadOnlySpan<byte> p)
    {
        try
        {
            return type switch
            {
                MessageType.MouseMove => new MouseMove(
                    BinaryPrimitives.ReadInt16BigEndian(p), BinaryPrimitives.ReadInt16BigEndian(p[2..])),
                MessageType.MouseButtons => new MouseButtons(p[0]),
                MessageType.MouseWheel => new MouseWheel(unchecked((sbyte)p[0]), unchecked((sbyte)p[1])),
                MessageType.Keyboard => new KeyboardReport(p[0], p.Slice(1, KeyboardReport.KeyCount).ToArray()),
                MessageType.ReleaseAll => new ReleaseAll(),
                MessageType.Wake => new Wake(),
                MessageType.Ping => new Ping(BinaryPrimitives.ReadUInt32BigEndian(p)),
                MessageType.PointerSpeed => new PointerSpeed(BinaryPrimitives.ReadUInt16BigEndian(p)),
                MessageType.Pong =>new Pong(BinaryPrimitives.ReadUInt32BigEndian(p)),
                MessageType.ScreenInfo => new ScreenInfo(
                    BinaryPrimitives.ReadUInt16BigEndian(p), BinaryPrimitives.ReadUInt16BigEndian(p[2..]), p[4]),
                MessageType.EdgeHit => new EdgeHit(p[0], BinaryPrimitives.ReadUInt16BigEndian(p[1..])),
                MessageType.SetPhoneEdge => new SetPhoneEdge(p[0]),
                MessageType.SetPhoneTurn => new SetPhoneTurn(p[0]),
                MessageType.ShowRuler => new ShowRuler(
                    p[0], BinaryPrimitives.ReadUInt16BigEndian(p[1..]), BinaryPrimitives.ReadUInt16BigEndian(p[3..])),
                MessageType.HideRuler => new HideRuler(),
                MessageType.PointTo => new PointTo(
                    BinaryPrimitives.ReadUInt16BigEndian(p), BinaryPrimitives.ReadUInt16BigEndian(p[2..])),
                MessageType.SetGate => new SetGate(
                    BinaryPrimitives.ReadUInt16BigEndian(p), BinaryPrimitives.ReadUInt16BigEndian(p[2..])),
                MessageType.EnterAt => new EnterAt(p[0], BinaryPrimitives.ReadUInt16BigEndian(p[1..])),
                MessageType.ClipboardChunk => new ClipboardChunk((p[0] & 1) != 0, p[1..].ToArray()),
                _ => null,
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // payload shorter than its type needs: treat as unknown and skip
        }
    }

    private bool ReadExactly(byte[] buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }
}
