using Mbb.Core.Input;
using Mbb.Core.Link;
using Mbb.Core.Protocol;

namespace Mbb.Core.Tests.Input;

public class ScreenControlTests
{
    private sealed class FakeLink : IPhoneLink
    {
        public List<Message> Sent { get; } = [];
        public bool IsConnected => true;
        public event Action<Message>? Received { add { } remove { } }
        public event Action? Disconnected { add { } remove { } }
        public void Send(Message message) => Sent.Add(message);
    }

    private static readonly ScanCode A = new(0x1E, false);

    private readonly FakeLink _link = new();
    private long _now = 100_000;
    private bool _crossed;
    private readonly ScreenControl _control;

    public ScreenControlTests() => _control = new ScreenControl(_link, () => _now, () => _crossed);

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 1, 65535, 65535)]
    [InlineData(0.5, 0.25, 32768, 16384)]
    [InlineData(-0.2, 1.7, 0, 65535)] // dragged out of the picture
    public void PointAt_SendsThePlaceOnThePicture(double x, double y, int wireX, int wireY)
    {
        _control.PointAt(x, y);
        Assert.Equal(new PointTo((ushort)wireX, (ushort)wireY), Assert.Single(_link.Sent));
    }

    [Fact]
    public void WhileThePointerIsParked_ItsPlaceOnThePictureMeansNothing()
    {
        // Crossed over the monitor's edge: the PC's pointer waits in the middle of the monitor, maybe on the picture.
        _crossed = true;
        _control.PointAt(0.13, 0.78);
        Assert.Empty(_link.Sent);

        _crossed = false;
        _control.PointAt(0.5, 0.25);
        Assert.Equal(new PointTo(32768, 16384), Assert.Single(_link.Sent));
    }

    [Fact]
    public void AFirstPress_AlsoWakesTheScreen_LaterOnesDoNot()
    {
        _control.Button(1, true);
        _control.Button(1, false);
        _now += 1000;
        _control.Button(2, true);

        Assert.Equal([new Wake(), new MouseButtons(1), new MouseButtons(0), new MouseButtons(2)], _link.Sent);
    }

    [Fact]
    public void Buttons_HoldTogether()
    {
        _control.Button(1, true);
        _control.Button(2, true);
        _control.Button(1, false);
        Assert.Equal(new MouseButtons(2), _link.Sent.Last());
    }

    [Fact]
    public void Wheel_SendsWholeNotches()
    {
        _control.Wheel(60, horizontal: false);
        Assert.Empty(_link.Sent);
        _control.Wheel(60, horizontal: false);
        _control.Wheel(-240, horizontal: true);
        Assert.Equal([new MouseWheel(1, 0), new MouseWheel(0, -2)], _link.Sent);
    }

    [Fact]
    public void Keys_GoToThePhone_UnknownOnesStayHere()
    {
        Assert.True(_control.Key(A, true));
        Assert.True(_control.Key(A, true)); // auto-repeat: taken, but nothing new to tell
        Assert.True(_control.Key(A, false));
        Assert.False(_control.Key(new ScanCode(0x7F, false), true));

        Assert.Equal(2, _link.Sent.Count);
        Assert.Equal(0x04, Assert.IsType<KeyboardReport>(_link.Sent[0]).Usages[0]);
        Assert.Equal(0, Assert.IsType<KeyboardReport>(_link.Sent[1]).Usages[0]);
    }

    [Fact]
    public void Release_LiftsWhatIsHeld_Once()
    {
        _control.Key(A, true);
        _control.Button(1, true);
        _link.Sent.Clear();

        _control.Release();
        _control.Release();

        Assert.Equal([new ReleaseAll()], _link.Sent);
        _control.Key(A, true);
        Assert.Equal(0x04, Assert.IsType<KeyboardReport>(_link.Sent.Last()).Usages[0]);
    }
}
