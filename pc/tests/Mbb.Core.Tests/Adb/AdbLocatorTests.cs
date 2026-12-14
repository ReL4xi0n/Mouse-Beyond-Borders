using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class AdbLocatorTests
{
    private static string Find(string configured, Dictionary<string, string> env, params string[] existing) =>
        AdbLocator.Find(configured, name => env.GetValueOrDefault(name), path => existing.Contains(path));

    [Fact]
    public void ConfiguredPathWins()
    {
        Assert.Equal(@"D:\tools\adb.exe", Find(@"D:\tools\adb.exe", new() { ["ANDROID_HOME"] = @"C:\sdk" }, @"C:\sdk\platform-tools\adb.exe"));
    }

    [Fact]
    public void AndroidHomeIsUsed_WhenItHasAdb()
    {
        Assert.Equal(@"C:\sdk\platform-tools\adb.exe", Find("", new() { ["ANDROID_HOME"] = @"C:\sdk" }, @"C:\sdk\platform-tools\adb.exe"));
    }

    [Fact]
    public void DevSetupSdkIsFound_WhenStartedFromExplorer()
    {
        // Started by double-click: no ANDROID_HOME, but scripts/setup-dev.ps1 put the SDK under LOCALAPPDATA.
        var env = new Dictionary<string, string> { ["LOCALAPPDATA"] = @"C:\Users\u\AppData\Local" };
        Assert.Equal(
            @"C:\Users\u\AppData\Local\mbb-dev\android-sdk\platform-tools\adb.exe",
            Find("", env, @"C:\Users\u\AppData\Local\mbb-dev\android-sdk\platform-tools\adb.exe"));
    }

    [Fact]
    public void FallsBackToPath()
    {
        Assert.Equal("adb", Find("", new()));
    }
}
