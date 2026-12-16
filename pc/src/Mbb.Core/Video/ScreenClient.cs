using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Mbb.Core.Video;

/// <summary>
/// Shows the phone's screen for as long as it lives: the phone records only while this is connected. See the phone's
/// ScreenServer for what goes over the wire. Only the newest picture is kept.
/// </summary>
public sealed class ScreenClient(int port, int maxSide, int bitRate) : IDisposable
{
    private const byte Size = 1, Data = 2;

    private readonly TcpClient _client = new() { NoDelay = true };
    private readonly object _gate = new();
    private VideoFrame? _latest;
    private bool _isNew;
    private volatile bool _closed;

    /// <summary>A new picture can be taken with <see cref="Take"/>. Raised on a background thread.</summary>
    public event Action? FrameReady;

    /// <summary>The picture ended by itself, and why. Raised on a background thread, at most once.</summary>
    public event Action<string>? Ended;

    public void Start() => new Thread(Run) { IsBackground = true, Name = "mbb-screen" }.Start();

    /// <summary>Hands over the newest picture if there has been one since the last call; valid only during the call.</summary>
    public bool Take(Action<VideoFrame> show)
    {
        lock (_gate)
        {
            if (!_isNew) return false;
            _isNew = false;
            show(_latest!);
            return true;
        }
    }

    private void Run()
    {
        H264Decoder? decoder = null;
        try
        {
            _client.Connect(IPAddress.Loopback, port);
            var stream = _client.GetStream();
            var request = new byte[6];
            BinaryPrimitives.WriteUInt16BigEndian(request, (ushort)maxSide);
            BinaryPrimitives.WriteInt32BigEndian(request.AsSpan(2), bitRate);
            stream.Write(request);

            var head = new byte[5];
            var body = new byte[256 * 1024];
            while (true)
            {
                stream.ReadExactly(head);
                var length = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(1));
                if (length is < 0 or > 32 * 1024 * 1024) throw new IOException($"piece of {length} bytes");
                if (body.Length < length) body = new byte[length * 3 / 2];
                stream.ReadExactly(body, 0, length);
                switch (head[0])
                {
                    case Size:
                        decoder?.Dispose();
                        decoder = new H264Decoder(
                            BinaryPrimitives.ReadUInt16BigEndian(body), BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(2)));
                        break;
                    case Data:
                        decoder?.Decode(body.AsSpan(0, length), Keep);
                        // Told only now, so a PC that cannot keep up slows the phone down instead of falling behind.
                        stream.WriteByte(0);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            if (!_closed) Ended?.Invoke(ex.Message);
        }
        finally
        {
            decoder?.Dispose();
            _client.Dispose();
        }
    }

    private void Keep(VideoFrame frame)
    {
        lock (_gate)
        {
            if (_latest is null || _latest.Width != frame.Width || _latest.Height != frame.Height)
                _latest = frame with { Bgra = new byte[frame.Bgra.Length] };
            frame.Bgra.CopyTo(_latest.Bgra, 0);
            _isNew = true;
        }
        FrameReady?.Invoke();
    }

    public void Dispose()
    {
        _closed = true;
        _client.Dispose(); // ends the thread's read
    }
}
