namespace Mbb.Core.Adb;

/// <summary>
/// A phone adb can reach, as advertised over mDNS. Wireless debugging names look like
/// adb-&lt;serial&gt;-&lt;random&gt;; a phone put in `adb tcpip` mode by hand is <paramref name="Fixed"/>.
/// </summary>
public sealed record AdbService(string Name, string Address, bool Fixed = false);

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
    private const string FixedService = "_adb._tcp";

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
            if (await AttachedAsync(serial, ct) is { } attached)
            {
                address = attached; // adb already has it: nothing to connect
            }
            else
            {
                var (_, mdns) = await runner.RunAsync(adbPath, ["mdns", "services"], ct);
                var found = Pick(ParseMdns(mdns), serial, lastAddress)
                    ?? throw new AdbException(
                        (address.Contains("._adb") ? "Telefon ağda bulunamadı." : $"{first.Message}\nTelefon ağda da bulunamadı.")
                        + " Telefonda Kablosuz hata ayıklama açık görünse bile kapatıp açın.");
                address = found.Address;
                await adb.ConnectAsync(address, ct);
            }
        }

        if (string.IsNullOrWhiteSpace(serial))
        {
            var (exit, output) = await runner.RunAsync(adbPath, ["-s", address, "shell", "getprop", "ro.serialno"], ct);
            serial = exit == 0 && output.Trim() is { Length: > 0 } s ? s : null;
        }
        return new PhoneAddress(address, serial);
    }

    /// <summary>
    /// The known phone among those adb is already talking to: over a USB cable, or wireless after adb reconnected
    /// it by itself (it does, even when mDNS is too patchy for us to see the phone). Matched by serial only, so
    /// another phone this PC was paired with is never taken; with no serial yet, only if it is the only one.
    /// </summary>
    private async Task<string?> AttachedAsync(string? serial, CancellationToken ct)
    {
        var (_, listed) = await runner.RunAsync(adbPath, ["devices", "-l"], ct);
        var ready = ParseDevices(listed);
        if (string.IsNullOrWhiteSpace(serial)) return ready.Count == 1 ? ready[0] : null;

        // An ip:port first: it is what the app saves and can reconnect to later.
        foreach (var name in ready.Where(n => n.Contains(':') && !n.StartsWith("adb-", StringComparison.Ordinal)))
        {
            var (exit, said) = await runner.RunAsync(adbPath, ["-s", name, "shell", "getprop", "ro.serialno"], ct);
            if (exit == 0 && said.Trim() == serial) return name;
        }
        return ready.FirstOrDefault(n => n == serial) // USB: adb names it by its serial
            ?? ready.FirstOrDefault(n => n.StartsWith($"adb-{serial}-", StringComparison.Ordinal));
    }

    /// <summary>Reads `adb devices -l`: the names of devices that are ready (not offline or unauthorized).</summary>
    public static IReadOnlyList<string> ParseDevices(string output) =>
        output.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2 && parts[1] == "device")
            .Select(parts => parts[0])
            .ToList();

    /// <summary>Reads `adb mdns services`: one "name  type  ip:port" line per service.</summary>
    public static IReadOnlyList<AdbService> ParseMdns(string output) =>
        output.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 3 && (IsService(parts[1], ConnectService) || IsService(parts[1], FixedService)))
            .Select(parts => new AdbService(parts[0], parts[2], Fixed: IsService(parts[1], FixedService)))
            .ToList();

    // Some adb versions print the type with a trailing dot.
    private static bool IsService(string type, string service) => type.TrimEnd('.') == service;

    /// <summary>
    /// The known phone by serial (its fixed port first); with no serial yet, one on the host it was last
    /// seen on; with nothing known at all, the only phone around. Never a guess between phones, nor another
    /// phone than the known one.
    /// </summary>
    public static AdbService? Pick(IReadOnlyList<AdbService> services, string? serial, string lastAddress)
    {
        // A known serial is the only safe key: on another network the old IP may belong to another device.
        if (!string.IsNullOrWhiteSpace(serial))
            return services
                .Where(s => s.Name == $"adb-{serial}" || s.Name.StartsWith($"adb-{serial}-", StringComparison.Ordinal))
                .OrderByDescending(s => s.Fixed)
                .FirstOrDefault();

        var host = Host(lastAddress);
        if (host.Length > 0)
        {
            var byHost = services.FirstOrDefault(s => Host(s.Address) == host);
            if (byHost is not null) return byHost;
        }

        // The same phone can be listed twice (wireless debugging and fixed port); it is still one phone.
        var phones = services.GroupBy(s => Host(s.Address)).ToList();
        return host.Length == 0 && phones.Count == 1 ? phones[0].OrderByDescending(s => s.Fixed).First() : null;
    }

    private static string Host(string address)
    {
        var colon = address.LastIndexOf(':');
        return colon > 0 ? address[..colon] : address.Trim();
    }
}
