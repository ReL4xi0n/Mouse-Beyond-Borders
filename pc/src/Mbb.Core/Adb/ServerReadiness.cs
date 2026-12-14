namespace Mbb.Core.Adb;

/// <summary>
/// Watches the phone server's output (fed line by line from the `adb shell` process) and completes
/// <see cref="Ready"/> once it listens on its socket. If the output ends first, the server died during
/// start-up: <see cref="Ready"/> fails with its last lines, which usually hold the reason.
/// The output must be read in any case: an unread pipe fills up and then blocks the server's logging.
/// </summary>
public sealed class ServerReadiness
{
    public const int KeptLines = 20;
    private const string ListeningMarker = "listening on @mbb";

    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Queue<string> _recent = new();
    private readonly Lock _lock = new();

    public Task Ready => _ready.Task;

    public string RecentOutput
    {
        get { lock (_lock) return string.Join('\n', _recent); }
    }

    /// <summary>One line of output; null when the output has ended.</summary>
    public void OnLine(string? line)
    {
        if (line is null)
        {
            _ready.TrySetException(new AdbException($"Telefondaki sunucu başlamadan kapandı:\n{RecentOutput}"));
            return;
        }
        lock (_lock)
        {
            _recent.Enqueue(line);
            while (_recent.Count > KeptLines) _recent.Dequeue();
        }
        if (line.Contains(ListeningMarker, StringComparison.Ordinal)) _ready.TrySetResult();
    }
}
