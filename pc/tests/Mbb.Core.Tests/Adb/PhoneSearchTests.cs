using System.Net;
using System.Net.Sockets;
using System.Text;
using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class PhoneSearchTests
{
    private const string Arp = """

        Interface: 10.230.173.253 --- 0x4
          Internet Address      Physical Address      Type
          10.230.173.162        b6-5d-74-42-7f-96     dynamic
          224.0.0.22            01-00-5e-00-00-16     static

        Interface: 10.5.201.187 --- 0x7
          10.5.200.1            00-1a-1e-01-02-03     dynamic
          10.5.201.190          ee-25-6d-e0-3a-d0     dynamic
          10.5.201.186          5c-b4-7e-9a-d1-f7     dynamic
        """;

    private static readonly PhoneWifi Wifi = new("10.5.201.186", "EE:25:6D:E0:3A:D0");

    [Fact]
    public void Hosts_ThePhoneIsTheOtherEndOfItsUsbTethering() =>
        Assert.Equal(["10.230.173.162"], PhoneSearch.PickHosts(Arp, usbGateways: ["10.230.173.162"], wifi: null));

    [Fact]
    public void Hosts_OnWifi_ItIsKnownByItsHardwareAddress_NotByItsOldIp() =>
        // Its address of last time went to another device, which must be left alone.
        Assert.Equal(["10.5.201.190"], PhoneSearch.PickHosts(Arp, usbGateways: [], Wifi));

    [Fact]
    public void Hosts_ARouterBehindAUsbNetworkAdapter_IsNotAPhone() =>
        // Docks use the same kind of adapter; a phone makes its address up (locally administered), a router does not.
        Assert.Empty(PhoneSearch.PickHosts(Arp, usbGateways: ["10.5.200.1"], wifi: null));

    [Fact]
    public void Hosts_NothingKnown_NothingToSearch() =>
        Assert.Empty(PhoneSearch.PickHosts(Arp, usbGateways: [], wifi: null));

    /// <summary>Answers every connection like wireless debugging does, or like some other service.</summary>
    private static TcpListener Serve(string answer)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    await stream.ReadAsync(new byte[256]);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { return; }
                catch (IOException) { }
            }
        });
        return listener;
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    [Fact]
    public async Task FindPort_FindsAdbAmongTheOpenPorts()
    {
        using var other = Serve("HTTP/1.1 400 Bad Request");
        using var adb = Serve("STLS\0\0\0\u0001");
        var (from, to) = (Math.Min(Port(other), Port(adb)) - 20, Math.Max(Port(other), Port(adb)) + 20);

        Assert.Equal($"127.0.0.1:{Port(adb)}", await new PhoneSearch(from, to).FindAdbAsync("127.0.0.1"));
    }

    [Fact]
    public async Task FindPort_NullWhenNoAdbAnswers()
    {
        using var other = Serve("HTTP/1.1 400 Bad Request");
        Assert.Null(await new PhoneSearch(Port(other) - 5, Port(other) + 5).FindAdbAsync("127.0.0.1"));
    }

    [Fact]
    public async Task Answers_OnlyWhereAdbListens()
    {
        using var adb = Serve("STLS\0\0\0\u0001");
        using var other = Serve("SSH-2.0-x");
        var search = new PhoneSearch();
        Assert.True(await search.AnswersAsync($"127.0.0.1:{Port(adb)}"));
        Assert.False(await search.AnswersAsync($"127.0.0.1:{Port(other)}"));
        Assert.False(await search.AnswersAsync("not an address"));
    }

    [Fact]
    public void Pace_QuickAtFirst_ThenRarelySearching()
    {
        long now = 0;
        var pace = new RetryPace(() => now);
        Assert.Equal(RetryPace.Quick, pace.Delay);
        Assert.True(pace.MaySearch());
        now += 3000;
        Assert.True(pace.MaySearch());

        now += (long)RetryPace.QuickFor.TotalMilliseconds;
        Assert.Equal(RetryPace.Slow, pace.Delay);
        Assert.True(pace.MaySearch());
        now += 15_000;
        Assert.False(pace.MaySearch()); // looked a moment ago
        now += 45_000;
        Assert.True(pace.MaySearch());

        pace.Restart();
        Assert.Equal(RetryPace.Quick, pace.Delay);
        Assert.True(pace.MaySearch());
    }
}
