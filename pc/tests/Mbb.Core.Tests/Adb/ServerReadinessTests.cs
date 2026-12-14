using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class ServerReadinessTests
{
    [Fact]
    public async Task ReadyOnceTheServerListens()
    {
        var ready = new ServerReadiness();
        ready.OnLine("[mbb] restoring pointer settings");
        Assert.False(ready.Ready.IsCompleted);

        ready.OnLine("[mbb] listening on @mbb");

        await ready.Ready.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task FailsWithTheServerOutput_WhenItExitsFirst()
    {
        var ready = new ServerReadiness();
        ready.OnLine("Exception in thread \"main\" java.lang.ExceptionInInitializerError");
        ready.OnLine(null); // end of output: the server process is gone

        var ex = await Assert.ThrowsAsync<AdbException>(() => ready.Ready.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Contains("ExceptionInInitializerError", ex.Message);
    }

    [Fact]
    public async Task LinesAfterReadyAreHarmless()
    {
        var ready = new ServerReadiness();
        ready.OnLine("[mbb] listening on @mbb");
        ready.OnLine("[mbb] client connected");
        ready.OnLine(null);

        await ready.Ready.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void KeepsOnlyTheLastLines()
    {
        var ready = new ServerReadiness();
        for (var i = 0; i < 500; i++) ready.OnLine($"line {i}");
        Assert.True(ready.RecentOutput.Split('\n').Length <= ServerReadiness.KeptLines);
        Assert.EndsWith("line 499", ready.RecentOutput);
    }
}
