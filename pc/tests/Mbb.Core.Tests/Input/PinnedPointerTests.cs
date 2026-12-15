using Mbb.Core.Input;

namespace Mbb.Core.Tests.Input;

public class PinnedPointerTests
{
    private readonly PinnedPointer _pin = new(1920, 1080); // the middle of a 4K monitor

    [Fact]
    public void NothingIsDropped_WhenThePointerWasNeverPinned() =>
        Assert.False(_pin.IsStale(1925, 1082, 1820, 2119, nowMs: 0));

    [Fact]
    public void AMoveStillCountedFromTheMiddle_IsDropped_AfterThePointerWasPutAtTheEdge()
    {
        _pin.Pin();
        Assert.True(_pin.IsStale(1925, 1075, 1820, 2119, 0));
    }

    [Fact]
    public void AMoveThatArrivesBeforeThePointerIsPutAtTheEdge_IsDroppedToo()
    {
        _pin.Pin();
        Assert.True(_pin.IsStale(1925, 1075, 1920, 1080, 0));
    }

    [Fact]
    public void TheFirstMoveFromTheEdge_EndsIt()
    {
        _pin.Pin();
        Assert.True(_pin.IsStale(1925, 1075, 1820, 2119, 0));
        Assert.False(_pin.IsStale(1822, 2110, 1820, 2119, 5));
        Assert.False(_pin.IsStale(1925, 1075, 1820, 2119, 10)); // a pen may jump to the middle later on
    }

    [Fact]
    public void ThePointerIsNeverStuck_IfItCouldNotBePutAtTheEdge()
    {
        _pin.Pin();
        Assert.True(_pin.IsStale(1925, 1075, 1920, 1080, 1000));
        Assert.False(_pin.IsStale(1925, 1075, 1920, 1080, 1000 + PinnedPointer.GiveUpMs));
    }
}
