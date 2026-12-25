using System.Diagnostics;
using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class PhoneInfoTests
{
    [Fact]
    public void Parse_ReadsAllFields()
    {
        var info = PhoneInfo.Parse("Galaxy A54 5G\r\nsamsung\r\nSM-A546E\r\n16\r\nR5CW31CFCHB\r\n", "10.5.201.186:34323");
        Assert.Equal(new PhoneInfo("Galaxy A54 5G", "samsung", "SM-A546E", "16", "R5CW31CFCHB", "10.5.201.186:34323"), info);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("")]
    public void Parse_NameFallsBackToModel(string deviceName)
    {
        var info = PhoneInfo.Parse($"{deviceName}\nsamsung\nSM-A546E\n16\nR5CW31CFCHB\n", "a:1");
        Assert.Equal("samsung SM-A546E", info.Name);
    }

    [Fact]
    public void Parse_MissingLinesAreEmpty()
    {
        var info = PhoneInfo.Parse("Pixel\n", "a:1");
        Assert.Equal(new PhoneInfo("Pixel", "", "", "", "", "a:1"), info);
    }

    [Theory]
    [InlineData("Physical size: 1080x2340\n403.411 x 401.594 dpi")]
    [InlineData("Physical size: 2340x1080\n401.594 x 403.411 dpi")]
    public void Parse_WorksOutTheScreenSize(string screen)
    {
        var info = PhoneInfo.Parse($"P\nsamsung\nSM-A546E\n16\nR5\n{screen}\n", "a:1");
        Assert.Equal(148, info.Screen!.Long, 0.1);
        Assert.Equal(68, info.Screen.Short, 0.1);
    }

    [Theory]
    [InlineData("Physical size: 1080x2340\n")]
    [InlineData("Physical size: 1080x2340\n0 x 0 dpi")]
    [InlineData("Physical size: 1080x2340\n72 x 72 dpi")] // made up by the maker: no phone is 80 cm tall
    public void Parse_LeavesAnUnbelievableScreenSizeOut(string screen) =>
        Assert.Null(PhoneInfo.Parse($"P\nsamsung\nSM\n16\nR5\n{screen}\n", "a:1").Screen);

    [Fact]
    public void Parse_ReadsWhereThePhoneIsOnItsWifi()
    {
        PhoneWifi? Wifi(string line) => PhoneInfo.Parse($"P\nsamsung\nSM\n16\nR5\nusb=0\n{line}\n", "a:1").Wifi;
        Assert.Equal(new PhoneWifi("10.5.201.186", "ee:25:6d:e0:3a:d0"), Wifi("wifi=IP: /10.5.201.186 MAC: ee:25:6d:e0:3a:d0"));
        Assert.Equal(new PhoneWifi("10.5.201.186", "ee:25:6d:e0:3a:d0"), Wifi("wifi=MAC: ee:25:6d:e0:3a:d0 IP: /10.5.201.186"));
        Assert.Null(Wifi("wifi=MAC: 02:00:00:00:00:00 IP: /10.5.201.186")); // Android will not tell
        Assert.Null(Wifi("wifi="));
    }

    [Theory]
    [InlineData("usb=1", true)]
    [InlineData("usb=0", false)]
    [InlineData("usb=null", null)]
    [InlineData("", null)]
    public void Parse_TellsWhetherUsbDebuggingIsOn(string line, bool? on)
    {
        // The screen size may be missing, so the line is found by its name, not by its place.
        Assert.Equal(on, PhoneInfo.Parse($"P\nsamsung\nSM\n16\nR5\n{line}\n", "a:1").UsbDebugging);
        Assert.Equal(on, PhoneInfo.Parse($"P\nsamsung\nSM\n16\nR5\nPhysical size: 1080x2340\n403.411 x 401.594 dpi\r\n{line}\r\n", "a:1").UsbDebugging);
    }

    [Fact]
    public async Task ReadAsync_UsesOneShellCall()
    {
        var runner = new OneAnswer("Galaxy A54 5G\nsamsung\nSM-A546E\n16\nR5CW31CFCHB\n");
        var info = await PhoneInfo.ReadAsync(new AdbClient("adb", runner, "10.0.0.5:4444"), "10.0.0.5:4444");

        Assert.Equal("Galaxy A54 5G", info.Name);
        var call = Assert.Single(runner.Calls);
        Assert.Equal(["-s", "10.0.0.5:4444", "shell"], call.Take(3));
        Assert.Contains("settings get global device_name", call[3]);
        Assert.Contains("getprop ro.serialno", call[3]);
        Assert.Contains("settings get global adb_enabled", call[3]);
    }

    private sealed class OneAnswer(string output) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct = default)
        {
            Calls.Add(args);
            return Task.FromResult((0, output));
        }

        public Process Start(string exe, IReadOnlyList<string> args) => throw new NotSupportedException();
    }
}
