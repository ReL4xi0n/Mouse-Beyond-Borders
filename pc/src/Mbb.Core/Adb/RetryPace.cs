namespace Mbb.Core.Adb;

/// <summary>
/// How often to look for a lost phone: every few seconds at first, so it is back as soon as wireless debugging is
/// turned on; after a while rarely, so an evening without the phone does not keep the network busy.
/// </summary>
public sealed class RetryPace(Func<long>? nowMs = null)
{
    public static readonly TimeSpan Quick = TimeSpan.FromSeconds(3), Slow = TimeSpan.FromSeconds(15), QuickFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SlowSearch = TimeSpan.FromMinutes(1);

    private readonly Func<long> _nowMs = nowMs ?? (() => Environment.TickCount64);
    private long _since = (nowMs ?? (() => Environment.TickCount64))();
    private long? _searched;

    public bool IsSlow => _nowMs() - _since >= QuickFor.TotalMilliseconds;

    public TimeSpan Delay => IsSlow ? Slow : Quick;

    /// <summary>May the phone's ports be searched now (<see cref="PhoneSearch"/>)? Saying yes counts as a search.</summary>
    public bool MaySearch()
    {
        if (IsSlow && _searched is { } at && _nowMs() - at < SlowSearch.TotalMilliseconds) return false;
        _searched = _nowMs();
        return true;
    }

    /// <summary>Something changed that may bring the phone back: quick again.</summary>
    public void Restart()
    {
        _since = _nowMs();
        _searched = null;
    }
}
