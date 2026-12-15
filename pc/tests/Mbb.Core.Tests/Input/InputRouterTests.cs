using System.Collections.Concurrent;
using System.Diagnostics;
using Mbb.Core.Input;
using Mbb.Core.Layout;
using Mbb.Core.Link;
using Mbb.Core.Protocol;

namespace Mbb.Core.Tests.Input;

public class InputRouterTests : IDisposable
{
    private sealed class FakeLink : IPhoneLink
    {
        public ConcurrentQueue<Message> Sent { get; } = new();
        public volatile bool Throw;
        public volatile bool Block;
        public bool IsConnected { get; set; } = true;
        public event Action<Message>? Received { add { } remove { } }
        public event Action? Disconnected;

        public void Send(Message message)
        {
            if (Block) Thread.Sleep(5000);
            if (Throw) throw new IOException("link is dead");
            Sent.Enqueue(message);
        }

        public void RaiseDisconnected() => Disconnected?.Invoke();
    }

    private static readonly ScanCode LCtrl = new(0x1D, false);
    private static readonly ScanCode LAlt = new(0x38, false);
    private static readonly ScanCode Home = new(0x47, true);
    private static readonly ScanCode A = new(0x1E, false);

    // Primary monitor 1920x1080: phone zone is the middle third of the bottom edge.
    private static readonly EdgeZone Zone = new(ScreenSide.Bottom, 1080, 640, 1280);

    private readonly FakeLink _link = new();
    private readonly InputRouter _router;

    public InputRouterTests() => _router = new InputRouter(_link, Zone);

    public void Dispose() => _router.Dispose();

    private static void Eventually(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(2)), "condition not met in time");

    private void EnterPhone() => Assert.True(_router.HandleMouseMove(960, 1079, 0, 5));

    [Fact]
    public void EntersPhone_WhenHittingZoneMovingDown()
    {
        EnterPhone();

        Assert.Equal(RouterMode.Phone, _router.Mode);
        Eventually(() => _link.Sent.Contains(new Wake()));
    }

    [Fact]
    public void DoesNotEnter_OutsideZoneOrMovingSideways()
    {
        Assert.False(_router.HandleMouseMove(100, 1079, 0, 5));  // left of the zone
        Assert.False(_router.HandleMouseMove(960, 1079, 5, 0));  // along the edge, not into it
        Assert.False(_router.HandleMouseMove(960, 500, 0, 5));   // middle of the screen
        Assert.Equal(RouterMode.Pc, _router.Mode);
    }

    [Fact]
    public void DoesNotEnter_WhilePaused()
    {
        _router.Paused = true;
        Assert.False(_router.HandleMouseMove(960, 1079, 0, 5));
        Assert.Equal(RouterMode.Pc, _router.Mode);

        _router.Paused = false;
        Assert.True(_router.HandleMouseMove(960, 1079, 0, 5));
    }

    [Fact]
    public void DoesNotEnter_WhenDisconnected()
    {
        _link.IsConnected = false;

        Assert.False(_router.HandleMouseMove(960, 1079, 0, 5));
        Assert.Equal(RouterMode.Pc, _router.Mode);
    }

    [Fact]
    public void PhoneMode_SwallowsAndForwardsMove()
    {
        EnterPhone();

        Assert.True(_router.HandleMouseMove(960, 540, 7, -4));
        Eventually(() => _link.Sent.Contains(new MouseMove(7, -4)));
    }

    [Fact]
    public void PcMode_PassesEverythingThrough()
    {
        Assert.False(_router.HandleKey(A, true));
        Assert.False(_router.HandleButton(0b1, true));
        Assert.False(_router.HandleWheel(120, false));
        Thread.Sleep(100);
        Assert.Empty(_link.Sent);
    }

    [Fact]
    public void Wheel_AccumulatesToNotches()
    {
        EnterPhone();

        Assert.True(_router.HandleWheel(60, horizontal: false));
        Assert.True(_router.HandleWheel(60, horizontal: false));
        _router.HandleWheel(-120, horizontal: false);
        _router.HandleWheel(240, horizontal: true);

        Eventually(() => _link.Sent.OfType<MouseWheel>().Count() == 3);
        Assert.Equal([new MouseWheel(1, 0), new MouseWheel(-1, 0), new MouseWheel(0, 2)], _link.Sent.OfType<MouseWheel>());
    }

    [Fact]
    public void Buttons_ForwardMaskInPhoneMode()
    {
        EnterPhone();

        Assert.True(_router.HandleButton(0b1, down: true));
        Assert.True(_router.HandleButton(0b10, down: true));
        Assert.True(_router.HandleButton(0b1, down: false));

        Eventually(() => _link.Sent.OfType<MouseButtons>().Count() == 3);
        Assert.Equal([new MouseButtons(1), new MouseButtons(3), new MouseButtons(2)], _link.Sent.OfType<MouseButtons>());
    }

    [Fact]
    public void Keys_SendKeyboardReportsInPhoneMode()
    {
        EnterPhone();

        Assert.True(_router.HandleKey(A, true));
        Assert.True(_router.HandleKey(A, true)); // auto-repeat: swallowed, nothing new sent
        Assert.True(_router.HandleKey(A, false));

        Eventually(() => _link.Sent.OfType<KeyboardReport>().Count() == 2);
        var reports = _link.Sent.OfType<KeyboardReport>().ToArray();
        Assert.Equal(new byte[] { 0x04, 0, 0, 0, 0, 0 }, reports[0].Usages);
        Assert.Equal(new byte[6], reports[1].Usages);
    }

    [Fact]
    public void EmergencyHotkey_ReturnsToPc_WhenLinkThrows()
    {
        EnterPhone();
        _link.Throw = true;

        _router.HandleKey(LCtrl, true);
        _router.HandleKey(LAlt, true);
        Assert.True(_router.HandleKey(Home, true)); // the hotkey itself is not passed to Windows

        Assert.Equal(RouterMode.Pc, _router.Mode);
    }

    [Fact]
    public void EmergencyHotkey_SendsReleaseAll()
    {
        EnterPhone();

        _router.HandleKey(LCtrl, true);
        _router.HandleKey(LAlt, true);
        _router.HandleKey(Home, true);

        Eventually(() => _link.Sent.Contains(new ReleaseAll()));
        Assert.Equal(RouterMode.Pc, _router.Mode);
    }

    [Fact]
    public void Hotkey_InPcMode_PassesThroughToWindows()
    {
        _router.HandleKey(LCtrl, true);
        _router.HandleKey(LAlt, true);

        Assert.False(_router.HandleKey(Home, true));
        Assert.False(_router.HandleKey(Home, false));
    }

    [Fact]
    public void AfterHotkey_ModifierUpsGoToPc()
    {
        EnterPhone();
        _router.HandleKey(LCtrl, true);
        _router.HandleKey(LAlt, true);
        _router.HandleKey(Home, true);

        Assert.False(_router.HandleKey(Home, false));
        Assert.False(_router.HandleKey(LAlt, false));
        Assert.False(_router.HandleKey(LCtrl, false));
    }

    [Fact]
    public void KeyUp_GoesWhereKeyDownWent()
    {
        Assert.False(_router.HandleKey(LCtrl, true)); // held on the PC
        EnterPhone();

        Assert.False(_router.HandleKey(LCtrl, false)); // so its release belongs to the PC

        Thread.Sleep(100);
        Assert.Empty(_link.Sent.OfType<KeyboardReport>());
    }

    [Fact]
    public void ButtonUp_GoesWhereButtonDownWent()
    {
        Assert.False(_router.HandleButton(0b1, true)); // dragging on the PC across the edge
        EnterPhone();

        Assert.False(_router.HandleButton(0b1, false));
    }

    [Fact]
    public void Disconnected_ForcesPc()
    {
        EnterPhone();
        RouterMode? changedTo = null;
        _router.ModeChanged += m => changedTo = m;

        _link.RaiseDisconnected();

        Assert.Equal(RouterMode.Pc, _router.Mode);
        Assert.Equal(RouterMode.Pc, changedTo);
    }

    [Fact]
    public void HandleMouse_DoesNotBlock_WhenLinkIsStalled()
    {
        EnterPhone();
        _link.Block = true;

        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) _router.HandleMouseMove(960, 540, 1, 1);
        _router.HandleKey(A, true);

        Assert.True(clock.ElapsedMilliseconds < 50, $"took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Entering_PostsEnterAtOppositeEdge()
    {
        Assert.True(_router.HandleMouseMove(960, 1079, 0, 5)); // the middle of the zone

        Eventually(() => _link.Sent.Contains(new EnterAt(EdgeHit.Top, 500)));
        Assert.True(_link.Sent.ToList().IndexOf(new Wake()) < _link.Sent.ToList().IndexOf(new EnterAt(EdgeHit.Top, 500)));
    }

    [Fact]
    public void Entering_ComesOutInsideThePhonesOwnGate()
    {
        _router.Gate = new PhoneGate(0, 0.1);
        Assert.True(_router.HandleMouseMove(960, 1079, 0, 5)); // the middle of the zone
        Eventually(() => _link.Sent.Contains(new EnterAt(EdgeHit.Top, 50)));
    }

    [Fact]
    public void ZoneCanChangeWhileRunning()
    {
        _router.Zone = new EdgeZone(ScreenSide.Right, 1920, 0, 360);

        Assert.False(_router.HandleMouseMove(960, 1079, 0, 5)); // the old zone no longer leads to the phone
        Assert.True(_router.HandleMouseMove(1919, 180, 5, 0));
        Eventually(() => _link.Sent.Contains(new EnterAt(EdgeHit.Left, 500)));
    }
}