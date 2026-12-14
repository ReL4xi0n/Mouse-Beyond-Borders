namespace Mbb.Core.Adb;

/// <summary>
/// A phone adb can reach, as advertised over mDNS. Wireless debugging names look like
/// adb-&lt;serial&gt;-&lt;random&gt;; the fixed port (<see cref="PhoneFinder.FixedPort"/>) is <paramref name="Fixed"/>.
/// </summary>
public sealed record AdbService(string Name, string Address, bool Fixed = false);

/// <summary>Where the phone was reached, and its hardware serial (stable across networks and ports).</summary>
public sealed record PhoneAddress(string Address, string? Serial);

/// <summary>
/// Connects adb to the phone even when its wireless-debugging port has changed. Android picks a new port
/// every time wireless debugging comes back on (Wi-Fi off and on, a different network, a reboot). The
/// pairing survives, so the phone only has to be found again, which mDNS does.
/// </summary>
public sealed class PhoneFinder(
    string adbPath, IProcessRunner runner, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>
    /// The port adb is moved to once connected. Unlike wireless debugging, which Android switches off
    /// whenever Wi-Fi drops or roams to another access point, it stays open until the phone restarts.
    /// </summary>
    public const int FixedPort = 5555;

    private const string ConnectService = "_adb-tls-connect._tcp";
    private const string FixedService = "_adb._tcp";
    private const int PinAttempts = 6;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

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

    /// <summary>
    /// Moves adb on the phone to <see cref="FixedPort"/> and connects there, so the link outlives wireless
    /// debugging being switched off. Returns <paramref name="phone"/> unchanged if it is already there or the
    /// phone declines; throws if the phone restarted adb but the fixed port never answered (the old
    /// connection is gone by then, so the caller has to find the phone again).
    /// </summary>
    public async Task<PhoneAddress> PinPortAsync(PhoneAddress phone, CancellationToken ct = default)
    {
        var host = Host(phone.Address);
        if (phone.Address == $"{host}:{FixedPort}") return phone;

        var (_, said) = await runner.RunAsync(adbPath, ["-s", phone.Address, "tcpip", FixedPort.ToString()], ct);
        if (!said.Contains("restarting", StringComparison.OrdinalIgnoreCase)) return phone;

        var adb = new AdbClient(adbPath, runner);
        var pinned = $"{host}:{FixedPort}";
        for (var attempt = 1; ; attempt++)
        {
            await _delay(TimeSpan.FromSeconds(1), ct); // adbd restarts before it listens again
            try
            {
                await adb.ConnectAsync(pinned, ct);
                return phone with { Address = pinned };
            }
            catch (AdbException) when (attempt < PinAttempts)
            {
            }
        }
    }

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
