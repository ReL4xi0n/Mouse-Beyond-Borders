using Mbb.Core.Input;

namespace Mbb.Core.Tests.Input;

public class KeyboardStateTests
{
    private static readonly ScanCode A = new(0x1E, false);
    private static readonly ScanCode LShift = new(0x2A, false);

    [Fact]
    public void PressA_ThenShift_ReportHasBoth()
    {
        var state = new KeyboardState();

        Assert.True(state.Apply(A, down: true));
        Assert.True(state.Apply(LShift, down: true));

        var report = state.ToReport();
        Assert.Equal(0x02, report.Modifiers);
        Assert.Equal(new byte[] { 0x04, 0, 0, 0, 0, 0 }, report.Usages);
    }

    [Fact]
    public void ReleaseAll_GivesEmptyReport()
    {
        var state = new KeyboardState();
        state.Apply(A, true);
        state.Apply(LShift, true);

        state.Clear();

        var report = state.ToReport();
        Assert.Equal(0, report.Modifiers);
        Assert.Equal(new byte[6], report.Usages);
    }

    [Fact]
    public void KeyUp_RemovesOnlyThatKey()
    {
        var state = new KeyboardState();
        state.Apply(A, true);
        state.Apply(new ScanCode(0x1F, false), true); // S

        Assert.True(state.Apply(A, down: false));

        Assert.Equal(new byte[] { 0x16, 0, 0, 0, 0, 0 }, state.ToReport().Usages);
    }

    [Fact]
    public void SeventhKeyIgnored()
    {
        var state = new KeyboardState();
        ushort[] seven = [0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16]; // Q W E R T Y U
        foreach (var c in seven[..6]) Assert.True(state.Apply(new ScanCode(c, false), true));

        Assert.False(state.Apply(new ScanCode(seven[6], false), true));
        Assert.DoesNotContain((byte)0x18, state.ToReport().Usages); // U
    }

    [Fact]
    public void RepeatDownNotAChange()
    {
        var state = new KeyboardState();
        state.Apply(A, true);

        Assert.False(state.Apply(A, true));
    }

    [Fact]
    public void UnknownKey_NotAChange()
    {
        Assert.False(new KeyboardState().Apply(new ScanCode(0x7F, true), true));
    }
}
