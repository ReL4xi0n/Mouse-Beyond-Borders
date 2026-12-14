namespace Mbb.Core.Adb;

/// <summary>A phone advertising wireless debugging over mDNS. Name looks like adb-&lt;serial&gt;-&lt;random&gt;.</summary>
public sealed record AdbService(string Name, string Address);

/// <summary>Where the phone was reached, and its hardware serial (stable across networks and ports).</summary>
public sealed record PhoneAddress(string Address, string? Serial);

/// <summary>
/// Connects adb to the phone even when its wireless-debugging port has changed. Android picks a new port
/// every time wireless debugging comes back on (Wi-Fi off and on, a different network, a reboot). The
/// pairing survives, so the phone only has to be found again, which mDNS does.
/// </summary>
public sealed class PhoneFinder(string adbPath, IProcessRunner runner)
{
    private const string ConnectService = "_adb-tls-connect._tcp";

    public async Task<PhoneAddress> ConnectAsync(string lastAddress, string? serial, CancellationToken ct = default)
    {
        var adb = new AdbClient(adbPath, runner);
        var address = lastAddress;
        try
        {
            if (string.IsNullOrWhiteSpace(address)) throw new AdbException("no saved phone address");
            await adb.ConnectAsync(address, ct);
        }
        catch (AdbException first)
        {
            var (_, mdns) = await runner.RunAsync(adbPath, ["mdns", "services"], ct);
            var found = Pick(ParseMdns(mdns), serial, lastAddress)
                ?? throw new AdbException($"{first.Message} (telefon ağda da bulunamadı: kablosuz hata ayıklama açık mı?)");
            address = found.Address;
            await adb.ConnectAsync(address, ct);
        }

        if (string.IsNullOrWhiteSpace(serial))
        {
            var (exit, output) = await runner.RunAsync(adbPath, ["-s", address, "shell", "getprop", "ro.serialno"], ct);
            serial = exit == 0 && output.Trim() is { Length: > 0 } s ? s : null;
        }
        return new PhoneAddress(address, serial);
    }

    /// <summary>Reads `adb mdns services`: one "name  type  ip:port" line per service.</summary>
    public static IReadOnlyList<AdbService> ParseMdns(string output) =>
        output.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 3 && parts[1].StartsWith(ConnectService, StringComparison.Ordinal))
            .Select(parts => new AdbService(parts[0], parts[2]))
            .ToList();

    /// <summary>
    /// The known phone by serial; with no serial yet, one on the host it was last seen on; with nothing
    /// known at all, the only phone around. Never a guess between phones, nor another phone than the known one.
    /// </summary>
    public static AdbService? Pick(IReadOnlyList<AdbService> services, string? serial, string lastAddress)
    {
        // A known serial is the only safe key: on another network the old IP may belong to another device.
        if (!string.IsNullOrWhiteSpace(serial))
            return services.FirstOrDefault(s => s.Name.StartsWith($"adb-{serial}-", StringComparison.Ordinal));

        var host = Host(lastAddress);
        if (host.Length > 0)
        {
            var byHost = services.FirstOrDefault(s => Host(s.Address) == host);
            if (byHost is not null) return byHost;
        }

        return host.Length == 0 && services.Count == 1 ? services[0] : null;
    }

    private static string Host(string address)
    {
        var colon = address.LastIndexOf(':');
        return colon > 0 ? address[..colon] : address.Trim();
    }
}
