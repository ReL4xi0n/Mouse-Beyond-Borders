using System.Diagnostics;

namespace Mbb.Core.Adb;

public sealed class AdbException(string message) : Exception(message);

/// <summary>Thin wrapper over adb.exe. Every command targets <paramref name="serial"/> when one is given.</summary>
public sealed class AdbClient(string adbPath, IProcessRunner runner, string? serial = null)
{
    public const string Package = "io.github.rel4xi0n.mbb";
    public const string ServerClass = Package + ".server.Server";
    private const string ServerFile = "/data/local/tmp/mbb-server.apk"; // the shell user's own folder

    public async Task ConnectAsync(string hostPort, CancellationToken ct = default)
    {
        // `adb connect` exits 0 even when it fails, so judge by its output.
        var (_, output) = await runner.RunAsync(adbPath, ["connect", hostPort], ct);
        if (!output.Contains("connected to", StringComparison.OrdinalIgnoreCase))
            throw new AdbException($"adb connect {hostPort}: {output.Trim()}");
    }

    /// <summary>
    /// `adb connect` says "failed to connect" when something answered on the port but the adb handshake failed
    /// (the pairing is gone, or the port belongs to another service on the phone, e.g. after wireless debugging
    /// went off), and "cannot connect" when nothing listens on the port.
    /// </summary>
    public static bool LooksUnpaired(string message) =>
        message.Contains("failed to connect", StringComparison.OrdinalIgnoreCase);

    /// <summary>Pairs this PC with the phone using the code from its "Pair device with pairing code" screen.</summary>
    public async Task PairAsync(string hostPort, string code, CancellationToken ct = default)
    {
        // Like `adb connect`, `adb pair` exits 0 even when it fails.
        var (_, output) = await runner.RunAsync(adbPath, ["pair", hostPort, code], ct);
        if (!output.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
            throw new AdbException($"adb pair {hostPort}: {output.Trim()}");
    }

    /// <summary>
    /// Puts the server on the phone and returns the path to start it from. It only needs the file there, so
    /// installing it as an app is optional; without it nothing shows up among the phone's apps.
    /// </summary>
    public async Task<string> DeployServerAsync(string apkPath, bool install, CancellationToken ct = default)
    {
        await StopServerAsync(ct); // never replace the file under a running server
        if (install)
        {
            await InstallAsync(apkPath, ct);
            return await GetApkPathAsync(Package, ct);
        }
        await RunCheckedAsync(["push", apkPath, ServerFile], ct);
        return ServerFile;
    }

    /// <summary>Removes the installed app; does nothing when it is not installed.</summary>
    public async Task UninstallAsync(CancellationToken ct = default)
    {
        var (_, output) = await runner.RunAsync(adbPath, WithSerial(["shell", "pm", "path", Package]), ct);
        if (output.Contains("package:")) await RunCheckedAsync(["uninstall", Package], ct);
    }

    public Task InstallAsync(string apkPath, CancellationToken ct = default) =>
        RunCheckedAsync(["install", "-r", apkPath], ct);

    public async Task<string> GetApkPathAsync(string package, CancellationToken ct = default)
    {
        var output = await RunCheckedAsync(["shell", "pm", "path", package], ct);
        var line = output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("package:"))
            ?? throw new AdbException($"{package} is not installed on the phone");
        return line["package:".Length..];
    }

    /// <summary>Starts the input server as the shell user. Stays alive as long as the returned process does.</summary>
    public Process StartServer(string apkPath) =>
        runner.Start(adbPath, WithSerial(["shell", $"CLASSPATH={apkPath} app_process / {ServerClass}"]));

    public Task StopServerAsync(CancellationToken ct = default) =>
        runner.RunAsync(adbPath, WithSerial(["shell", $"pkill -f {ServerClass}"]), ct);

    /// <summary>
    /// Turns USB debugging on, so Android starts adbd again after a USB mode change (see <see cref="PhoneInfo"/>).
    /// The switch is such a change itself: the link drops for a few seconds, often before the command has answered.
    /// </summary>
    public async Task TurnOnUsbDebuggingAsync(CancellationToken ct = default)
    {
        var (_, output) = await runner.RunAsync(adbPath, WithSerial(["shell", "settings put global adb_enabled 1"]), ct);
        if (output.Contains("Exception") || output.Contains("denial", StringComparison.OrdinalIgnoreCase))
            throw new AdbException($"adb_enabled: {output.Trim()}");
    }

    /// <summary>Runs <paramref name="command"/> in the phone's shell and returns what it printed.</summary>
    public Task<string> ShellAsync(string command, CancellationToken ct = default) =>
        RunCheckedAsync(["shell", command], ct);

    public Task ForwardAsync(int localPort, string abstractName, CancellationToken ct = default) =>
        RunCheckedAsync(["forward", $"tcp:{localPort}", $"localabstract:{abstractName}"], ct);

    private async Task<string> RunCheckedAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var (exit, output) = await runner.RunAsync(adbPath, WithSerial(args), ct);
        if (exit != 0) throw new AdbException($"adb {string.Join(' ', args)}: {output.Trim()}");
        return output;
    }

    private IReadOnlyList<string> WithSerial(IReadOnlyList<string> args) =>
        serial is null ? args : ["-s", serial, .. args];
}
