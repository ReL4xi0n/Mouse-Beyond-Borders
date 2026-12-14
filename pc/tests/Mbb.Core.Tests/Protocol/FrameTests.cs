using Mbb.Core.Protocol;

namespace Mbb.Core.Tests.Protocol;

public class FrameTests
{
    [Fact]
    public void Encode_MouseMove()
    {
        Assert.Equal(
            new byte[] { 0x00, 0x05, 0x01, 0xFF, 0xFE, 0x01, 0x2C },
            FrameWriter.Encode(new MouseMove(-2, 300)));
    }

    [Fact]
    public void Encode_Keyboard()
    {
        Assert.Equal(
            new byte[] { 0x00, 0x08, 0x04, 0x02, 0x04, 0, 0, 0, 0, 0 },
            FrameWriter.Encode(new KeyboardReport(0x02, [0x04, 0, 0, 0, 0, 0])));
    }

    [Fact]
    public void Encode_ReleaseAll()
    {
        Assert.Equal(new byte[] { 0x00, 0x01, 0x05 }, FrameWriter.Encode(new ReleaseAll()));
    }

    public static TheoryData<Message> AllMessages() => new()
    {
        new MouseMove(-32768, 32767),
        new MouseButtons(0b1_0101),
        new MouseWheel(-3, 2),
        new KeyboardReport(0x41, [0x04, 0x2F, 0x33, 0, 0, 0]),
        new ReleaseAll(),
        new Wake(),
        new Ping(0xFFFF_FFFE),
        new Pong(7),
        new ScreenInfo(1080, 2340, 3),
        new EdgeHit(EdgeHit.Top, 540, 0),
        new PointerSpeed(1500),
    };

    [Fact]
    public void Encode_PointerSpeed()
    {
        Assert.Equal(new byte[] { 0x00, 0x03, 0x08, 0x05, 0xDC }, FrameWriter.Encode(new PointerSpeed(1500)));
    }

    [Theory]
    [InlineData(1.0, 1000)]
    [InlineData(0.75, 750)]
    [InlineData(0.0, 100)]    // never stops the cursor
    [InlineData(99.0, 10000)] // never makes it uncontrollable
    [InlineData(double.NaN, 1000)]
    public void PointerSpeed_FromMultiplier(double multiplier, int permille)
    {
        Assert.Equal(new PointerSpeed((ushort)permille), PointerSpeed.FromMultiplier(multiplier));
    }

    [Theory]
    [MemberData(nameof(AllMessages))]
    public void RoundTrip_AllTypes(Message message)
    {
        var reader = new FrameReader(new MemoryStream(FrameWriter.Encode(message)));

        var decoded = reader.ReadNext();

        if (message is KeyboardReport expected)
        {
            var actual = Assert.IsType<KeyboardReport>(decoded);
            Assert.Equal(expected.Modifiers, actual.Modifiers);
            Assert.Equal(expected.Usages, actual.Usages);
        }
        else
        {
            Assert.Equal(message, decoded);
        }
        Assert.Null(reader.ReadNext());
    }

    [Fact]
    public void ReadNext_SkipsUnknownType()
    {
        byte[] unknown = [0x00, 0x03, 0x7E, 0xAA, 0xBB];
        var stream = new MemoryStream([.. unknown, .. FrameWriter.Encode(new Pong(7))]);

        Assert.Equal(new Pong(7), new FrameReader(stream).ReadNext());
    }

    [Fact]
    public void Encode_EdgeHit()
    {
        Assert.Equal(
            new byte[] { 0x00, 0x06, 0x83, 0x00, 0x02, 0x1C, 0x00, 0x00 },
            FrameWriter.Encode(new EdgeHit(EdgeHit.Top, 540, 0)));
    }

    [Fact]
    public void ReadNext_ReturnsNullAtEnd()
    {
        Assert.Null(new FrameReader(new MemoryStream()).ReadNext());
    }
}
