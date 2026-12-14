using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Mbb.Core.Adb;
using Mbb.Core.Input;
using Mbb.Core.Link;
using Mbb.Core.Protocol;
using Mbb.Tray.Hooks;
using Screen = System.Windows.Forms.Screen;

namespace Mbb.Tray;

public partial class App : Application
{
    private const int ForwardPort = 27184;

    /// <summary>PointerSpeed: phone pixels per PC pixel (1 = the phone cursor moves like the PC's).</summary>
    private sealed record Settings(string Device = "", string AdbPath = "", string ApkPath = "", double PointerSpeed = 1.0);

    private Settings _settings = new();
    private TrayIcon? _tray;
    private Process? _server;
    private PhoneLink? _link;
    private InputRouter? _router;
    private LowLevelHooks? _hooks;
    private volatile int _phoneWidth = 1080;
    private volatile int _returnX = -1; // where the PC cursor reappears after an edge return; -1 = where it left

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A previous crash may have left the system cursors blank.
        CursorHider.Restore();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorHider.Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => CursorHider.Restore();
        DispatcherUnhandledException += (_, _) => CursorHider.Restore();

        _settings = LoadSettings();
        _tray = new TrayIcon(
            backToPc: () => _router?.ForcePc(),
            reconnect: () => _ = ConnectAsync(),
            exit: Shutdown,
            pointerSpeed: _settings.PointerSpeed,
            setPointerSpeed: SetPointerSpeed);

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
            _link.Received += OnPhoneMessage;
            _link.Connect(ForwardPort);
            _link.Send(PointerSpeed.FromMultiplier(_settings.PointerSpeed));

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
        _zone = zone;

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
                var x = _returnX >= 0 ? _returnX : lastEntryX;
                _returnX = -1;
                Native.SetCursorPos(x, zone.BottomY - 40);
            }
        };
        _hooks = new LowLevelHooks(_router, lockPoint);
    }

    private EdgeZone _zone;

    /// <summary>Raised on the link's receive thread.</summary>
    private void OnPhoneMessage(Message message)
    {
        switch (message)
        {
            case ScreenInfo info:
                _phoneWidth = Math.Max(1, (int)info.Width);
                break;
            case EdgeHit hit when hit.Edge == EdgeHit.Top:
                // Map the phone's x onto the stretch of the monitor edge that leads to the phone.
                var span = _zone.Right - _zone.Left;
                _returnX = _zone.Left + (int)((long)hit.X * span / _phoneWidth);
                _router?.ForcePc();
                break;
        }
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

    private void SetPointerSpeed(double speed)
    {
        _settings = _settings with { PointerSpeed = speed };
        if (_link is { IsConnected: true } link) link.Send(PointerSpeed.FromMultiplier(speed));
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            _tray?.Notify("Ayar kaydedilemedi", ex.Message); // the new speed still applies until exit
        }
    }

    private static string SettingsPath => Path.Combine(AppContext.BaseDirectory, "appsettings.json");

    private static Settings LoadSettings()
    {
        if (!File.Exists(SettingsPath)) return new Settings();
        return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath),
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
