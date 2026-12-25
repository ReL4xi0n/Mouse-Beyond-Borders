using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Mbb.Core.Adb;

/// <summary>The phone on its Wi-Fi network: its address there, and the hardware address it uses on that network.</summary>
public sealed record PhoneWifi(string Ip, string Mac);

/// <summary>Finds wireless debugging on the phone when its announcement (mDNS) does not reach the PC.</summary>
public interface IPhoneSearch
{
    /// <summary>Does adb listen on this ip:port? Quick, unlike `adb connect` to a port nobody listens on.</summary>
    Task<bool> AnswersAsync(string address, CancellationToken ct = default);

    /// <summary>The addresses that are surely a phone: the known one on this Wi-Fi, or one sharing its internet over USB.</summary>
    Task<IReadOnlyList<string>> HostsAsync(PhoneWifi? wifi, CancellationToken ct = default);

    /// <summary>The ip:port adb listens on at <paramref name="host"/>, or null.</summary>
    Task<string?> FindAdbAsync(string host, CancellationToken ct = default);
}

/// <summary>
/// Android picks the wireless-debugging port at random, from <paramref name="firstPort"/> to
/// <paramref name="lastPort"/> (its ip_local_port_range), each time the switch is turned on, and tells it only over
/// multicast on Wi-Fi. That never arrives over USB tethering or on networks that filter it, so the phone, and only
/// the phone, is asked port by port: about 3 seconds for all of them.
/// </summary>
public sealed partial class PhoneSearch(int firstPort = 32768, int lastPort = 60999) : IPhoneSearch
{
    private const int AtOnce = 128;
    private static readonly TimeSpan ConnectWithin = TimeSpan.FromSeconds(1), AnswerWithin = TimeSpan.FromSeconds(2);
    private static readonly byte[] Greeting = MakeGreeting();

    public async Task<bool> AnswersAsync(string address, CancellationToken ct = default) =>
        IPEndPoint.TryParse(address, out var at) && at.Port != 0 && await IsAdbAsync(at, ct);

    public async Task<string?> FindAdbAsync(string host, CancellationToken ct = default)
    {
        if (!IPAddress.TryParse(host, out var ip)) return null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string? found = null;
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(firstPort, lastPort - firstPort + 1),
                new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stop.Token },
                async (port, token) =>
                {
                    if (!await IsAdbAsync(new IPEndPoint(ip, port), token)) return;
                    Interlocked.CompareExchange(ref found, $"{host}:{port}", null);
                    stop.Cancel();
                });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { } // found
        return found;
    }

    public async Task<IReadOnlyList<string>> HostsAsync(PhoneWifi? wifi, CancellationToken ct = default)
    {
        var gateways = UsbGateways();
        // The table holds only whom the PC talked to lately; one ping puts the phone in it.
        await Task.WhenAll(gateways.Append(wifi?.Ip).OfType<string>().Select(PingAsync));
        var (_, arp) = await new ProcessRunner().RunAsync("arp", ["-a"], ct);
        return PickHosts(arp, gateways, wifi);
    }

    /// <summary>
    /// Reads `arp -a`. On Wi-Fi the phone is recognised by its hardware address, because its old IP may belong to
    /// another device now. A gateway behind a USB network adapter is a phone sharing its internet if its hardware
    /// address is a made-up one; a router (such adapters are in docks too) has one from its maker.
    /// </summary>
    public static IReadOnlyList<string> PickHosts(string arp, IReadOnlyCollection<string> usbGateways, PhoneWifi? wifi)
    {
        var known = wifi is null ? null : Hex(wifi.Mac);
        return ArpEntry().Matches(arp)
            .Select(m => (Ip: m.Groups[1].Value, Mac: Hex(m.Groups[2].Value)))
            .Where(e => e.Mac == known || (usbGateways.Contains(e.Ip) && IsMadeUp(e.Mac)))
            .OrderByDescending(e => usbGateways.Contains(e.Ip)) // the cable is the quicker way
            .Select(e => e.Ip)
            .Distinct()
            .ToList();
    }

    private static string Hex(string mac) => mac.Replace("-", "").Replace(":", "").ToLowerInvariant();

    private static bool IsMadeUp(string mac) => (Convert.ToByte(mac[..2], 16) & 0b11) == 0b10; // locally administered, one device

    private static List<string> UsbGateways() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up
            && (n.Description.Contains("NDIS", StringComparison.OrdinalIgnoreCase) || n.Description.Contains("NCM", StringComparison.OrdinalIgnoreCase)))
        .SelectMany(n => n.GetIPProperties().GatewayAddresses)
        .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork)
        .Select(g => g.Address.ToString())
        .ToList();

    private static async Task PingAsync(string ip)
    {
        try
        {
            using var ping = new Ping();
            await ping.SendPingAsync(ip, 500);
        }
        catch (Exception e) when (e is PingException or ArgumentException or FormatException) { }
    }

    /// <summary>Connects and says hello as adb does; wireless debugging answers by asking for encryption (STLS).</summary>
    private static async Task<bool> IsAdbAsync(IPEndPoint at, CancellationToken ct)
    {
        using var socket = new Socket(at.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        FailAtOnce(socket);
        using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            late.CancelAfter(ConnectWithin);
            await socket.ConnectAsync(at, late.Token);
            late.CancelAfter(AnswerWithin);
            await socket.SendAsync(Greeting, SocketFlags.None, late.Token);
            var answer = new byte[4];
            for (var got = 0; got < answer.Length;)
            {
                var n = await socket.ReceiveAsync(answer.AsMemory(got), SocketFlags.None, late.Token);
                if (n == 0) return false;
                got += n;
            }
            return Encoding.ASCII.GetString(answer) is "STLS" or "AUTH" or "CNXN";
        }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    /// <summary>Windows asks a port that said no three more times, 2 seconds in all; for a whole range that is minutes.</summary>
    private static void FailAtOnce(Socket socket)
    {
        if (!OperatingSystem.IsWindows()) return;
        const int SIO_TCP_INITIAL_RTO = unchecked((int)0x98000011);
        // TCP_INITIAL_RTO_PARAMETERS: the timeout left as it is, no retransmissions.
        try { socket.IOControl(SIO_TCP_INITIAL_RTO, [0xFF, 0xFF, 0xFE, 0], null); }
        catch (SocketException) { } // only slower
    }

    /// <summary>adb's first message: a 24-byte header (CNXN, version, largest payload, length, checksum, magic) and a banner.</summary>
    private static byte[] MakeGreeting()
    {
        const uint cnxn = 0x4E584E43;
        var banner = "host::features=shell_v2\0"u8;
        uint sum = 0;
        foreach (var b in banner) sum += b;
        var message = new byte[24 + banner.Length];
        uint[] header = [cnxn, 0x01000001, 1024 * 1024, (uint)banner.Length, sum, ~cnxn];
        for (var i = 0; i < header.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(i * 4), header[i]);
        banner.CopyTo(message.AsSpan(24));
        return message;
    }

    [GeneratedRegex(@"(\d+\.\d+\.\d+\.\d+)\s+((?:[0-9a-fA-F]{2}[-:]){5}[0-9a-fA-F]{2})")]
    private static partial Regex ArpEntry();
}
