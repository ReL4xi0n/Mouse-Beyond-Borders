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
    public async Task Connect_KeepsAdbsOwnNameForThePhoneOutOfTheMessage()
    {
        // Saved when adb had found the phone by itself; "cannot resolve host adb-R5..." tells nobody anything.
        const string name = "adb-R5CW31CFCHB-XSdooC._adb-tls-connect._tcp";
        var runner = new ScriptedRunner(new() { [$"connect {name}"] = $"cannot resolve host '{name}' and port 5555" });

        var lost = await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", runner).ConnectAsync(name, serial: "R5CW31CFCHB"));

        Assert.StartsWith("Telefon ağda bulunamadı.", lost.Message);
    }

    private const string Attached = """
        List of devices attached
        10.5.201.186:34025     device product:a54xnstur model:SM_A546E device:a54x transport_id:32
        adb-R5CW31CFCHB-XSdooC._adb-tls-connect._tcp device product:a54xnstur model:SM_A546E device:a54x transport_id:30

        """;

    [Fact]
    public void ParseDevices_KeepsOnlyReadyOnes()
    {
        var listed = "List of devices attached\n10.5.201.186:5555      unauthorized transport_id:26\n10.5.201.186:36227     offline transport_id:22\nR5CW31CFCHB            device usb:1-1 product:a54xnstur\n";
        Assert.Equal(["R5CW31CFCHB"], PhoneFinder.ParseDevices(listed));
    }

    [Fact]
    public async Task Connect_TakesThePhoneAdbAlreadyHas_WhenMdnsIsSilent()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:37573"] = "cannot connect to 10.5.201.186:37573: refused (10061)",
            ["devices -l"] = Attached,
            ["-s 10.5.201.186:34025 shell getprop ro.serialno"] = "R5CW31CFCHB\r\n",
            ["mdns services"] = "List of discovered mdns services\n",
        });

        var found = await new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:37573", serial: "R5CW31CFCHB");

        Assert.Equal(new PhoneAddress("10.5.201.186:34025", "R5CW31CFCHB"), found);
        Assert.DoesNotContain("mdns services", runner.Calls);
    }

    [Fact]
    public async Task Connect_NeverTakesAnotherPhoneAdbHas()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:37573"] = "cannot connect to 10.5.201.186:37573",
            ["devices -l"] = "List of devices attached\n10.5.201.77:40111     device product:x model:Other transport_id:3\nOTHERUSB0001    device usb:1-2\n",
            ["-s 10.5.201.77:40111 shell getprop ro.serialno"] = "OTHERPHONE1\n",
            ["mdns services"] = "List of discovered mdns services\n",
        });

        await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:37573", serial: "R5CW31CFCHB"));
    }

    [Fact]
    public async Task Connect_UsesTheUsbCable_OfTheKnownPhone()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:37573"] = "cannot connect to 10.5.201.186:37573",
            ["devices -l"] = "List of devices attached\nR5CW31CFCHB            device usb:1-1 product:a54xnstur\n",
        });

        var found = await new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:37573", serial: "R5CW31CFCHB");

        Assert.Equal(new PhoneAddress("R5CW31CFCHB", "R5CW31CFCHB"), found);
    }

    [Fact]
    public async Task Connect_DoesNotGuess_BetweenSeveralPhonesAdbHas_WhenNothingIsKnown()
    {
        var runner = new ScriptedRunner(new()
        {
            ["devices -l"] = "List of devices attached\n10.5.201.77:40111     device\n10.5.201.186:34025     device\n",
            ["mdns services"] = "List of discovered mdns services\n",
        });

        await Assert.ThrowsAsync<AdbException>(() => new PhoneFinder("adb", runner).ConnectAsync("", serial: null));
    }

    [Fact]
    public async Task Connect_Throws_WhenThePhoneIsNowhere()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:46567"] = "cannot connect to 10.5.201.186:46567",
            ["mdns services"] = "List of discovered mdns services\n",
        });

        var lost = await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", runner).ConnectAsync("10.5.201.186:46567", serial: "R5CW31CFCHB"));
        // The phone may show the switch as on while nothing listens, so "is it on?" would mislead.
        Assert.Contains("açık görünse bile kapatıp açın", lost.Message);
    }

    /// <summary>A network where only <paramref name="adb"/> speaks adb, on the phone's hosts.</summary>
    private sealed class FakeSearch(IReadOnlyList<string> hosts, params string[] adb) : IPhoneSearch
    {
        public List<string> Searched { get; } = [];
        public Task<bool> AnswersAsync(string address, CancellationToken ct = default) => Task.FromResult(adb.Contains(address));
        public Task<IReadOnlyList<string>> HostsAsync(PhoneWifi? wifi, CancellationToken ct = default) => Task.FromResult(hosts);

        public Task<string?> FindAdbAsync(string host, CancellationToken ct = default)
        {
            Searched.Add(host);
            return Task.FromResult(adb.FirstOrDefault(a => a.StartsWith(host + ":")));
        }
    }

    [Fact]
    public async Task Connect_SearchesThePhoneItself_WhenItsAnnouncementDoesNotGetThrough()
    {
        // Over USB tethering, or a Wi-Fi that filters multicast. The name adb once gave it leads nowhere.
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.230.173.162:34205"] = "connected to 10.230.173.162:34205",
            ["-s 10.230.173.162:34205 shell getprop ro.serialno"] = "R5CW31CFCHB\r\n",
        });
        var search = new FakeSearch(["10.230.173.162"], "10.230.173.162:34205");

        var found = await new PhoneFinder("adb", runner, search)
            .ConnectAsync("adb-R5CW31CFCHB-XSdooC._adb-tls-connect._tcp", serial: "R5CW31CFCHB");

        Assert.Equal(new PhoneAddress("10.230.173.162:34205", "R5CW31CFCHB"), found);
    }

    [Fact]
    public async Task Connect_DoesNotWaitForAdb_OnAnOldPort()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.5.201.186:34205"] = "connected to 10.5.201.186:34205",
            ["-s 10.5.201.186:34205 shell getprop ro.serialno"] = "R5CW31CFCHB\n",
        });

        await new PhoneFinder("adb", runner, new FakeSearch(["10.5.201.186"], "10.5.201.186:34205"))
            .ConnectAsync("10.5.201.186:44293", serial: "R5CW31CFCHB");

        Assert.DoesNotContain("connect 10.5.201.186:44293", runner.Calls);
    }

    [Fact]
    public async Task Connect_LetsGoOfAnotherPhoneTheSearchFound()
    {
        var runner = new ScriptedRunner(new()
        {
            ["connect 10.230.173.162:34205"] = "connected to 10.230.173.162:34205",
            ["-s 10.230.173.162:34205 shell getprop ro.serialno"] = "OTHERPHONE1\n",
        });

        await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", runner, new FakeSearch(["10.230.173.162"], "10.230.173.162:34205"))
                .ConnectAsync("", serial: "R5CW31CFCHB"));

        Assert.Contains("disconnect 10.230.173.162:34205", runner.Calls);
    }

    [Fact]
    public async Task Connect_AnUnpairedPhoneTheSearchFound_SaysSo()
    {
        var runner = new ScriptedRunner(new() { ["connect 10.230.173.162:34205"] = "failed to connect to 10.230.173.162:34205" });

        var refused = await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", runner, new FakeSearch(["10.230.173.162"], "10.230.173.162:34205"))
                .ConnectAsync("", serial: "R5CW31CFCHB"));

        Assert.True(AdbClient.LooksUnpaired(refused.Message));
    }

    [Fact]
    public async Task Connect_TellsWhenThePhoneIsThereButDebuggingIsNot()
    {
        var lost = await Assert.ThrowsAsync<AdbException>(() =>
            new PhoneFinder("adb", new ScriptedRunner([]), new FakeSearch(["10.230.173.162"]))
                .ConnectAsync("10.5.201.186:44293", serial: "R5CW31CFCHB"));

        Assert.StartsWith("Telefona ulaşılıyor ama Kablosuz hata ayıklama yanıt vermiyor.", lost.Message);
        Assert.False(AdbClient.LooksUnpaired(lost.Message));
    }
}
