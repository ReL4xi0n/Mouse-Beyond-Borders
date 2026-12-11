// End-to-end probe: installs the companion APK, starts the input server and drives the phone
// with a virtual mouse and keyboard, so the whole pipe can be checked by eye.
// Usage: dotnet run --project pc/src/Mbb.Probe -- <phone-host:port> [path-to-app-debug.apk]

using Mbb.Core.Adb;
using Mbb.Core.Link;
using Mbb.Core.Protocol;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: mbb-probe <phone-host:port> [app-debug.apk]");
    return 2;
}

var device = args[0];
var repo = FindRepoRoot();
var apk = args.Length > 1 ? args[1] : Path.Combine(repo, "android", "app", "build", "outputs", "apk", "debug", "app-debug.apk");
var sdk = Environment.GetEnvironmentVariable("ANDROID_HOME");
var adbPath = sdk is null ? "adb" : Path.Combine(sdk, "platform-tools", "adb.exe");
const int port = 27184;

var adb = new AdbClient(adbPath, new ProcessRunner(), serial: device);
await new AdbClient(adbPath, new ProcessRunner()).ConnectAsync(device);
Console.WriteLine($"connected to {device}");

await adb.InstallAsync(apk);
var apkOnPhone = await adb.GetApkPathAsync(AdbClient.Package);
await adb.StopServerAsync();
using var server = adb.StartServer(apkOnPhone);
await Task.Delay(1500); // give app_process time to open the socket
await adb.ForwardAsync(port, "mbb");
Console.WriteLine("server started, port forwarded");

using var link = new PhoneLink();
link.Received += m => Console.WriteLine($"phone says: {m}");
link.Disconnected += () => Console.WriteLine("!! phone link lost");
link.Connect(port);

link.Send(new Wake());
await Task.Delay(800);

// Open our own screen, whose focused scratch field receives the typing below.
var runner = new ProcessRunner();
await runner.RunAsync(adbPath, ["-s", device, "shell", "am", "start", "-W", "-n", $"{AdbClient.Package}/.MainActivity"]);
await Task.Delay(800);

Console.WriteLine("drawing a 200 px square with the pointer");
foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
{
    for (var i = 0; i < 40; i++)
    {
        link.Send(new MouseMove((short)(dx * 5), (short)(dy * 5)));
        await Task.Delay(10);
    }
}

Console.WriteLine("left click");
link.Send(new MouseButtons(0b1));
await Task.Delay(50);
link.Send(new MouseButtons(0));
await Task.Delay(500);

// Turkish Q positions: the I key gives ı, [ gives ğ, ] gives ü, ; gives ş, , gives ö, . gives ç.
Console.WriteLine("typing ığüşöç");
foreach (byte usage in new byte[] { 0x0C, 0x2F, 0x30, 0x33, 0x36, 0x37 })
{
    link.Send(new KeyboardReport(0, [usage, 0, 0, 0, 0, 0]));
    await Task.Delay(30);
    link.Send(new KeyboardReport(0, new byte[6]));
    await Task.Delay(30);
}

link.Send(new ReleaseAll());
await Task.Delay(500);

// Read back what landed in the scratch field (only our app's screen is in the dump).
await runner.RunAsync(adbPath, ["-s", device, "shell", "uiautomator", "dump", "/data/local/tmp/mbb-ui.xml"]);
var (_, ui) = await runner.RunAsync(adbPath, ["-s", device, "shell", "cat", "/data/local/tmp/mbb-ui.xml"]);
var typed = System.Text.RegularExpressions.Regex.Match(ui, "text=\"([^\"]*)\"[^>]*class=\"android.widget.EditText\"");
File.WriteAllText(Path.Combine(Path.GetTempPath(), "mbb-typed.txt"), typed.Success ? typed.Groups[1].Value : "<field not found>");
Console.WriteLine($"scratch field now contains: {(typed.Success ? typed.Groups[1].Value : "<field not found>")}");
Console.WriteLine($"done (link connected: {link.IsConnected})");
link.Dispose();

// Round-trip time through Wi-Fi + adb tunnel while input keeps flowing (keeps the phone's Wi-Fi awake).
await Task.Delay(800); // the server accepts the next client once the previous one is gone
Console.WriteLine("measuring round trip under a steady input stream…");
using (var tcp = new System.Net.Sockets.TcpClient { NoDelay = true })
{
    tcp.Connect(System.Net.IPAddress.Loopback, port);
    var stream = tcp.GetStream();
    var reader = new FrameReader(stream);
    var rtts = new List<double>();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var pending = new System.Collections.Concurrent.ConcurrentDictionary<uint, double>();
    var receiving = Task.Run(() =>
    {
        while (reader.ReadNext() is { } m)
            if (m is Pong p && pending.TryRemove(p.Seq, out var sentAt))
                lock (rtts) rtts.Add(clock.Elapsed.TotalMilliseconds - sentAt);
    });
    for (uint i = 0; i < 300; i++)
    {
        stream.Write(FrameWriter.Encode(new MouseMove((short)(i % 2 == 0 ? 1 : -1), 0)));
        if (i % 6 == 0)
        {
            pending[i] = clock.Elapsed.TotalMilliseconds;
            stream.Write(FrameWriter.Encode(new Ping(i)));
        }
        await Task.Delay(8);
    }
    await Task.Delay(500);
    lock (rtts)
    {
        rtts.Sort();
        if (rtts.Count > 0)
            Console.WriteLine($"RTT ms over {rtts.Count} pings: min {rtts[0]:F1}, median {rtts[rtts.Count / 2]:F1}, " +
                              $"p95 {rtts[(int)(rtts.Count * 0.95)]:F1}, max {rtts[^1]:F1}");
        else Console.WriteLine("no pongs received");
    }
}
server.Kill();
return 0;

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git"))) dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}
