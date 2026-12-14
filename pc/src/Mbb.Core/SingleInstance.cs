namespace Mbb.Core;

/// <summary>
/// One running copy per user session. A second launch wakes the first (so it can show its window) and
/// is told to exit, instead of starting a second tray icon and a second link to the phone.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle _wake;
    private readonly RegisteredWaitHandle _registration;

    private SingleInstance(EventWaitHandle wake, Action onWake)
    {
        _wake = wake;
        _registration = ThreadPool.RegisterWaitForSingleObject(
            wake, (_, _) => onWake(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>
    /// Returns the claim if this is the only copy; <paramref name="onWake"/> then runs (on a pool thread)
    /// each time another copy is launched. Returns null if a copy is already running, after waking it.
    /// </summary>
    public static SingleInstance? Claim(string name, Action onWake)
    {
        var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + name, out var createdNew);
        if (createdNew) return new SingleInstance(wake, onWake);
        wake.Set();
        wake.Dispose();
        return null;
    }

    public void Dispose()
    {
        _registration.Unregister(null);
        _wake.Dispose();
    }
}
