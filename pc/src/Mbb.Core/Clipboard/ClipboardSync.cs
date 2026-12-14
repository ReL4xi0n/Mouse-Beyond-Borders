using System.Text;
using Mbb.Core.Protocol;

namespace Mbb.Core.Clipboard;

/// <summary>
/// Keeps the PC's and the phone's clipboards equal for text: UTF-8 in <see cref="ClipboardChunk"/>s, the last one
/// marked. The text last synced either way is remembered, so Windows reporting our own write (or the same change
/// twice) sends nothing back. Same rules as the phone's ClipboardSync. Thread-safe.
/// </summary>
public sealed class ClipboardSync(Action<Message> send, Action<string> write, int chunkSize = ClipboardSync.MaxData)
{
    /// <summary>Larger texts are not synced: 1 MiB of UTF-8.</summary>
    public const int MaxBytes = 1_048_576;
    public const int MaxData = ClipboardChunk.MaxData;

    private readonly Lock _gate = new();
    private readonly MemoryStream _incoming = new();
    private bool _incomingTooLarge;
    private string? _lastSynced;

    /// <summary>The PC's clipboard changed to <paramref name="text"/> (null: not text).</summary>
    public void OnLocal(string? text)
    {
        var chunks = new List<ClipboardChunk>();
        lock (_gate)
        {
            if (string.IsNullOrEmpty(text) || text == _lastSynced) return;
            var bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > MaxBytes) return;
            _lastSynced = text;
            var size = Math.Clamp(chunkSize, 1, MaxData);
            for (var at = 0; at < bytes.Length; at += size)
                chunks.Add(new ClipboardChunk(at + size >= bytes.Length, bytes[at..Math.Min(at + size, bytes.Length)]));
        }
        // Outside the lock: sending may wait on the link, and text from the other side must not wait for it.
        chunks.ForEach(send);
    }

    /// <summary>A piece of the phone's clipboard; the text is written when the last piece arrives.</summary>
    public void OnRemote(ClipboardChunk chunk)
    {
        string? text;
        lock (_gate)
        {
            if (_incoming.Length + chunk.Data.Length > MaxBytes) _incomingTooLarge = true;
            if (!_incomingTooLarge) _incoming.Write(chunk.Data);
            if (!chunk.Last) return;
            text = _incomingTooLarge ? null : Encoding.UTF8.GetString(_incoming.GetBuffer(), 0, (int)_incoming.Length);
            _incoming.SetLength(0);
            _incomingTooLarge = false;
            if (string.IsNullOrEmpty(text)) return;
            _lastSynced = text;
        }
        write(text);
    }
}
