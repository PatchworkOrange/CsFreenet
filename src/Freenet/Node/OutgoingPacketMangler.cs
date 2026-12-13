using Freenet.IO;
using Freenet.IO.Comm;

namespace Freenet.Node;

/// <summary>Encrypts and sends packets for a set of peers (the outgoing half of FNPPacketMangler).</summary>
public interface IOutgoingPacketMangler
{
    /// <summary>Sends a handshake, if possible, to the node.</summary>
    void SendHandshake(PeerNode pn, bool notRegistered);

    bool IsDisconnected(IPeerContext context);

    /// <summary>The negotiation types supported.</summary>
    int[] SupportedNegTypes(bool forPublic);

    ISocketHandler GetSocketHandler();

    /// <summary>Our addresses: those we detected, for noderefs.</summary>
    Peer[] GetPrimaryIPAddress();

    /// <summary>The compressed noderef sent in handshakes.</summary>
    byte[] GetCompressedNoderef();

    bool AlwaysAllowLocalAddresses();

    AddressTracker.Status GetConnectivityStatus();

    bool AllowConnection(PeerNode node, FreenetInetAddress addr);

    void SetPortForwardingBroken();
}

/// <summary>Thrown when a synchronous send waits too long.</summary>
public class SyncSendWaitedTooLongException : Exception
{
}

/// <summary>A peer connection. Filled in with the node layer.</summary>
