using Mbb.Core;

namespace Mbb.Core.Tests;

public class SingleInstanceTests
{
    private static string UniqueName() => "MbbTest." + Guid.NewGuid().ToString("N");

    [Fact]
    public void FirstLaunch_IsPrimary()
    {
        using var first = SingleInstance.Claim(UniqueName(), () => { });
        Assert.NotNull(first);
    }

    [Fact]
    public void SecondLaunch_IsNotPrimary_AndWakesTheFirst()
    {
        var name = UniqueName();
        using var woken = new ManualResetEventSlim();
        using var first = SingleInstance.Claim(name, woken.Set);

        var second = SingleInstance.Claim(name, () => { });

        Assert.Null(second);
        Assert.True(woken.Wait(TimeSpan.FromSeconds(5)), "the running copy was not asked to show itself");
    }

    [Fact]
    public void AfterTheFirstExits_ANewLaunchIsPrimaryAgain()
    {
        var name = UniqueName();
        SingleInstance.Claim(name, () => { })!.Dispose();

        using var next = SingleInstance.Claim(name, () => { });
        Assert.NotNull(next);
    }
}
