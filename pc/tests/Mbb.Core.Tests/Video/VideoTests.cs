using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Mbb.Core.Video;

namespace Mbb.Core.Tests.Video;

public class VideoTests
{
    /// <summary>320x176, 12 frames: red and green above, blue and white below (made with ffmpeg).</summary>
    private static byte[] FourColours => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Video", "four-colours.h264"));

    [Theory]
    [InlineData(16, 128, 128, 0, 0, 0)]
    [InlineData(235, 128, 128, 255, 255, 255)]
    [InlineData(63, 102, 240, 255, 0, 0)]   // BT.709 red
    [InlineData(173, 42, 26, 0, 255, 0)]    // green
    [InlineData(32, 240, 118, 0, 0, 255)]   // blue
    public void Nv12_BecomesTheRightColour(byte y, byte u, byte v, int r, int g, int b)
    {
        // 2x2 pixels in rows of 4: the last two bytes of a row are padding and must not show.
        byte[] nv12 = [y, y, 99, 99, y, y, 99, 99, u, v, 99, 99];
        var bgra = new byte[2 * 2 * 4];

        Nv12.ToBgra(nv12, stride: 4, planeHeight: 2, width: 2, height: 2, bgra);

        for (var i = 0; i < 4; i++)
        {
            Assert.InRange(bgra[i * 4], b - 3, b + 3);
            Assert.InRange(bgra[i * 4 + 1], g - 3, g + 3);
            Assert.InRange(bgra[i * 4 + 2], r - 3, r + 3);
            Assert.Equal(255, bgra[i * 4 + 3]);
        }
    }

    [Fact]
    public void Decoder_GivesEachFrameAtOnce()
    {
        using var decoder = new H264Decoder(320, 176);
        var seen = new List<(int Fed, VideoFrame Frame)>();
        var fed = 0;
        foreach (var frame in Frames(FourColours))
        {
            fed++;
            decoder.Decode(frame, f => seen.Add((fed, f)));
        }

        Assert.Equal(12, fed);
        // "At once": a decoder that holds frames back would make the phone lag behind the mouse.
        Assert.Equal(Enumerable.Range(1, 12), seen.Select(s => s.Fed));
        AssertFourColours(seen[^1].Frame);
    }

    [Fact]
    public async Task Client_AsksShowsAndConfirmsEveryPiece()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var shown = new SemaphoreSlim(0);
        using var client = new ScreenClient(((IPEndPoint)listener.LocalEndpoint).Port, maxSide: 1600, bitRate: 6_000_000);
        client.FrameReady += () => shown.Release();
        client.Start();

        using var phone = await listener.AcceptTcpClientAsync();
        var stream = phone.GetStream();
        var request = new byte[6];
        await stream.ReadExactlyAsync(request);
        Assert.Equal(1600, BinaryPrimitives.ReadUInt16BigEndian(request));
        Assert.Equal(6_000_000, BinaryPrimitives.ReadInt32BigEndian(request.AsSpan(2)));

        stream.Write([1, 0, 0, 0, 4, 320 >> 8, 320 & 255, 0, 176]);
        foreach (var frame in Frames(FourColours))
        {
            var head = new byte[5];
            head[0] = 2;
            BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(1), frame.Length);
            stream.Write(head);
            stream.Write(frame);
            Assert.Equal(0, stream.ReadByte()); // taken: the phone may send another
            Assert.True(await shown.WaitAsync(TimeSpan.FromSeconds(5)));
        }

        VideoFrame? last = null;
        Assert.True(client.Take(f => last = f with { Bgra = [.. f.Bgra] }));
        Assert.False(client.Take(_ => { })); // nothing new since
        AssertFourColours(last!);
        listener.Stop();
    }

    [Fact]
    public async Task Client_TellsWhenThePhoneEndsThePicture()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var ended = new TaskCompletionSource<string>();
        using var client = new ScreenClient(((IPEndPoint)listener.LocalEndpoint).Port, 1600, 6_000_000);
        client.Ended += why => ended.TrySetResult(why);
        client.Start();
        (await listener.AcceptTcpClientAsync()).Close();

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        listener.Stop();
    }

    [Fact]
    public async Task Client_IsQuiet_WhenWeCloseItOurselves()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var ended = false;
        var client = new ScreenClient(((IPEndPoint)listener.LocalEndpoint).Port, 1600, 6_000_000);
        client.Ended += _ => ended = true;
        client.Start();
        using var phone = await listener.AcceptTcpClientAsync();

        client.Dispose();

        var buffer = new byte[16];
        var stream = phone.GetStream();
        stream.ReadTimeout = 5000;
        while (stream.Read(buffer) > 0) { } // the phone sees the end and stops recording
        await Task.Delay(50);
        Assert.False(ended);
        listener.Stop();
    }

    private static void AssertFourColours(VideoFrame frame)
    {
        Assert.Equal((320, 176), (frame.Width, frame.Height));
        Assert.Equal("red", Name(frame, 40, 40));
        Assert.Equal("green", Name(frame, 280, 40));
        Assert.Equal("blue", Name(frame, 40, 140));
        Assert.Equal("white", Name(frame, 280, 140));
    }

    private static string Name(VideoFrame frame, int x, int y)
    {
        var i = (y * frame.Width + x) * 4;
        return (frame.Bgra[i + 2] > 200, frame.Bgra[i + 1] > 200, frame.Bgra[i] > 200) switch
        {
            (true, false, false) => "red",
            (false, true, false) => "green",
            (false, false, true) => "blue",
            (true, true, true) => "white",
            _ => $"{frame.Bgra[i + 2]},{frame.Bgra[i + 1]},{frame.Bgra[i]}",
        };
    }

    /// <summary>Cuts the stream before each access unit delimiter (type 9), so each piece is one frame.</summary>
    private static List<byte[]> Frames(byte[] stream)
    {
        var starts = new List<int>();
        for (var i = 0; i + 4 < stream.Length; i++)
            if (stream[i] == 0 && stream[i + 1] == 0 && stream[i + 2] == 0 && stream[i + 3] == 1 && (stream[i + 4] & 31) == 9) starts.Add(i);
        return [.. starts.Select((s, n) => stream[s..(n + 1 < starts.Count ? starts[n + 1] : stream.Length)])];
    }
}
