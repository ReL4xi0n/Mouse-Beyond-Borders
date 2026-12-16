using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Mbb.Core.Protocol;

namespace Mbb.Core.Link;

/// <summary>
/// TCP connection to the input server through the `adb forward` port.
/// Sending is queued and done on its own thread; consecutive mouse moves are merged before sending.
/// Clipboard chunks wait until no input is queued and go at most one per <c>bulkInterval</c>, so a long text
/// never sits in front of mouse moves and pings on a slow link.
/// A ping every <c>pingInterval</c> keeps watch: no pong within <c>timeout</c> means the phone is gone.
/// </summary>
public sealed class PhoneLink(TimeSpan? pingInterval = null, TimeSpan? timeout = null, TimeSpan? bulkInterval = null)
    : IPhoneLink, IDisposable
{
    private readonly TimeSpan _pingInterval = pingInterval ?? TimeSpan.FromSeconds(1);
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(3);
    private readonly long _bulkIntervalMs = (long)(bulkInterval ?? TimeSpan.FromMilliseconds(80)).TotalMilliseconds;
    private readonly Channel<Message> _queue = Channel.CreateUnbounded<Message>(new() { SingleReader = true });
    private readonly System.Collections.Concurrent.ConcurrentQueue<Message> _bulk = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _stop = new();
    private TcpClient? _client;
    private NetworkStream? _stream;
    private long _lastPongTicks;
    private uint _pingSeq;
    private int _disconnected; // 0 = no, 1 = yes (set once)

    public event Action<Message>? Received;
    public event Action? Disconnected;

    public bool IsConnected => _stream is not null && Volatile.Read(ref _disconnected) == 0;

    public void Send(Message message)
    {
        if (message is ClipboardChunk) _bulk.Enqueue(message);
        else _queue.Writer.TryWrite(message);
        _signal.Release();
    }

    public void Connect(int port)
    {
        _client = new TcpClient { NoDelay = true };
        _client.Connect(IPAddress.Loopback, port);
        _stream = _client.GetStream();
        Volatile.Write(ref _lastPongTicks, Environment.TickCount64);

        new Thread(SendLoop) { IsBackground = true, Name = "mbb-send" }.Start();
        new Thread(ReceiveLoop) { IsBackground = true, Name = "mbb-receive" }.Start();
        new Thread(WatchLoop) { IsBackground = true, Name = "mbb-watch" }.Start();
    }

    private void SendLoop()
    {
        var reader = _queue.Reader;
        long nextBulk = 0;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                if (reader.TryRead(out var message))
                {
                    if (message is MouseMove move) message = Coalesce(reader, move);
                    // Only the last of several points matters.
                    while (message is PointTo && reader.TryPeek(out var next) && next is PointTo && reader.TryRead(out _))
                        message = next;
                    _stream!.Write(FrameWriter.Encode(message));
                    continue;
                }
                var now = Environment.TickCount64;
                if (now >= nextBulk && _bulk.TryDequeue(out var chunk))
                {
                    _stream!.Write(FrameWriter.Encode(chunk));
                    nextBulk = now + _bulkIntervalMs;
                    continue;
                }
                _signal.Wait(_bulk.IsEmpty ? Timeout.Infinite : (int)Math.Max(1, nextBulk - now), _stop.Token);
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested) { }
        catch (Exception) { Lost(); }
    }

    /// <summary>Merges queued moves that directly follow <paramref name="first"/>, without overflowing a short.</summary>
    private static MouseMove Coalesce(ChannelReader<Message> reader, MouseMove first)
    {
        int dx = first.Dx, dy = first.Dy;
        while (reader.TryPeek(out var next) && next is MouseMove m
               && Fits(dx + m.Dx) && Fits(dy + m.Dy)
               && reader.TryRead(out _))
        {
            dx += m.Dx;
            dy += m.Dy;
        }
        return new MouseMove((short)dx, (short)dy);
    }

    private static bool Fits(int v) => v is >= short.MinValue and <= short.MaxValue;

    private void ReceiveLoop()
    {
        try
        {
            var reader = new FrameReader(_stream!);
            while (reader.ReadNext() is { } message)
            {
                if (message is Pong) Volatile.Write(ref _lastPongTicks, Environment.TickCount64);
                else Received?.Invoke(message);
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested) { return; }
        catch (Exception) { }
        Lost();
    }

    private void WatchLoop()
    {
        while (!_stop.IsCancellationRequested && Volatile.Read(ref _disconnected) == 0)
        {
            Send(new Ping(++_pingSeq));
            var waitMs = (int)Math.Min(_pingInterval.TotalMilliseconds, _timeout.TotalMilliseconds / 2);
            if (_stop.Token.WaitHandle.WaitOne(waitMs)) return;
            var silentFor = Environment.TickCount64 - Volatile.Read(ref _lastPongTicks);
            if (silentFor > _timeout.TotalMilliseconds) Lost();
        }
    }

    private void Lost()
    {
        if (Interlocked.Exchange(ref _disconnected, 1) != 0) return;
        try { _client?.Close(); } catch { /* already closed */ }
        Disconnected?.Invoke();
    }

    public void Dispose()
    {
        _stop.Cancel();
        Interlocked.Exchange(ref _disconnected, 1);
        _queue.Writer.TryComplete();
        _client?.Dispose();
    }
}
