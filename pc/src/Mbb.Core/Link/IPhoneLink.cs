using Mbb.Core.Protocol;

namespace Mbb.Core.Link;

public interface IPhoneLink
{
    /// <summary>Queues a message for the phone. Never blocks.</summary>
    void Send(Message message);

    /// <summary>Messages from the phone other than Pong (e.g. ScreenInfo). Raised on a background thread.</summary>
    event Action<Message>? Received;

    /// <summary>Raised once when the connection is lost or the phone stops answering pings.</summary>
    event Action? Disconnected;

    bool IsConnected { get; }
}
