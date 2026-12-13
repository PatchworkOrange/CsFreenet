using Freenet.Compat;
using Freenet.IO.Xfer;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Transport.IP;

namespace Freenet.IO.Comm;

/// <summary>Everything the messaging layer needs to know about a peer.</summary>
public interface IPeerContext
{
    Peer? GetPeer();

    void ForceDisconnect();

    bool IsConnected();

    bool IsRoutable();

    int GetVersionNumber();

    /// <summary>Sends a message asynchronously; throws NotConnectedException if not connected.</summary>
    MessageItem SendAsync(Message msg, IAsyncMessageCallback? cb, IByteCounter? ctr);

    /// <summary>The boot ID of the peer's current connection, or 0.</summary>
    long GetBootID();

    PacketThrottle? GetThrottle();

    ISocketHandler GetSocketHandler();

    IOutgoingPacketMangler GetOutgoingMangler();

    WeakReference<IPeerContext> GetWeakRef();

    string ShortToString();

    void TransferFailed(string reason, bool realTime);

    bool UnqueueMessage(MessageItem item);

    void ReportThrottledPacketSendTime(long time, bool realTime);

    int GetThrottleWindowSize();
}

public interface IByteCounter
{
    void SentBytes(int x);

    void ReceivedBytes(int x);

    /// <summary>Bytes of real payload sent, for stats; also counted in SentBytes.</summary>
    void SentPayload(int x);
}

/// <summary>Called when an asynchronous send completes or fails.</summary>
public interface IAsyncMessageCallback
{
    /// <summary>The packet has been sent.</summary>
    void Sent();

    /// <summary>The packet has been acknowledged.</summary>
    void Acknowledged();

    /// <summary>The node disconnected before the packet could be acknowledged.</summary>
    void Disconnected();

    /// <summary>The packet could not be sent.</summary>
    void FatalError();
}

public interface IAsyncMessageFilterCallback
{
    void OnMatched(Message m);

    /// <summary>Should the filter be removed now? Polled regularly.</summary>
    bool ShouldTimeout();

    void OnTimeout();

    void OnDisconnect(IPeerContext ctx);

    void OnRestarted(IPeerContext ctx);
}

/// <summary>A callback that is run off-thread, at the given NativeThread priority.</summary>
public interface ISlowAsyncMessageFilterCallback : IAsyncMessageFilterCallback
{
    int GetPriority();
}

public interface IDispatcher
{
    /// <summary>True if the message was handled.</summary>
    bool HandleMessage(Message m);
}

/// <summary>Base of the socket handlers (marker).</summary>
public interface ISocketHandler
{
}

public interface IPortForwardSensitiveSocketHandler : ISocketHandler
{
    void RescanPortForward();
}

/// <summary>Decrypts and dispatches incoming packets.</summary>
public interface IIncomingPacketFilter
{
    enum DECODED
    {
        DECODED,
        NOT_DECODED,
        DIDNT_WANT_OPENNET,
        SHUTTING_DOWN,
    }

    DECODED Process(byte[] buf, int offset, int length, Peer peer, long now);

    bool IsDisconnected(IPeerContext? context);
}

/// <summary>A socket handler that sends and receives packets.</summary>
public interface IPacketSocketHandler : ISocketHandler
{
    int GetMaxPacketSize();

    /// <summary>Sends a packet; throws Peer.LocalAddressException for a local address when not allowed.</summary>
    void SendPacket(byte[] blockToSend, Peer destination, bool allowLocalAddresses);

    /// <summary>The size of the headers (IP, UDP), for bandwidth accounting.</summary>
    int GetHeadersLength();

    int GetHeadersLength(Peer peer);

    void SetLowLevelFilter(IIncomingPacketFilter f);

    /// <summary>Minimum size of a sensible packet.</summary>
    int GetPacketSendThreshold();

    AddressTracker.Status GetDetectedConnectivityStatus();
}

public class NotConnectedException : LightweightException
{
    public NotConnectedException(string message) : base(message) { }

    public NotConnectedException() { }

    public NotConnectedException(DisconnectedException e) : base(e.ToString(), e) { }
}

public class DisconnectedException : LightweightException
{
}

/// <summary>The peer restarted: counts as a disconnection.</summary>
public class PeerRestartedException : DisconnectedException
{
}

public class ReferenceSignatureVerificationException : Exception
{
    public ReferenceSignatureVerificationException(Exception e) : base(e.ToString(), e) { }

    public ReferenceSignatureVerificationException() { }

    public ReferenceSignatureVerificationException(string message) : base(message) { }
}

/// <summary>Why a block transfer failed. The reason codes go on the wire.</summary>
public class RetrievalException : LightweightException
{
    public const int UNKNOWN = 0;
    public const int PREMATURE_EOF = 2;
    public const int IO_ERROR = 3;
    public const int SENDER_DIED = 5;
    public const int TIMED_OUT = 4;
    public const int ALREADY_CACHED = 6;
    public const int SENDER_DISCONNECTED = 7;
    public const int NO_DATAINSERT = 8;
    public const int CANCELLED_BY_RECEIVER = 9;
    public const int RECEIVER_DIED = 11;
    public const int UNABLE_TO_SEND_BLOCK_WITHIN_TIMEOUT = 12;
    public const int GONE_TO_TURTLE_MODE = 13;
    public const int TURTLE_KILLED = 14;

    internal readonly int _reason;
    internal readonly string _cause;

    public RetrievalException(int reason)
    {
        _reason = reason;
        _cause = GetErrString(reason);
    }

    public RetrievalException(int reason, string? cause)
    {
        _reason = reason;
        _cause = string.IsNullOrEmpty(cause) || cause == "null" ? GetErrString(reason) : cause;
    }

    public int GetReason() => _reason;

    public override string ToString() => GetErrString(_reason) + ":" + _cause;

    public override string Message => ToString();

    public string GetErrString() => GetErrString(_reason);

    public static string GetErrString(int reason) => reason switch
    {
        PREMATURE_EOF => "PREMATURE_EOF",
        IO_ERROR => "IO_ERROR",
        SENDER_DIED => "SENDER_DIED",
        TIMED_OUT => "TIMED_OUT",
        ALREADY_CACHED => "ALREADY_CACHED",
        SENDER_DISCONNECTED => "SENDER_DISCONNECTED",
        NO_DATAINSERT => "NO_DATAINSERT",
        CANCELLED_BY_RECEIVER => "CANCELLED_BY_RECEIVER",
        UNKNOWN => "UNKNOWN",
        UNABLE_TO_SEND_BLOCK_WITHIN_TIMEOUT => "UNABLE_TO_SEND_BLOCK_WITHIN_TIMEOUT",
        GONE_TO_TURTLE_MODE => "GONE_TO_TURTLE_MODE",
        TURTLE_KILLED => "TURTLE_KILLED",
        _ => "UNKNOWN (" + reason + ")",
    };
}

/// <summary>Traffic class (DSCP / TOS) values for the UDP socket.</summary>
public sealed class TrafficClass : JavaEnum<TrafficClass>
{
    private static readonly List<TrafficClass> all = [];

    public static readonly TrafficClass BEST_EFFORT = new(0, nameof(BEST_EFFORT));
    public static readonly TrafficClass DSCP_CRITICAL = new(0xB8, nameof(DSCP_CRITICAL));
    public static readonly TrafficClass DSCP_AF11 = new(0x28, nameof(DSCP_AF11));
    public static readonly TrafficClass DSCP_AF12 = new(0x30, nameof(DSCP_AF12));
    public static readonly TrafficClass DSCP_AF13 = new(0x38, nameof(DSCP_AF13));
    public static readonly TrafficClass DSCP_AF21 = new(0x48, nameof(DSCP_AF21));
    public static readonly TrafficClass DSCP_AF22 = new(0x50, nameof(DSCP_AF22));
    public static readonly TrafficClass DSCP_AF23 = new(0x52, nameof(DSCP_AF23));
    public static readonly TrafficClass DSCP_AF31 = new(0x58, nameof(DSCP_AF31));
    public static readonly TrafficClass DSCP_AF32 = new(0x70, nameof(DSCP_AF32));
    public static readonly TrafficClass DSCP_AF33 = new(0x78, nameof(DSCP_AF33));
    public static readonly TrafficClass DSCP_AF41 = new(0x88, nameof(DSCP_AF41));
    public static readonly TrafficClass DSCP_AF42 = new(0x90, nameof(DSCP_AF42));
    public static readonly TrafficClass DSCP_AF43 = new(0x98, nameof(DSCP_AF43));
    public static readonly TrafficClass DSCP_CS0 = new(0, nameof(DSCP_CS0));
    public static readonly TrafficClass DSCP_CS1 = new(0x20, nameof(DSCP_CS1));
    public static readonly TrafficClass DSCP_CS2 = new(0x40, nameof(DSCP_CS2));
    public static readonly TrafficClass DSCP_CS3 = new(0x60, nameof(DSCP_CS3));
    public static readonly TrafficClass DSCP_CS4 = new(0x80, nameof(DSCP_CS4));
    public static readonly TrafficClass DSCP_CS5 = new(0xA0, nameof(DSCP_CS5));
    public static readonly TrafficClass DSCP_CS6 = new(0xC0, nameof(DSCP_CS6));
    public static readonly TrafficClass DSCP_CS7 = new(0xE0, nameof(DSCP_CS7));
    public static readonly TrafficClass RFC1349_IPTOS_LOWCOST = new(0x02, nameof(RFC1349_IPTOS_LOWCOST));
    public static readonly TrafficClass RFC1349_IPTOS_RELIABILITY = new(0x04, nameof(RFC1349_IPTOS_RELIABILITY));
    public static readonly TrafficClass RFC1349_IPTOS_THROUGHPUT = new(0x08, nameof(RFC1349_IPTOS_THROUGHPUT));
    public static readonly TrafficClass RFC1349_IPTOS_LOWDELAY = new(0x10, nameof(RFC1349_IPTOS_LOWDELAY));

    public readonly int value;

    private TrafficClass(int tc, string name) : base(all.Count, name)
    {
        value = tc;
        all.Add(this);
    }

    public static IReadOnlyList<TrafficClass> Values() => all;

    public static TrafficClass GetDefault() => DSCP_CS1;

    public static TrafficClass FromNameOrValue(string tcName)
    {
        int tcParsed = -1;
        try
        {
            tcParsed = Java.ParseInt(tcName);
        }
        catch (FormatException) { }
        foreach (TrafficClass t in all)
            if (t.ToString().Equals(tcName, StringComparison.OrdinalIgnoreCase) || t.value == tcParsed) return t;
        throw new ArgumentException();
    }
}

/// <summary>Counts bytes in and out, excluding local addresses.</summary>
public class IOStatisticCollector
{
    private long totalBytesIn;
    private long totalBytesOut;

    public void ReportReceivedBytes(InetAddress addr, int bytes)
    {
        if (IsLocal(addr) || bytes <= 0) return;
        lock (this) totalBytesIn += bytes;
    }

    public void ReportSentBytes(InetAddress addr, int bytes)
    {
        if (IsLocal(addr) || bytes <= 0) return;
        lock (this) totalBytesOut += bytes;
    }

    /// <summary>{ bytes out, bytes in }.</summary>
    public long[] GetTotalIO()
    {
        lock (this) return [totalBytesOut, totalBytesIn];
    }

    private static bool IsLocal(InetAddress address) =>
        address.IsLinkLocalAddress() || address.IsLoopbackAddress() || IPUtil.IsSiteLocalAddress(address);
}
