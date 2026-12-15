using Mbb.Core.Input;
using Mbb.Core.Layout;
using Mbb.Core.Protocol;

namespace Mbb.Core.Tests.Layout;

public class RulerTests
{
    // 4 pixels per millimetre both ways.
    private static readonly MonitorInfo Primary = new("A", new Rect(0, 0, 1920, 1080), Primary: true, WidthMm: 480, HeightMm: 270);
    private static readonly PhoneSize Phone = new(Long: 150, Short: 70);

    private static PhonePlacement Under(double center = 0.5, int turn = 1) => new("A", ScreenSide.Bottom, center, turn, Phone);

    private static EdgeZone Zone(PhonePlacement p, params MonitorInfo[] monitors) =>
        PhoneLayout.Zone(monitors.Length == 0 ? [Primary] : monitors, p);

    [Fact]
    public void Zone_IsAsLongAsThePhoneEdgeFacingIt()
    {
        Assert.Equal(new EdgeZone(ScreenSide.Bottom, 1080, 660, 1260), Zone(Under(turn: 1))); // lying: 150 mm
        Assert.Equal(new EdgeZone(ScreenSide.Bottom, 1080, 820, 1100), Zone(Under(turn: 0))); // standing: 70 mm
    }

    [Fact]
    public void Zone_AssumesAnOrdinaryScreen_WhenTheMonitorSizeIsUnknown()
    {
        var zone = Zone(Under(), new MonitorInfo("A", Primary.Bounds, true));
        Assert.Equal(567, zone.To - zone.From); // 150 mm at 96 dpi
    }

    [Fact]
    public void Zone_UsesTheRightSide_WhenATurnedMonitorReportsItsUnturnedSize()
    {
        var zone = Zone(Under(), new MonitorInfo("A", new Rect(0, 0, 1080, 1920), true, WidthMm: 480, HeightMm: 270));
        Assert.Equal(600, zone.To - zone.From);
    }

    [Fact]
    public void Zone_NeverGoesPastTheSide()
    {
        Assert.Equal(new EdgeZone(ScreenSide.Bottom, 1080, 0, 1920), Zone(Under() with { Size = new PhoneSize(900, 70) }));
    }

    [Fact]
    public void Snap_KeepsThePhoneSize()
    {
        Assert.Equal(Phone, PhoneLayout.Snap([Primary], 960, 1150, 1, Phone)!.Size);
    }

    [Fact]
    public void Move_PutsTheMiddleThere_AndKeepsTheRest()
    {
        Assert.Equal(Under(0.4), Ruler.Move([Primary], Under(), 768, 1050));
    }

    [Fact]
    public void Move_CatchesOnTheMonitorsMiddle()
    {
        Assert.Equal(0.5, Ruler.Move([Primary], Under(0.4), 964, 1050).Center); // 1 mm off
        Assert.NotEqual(0.5, Ruler.Move([Primary], Under(0.4), 980, 1050).Center); // 5 mm off
    }

    [Fact]
    public void Move_StopsWhereThePhoneMeetsTheCorner()
    {
        // The zone is 600 px long, so its middle gets no nearer to the corner than 300.
        Assert.Equal(300 / 1920.0, Ruler.Move([Primary], Under(), 100, 1070).Center, 4);
    }

    [Fact]
    public void Move_ReachesAnotherSide()
    {
        var moved = Ruler.Move([Primary], Under(), 1900, 540);
        Assert.Equal((ScreenSide.Right, 1), (moved.Side, moved.Turn));
    }

    [Fact]
    public void Resize_MovesOneEnd_AndLeavesTheOther()
    {
        var zone = Zone(Ruler.Resize([Primary], Under(), atStart: false, at: 1180));
        Assert.Equal((660, 1180), (zone.From, zone.To));
        zone = Zone(Ruler.Resize([Primary], Under(), atStart: true, at: 560));
        Assert.Equal((560, 1260), (zone.From, zone.To));
    }

    [Fact]
    public void Resize_ChangesOnlyTheEdgeFacingTheMonitor()
    {
        Assert.Equal(new PhoneSize(130, 70), Ruler.Resize([Primary], Under(turn: 1), false, 1180).Size);
        Assert.Equal(new PhoneSize(150, 90), Ruler.Resize([Primary], Under(turn: 0), false, 1180).Size);
    }

    [Fact]
    public void Resize_StopsAtASmallPhone_AndAtTheMonitorsEnd()
    {
        Assert.Equal(Ruler.MinMm, Ruler.Resize([Primary], Under(), false, 100).Size!.Long);
        Assert.Equal(1920, Zone(Ruler.Resize([Primary], Under(), false, 5000)).To);
    }

    [Fact]
    public void StretchMm_IsWhereTheMonitorsRulerLiesOnItsOwnScale()
    {
        Assert.Equal((-75, 75), Ruler.StretchMm([Primary], Under()));
        Assert.Equal((-123, 27), Ruler.StretchMm([Primary], Under(0.4)));
    }

    [Fact]
    public void ForPhone_MeasuresThePhonesOwnEdge_WhateverTheMonitorsRulerIsSetTo()
    {
        var narrow = Ruler.Resize([Primary], Under(), atStart: true, at: 1220); // the monitor's right 10 mm
        Assert.Equal(new ShowRuler(EdgeHit.Top, 1480, ShowRuler.NoMarker), Ruler.ForPhone([Primary], narrow, PhoneSize.Ordinary, null));
        Assert.Equal(new ShowRuler(EdgeHit.Left, 680, ShowRuler.NoMarker),
            Ruler.ForPhone([Primary], Under() with { Side = ScreenSide.Right }, PhoneSize.Ordinary, null));
    }

    [Fact]
    public void ForPhone_MarksWhereThePointerWouldComeOut()
    {
        var placement = Under() with { Gate = new PhoneGate(0.2, 0.4) };
        Assert.Equal(300, Ruler.ForPhone([Primary], placement, PhoneSize.Ordinary, (960, 1000))!.Marker);
        Assert.Equal(200, Ruler.ForPhone([Primary], placement, PhoneSize.Ordinary, (660, 1000))!.Marker);
        Assert.Equal(ShowRuler.NoMarker, Ruler.ForPhone([Primary], placement, PhoneSize.Ordinary, (500, 1000))!.Marker); // beside it
        Assert.Equal(ShowRuler.NoMarker, Ruler.ForPhone([Primary], placement, PhoneSize.Ordinary, (960, 400))!.Marker); // far from the edge
    }

    [Fact]
    public void DraggingTheMonitorsRuler_LeavesThePhonesAlone()
    {
        var gate = new PhoneGate(0, 0.07);
        var from = Under() with { Gate = gate };
        Assert.Equal(gate, Ruler.Move([Primary], from, 768, 1050).Gate);
        Assert.Equal(gate, Ruler.Resize([Primary], from, atStart: false, at: 1180).Gate);
    }

    [Fact]
    public void TheMonitorsRight10Mm_CanLeadToThePhonesLeft10Mm()
    {
        var placement = Ruler.Resize([Primary], Under(), atStart: true, at: 1220) with { Gate = new PhoneGate(0, 0.1) };
        var zone = Zone(placement);
        Assert.Equal((1220, 1260), (zone.From, zone.To));
        Assert.Equal(0, placement.Gate!.ToEdge(zone.AlongPermille(1220, 1079)));
        Assert.Equal(100, placement.Gate.ToEdge(zone.AlongPermille(1260, 1079)));
        Assert.Equal((1240, 1079), zone.PointAt(placement.Gate.ToZone(50), inset: 0)); // and back
    }

    [Fact]
    public void Gate_ClampsWhatLiesBesideIt_AndSurvivesNonsense()
    {
        var gate = new PhoneGate(0.2, 0.4);
        Assert.Equal((0, 1000), (gate.ToZone(100), gate.ToZone(900)));
        Assert.Equal(0, new PhoneGate(0.5, 0.5).ToZone(500));
        Assert.Equal((0, 1000), (new PhoneGate(-3, 7).ToEdge(0), new PhoneGate(-3, 7).ToEdge(1000)));
    }

    [Fact]
    public void OffsetMm_IsMeasuredFromTheMonitorsMiddle()
    {
        Assert.Equal(0, Ruler.OffsetMm([Primary], Under()), 1);
        Assert.Equal(-48, Ruler.OffsetMm([Primary], Under(0.4)), 1);
    }
}
