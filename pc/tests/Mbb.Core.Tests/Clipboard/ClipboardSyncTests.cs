using System.Text;
using Mbb.Core.Clipboard;
using Mbb.Core.Protocol;

namespace Mbb.Core.Tests.Clipboard;

public class ClipboardSyncTests
{
    private readonly List<Message> _sent = [];
    private readonly List<string> _written = [];
    private readonly ClipboardSync _sync;

    public ClipboardSyncTests() => _sync = new ClipboardSync(_sent.Add, _written.Add);

    private List<ClipboardChunk> Chunks => _sent.OfType<ClipboardChunk>().ToList();

    [Fact]
    public void LocalTextIsSentAsOneChunk()
    {
        _sync.OnLocal("merhaba");
        Assert.Equal([new ClipboardChunk(true, Encoding.UTF8.GetBytes("merhaba"))], _sent);
    }

    [Fact]
    public void LargeTextIsSplitAndReassembled()
    {
        var text = new string('ğ', 150_000); // 300 000 bytes of UTF-8
        _sync.OnLocal(text);
        Assert.Equal([false, false, false, false, true], Chunks.Select(c => c.Last));
        Assert.All(Chunks, c => Assert.True(c.Data.Length <= ClipboardSync.MaxData));

        var received = new List<string>();
        var other = new ClipboardSync(_ => { }, received.Add);
        Chunks.ForEach(other.OnRemote);
        Assert.Equal([text], received);
    }

    [Fact]
    public void RemoteTextIsNotSentBack()
    {
        _sync.OnRemote(new ClipboardChunk(true, Encoding.UTF8.GetBytes("telefondan")));
        Assert.Equal(["telefondan"], _written);
        _sync.OnLocal("telefondan"); // Windows reports our own write as a change
        Assert.Empty(_sent);
    }

    [Fact]
    public void TooLargeIsSkipped()
    {
        _sync.OnLocal(new string('a', ClipboardSync.MaxBytes + 1));
        Assert.Empty(_sent);
    }

    [Fact]
    public void NonTextIsIgnored()
    {
        _sync.OnLocal(null);
        _sync.OnLocal("");
        Assert.Empty(_sent);
    }

    [Fact]
    public void SameLocalTextTwiceIsSentOnce()
    {
        _sync.OnLocal("iki kez");
        _sync.OnLocal("iki kez");
        Assert.Single(Chunks);
    }

    [Fact]
    public void OversizedRemoteIsDropped_AndTheNextOneStillArrives()
    {
        var big = new byte[ClipboardSync.MaxData];
        for (var i = 0; i < ClipboardSync.MaxBytes / ClipboardSync.MaxData + 1; i++) _sync.OnRemote(new ClipboardChunk(false, big));
        _sync.OnRemote(new ClipboardChunk(true, big));
        Assert.Empty(_written);

        _sync.OnRemote(new ClipboardChunk(true, Encoding.UTF8.GetBytes("sonra")));
        Assert.Equal(["sonra"], _written);
    }
}
