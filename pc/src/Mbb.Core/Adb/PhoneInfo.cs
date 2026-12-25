using System.Globalization;
using System.Text.RegularExpressions;
using Mbb.Core.Layout;

namespace Mbb.Core.Adb;

/// <summary>
/// What the app shows about the connected phone; <see cref="Screen"/> is null when it does not tell its size.
/// <see cref="UsbDebugging"/> matters to the wireless link too: Android stops adbd whenever the USB mode changes (a
/// cable, file transfer, USB tethering) and starts it again only with USB debugging on. Without it the link dies
/// for good while the phone still shows wireless debugging as on. Null when the phone does not say.
/// <see cref="Wifi"/> finds it again on its network (<see cref="PhoneSearch"/>).
/// </summary>
public sealed partial record PhoneInfo(
    string Name, string Manufacturer, string Model, string Android, string Serial, string Address, PhoneSize? Screen = null,
    bool? UsbDebugging = null, PhoneWifi? Wifi = null)
{
    /// <summary>
    /// One line per value, in this order; `settings` prints "null" when the user never named the phone. The screen
    /// lines may be missing, so what comes after them carries its name.
    /// </summary>
    private const string Command =
        "settings get global device_name; getprop ro.product.manufacturer; getprop ro.product.model; " +
        "getprop ro.build.version.release; getprop ro.serialno; " +
        "wm size | head -n 1; dumpsys display | grep -m 1 -oE '[0-9.]+ x [0-9.]+ dpi'; " +
        "echo usb=$(settings get global adb_enabled); " +
        "echo wifi=$(cmd wifi status 2>/dev/null | grep -oE ' MAC: [0-9a-fA-F:]{17}|IP: /[0-9.]+')";

    public static async Task<PhoneInfo> ReadAsync(AdbClient adb, string address, CancellationToken ct = default) =>
        Parse(await adb.ShellAsync(Command, ct), address);

    public static PhoneInfo Parse(string output, string address)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).ToList();
        string At(int i) => i < lines.Count ? lines[i] : "";

        var (manufacturer, model) = (At(1), At(2));
        var name = At(0) is "" or "null" ? $"{manufacturer} {model}".Trim() : At(0);
        return new PhoneInfo(name, manufacturer, model, At(3), At(4), address, ScreenSize(At(5), At(6)),
            lines.Contains("usb=1") ? true : lines.Contains("usb=0") ? false : null,
            WifiOf(lines.FirstOrDefault(l => l.StartsWith("wifi=", StringComparison.Ordinal)) ?? ""));
    }

    private static PhoneWifi? WifiOf(string line)
    {
        var (ip, mac) = (WifiIp().Match(line), WifiMac().Match(line));
        // 02:00:00:00:00:00 is what Android says when it will not tell.
        return ip.Success && mac.Success && mac.Groups[1].Value != "02:00:00:00:00:00"
            ? new PhoneWifi(ip.Groups[1].Value, mac.Groups[1].Value)
            : null;
    }

    private static PhoneSize? ScreenSize(string pixels, string dpi)
    {
        var (px, d) = (Pixels().Match(pixels), Dpi().Match(dpi));
        if (!px.Success || !d.Success) return null;
        double Mm(int i) => double.Parse(px.Groups[i].Value, CultureInfo.InvariantCulture)
            / double.Parse(d.Groups[i].Value, CultureInfo.InvariantCulture) * 25.4;
        var (a, b) = (Mm(1), Mm(2));
        var size = new PhoneSize(Math.Round(Math.Max(a, b), 1), Math.Round(Math.Min(a, b), 1));
        // Some makers put made-up densities here; better no size than a wrong one.
        return size is { Long: >= 80 and <= 400, Short: >= 40 and <= 300 } ? size : null;
    }

    [GeneratedRegex(@"IP: /(\d+\.\d+\.\d+\.\d+)")]
    private static partial Regex WifiIp();

    [GeneratedRegex(@"\bMAC: ([0-9a-fA-F:]{17})")]
    private static partial Regex WifiMac();

    [GeneratedRegex(@"(\d+)x(\d+)")]
    private static partial Regex Pixels();

    [GeneratedRegex(@"(\d+(?:\.\d+)?) x (\d+(?:\.\d+)?) dpi")]
    private static partial Regex Dpi();
}
