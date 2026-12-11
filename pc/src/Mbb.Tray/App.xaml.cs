using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Mbb.Core.Adb;
using Mbb.Core.Input;
using Mbb.Core.Link;
using Mbb.Tray.Hooks;
using Screen = System.Windows.Forms.Screen;

namespace Mbb.Tray;

public partial class App : Application
{
    private const int ForwardPort = 27184;

    private sealed record Settings(string Device = "", string AdbPath = "", string ApkPath = "");

    private Settings _settings = new();
    private TrayIcon? _tray;
    private Process? _server;
    private PhoneLink? _link;
    private InputRouter? _router;
    private LowLevelHooks? _hooks;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A previous crash may have left the system cursors blank.
        CursorHider.Restore();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorHider.Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => CursorHider.Restore();
        DispatcherUnhandledException += (_, _) => CursorHider.Restore();

        _settings = LoadSettings();
        _tray = new TrayIcon(backToPc: () => _router?.ForcePc(), reconnect: () => _ = ConnectAsync(), exit: Shutdown);

        if (string.IsNullOrWhiteSpace(_settings.Device))
        {
            _tray.SetStatus(LinkStatus.Disconnected, "appsettings.json: Device boş");
            _tray.Notify("Telefon adresi yok", "appsettings.json içindeki \"Device\" alanına telefonun IP:port adresini yazın.");
            return;
        }
        _ = ConnectAsync();
    }

    private async Task ConnectAsync()
    {
        TearDownLink();
        _tray!.SetStatus(LinkStatus.Connecting);
        try
        {
            var adbPath = Resolve(_settings.AdbPath, () =>
            {
                var sdk = Environment.GetEnvironmentVariable("ANDROID_HOME");
                return sdk is null ? "adb" : Path.Combine(sdk, "platform-tools", "adb.exe");
            });
            var apk = Resolve(_settings.ApkPath, () =>
                Path.Combine(FindRepoRoot(), "android", "app", "build", "outputs", "apk", "debug", "app-debug.apk"));

            var runner = new ProcessRunner();
            await new AdbClient(adbPath, runner).ConnectAsync(_settings.Device);
            var adb = new AdbClient(adbPath, runner, _settings.Device);
            await adb.InstallAsync(apk);
            var apkOnPhone = await adb.GetApkPathAsync(AdbClient.Package);
            await adb.StopServerAsync();
            _server = adb.StartServer(apkOnPhone);
            await Task.Delay(1500);
            await adb.ForwardAsync(ForwardPort, "mbb");

            _link = new PhoneLink();
            _link.Disconnected += () => Dispatcher.Invoke(() =>
            {
                _tray.SetStatus(LinkStatus.Disconnected);
                _tray.Notify("Telefon bağlantısı koptu", "Kontrol PC'ye döndü. Menüden yeniden bağlanabilirsiniz.");
            });
            _link.Connect(ForwardPort);

            StartRouting(_link);
            _tray.SetStatus(LinkStatus.Connected, _settings.Device);
        }
        catch (Exception ex)
        {
            _tray.SetStatus(LinkStatus.Disconnected, ex.Message);
            _tray.Notify("Bağlanılamadı", ex.Message);
        }
    }

    private void StartRouting(IPhoneLink link)
    {
        var bounds = Screen.PrimaryScreen!.Bounds;
        var zone = EdgeZone.BottomCenterThird(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        var lockPoint = new Native.POINT { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 };
        var lastEntryX = lockPoint.X;

        _router = new InputRouter(link, zone);
        _router.ModeChanged += mode =>
        {
            if (mode == RouterMode.Phone)
            {
                Native.GetCursorPos(out var at);
                lastEntryX = at.X;
                Native.SetCursorPos(lockPoint.X, lockPoint.Y);
                CursorHider.Hide();
            }
            else
            {
                CursorHider.Restore();
                // Come back a little above the edge, so the next tiny move does not re-enter the phone.
                Native.SetCursorPos(lastEntryX, zone.BottomY - 40);
            }
        };
        _hooks = new LowLevelHooks(_router, lockPoint);
    }

    private void TearDownLink()
    {
        _hooks?.Dispose();
        _hooks = null;
        _router?.ForcePc();
        _router?.Dispose();
        _router = null;
        _link?.Dispose();
        _link = null;
        try { _server?.Kill(); } catch { /* already gone */ }
        _server = null;
        CursorHider.Restore();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        TearDownLink();
        _tray?.Dispose();
        base.OnExit(e);
    }

    private static Settings LoadSettings()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path)) return new Settings();
        return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new Settings();
    }

    private static string Resolve(string configured, Func<string> fallback) =>
        string.IsNullOrWhiteSpace(configured) ? fallback() : configured;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git"))) dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
