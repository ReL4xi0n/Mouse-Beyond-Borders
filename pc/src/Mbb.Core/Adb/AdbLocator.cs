namespace Mbb.Core.Adb;

/// <summary>
/// Finds adb.exe. A tray started by double-click has no ANDROID_HOME, so the SDK that
/// scripts/setup-dev.ps1 installs under LOCALAPPDATA is checked too before falling back to PATH.
/// </summary>
public static class AdbLocator
{
    public static string Find(string? configured, Func<string, string?> env, Func<string, bool> exists)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        foreach (var sdk in new[] { env("ANDROID_HOME"), env("ANDROID_SDK_ROOT"), Combine(env("LOCALAPPDATA"), @"mbb-dev\android-sdk") })
        {
            if (string.IsNullOrEmpty(sdk)) continue;
            var adb = Path.Combine(sdk, "platform-tools", "adb.exe");
            if (exists(adb)) return adb;
        }
        return "adb";
    }

    public static string Find(string? configured) =>
        Find(configured, Environment.GetEnvironmentVariable, File.Exists);

    private static string? Combine(string? root, string rest) =>
        string.IsNullOrEmpty(root) ? null : Path.Combine(root, rest);
}
