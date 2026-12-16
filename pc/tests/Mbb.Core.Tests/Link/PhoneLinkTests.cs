using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Mbb.Core.Link;
using Mbb.Core.Protocol;

namespace Mbb.Core.Tests.Link;

public class PhoneLinkTests
{
    private static (TcpListener Listener, int Port) Listen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return (listener, ((IPEndPoint)listener.LocalEndpoint).Port);
    }

    [Fact]
    public async Task Send_CoalescesMouseMoves()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromHours(1));
        // Queued before the connection exists, so the sender sees all three at once.
        link.Send(new MouseMove(1, 1));
        link.Send(new MouseMove(1, 1));
        link.Send(new MouseMove(1, 1));

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        var first = new FrameReader(server.GetStream()).ReadNext();

        Assert.Equal(new MouseMove(3, 3), first);
        listener.Stop();
    }

    [Fact]
    public async Task Send_SkipsPointsThatAreAlreadyOld()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromHours(1));
        link.Send(new PointTo(1, 1));
        link.Send(new PointTo(2, 2));
        link.Send(new MouseButtons(1)); // pressed here: this point must not be skipped
        link.Send(new PointTo(3, 3));

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        var reader = new FrameReader(server.GetStream());

        Assert.Equal(new PointTo(2, 2), reader.ReadNext());
        Assert.Equal(new MouseButtons(1), reader.ReadNext());
        Assert.Equal(new PointTo(3, 3), reader.ReadNext());
        listener.Stop();
    }

    [Fact]
    public async Task Send_KeepsOrderOfOtherMessages()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromHours(1));
        link.Send(new MouseMove(1, 0));
        link.Send(new MouseButtons(1));
        link.Send(new MouseMove(2, 0));

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        var reader = new FrameReader(server.GetStream());

        Assert.Equal(new MouseMove(1, 0), reader.ReadNext());
        Assert.Equal(new MouseButtons(1), reader.ReadNext());
        Assert.Equal(new MouseMove(2, 0), reader.ReadNext());
        listener.Stop();
    }

    [Fact]
    public async Task Received_RaisedForPhoneMessages()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromHours(1));
        var got = new TaskCompletionSource<Message>();
        link.Received += m => got.TrySetResult(m);

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        server.GetStream().Write(FrameWriter.Encode(new ScreenInfo(1080, 2340, 0)));

        Assert.Equal(new ScreenInfo(1080, 2340, 0), await got.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        listener.Stop();
    }

    [Fact]
    public async Task Disconnected_FiresWhenPongsStop()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromMilliseconds(100), timeout: TimeSpan.FromMilliseconds(600));
        var gone = new TaskCompletionSource();
        link.Disconnected += () => gone.TrySetResult();
        var clock = Stopwatch.StartNew();

        link.Connect(port);
        using var silentServer = await listener.AcceptTcpClientAsync(); // accepts, never answers pings

        await gone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.InRange(clock.Elapsed, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(3));
        Assert.False(link.IsConnected);
        listener.Stop();
    }

    [Fact]
    public async Task StaysConnected_WhilePongsArrive()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromMilliseconds(100), timeout: TimeSpan.FromMilliseconds(600));
        var disconnected = false;
        link.Disconnected += () => disconnected = true;

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        var stream = server.GetStream();
        var echo = Task.Run(() =>
        {
            var reader = new FrameReader(stream);
            while (reader.ReadNext() is { } m)
                if (m is Ping p) stream.Write(FrameWriter.Encode(new Pong(p.Seq)));
        });

        await Task.Delay(1500);
        Assert.False(disconnected);
        Assert.True(link.IsConnected);
        listener.Stop();
    }

    /// <summary>The link pings once as soon as it connects; these tests look past it.</summary>
    private static Message? NextNotPing(FrameReader reader)
    {
        while (true)
        {
            var m = reader.ReadNext();
            if (m is not Ping) return m;
        }
    }

    [Fact]
    public async Task Clipboard_YieldsToInput()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromHours(1), bulkInterval: TimeSpan.FromMilliseconds(50));
        link.Send(new ClipboardChunk(false, new byte[10]));
        link.Send(new ClipboardChunk(true, new byte[10]));
        link.Send(new MouseMove(5, 0));

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        var reader = new FrameReader(server.GetStream());

        Assert.Equal(new MouseMove(5, 0), NextNotPing(reader));
        Assert.IsType<ClipboardChunk>(NextNotPing(reader));
        Assert.IsType<ClipboardChunk>(NextNotPing(reader));
        listener.Stop();
    }

    [Fact]
    public async Task Clipboard_ChunksArePaced()
    {
        var (listener, port) = Listen();
        using var link = new PhoneLink(pingInterval: TimeSpan.FromHours(1), bulkInterval: TimeSpan.FromMilliseconds(100));
        for (var i = 0; i < 3; i++) link.Send(new ClipboardChunk(i == 2, new byte[10]));

        link.Connect(port);
        using var server = await listener.AcceptTcpClientAsync();
        var reader = new FrameReader(server.GetStream());
        NextNotPing(reader);
        var clock = Stopwatch.StartNew();
        NextNotPing(reader);
        NextNotPing(reader);
        Assert.True(clock.ElapsedMilliseconds >= 180, $"3 chunks in {clock.ElapsedMilliseconds} ms");
        listener.Stop();
    }
}
