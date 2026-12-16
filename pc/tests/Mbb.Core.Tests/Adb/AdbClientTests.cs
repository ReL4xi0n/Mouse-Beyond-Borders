using System.Diagnostics;
using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class AdbClientTests
{
    private sealed class FakeRunner(string output = "", int exit = 0) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct = default)
        {
            Calls.Add(args);
            return Task.FromResult((exit, output));
        }

        public Process Start(string exe, IReadOnlyList<string> args)
        {
            Calls.Add(args);
            return new Process();
        }
    }

    [Fact]
    public void StartServer_BuildsAppProcessCommand()
    {
        var runner = new FakeRunner();

        new AdbClient("adb", runner).StartServer("/data/app/x/base.apk");

        Assert.Equal(
            ["shell", "CLASSPATH=/data/app/x/base.apk app_process / io.github.rel4xi0n.mbb.server.Server"],
            runner.Calls.Single());
    }

    [Fact]
    public async Task GetApkPath_StripsPrefix()
    {
        var runner = new FakeRunner("package:/data/app/x/base.apk\r\n");

        var path = await new AdbClient("adb", runner).GetApkPathAsync("io.github.rel4xi0n.mbb");

        Assert.Equal("/data/app/x/base.apk", path);
    }

    [Fact]
    public async Task Serial_IsPassedToEveryCommand()
    {
        var runner = new FakeRunner();

        await new AdbClient("adb", runner, serial: "10.0.0.5:4444").ForwardAsync(27184, "mbb");

        Assert.Equal(["-s", "10.0.0.5:4444", "forward", "tcp:27184", "localabstract:mbb"], runner.Calls.Single());
    }

    [Fact]
    public async Task Connect_Throws_WhenAdbDoesNotReportConnected()
    {
        var runner = new FakeRunner("failed to connect to 10.0.0.5:4444");

        await Assert.ThrowsAsync<AdbException>(() => new AdbClient("adb", runner).ConnectAsync("10.0.0.5:4444"));
    }

    [Fact]
    public async Task FailedCommand_ThrowsWithOutput()
    {
        var runner = new FakeRunner("error: device offline", exit: 1);

        var ex = await Assert.ThrowsAsync<AdbException>(() => new AdbClient("adb", runner).InstallAsync("a.apk"));
        Assert.Contains("device offline", ex.Message);
    }

    [Fact]
    public async Task DeployServer_WithoutInstalling_OnlyCopiesTheFile()
    {
        var runner = new FakeRunner();

        var path = await new AdbClient("adb", runner).DeployServerAsync("a.apk", install: false);

        Assert.Equal("/data/local/tmp/mbb-server.apk", path);
        Assert.Equal(2, runner.Calls.Count);
        Assert.StartsWith("pkill", runner.Calls[0][1]); // a running server must not have its file replaced under it
        Assert.Equal(["push", "a.apk", "/data/local/tmp/mbb-server.apk"], runner.Calls[1]);
    }

    [Fact]
    public async Task DeployServer_Installing_RunsTheInstalledApp()
    {
        var runner = new FakeRunner("package:/data/app/x/base.apk\n");

        var path = await new AdbClient("adb", runner).DeployServerAsync("a.apk", install: true);

        Assert.Equal("/data/app/x/base.apk", path);
        Assert.Contains(runner.Calls, c => c.SequenceEqual(["install", "-r", "a.apk"]));
        Assert.DoesNotContain(runner.Calls, c => c[0] == "push");
    }

    [Fact]
    public async Task Uninstall_RemovesTheApp_WhenItIsThere()
    {
        var runner = new FakeRunner("package:/data/app/x/base.apk\n");

        await new AdbClient("adb", runner).UninstallAsync();

        Assert.Equal(["uninstall", AdbClient.Package], runner.Calls.Last());
    }

    [Fact]
    public async Task Uninstall_DoesNothing_WhenItIsNotThere()
    {
        var runner = new FakeRunner("", exit: 1); // what `pm path` gives for an unknown package

        await new AdbClient("adb", runner).UninstallAsync();

        Assert.DoesNotContain(runner.Calls, c => c[0] == "uninstall");
    }

    [Fact]
    public async Task TurnOnUsbDebugging_ChangesOnlyThatSetting()
    {
        var runner = new FakeRunner("");

        await new AdbClient("adb", runner, "10.0.0.5:4444").TurnOnUsbDebuggingAsync();

        Assert.Equal(["-s", "10.0.0.5:4444", "shell", "settings put global adb_enabled 1"], Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task TurnOnUsbDebugging_IsFine_WhenTheLinkDropsBecauseOfIt()
    {
        // Android restarts adbd for the new USB mode, often before the command has answered.
        await new AdbClient("adb", new FakeRunner("error: closed", exit: 1), "a:1").TurnOnUsbDebuggingAsync();
    }

    [Fact]
    public async Task TurnOnUsbDebugging_Throws_WhenThePhoneRefuses()
    {
        var refused = new FakeRunner("java.lang.SecurityException: Permission denial: writing to settings requires:android.permission.WRITE_SECURE_SETTINGS", exit: 255);

        await Assert.ThrowsAsync<AdbException>(() => new AdbClient("adb", refused, "a:1").TurnOnUsbDebuggingAsync());
    }
}
