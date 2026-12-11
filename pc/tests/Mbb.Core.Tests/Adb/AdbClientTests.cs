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
}
