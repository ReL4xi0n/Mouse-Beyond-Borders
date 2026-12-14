namespace Mbb.Core.Adb;

/// <summary>What the main window shows about the connected phone.</summary>
public sealed record PhoneInfo(string Name, string Manufacturer, string Model, string Android, string Serial, string Address)
{
    /// <summary>One line per value, in this order; `settings` prints "null" when the user never named the phone.</summary>
    private const string Command =
        "settings get global device_name; getprop ro.product.manufacturer; getprop ro.product.model; " +
        "getprop ro.build.version.release; getprop ro.serialno";

    public static async Task<PhoneInfo> ReadAsync(AdbClient adb, string address, CancellationToken ct = default) =>
        Parse(await adb.ShellAsync(Command, ct), address);

    public static PhoneInfo Parse(string output, string address)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).ToList();
        string At(int i) => i < lines.Count ? lines[i] : "";

        var (manufacturer, model) = (At(1), At(2));
        var name = At(0) is "" or "null" ? $"{manufacturer} {model}".Trim() : At(0);
        return new PhoneInfo(name, manufacturer, model, At(3), At(4), address);
    }
}
