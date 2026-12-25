using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Mbb.Core;
using Mbb.Core.Adb;
using Mbb.Core.Clipboard;
using Mbb.Core.Input;
using Mbb.Core.Layout;
using Mbb.Core.Link;
using Mbb.Core.Protocol;
using Mbb.Tray.Hooks;
using Microsoft.Win32;

namespace Mbb.Tray;

public partial class App : Application
{
    private const int ForwardPort = 27184;

    /// <summary>Leads to the phone's picture.</summary>
    internal const int ScreenPort = ForwardPort + 1;

    /// <summary>
    /// Device: the phone's last wireless-debugging ip:port; DeviceSerial: its hardware serial, used to find it
    /// again when the port or network changes. Both are learnt and saved by the app.
    /// PointerSpeed: phone pixels per PC pixel (1 = the phone cursor moves like the PC's).
    /// Placement: where the phone sits around the monitors; the cursor crosses to it through that edge.
    /// ClipboardSync: copy text on one side, paste it on the other.
    /// InstallPhoneApp: also install the phone part as an app. Null (never chosen) installs nothing but leaves
    /// an app that is already there alone; false removes it.
    /// ShowScreen: the phone's screen is shown, and can be used, in the window.
    /// PhoneWifi: how to recognise the phone on its Wi-Fi; learnt when connected.
    /// </summary>
    private sealed record Settings(
        string Device = "", string DeviceSerial = "", string AdbPath = "", string ApkPath = "", double PointerSpeed = 1.0,
        PhonePlacement? Placement = null, bool ClipboardSync = true, bool? InstallPhoneApp = null,
        bool ShowScreen = true, PhoneWifi? PhoneWifi = null)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public PhonePlacement PlacementOrDefault => Placement ?? PhonePlacement.Default;
    }

    private readonly RetryPace _pace = new();
    private CancellationTokenSource? _retry;
    private bool _connecting;
    private bool _exiting;

    private Settings _settings = new();
    private TrayIcon? _tray;
    private Process? _server;
    private PhoneLink? _link;
    private InputRouter? _router;

    /// <summary>The mouse crossed over to the phone; the PC's pointer is parked and hidden.</summary>
    internal bool MouseOnPhone => _router?.Mode == RouterMode.Phone;
    private LowLevelHooks? _hooks;
    private ClipboardWatcher? _clipboardWatcher;
    private volatile ClipboardSync? _clipboard; // set while connected with clipboard sync on
    private readonly object _returnGate = new();
    private (int X, int Y)? _returnPoint; // where the PC cursor reappears after the phone's edge was hit

    /// <summary>The monitors as Windows reports them now; refreshed when the display settings change.</summary>
    public IReadOnlyList<MonitorInfo> Monitors { get; private set; } = [];

    /// <summary>Raised on the UI thread when the monitors, the placement or the connection change.</summary>
    public event Action? StateChanged;

    public PhonePlacement Placement => _settings.PlacementOrDefault;
    internal LinkStatus Status { get; private set; } = LinkStatus.Connecting;
    /// <summary>Why the last connection attempt failed, when it did.</summary>
    public string? StatusDetail { get; private set; }
    /// <summary>The connected phone; kept after a disconnect so the window still says which phone it was.</summary>
    public PhoneInfo? Phone { get; private set; }
    public string Address => _settings.Device;
    public double CursorSpeed => _settings.PointerSpeed;
    public bool IsExiting => _exiting;

    private MainWindow? _window;
    private SingleInstance? _instance;

    public void ShowWindow() => (_window ??= new MainWindow(this)).Present();

    public void Reconnect() => _ = ConnectAsync();

    /// <summary>The last attempt reached the phone but it refused this PC's key: it has to be paired again.</summary>
    public bool NeedsPairing { get; private set; }

    /// <summary>Connects to an address typed from the phone's Wireless debugging screen.</summary>
    public void ConnectTo(string address)
    {
        _settings = _settings with { Device = address };
        SaveSettings();
        Reconnect();
    }

    /// <summary>Pairs with the code from the phone, then connects. Returns why it failed, or null.</summary>
    public async Task<string?> PairAsync(string address, string code)
    {
        try
        {
            await new AdbClient(AdbLocator.Find(_settings.AdbPath), new ProcessRunner()).PairAsync(address, code);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "adb çalıştırılamadı.";
        }
        catch (AdbException ex)
        {
            return ex.Message.Contains("Wrong password", StringComparison.OrdinalIgnoreCase)
                ? "Kod yanlış ya da süresi doldu. Telefonda yeni bir kod alıp tekrar deneyin."
                : $"Eşleştirilemedi: {ex.Message}";
        }
        NeedsPairing = false;
        Reconnect();
        return null;
    }

    /// <summary>
    /// The link would not survive a USB cable or mode change: connected wirelessly with USB debugging off.
    /// </summary>
    public bool DropsWithUsb => Status == LinkStatus.Connected && Phone?.UsbDebugging == false;

    /// <summary>
    /// Turns USB debugging on, at the user's request. The link drops and is found again by itself, and the phone is
    /// asked again then. Returns why it failed, or null.
    /// </summary>
    public async Task<string?> TurnOnUsbDebuggingAsync()
    {
        if (Phone is not { } phone) return "Telefon bağlı değil.";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await new AdbClient(AdbLocator.Find(_settings.AdbPath), new ProcessRunner(), phone.Address).TurnOnUsbDebuggingAsync(timeout.Token);
        }
        catch (OperationCanceledException) { } // the link went with it; reconnecting tells whether it worked
        catch (Exception ex) when (ex is AdbException or System.ComponentModel.Win32Exception)
        {
            Trace.WriteLine($"usb debugging: {ex.Message}");
            return "Telefon buna izin vermedi. Telefonda Ayarlar → Geliştirici seçenekleri → USB hata ayıklama'yı elle açın.";
        }
        Phone = phone with { UsbDebugging = true };
        StateChanged?.Invoke();
        return null;
    }

    private void SetStatus(LinkStatus status, string? detail = null)
    {
        Status = status;
        StatusDetail = detail;
        _tray?.SetStatus(status, detail);
        StateChanged?.Invoke();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Launching again (shortcut, Start menu) opens the window of the copy already running.
        Native.AllowSetForegroundWindow(Native.ASFW_ANY);
        _instance = SingleInstance.Claim("MouseBeyondBorders", () => Dispatcher.BeginInvoke(ShowWindow));
        if (_instance is null)
        {
            _exiting = true;
            Shutdown();
            return;
        }

        // A previous crash may have left the system cursors blank.
        CursorHider.Restore();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorHider.Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => CursorHider.Restore();
        DispatcherUnhandledException += (_, _) => CursorHider.Restore();

        _keepPhoneAwake.Tick += (_, _) => WakePhone();
        _followPointer.Tick += (_, _) => ShowRulerOnPhone();
        _saveSoon.Tick += (_, _) => { _saveSoon.Stop(); SaveSettings(); };
        _settings = LoadSettings();
        Monitors = Mbb.Tray.Monitors.Current();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        try
        {
            _clipboardWatcher = new ClipboardWatcher();
            _clipboardWatcher.Changed += () => _clipboard?.OnLocal(ClipboardWatcher.ReadText());
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"clipboard watcher unavailable: {ex.Message}"); // everything else still works
        }
        _tray = new TrayIcon(
            open: ShowWindow,
            backToPc: () => _router?.ForcePc(),
            reconnect: () => _ = ConnectAsync(),
            exit: () => { _exiting = true; Shutdown(); },
            pointerSpeed: _settings.PointerSpeed,
            setPointerSpeed: SetPointerSpeed);

        // With no saved address the phone is still found if it is the only one advertising wireless debugging.
        _ = ConnectAsync();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(LookSooner);
        // A person who starts the app wants to see it; "--tray" is for starting quietly with Windows.
        if (!e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase)) ShowWindow();
    }

    /// <summary>Connect now (start-up, or the menu); on failure keep retrying in the background.</summary>
    private async Task ConnectAsync()
    {
        _retry?.Cancel();
        _retry = null;
        _pace.Restart();
        if (!await TryConnectAsync(notifyOnFailure: true)) ScheduleReconnect();
    }

    /// <summary>
    /// The phone may be back (a cable or network came, or the user opened the window to look): if it has been gone
    /// for so long that it is only looked for now and then, look often again.
    /// </summary>
    public void LookSooner()
    {
        if (_retry is null || !_pace.IsSlow) return;
        _retry.Cancel();
        _retry = null;
        _pace.Restart();
        ScheduleReconnect();
    }

    /// <summary>Retries at <see cref="RetryPace"/> until connected, the user connects by hand, or the app exits.</summary>
    private void ScheduleReconnect()
    {
        if (_exiting || _retry is not null) return;
        var cts = new CancellationTokenSource();
        _retry = cts;
        _ = RetryLoopAsync();

        async Task RetryLoopAsync()
        {
            while (!cts.IsCancellationRequested)
            {
                try { await Task.Delay(_pace.Delay, cts.Token); }
                catch (OperationCanceledException) { return; }
                if (cts.IsCancellationRequested) return;
                if (Status == LinkStatus.Connected) // an attempt already on its way made it
                {
                    if (_retry == cts) _retry = null;
                    return;
                }
                if (await TryConnectAsync(notifyOnFailure: false))
                {
                    if (_retry == cts) _retry = null;
                    _tray!.Notify("Telefona yeniden bağlanıldı", _settings.Device);
                    return;
                }
            }
        }
    }

    private void OnLinkLost(PhoneLink link)
    {
        if (_link != link || _exiting) return; // an old link, or one we closed ourselves
        SetStatus(LinkStatus.Disconnected, "Bağlantı koptu; telefon bulununca yeniden bağlanılacak.");
        _pace.Restart();
        _tray!.Notify("Telefon bağlantısı koptu", "Kontrol PC'ye döndü. Telefon yeniden bulununca kendiliğinden bağlanılacak.");
        ScheduleReconnect();
    }

    private async Task<bool> TryConnectAsync(bool notifyOnFailure)
    {
        if (_connecting || _exiting) return false;
        _connecting = true;
        TearDownLink();
        SetStatus(LinkStatus.Connecting);
        try
        {
            var adbPath = AdbLocator.Find(_settings.AdbPath);
            var apk = Resolve(_settings.ApkPath, () =>
            {
                // A release ships the server next to the exe; a dev build uses the one Gradle just built.
                var beside = Path.Combine(AppContext.BaseDirectory, ServerApkName);
                return File.Exists(beside)
                    ? beside
                    : Path.Combine(FindRepoRoot(), "android", "app", "build", "outputs", "apk", "debug", "app-debug.apk");
            });

            var runner = new ProcessRunner();
            var finder = new PhoneFinder(adbPath, runner, new PhoneSearch(), _settings.PhoneWifi, searchPorts: _pace.MaySearch());
            var phone = await finder.ConnectAsync(
                _settings.Device, string.IsNullOrWhiteSpace(_settings.DeviceSerial) ? null : _settings.DeviceSerial);
            if (phone.Address != _settings.Device || (phone.Serial is not null && phone.Serial != _settings.DeviceSerial))
            {
                _settings = _settings with { Device = phone.Address, DeviceSerial = phone.Serial ?? _settings.DeviceSerial };
                SaveSettings();
            }
            var adb = new AdbClient(adbPath, runner, phone.Address);
            var apkOnPhone = await adb.DeployServerAsync(apk, install: InstallPhoneApp);
            if (_settings.InstallPhoneApp is false) await adb.UninstallAsync();
            _server = adb.StartServer(apkOnPhone);
            // Read its output for as long as it runs (an unread pipe would block it) and wait until it listens.
            var readiness = new ServerReadiness();
            _server.OutputDataReceived += (_, e) => readiness.OnLine(e.Data);
            _server.ErrorDataReceived += (_, e) => { if (e.Data is not null) readiness.OnLine(e.Data); };
            _server.BeginOutputReadLine();
            _server.BeginErrorReadLine();
            await readiness.Ready.WaitAsync(TimeSpan.FromSeconds(15));
            await adb.ForwardAsync(ForwardPort, "mbb");
            await adb.ForwardAsync(ScreenPort, "mbb-screen");

            var link = new PhoneLink();
            // BeginInvoke: never block the link's thread on the UI thread.
            link.Disconnected += () => Dispatcher.BeginInvoke(() => OnLinkLost(link));
            link.Received += OnPhoneMessage;
            _link = link;
            link.Connect(ForwardPort);
            link.Send(PointerSpeed.FromMultiplier(_settings.PointerSpeed));
            SendPlacement(link);
            ShowRulerOnPhone();
            StartClipboard(link);

            StartRouting(link);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                Phone = await PhoneInfo.ReadAsync(adb, phone.Address, timeout.Token);
            }
            catch (Exception ex) { Trace.WriteLine($"phone info: {ex.Message}"); } // only the window's labels miss it
            if (Phone?.Wifi is { } wifi && wifi != _settings.PhoneWifi)
            {
                _settings = _settings with { PhoneWifi = wifi };
                SaveSettings();
            }
            if (_link != link) return false; // lost while reading; OnLinkLost already set the status
            NeedsPairing = false;
            SetStatus(LinkStatus.Connected, _settings.Device);
            return true;
        }
        catch (Exception ex)
        {
            TearDownLink();
            NeedsPairing = ex is AdbException && AdbClient.LooksUnpaired(ex.Message);
            var reason = ex is System.ComponentModel.Win32Exception
                ? $"adb çalıştırılamadı: {AdbLocator.Find(_settings.AdbPath)}. Android SDK platform-tools kurulu mu, appsettings.json'daki AdbPath doğru mu?"
                : NeedsPairing
                    ? "Telefon bağlantıyı kabul etmedi. Kablosuz hata ayıklama kapalı olabilir (açıp ekrandaki adresi aşağıya yazın) ya da eşleşme silinmiş olabilir (aşağıdan eşleştirin)."
                    : ex.Message;
            SetStatus(LinkStatus.Disconnected, reason);
            if (notifyOnFailure)
                _tray!.Notify("Bağlanılamadı", $"{reason}\nBirkaç saniyede bir yeniden denenecek.");
            return false;
        }
        finally
        {
            _connecting = false;
        }
    }

    private EdgeZone CurrentZone() => PhoneLayout.Zone(Monitors, _settings.PlacementOrDefault);

    private void StartRouting(IPhoneLink link)
    {
        var primary = PhoneLayout.Primary(Monitors).Bounds;
        // Parked here while the phone has control: far from any edge, so it never re-enters by accident.
        var lockPoint = new Native.POINT { X = primary.Left + primary.Width / 2, Y = primary.Top + primary.Height / 2 };
        ushort lastEntryAlong = 500;

        var router = new InputRouter(link, CurrentZone());
        UsePlacement(router);
        var switching = new object();
        router.ModeChanged += mode =>
        {
            // Entering runs on the hook thread, coming back on the link's: one at a time, and one that was
            // overtaken does nothing, or a quick there-and-back would leave the cursor parked and hidden.
            lock (switching)
            {
                if (router.Mode == mode) OnModeChanged(mode);
            }
        };

        void OnModeChanged(RouterMode mode)
        {
            var zone = router.Zone;
            if (mode == RouterMode.Phone)
            {
                lock (_returnGate) _returnPoint = null;
                Native.GetCursorPos(out var at);
                lastEntryAlong = zone.AlongPermille(at.X, at.Y);
                Native.SetCursorPos(lockPoint.X, lockPoint.Y);
                CursorHider.Hide();
            }
            else
            {
                (int X, int Y)? back;
                lock (_returnGate) { back = _returnPoint; _returnPoint = null; }
                // Come back a little inside the edge, so the next tiny move does not re-enter the phone.
                var (x, y) = back ?? zone.PointAt(lastEntryAlong, inset: ReturnInset);
                Native.SetCursorPos(x, y);
                CursorHider.Restore(); // last, so it is never seen at the parked point
            }
        }
        _router = router;
        _hooks = new LowLevelHooks(router, lockPoint);
    }

    private const int ReturnInset = 40;

    /// <summary>Raised on the link's receive thread.</summary>
    private void OnPhoneMessage(Message message)
    {
        if (message is ClipboardChunk chunk)
        {
            _clipboard?.OnRemote(chunk);
            return;
        }
        if (message is SetGate gate)
        {
            Dispatcher.BeginInvoke(() => OnGateDragged(gate));
            return;
        }
        if (message is not EdgeHit hit || _router is not { } router) return;
        var zone = router.Zone;
        if (hit.Edge != (byte)zone.Side.Opposite()) return; // an edge that does not face the PC
        // Map where the phone's edge was hit onto the stretch of the monitor edge that leads to the phone.
        var point = zone.PointAt(router.Gate.ToZone(hit.Along), inset: ReturnInset);
        lock (_returnGate) _returnPoint = point;
        router.ForcePc();
    }

    private void StartClipboard(IPhoneLink link)
    {
        _clipboard = _settings.ClipboardSync && _clipboardWatcher is not null
            // 16 kB pieces, paced by the link: a long text never holds up the mouse for long.
            ? new ClipboardSync(link.Send, text => Dispatcher.BeginInvoke(() => ClipboardWatcher.WriteText(text)), chunkSize: 16_000)
            : null;
    }

    public bool ClipboardSyncEnabled => _settings.ClipboardSync;

    /// <summary>Turns clipboard sharing on or off: saved, and applied at once if connected.</summary>
    public void SetClipboardSync(bool on)
    {
        _settings = _settings with { ClipboardSync = on };
        SaveSettings();
        if (_link is { IsConnected: true } link) StartClipboard(link);
        StateChanged?.Invoke();
    }

    public bool ShowScreen => _settings.ShowScreen;

    public void SetShowScreen(bool on)
    {
        _settings = _settings with { ShowScreen = on };
        SaveSettings();
        StateChanged?.Invoke();
    }

    /// <summary>The connection to the phone, while there is one.</summary>
    internal IPhoneLink? Link => Status == LinkStatus.Connected ? _link : null;

    public bool InstallPhoneApp => _settings.InstallPhoneApp is true;

    /// <summary>Installs or removes the phone app: saved, and done by connecting again.</summary>
    public void SetInstallPhoneApp(bool on)
    {
        _settings = _settings with { InstallPhoneApp = on };
        SaveSettings();
        Reconnect();
    }

    /// <summary>Moves the phone to a new place around the monitors: saved, and used at once if connected.</summary>
    public void SetPlacement(PhonePlacement placement)
    {
        _settings = _settings with { Placement = placement };
        SaveSettings();
        ApplyPlacement();
    }

    /// <summary>The placement while the ruler is being dragged: shown and crossed at once, saved by the drop.</summary>
    internal void PreviewPlacement(PhonePlacement placement)
    {
        _settings = _settings with { Placement = placement };
        if (_router is { } router) UsePlacement(router);
        if (_link is { IsConnected: true } link) SendGate(link);
        ShowRulerOnPhone();
        StateChanged?.Invoke();
    }

    private void UsePlacement(InputRouter router)
    {
        router.Zone = CurrentZone();
        router.Gate = Placement.Gate ?? PhoneGate.Whole;
    }

    private (IPhoneLink, SetGate)? _sentGate;

    private void SendGate(IPhoneLink link)
    {
        var gate = Placement.Gate ?? PhoneGate.Whole;
        var message = new SetGate(gate.ToEdge(0), gate.ToEdge(1000));
        if (_sentGate == (link, message)) return;
        _sentGate = (link, message);
        link.Send(message);
    }

    /// <summary>The user dragged the phone's ruler, on the phone.</summary>
    private void OnGateDragged(SetGate gate)
    {
        if (_link is not { } link) return;
        _sentGate = (link, gate); // the phone has it already; sending it back would fight the drag
        PreviewPlacement(Placement with { Gate = new PhoneGate(gate.From / 1000.0, gate.To / 1000.0) });
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    private readonly System.Windows.Threading.DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private (IPhoneLink, ShowRuler)? _sentRuler;

    /// <summary>Draws the phone's half of the ruler, if it is open and the phone does not show it like this already.</summary>
    private void ShowRulerOnPhone()
    {
        if (_ruler is null || _link is not { IsConnected: true } link) return;
        (int, int)? pointer = null;
        if (_router is { Mode: RouterMode.Pc } && Native.GetCursorPos(out var at)) pointer = (at.X, at.Y);
        if (Ruler.ForPhone(Monitors, Placement, KnownPhoneSize, pointer) is not { } ruler || _sentRuler == (link, ruler)) return;
        _sentRuler = (link, ruler);
        link.Send(ruler);
    }

    /// <summary>Keeps the phone's screen on while its half of the ruler is being looked at.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _keepPhoneAwake = new() { Interval = TimeSpan.FromSeconds(10) };

    /// <summary>Marks on the phone's ruler, while the pointer runs along the monitor's, where it would come out.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _followPointer = new() { Interval = TimeSpan.FromMilliseconds(30) };

    private void WakePhone()
    {
        if (_link is { IsConnected: true } link) link.Send(new Wake());
    }

    private EdgeRuler? _ruler;

    public bool RulerOpen => _ruler is not null;

    /// <summary>The phone's own screen size, or a common one until it has told.</summary>
    internal PhoneSize KnownPhoneSize => Phone?.Screen ?? PhoneSize.Ordinary;

    /// <summary>
    /// Shows a ruler on the monitor side the phone is at and one on the phone's edge facing it. Each is set on its
    /// own screen; the pointer passes from the one stretch to the other.
    /// </summary>
    public void OpenRuler()
    {
        if (_ruler is not null || Monitors.Count == 0) return;
        if (Placement.Size is null) SetPlacement(Placement with { Size = KnownPhoneSize });
        _ruler = new EdgeRuler(this);
        WakePhone();
        ShowRulerOnPhone();
        _keepPhoneAwake.Start();
        _followPointer.Start();
        StateChanged?.Invoke();
    }

    public void CloseRuler()
    {
        if (_ruler is null) return;
        _ruler.Dispose();
        _ruler = null;
        _keepPhoneAwake.Stop();
        _followPointer.Stop();
        _sentRuler = null;
        if (_link is { IsConnected: true } link) link.Send(new HideRuler());
        StateChanged?.Invoke();
    }

    internal void PauseCrossing(bool paused)
    {
        if (_router is { } router) router.Paused = paused;
    }

    private void ApplyPlacement()
    {
        if (_router is { } router) UsePlacement(router);
        if (_link is { IsConnected: true } link) SendPlacement(link);
        ShowRulerOnPhone();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Tells the phone how it lies and which of its sides faces the PC: it returns control through that side, and
    /// turns mouse moves and that side onto its screen when the phone lies turned.
    /// </summary>
    private void SendPlacement(IPhoneLink link)
    {
        SendGate(link);
        var placement = _settings.PlacementOrDefault;
        var turn = (byte)(placement.Turn & 3);
        var edge = (byte)PhoneLayout.PhoneEdge(Monitors, placement);
        // Moving along the same side changes neither, and each turn costs the phone two settings commands.
        if (_sentPlacement == (link, turn, edge)) return;
        _sentPlacement = (link, turn, edge);
        link.Send(new SetPhoneTurn(turn));
        link.Send(new SetPhoneEdge(edge));
    }

    private (IPhoneLink, byte, byte)? _sentPlacement;

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            Monitors = Mbb.Tray.Monitors.Current();
            // The parked cursor position and the zone both come from the monitors: start routing afresh, with
            // control back on the PC, rather than leave the cursor parked where there may be no screen now.
            if (_link is { IsConnected: true } link)
            {
                StopRouting();
                StartRouting(link);
            }
            ApplyPlacement(); // the zone falls back to a free side if the phone's monitor or side is gone
        });

    private void StopRouting()
    {
        _hooks?.Dispose();
        _hooks = null;
        _router?.ForcePc();
        _router?.Dispose();
        _router = null;
    }

    private void TearDownLink()
    {
        _clipboard = null;
        StopRouting();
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
        if (_saveSoon.IsEnabled) SaveSettings();
        _ruler?.Dispose();
        _ruler = null;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _clipboardWatcher?.Dispose();
        _retry?.Cancel();
        TearDownLink();
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    public void SetPointerSpeed(double speed)
    {
        _settings = _settings with { PointerSpeed = speed };
        if (_link is { IsConnected: true } link) link.Send(PointerSpeed.FromMultiplier(speed));
        SaveSettings();
        _tray?.ShowSpeed(speed);
        StateChanged?.Invoke();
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

    private const string ServerApkName = "mbb-server.apk";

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
