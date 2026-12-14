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

    /// <summary>
    /// Device: the phone's last wireless-debugging ip:port; DeviceSerial: its hardware serial, used to find it
    /// again when the port or network changes. Both are learnt and saved by the app.
    /// PointerSpeed: phone pixels per PC pixel (1 = the phone cursor moves like the PC's).
    /// </summary>
    private sealed record Settings(
        string Device = "", string DeviceSerial = "", string AdbPath = "", string ApkPath = "", double PointerSpeed = 1.0);

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(3), MaxRetry = TimeSpan.FromSeconds(15);
    private CancellationTokenSource? _retry;
    private bool _connecting;
    private bool _exiting;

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

        // With no saved address the phone is still found if it is the only one advertising wireless debugging.
        _ = ConnectAsync();
    }

    /// <summary>Connect now (start-up, or the menu); on failure keep retrying in the background.</summary>
    private async Task ConnectAsync()
    {
        _retry?.Cancel();
        _retry = null;
        if (!await TryConnectAsync(notifyOnFailure: true)) ScheduleReconnect();
    }

    /// <summary>Retries with a growing pause until connected, the user connects by hand, or the app exits.</summary>
    private void ScheduleReconnect()
    {
        if (_exiting || _retry is not null) return;
        var cts = new CancellationTokenSource();
        _retry = cts;
        _ = RetryLoopAsync();

        async Task RetryLoopAsync()
        {
            var delay = FirstRetry;
            while (!cts.IsCancellationRequested)
            {
                try { await Task.Delay(delay, cts.Token); }
                catch (OperationCanceledException) { return; }
                if (await TryConnectAsync(notifyOnFailure: false))
                {
                    if (_retry == cts) _retry = null;
                    _tray!.Notify("Telefona yeniden bağlanıldı", _settings.Device);
                    return;
                }
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, MaxRetry.TotalSeconds));
            }
        }
    }

    private void OnLinkLost(PhoneLink link)
    {
        if (_link != link || _exiting) return; // an old link, or one we closed ourselves
        _tray!.SetStatus(LinkStatus.Disconnected, "yeniden bağlanılıyor…");
        _tray.Notify("Telefon bağlantısı koptu", "Kontrol PC'ye döndü. Telefon yeniden bulununca kendiliğinden bağlanılacak.");
        ScheduleReconnect();
    }

    private async Task<bool> TryConnectAsync(bool notifyOnFailure)
    {
        if (_connecting || _exiting) return false;
        _connecting = true;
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
            var phone = await new PhoneFinder(adbPath, runner).ConnectAsync(
                _settings.Device, string.IsNullOrWhiteSpace(_settings.DeviceSerial) ? null : _settings.DeviceSerial);
            if (phone.Address != _settings.Device || (phone.Serial is not null && phone.Serial != _settings.DeviceSerial))
            {
                _settings = _settings with { Device = phone.Address, DeviceSerial = phone.Serial ?? _settings.DeviceSerial };
                SaveSettings();
            }
            var adb = new AdbClient(adbPath, runner, phone.Address);
            await adb.InstallAsync(apk);
            var apkOnPhone = await adb.GetApkPathAsync(AdbClient.Package);
            await adb.StopServerAsync();
            _server = adb.StartServer(apkOnPhone);
            // Read its output for as long as it runs (an unread pipe would block it) and wait until it listens.
            var readiness = new ServerReadiness();
            _server.OutputDataReceived += (_, e) => readiness.OnLine(e.Data);
            _server.ErrorDataReceived += (_, e) => { if (e.Data is not null) readiness.OnLine(e.Data); };
            _server.BeginOutputReadLine();
            _server.BeginErrorReadLine();
            await readiness.Ready.WaitAsync(TimeSpan.FromSeconds(15));
            await adb.ForwardAsync(ForwardPort, "mbb");

            var link = new PhoneLink();
            // BeginInvoke: never block the link's thread on the UI thread.
            link.Disconnected += () => Dispatcher.BeginInvoke(() => OnLinkLost(link));
            link.Received += OnPhoneMessage;
            _link = link;
            link.Connect(ForwardPort);
            link.Send(PointerSpeed.FromMultiplier(_settings.PointerSpeed));

            StartRouting(link);
            _tray.SetStatus(LinkStatus.Connected, _settings.Device);
            return true;
        }
        catch (Exception ex)
        {
            TearDownLink();
            _tray.SetStatus(LinkStatus.Disconnected, ex.Message);
            if (notifyOnFailure)
                _tray.Notify("Bağlanılamadı", $"{ex.Message}\nBirkaç saniyede bir yeniden denenecek.");
            return false;
        }
        finally
        {
            _connecting = false;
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
        var link = _link;
        _link = null; // first, so a late Disconnected from this link is recognised as ours and ignored
        link?.Dispose();
        try { _server?.Kill(); } catch { /* already gone */ }
        _server = null;
        CursorHider.Restore();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        _retry?.Cancel();
        TearDownLink();
        _tray?.Dispose();
        base.OnExit(e);
    }

    private void SetPointerSpeed(double speed)
    {
        _settings = _settings with { PointerSpeed = speed };
        if (_link is { IsConnected: true } link) link.Send(PointerSpeed.FromMultiplier(speed));
        SaveSettings();
    }

    private void SaveSettings()
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            _tray?.Notify("Ayar kaydedilemedi", ex.Message); // the change still applies until exit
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
