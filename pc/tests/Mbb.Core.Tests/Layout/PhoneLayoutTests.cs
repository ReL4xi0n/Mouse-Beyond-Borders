using Mbb.Core.Input;
using Mbb.Core.Layout;

namespace Mbb.Core.Tests.Layout;

public class PhoneLayoutTests
{
    private static readonly MonitorInfo Primary = new(@"\\.\DISPLAY1", new Rect(0, 0, 1920, 1080), Primary: true);
    private static readonly MonitorInfo RightOfPrimary = new(@"\\.\DISPLAY2", new Rect(1920, 0, 3840, 1080), Primary: false);

    [Fact]
    public void Zone_DefaultIsMiddleThirdOfPrimaryBottom()
    {
        Assert.Equal(new EdgeZone(ScreenSide.Bottom, 1080, 640, 1280), PhoneLayout.Zone([Primary], PhonePlacement.Default));
    }

    [Fact]
    public void Zone_RightSide_CenteredAtQuarter()
    {
        // A third of 1080 is 360, centred at 270: 90..450.
        var zone = PhoneLayout.Zone([Primary], new PhonePlacement(Primary.Device, ScreenSide.Right, 0.25));
        Assert.Equal(new EdgeZone(ScreenSide.Right, 1920, 90, 450), zone);
    }

    [Fact]
    public void Zone_IsClampedInsideTheSide()
    {
        var zone = PhoneLayout.Zone([Primary], new PhonePlacement(Primary.Device, ScreenSide.Top, 0.0));
        Assert.Equal(new EdgeZone(ScreenSide.Top, 0, 0, 640), zone);
    }

    [Fact]
    public void Zone_FallsBackToPrimary_WhenMonitorIsGone()
    {
        var zone = PhoneLayout.Zone([Primary], new PhonePlacement(@"\\.\DISPLAY7", ScreenSide.Left, 0.3));
        Assert.Equal(PhoneLayout.Zone([Primary], PhonePlacement.Default), zone);
    }

    [Fact]
    public void Zone_FallsBackToDefault_WhenSideIsNoLongerFree()
    {
        // The phone sat right of the primary; then a second monitor was placed there.
        var zone = PhoneLayout.Zone([Primary, RightOfPrimary], new PhonePlacement(Primary.Device, ScreenSide.Right, 0.5));
        Assert.Equal(PhoneLayout.Zone([Primary], PhonePlacement.Default), zone);
    }

    [Fact]
    public void Snap_PicksNearestSide()
    {
        var placement = PhoneLayout.Snap([Primary], 960, 1150);
        Assert.Equal(new PhonePlacement(Primary.Device, ScreenSide.Bottom, 0.5), placement);
    }

    [Fact]
    public void Snap_ProjectsAlongTheSide()
    {
        var placement = PhoneLayout.Snap([Primary], -50, 270);
        Assert.Equal(ScreenSide.Left, placement!.Side);
        Assert.Equal(0.25, placement.Center, 3);
    }

    [Fact]
    public void Snap_SkipsSidesSharedWithAnotherMonitor()
    {
        var placement = PhoneLayout.Snap([Primary, RightOfPrimary], 1925, 540);

        Assert.NotNull(placement);
        Assert.NotEqual((Primary.Device, ScreenSide.Right), (placement.Monitor, placement.Side));
        Assert.NotEqual((RightOfPrimary.Device, ScreenSide.Left), (placement.Monitor, placement.Side));
    }

    [Fact]
    public void IsFree_FalseWhenAnotherMonitorTouchesTheZone()
    {
        Assert.False(PhoneLayout.IsFree([Primary, RightOfPrimary], new EdgeZone(ScreenSide.Right, 1920, 0, 360)));
        Assert.True(PhoneLayout.IsFree([Primary, RightOfPrimary], new EdgeZone(ScreenSide.Bottom, 1080, 640, 1280)));
    }

    [Fact]
    public void Hits_RightZone_RequiresOutwardMove()
    {
        var zone = new EdgeZone(ScreenSide.Right, 1920, 90, 450);
        Assert.True(zone.Hits(1919, 200, 3, 0));
        Assert.True(zone.Hits(1925, 200, 3, 0));   // the hook may report a point past the edge
        Assert.False(zone.Hits(1919, 200, -3, 0)); // moving back in
        Assert.False(zone.Hits(1919, 600, 3, 0));  // beside the zone
        Assert.False(zone.Hits(1900, 200, 3, 0));  // not at the edge yet
    }

    [Fact]
    public void Hits_EachSide()
    {
        Assert.True(new EdgeZone(ScreenSide.Bottom, 1080, 640, 1280).Hits(640, 1079, 0, 1));
        Assert.True(new EdgeZone(ScreenSide.Top, 0, 640, 1280).Hits(1280, 0, 0, -1));
        Assert.True(new EdgeZone(ScreenSide.Left, 0, 0, 360).Hits(0, 360, -1, 0));
        Assert.False(new EdgeZone(ScreenSide.Bottom, 1080, 640, 1280).Hits(960, 1077, 0, 5));
    }

    [Fact]
    public void AlongPermille_AndPointAt_RoundTrip()
    {
        var zone = new EdgeZone(ScreenSide.Bottom, 1080, 640, 1280);
        Assert.Equal(250, zone.AlongPermille(800, 1079));
        Assert.Equal((800, 1039), zone.PointAt(250, inset: 40));

        var right = new EdgeZone(ScreenSide.Right, 1920, 90, 450);
        Assert.Equal(500, right.AlongPermille(1919, 270));
        Assert.Equal((1879, 270), right.PointAt(500, inset: 40));
    }

    [Fact]
    public void Opposite_PairsTheSides()
    {
        Assert.Equal(ScreenSide.Top, ScreenSide.Bottom.Opposite());
        Assert.Equal(ScreenSide.Right, ScreenSide.Left.Opposite());
    }

    [Fact]
    public void Zone_FallbackAvoidsASharedSide()
    {
        // An external primary above the laptop screen: the primary's bottom is shared, so the phone may not sit there.
        var laptop = new MonitorInfo(@"\\.\DISPLAY2", new Rect(0, 1080, 1920, 2160), Primary: false);
        var zone = PhoneLayout.Zone([Primary, laptop], PhonePlacement.Default);
        Assert.True(PhoneLayout.IsFree([Primary, laptop], zone));
        Assert.Equal(ScreenSide.Top, zone.Side);
    }

    [Fact]
    public void PhoneEdge_FollowsTheZoneInUse_NotTheSavedSide()
    {
        // Saved at the left of a monitor that is gone: the zone falls back to the primary's bottom, so the phone
        // must watch its top edge, not its right edge.
        var saved = new PhonePlacement(@"\\.\DISPLAY7", ScreenSide.Left, 0.5);
        Assert.Equal(ScreenSide.Top, PhoneLayout.PhoneEdge([Primary], saved));
    }
}
