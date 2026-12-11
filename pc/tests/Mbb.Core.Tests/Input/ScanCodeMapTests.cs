using Mbb.Core.Input;

namespace Mbb.Core.Tests.Input;

public class ScanCodeMapTests
{
    [Theory]
    [InlineData(0x1E, false, 0x04, 0x00)] // A
    [InlineData(0x17, false, 0x0C, 0x00)] // I key (ı on Turkish Q)
    [InlineData(0x1A, false, 0x2F, 0x00)] // [ (ğ)
    [InlineData(0x27, false, 0x33, 0x00)] // ; (ş)
    [InlineData(0x56, false, 0x64, 0x00)] // ISO <> key
    [InlineData(0x48, true, 0x52, 0x00)]  // Up
    [InlineData(0x47, true, 0x4A, 0x00)]  // Home
    [InlineData(0x47, false, 0x5F, 0x00)] // Keypad 7 (same scan code as Home, not extended)
    [InlineData(0x1D, false, 0x00, 0x01)] // Left Ctrl
    [InlineData(0x38, true, 0x00, 0x40)]  // AltGr / Right Alt
    [InlineData(0x5B, true, 0x00, 0x08)]  // Left Win
    [InlineData(0x3B, false, 0x3A, 0x00)] // F1
    [InlineData(0x58, false, 0x45, 0x00)] // F12
    [InlineData(0x1C, true, 0x58, 0x00)]  // Keypad Enter
    [InlineData(0x45, true, 0x53, 0x00)]  // Num Lock (extended in low-level hooks)
    [InlineData(0x30, true, 0x80, 0x00)]  // Volume Up
    public void MapsScanCodeToUsage(int code, bool extended, int usage, int modifier)
    {
        Assert.True(ScanCodeMap.TryGetUsage(new ScanCode((ushort)code, extended), out var u, out var m));
        Assert.Equal(usage, u);
        Assert.Equal(modifier, m);
    }

    [Fact]
    public void UnknownScanCode_IsNotMapped()
    {
        Assert.False(ScanCodeMap.TryGetUsage(new ScanCode(0x7F, true), out _, out _));
    }

    [Fact]
    public void EveryLetterAndDigitIsMapped()
    {
        int[] codes = [.. Enumerable.Range(0x02, 12), .. Enumerable.Range(0x10, 12),
                       .. Enumerable.Range(0x1E, 12), .. Enumerable.Range(0x2C, 10)];
        Assert.All(codes, c => Assert.True(ScanCodeMap.TryGetUsage(new ScanCode((ushort)c, false), out _, out _), $"0x{c:X2}"));
    }
}
