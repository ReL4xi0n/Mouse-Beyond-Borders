using System.Diagnostics;
using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class PhoneFinderTests
{
    private const string Mdns = """
        List of discovered mdns services
        adb-R5CW31CFCHB-XSdooC	_adb-tls-connect._tcp	10.5.201.186:34323
        adb-R5CW31CFCHB-XSdooC	_adb-tls-pairing._tcp	10.5.201.186:41001
        adb-OTHERPHONE1-abcDEF	_adb-tls-connect._tcp	10.5.201.77:40111

        """;

    [Fact]
    public void Parse_KeepsOnlyConnectServices()
    {
        Assert.Equal(
            [new AdbService("adb-R5CW31CFCHB-XSdooC", "10.5.201.186:34323"), new AdbService("adb-OTHERPHONE1-abcDEF", "10.5.201.77:40111")],
            PhoneFinder.ParseMdns(Mdns));
    }

    [Fact]
    public void Parse_HandlesWindowsLineEndings()
    {
        var crlf = "List of discovered mdns services\r\nadb-R5CW31CFCHB-XSdooC\t_adb-tls-connect._tcp\t10.5.201.186:34323\r\n\r\n";
        Assert.Equal([new AdbService("adb-R5CW31CFCHB-XSdooC", "10.5.201.186:34323")], PhoneFinder.ParseMdns(crlf));
    }

    [Fact]
    public void Pick_PrefersSerial_EvenOnANewNetwork()
    {
        var services = PhoneFinder.ParseMdns(Mdns);
        Assert.Equal("10.5.201.186:34323", PhoneFinder.Pick(services, serial: "R5CW31CFCHB", lastAddress: "192.168.1.20:5555")?.Address);
    }

    [Fact]
    public void Pick_FallsBackToTheSameHost()
    {
        var services = PhoneFinder.ParseMdns(Mdns);
        Assert.Equal("10.5.201.77:40111", PhoneFinder.Pick(services, serial: null, lastAddress: "10.5.201.77:39999")?.Address);
    }

    [Fact]
    public void Pick_TakesTheOnlyPhone_WhenNothingIsKnownYet()
    {
        var one = PhoneFinder.ParseMdns("adb-R5CW31CFCHB-XSdooC\t_adb-tls-connect._tcp\t10.5.201.186:34323\n");
        Assert.Equal("10.5.201.186:34323", PhoneFinder.Pick(one, serial: null, lastAddress: "")?.Address);
    }

    [Fact]
    public void Pick_KnownSerial_IgnoresAnotherDeviceOnTheOldIp()
    {
        var other = PhoneFinder.ParseMdns("adb-OTHERPHONE1-abcDEF\t_adb-tls-connect._tcp\t10.5.201.186:40111\n");
        Assert.Null(PhoneFinder.Pick(other, serial: "R5CW31CFCHB", lastAddress: "10.5.201.186:34323"));
    }

    [Fact]
    public void Pick_DoesNotGuessBetweenSeveralUnknownPhones()
    {
        Assert.Null(PhoneFinder.Pick(PhoneFinder.ParseMdns(Mdns), serial: null, lastAddress: ""));
    }

    [Fact]
    public void Pick_DoesNotTakeAnotherPhone_WhenTheKnownOneIsMissing()
    {
        var other = PhoneFinder.ParseMdns("adb-OTHERPHONE1-abcDEF\t_adb-tls-connect._tcp\t10.5.201.77:40111\n");
        Assert.Null(PhoneFinder.Pick(other, serial: "R5CW31CFCHB", lastAddress: "10.5.201.186:34323"));
    }

    /// <summary>Answers adb commands from a script keyed by the command's arguments.</summary>
    private sealed class ScriptedRunner(Dictionary<string, string> answers) : IProcessRunner
    {
        public List<string> Calls { get; } = [];

        public Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct = default)
        {
            var key = string.Join(' ', args);
            Calls.Add(key);
            return Task.FromResult((0, answers.GetValueOrDefault(key, "")));
        }

        public Process Start(string exe, IReadOnlyList<string> args) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Connect_UsesTheSavedAddress_WhenItWorks()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:34323"] = "already connected to 10.5.201.186:34323",
            ["-s 10.5.201.186:34323 shell getprop ro.serialno"] = "R5CW31CFCHB\r\n",
        });

        var found = await new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:34323", serial: null);

        Assert.Equal(new PhoneAddress("10.5.201.186:34323", "R5CW31CFCHB"), found);
        Assert.DoesNotContain("mdns services", runner.Calls);
    }

    [Fact]
    public async Task Connect_FindsTheNewPort_AfterWirelessDebuggingRestarted()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:46567"] = "cannot connect to 10.5.201.186:46567: refused (10061)",
            ["mdns services"] = Mdns,
            ["connect 10.5.201.186:34323"] = "connected to 10.5.201.186:34323",
        });

        var found = await new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:46567", serial: "R5CW31CFCHB");

        Assert.Equal(new PhoneAddress("10.5.201.186:34323", "R5CW31CFCHB"), found);
    }

    [Fact]
    public void Parse_AlsoKeepsTheFixedPortService()
    {
        var output = "adb-R5CW31CFCHB\t_adb._tcp\t10.35.20.62:5555\n";
        Assert.Equal([new AdbService("adb-R5CW31CFCHB", "10.35.20.62:5555", Fixed: true)], PhoneFinder.ParseMdns(output));
    }

    [Fact]
    public void Pick_PrefersTheFixedPort_OfTheKnownPhone()
    {
        var services = PhoneFinder.ParseMdns(Mdns + "adb-R5CW31CFCHB\t_adb._tcp\t10.35.20.62:5555\n");
        Assert.Equal("10.35.20.62:5555", PhoneFinder.Pick(services, serial: "R5CW31CFCHB", lastAddress: "")?.Address);
    }

    [Fact]
    public void Pick_FixedPortName_DoesNotMatchALongerSerial()
    {
        var services = PhoneFinder.ParseMdns("adb-R5CW31CFCHBX\t_adb._tcp\t10.35.20.9:5555\n");
        Assert.Null(PhoneFinder.Pick(services, serial: "R5CW31CFCHB", lastAddress: ""));
    }

    [Fact]
    public async Task PinPort_MovesAdbToTheFixedPort()
    {
        var runner = new ScriptedRunner(new()
        {
            ["-s 10.35.20.62:34323 tcpip 5555"] = "restarting in TCP mode port: 5555",
            ["connect 10.35.20.62:5555"] = "connected to 10.35.20.62:5555",
        });

        var pinned = await new PhoneFinder("adb", runner, NoDelay)
            .PinPortAsync(new PhoneAddress("10.35.20.62:34323", "R5CW31CFCHB"));

        Assert.Equal(new PhoneAddress("10.35.20.62:5555", "R5CW31CFCHB"), pinned);
    }

    [Fact]
    public async Task PinPort_DoesNothing_WhenAlreadyOnTheFixedPort()
    {
        var runner = new ScriptedRunner([]);
        var here = new PhoneAddress("10.35.20.62:5555", "R5CW31CFCHB");

        Assert.Equal(here, await new PhoneFinder("adb", runner, NoDelay).PinPortAsync(here));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task PinPort_KeepsTheAddress_WhenThePhoneRefuses()
    {
        var runner = new ScriptedRunner(new() { ["-s 10.35.20.62:34323 tcpip 5555"] = "error: closed" });
        var here = new PhoneAddress("10.35.20.62:34323", "R5CW31CFCHB");

        Assert.Equal(here, await new PhoneFinder("adb", runner, NoDelay).PinPortAsync(here));
        Assert.DoesNotContain("connect 10.35.20.62:5555", runner.Calls);
    }

    [Fact]
    public async Task PinPort_GivesUp_AfterAFewTries_WhenTheFixedPortNeverAnswers()
    {
        var runner = new ScriptedRunner(new() { ["-s 10.35.20.62:34323 tcpip 5555"] = "restarting in TCP mode port: 5555" });
        var here = new PhoneAddress("10.35.20.62:34323", "R5CW31CFCHB");

        await Assert.ThrowsAsync<AdbException>(() => new PhoneFinder("adb", runner, NoDelay).PinPortAsync(here));
        Assert.InRange(runner.Calls.Count(c => c == "connect 10.35.20.62:5555"), 2, 10);
    }

    private static Task NoDelay(TimeSpan _, CancellationToken __) => Task.CompletedTask;

    [Fact]
    public async Task Connect_Throws_WhenThePhoneIsNowhere()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:46567"] = "cannot connect to 10.5.201.186:46567",
            ["mdns services"] = "List of discovered mdns services\n",
        });

        await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:46567", serial: "R5CW31CFCHB"));
    }
}
