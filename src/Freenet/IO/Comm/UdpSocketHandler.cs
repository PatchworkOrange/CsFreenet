using System.Net;
using System.Net.Sockets;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.IO.Comm;

/// <summary>What UdpSocketHandler needs from the node (Java used the Node class directly).</summary>
public interface IUdpSocketHandlerContext
{
    TrafficClass GetTrafficClass();

    /// <summary>A fast, non-cryptographic random source (used only for debugging packet drops).</summary>
    JavaRandom GetFastWeakRandom();

    long GetLastBootId();

    long GetBootId();

    ProgramDirectory RunDir();

    int GetMinimumMTU();

    IExecutor GetExecutor();
}

/// <summary>Sends and receives the node's UDP packets on one port.</summary>
public class UdpSocketHandler : IPrioRunnable, IPacketSocketHandler, IPortForwardSensitiveSocketHandler
{
    private const int MAX_RECEIVE_SIZE = 1500;

    private readonly byte[] receiveBuffer = new byte[MAX_RECEIVE_SIZE];
    private readonly Socket datagramChannel;
    private readonly IPEndPoint localAddress;
    private readonly AddressTracker tracker;
    private IIncomingPacketFilter lowLevelFilter = null!;
    private readonly JavaRandom dropRandom;
    private int _dropProbability;
    // Icky layer violation
    private readonly IUdpSocketHandlerContext node;
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;
    private bool _isDone;
    private volatile bool _active = true;
    private readonly string title;
    private bool _started;
    private long startTime;
    private readonly IOStatisticCollector ioStatistics;

    static UdpSocketHandler()
    {
        Logger.RegisterClass(typeof(UdpSocketHandler));
    }

    // Linux setsockopt constants (RFC 5014): prefer public over temporary IPv6 source addresses.
    private const int IPPROTO_IPV6 = 0x29;
    private const int IPV6_ADDR_PREFERENCES = 0x48;
    private const int IPV6_PREFER_SRC_PUBLIC = 0x0002;
    private const int IPV6_TCLASS = 67;

    private static bool SetAddressPreference(Socket socket)
    {
        if (!OperatingSystem.IsLinux() || socket.AddressFamily != AddressFamily.InterNetworkV6) return false;
        try
        {
            socket.SetRawSocketOption(IPPROTO_IPV6, IPV6_ADDR_PREFERENCES, BitConverter.GetBytes(IPV6_PREFER_SRC_PUBLIC));
            return true;
        }
        catch (Exception e) when (e is SocketException or PlatformNotSupportedException)
        {
            Logger.Normal(typeof(UdpSocketHandler), e.Message, e);
            return false;
        }
    }

    public UdpSocketHandler(int listenPort, InetAddress bindToAddress, IUdpSocketHandlerContext node, long startupTime, string title, IOStatisticCollector ioStatistics)
    {
        this.node = node;
        this.ioStatistics = ioStatistics;
        this.title = title;
        localAddress = new IPEndPoint(bindToAddress.ToIPAddress(), listenPort);
        datagramChannel = new Socket(localAddress.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        // Like Java's DatagramChannel, an IPv6 wildcard socket also receives IPv4.
        if (localAddress.AddressFamily == AddressFamily.InterNetworkV6 && bindToAddress.IsAnyLocalAddress()) datagramChannel.DualMode = true;
        datagramChannel.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        if (OperatingSystem.IsWindows())
        {
            // Without this, an ICMP port unreachable reply makes the next receive fail (WSAECONNRESET).
            const int SIO_UDP_CONNRESET = unchecked((int)0x9800000C);
            datagramChannel.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null);
        }
        datagramChannel.Bind(localAddress);
        datagramChannel.ReceiveBufferSize = 65536;
        try
        {
            int tos = node.GetTrafficClass().value;
            if (localAddress.AddressFamily == AddressFamily.InterNetwork || datagramChannel.DualMode)
                datagramChannel.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.TypeOfService, tos);
            if (localAddress.AddressFamily == AddressFamily.InterNetworkV6 && OperatingSystem.IsLinux())
                datagramChannel.SetRawSocketOption(IPPROTO_IPV6, IPV6_TCLASS, BitConverter.GetBytes(tos));
        }
        catch (Exception e) when (e is SocketException or PlatformNotSupportedException)
        {
            Logger.Error(this, "Failed to set IP_TOS socket option", e);
        }
        bool r = SetAddressPreference(datagramChannel);
        if (logMINOR) Logger.Minor(this, "Setting IPV6_PREFER_SRC_PUBLIC for port " + listenPort + " is a " + (r ? "success" : "failure"));
        // Only used for debugging, no need to seed from Yarrow
        dropRandom = node.GetFastWeakRandom();
        tracker = AddressTracker.Create(node.GetLastBootId(), node.RunDir(), listenPort);
        tracker.StartSend(startupTime);
    }

    public void SetLowLevelFilter(IIncomingPacketFilter f) => lowLevelFilter = f;

    public InetAddress GetBindTo() => InetAddress.FromIPAddress(localAddress.Address);

    public string GetTitle() => title;

    /// <summary>Listens for packets.</summary>
    public void Run()
    {
        tracker.StartReceive(Java.CurrentTimeMillis());
        try
        {
            RunLoop();
        }
        catch (Exception t)
        {
            Console.Error.WriteLine(t);
        }
        finally
        {
            Console.Error.WriteLine("run() exiting for UdpSocketHandler on port " + localAddress.Port);
            Logger.Error(this, "run() exiting for UdpSocketHandler on port " + localAddress.Port);
            lock (this)
            {
                _isDone = true;
                Monitor.PulseAll(this);
            }
        }
    }

    private void RunLoop()
    {
        while (_active)
        {
            try
            {
                RealRun();
            }
            catch (Exception t)
            {
                Console.Error.WriteLine("Caught " + t);
                Logger.Error(this, "Caught " + t, t);
            }
        }
    }

    private void RealRun()
    {
        int length;
        IPEndPoint? remote = Receive(out length);
        long now = Java.CurrentTimeMillis();
        if (remote == null)
        {
            if (logDEBUG) Logger.Debug(this, "No packet received");
            return;
        }
        long start = Java.CurrentTimeMillis();
        var peer = new Peer(InetAddress.FromIPAddress(remote.Address), remote.Port);
        tracker.ReceivedPacketFrom(peer);
        long end = Java.CurrentTimeMillis();
        if (end - start > 50)
        {
            if (end - start > 3000) Logger.Error(this, "packet creation took " + (end - start) + "ms");
            else if (logMINOR) Logger.Minor(this, "packet creation took " + (end - start) + "ms");
        }
        try
        {
            if (logMINOR) Logger.Minor(this, "Processing packet of length " + length + " from " + peer);
            start = Java.CurrentTimeMillis();
            lowLevelFilter.Process(receiveBuffer, 0, length, peer, now);
            end = Java.CurrentTimeMillis();
            if (end - start > 50)
            {
                if (end - start > 3000) Logger.Error(this, "processing packet took " + (end - start) + "ms");
                else if (logMINOR) Logger.Minor(this, "processing packet took " + (end - start) + "ms");
            }
            if (logMINOR) Logger.Minor(this, "Successfully handled packet length " + length);
        }
        catch (Exception t)
        {
            Logger.Error(this, "Caught " + t + " from " + lowLevelFilter, t);
        }
    }

    private IPEndPoint? Receive(out int length)
    {
        length = 0;
        try
        {
            EndPoint any = datagramChannel.AddressFamily == AddressFamily.InterNetworkV6 ? new IPEndPoint(IPAddress.IPv6Any, 0) : new IPEndPoint(IPAddress.Any, 0);
            length = datagramChannel.ReceiveFrom(receiveBuffer, ref any);
            var remote = (IPEndPoint)any;
            InetAddress address = InetAddress.FromIPAddress(remote.Address);
            ioStatistics.ReportReceivedBytes(address, GetHeadersLength(address) + length);
            return remote;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Closed: just return silently.
            if (!_active) return null;
            if (e is SocketException se && (se.SocketErrorCode == SocketError.ConnectionReset || se.SocketErrorCode == SocketError.MessageSize)) return null;
            throw new IOException(e.Message, e);
        }
    }

    public void SendPacket(byte[] blockToSend, Peer destination, bool allowLocalAddresses)
    {
        if (!_active)
        {
            // For accurate AddressTracker data, we must not send any packets after shutdown.
            Logger.Error(this, "Trying to send packet but no longer active");
            return;
        }
        int port = destination.GetPort();
        InetAddress? address;
        // No DNS should be needed here, but go ahead if we can, and complain.
        if ((address = destination.GetAddress(false, allowLocalAddresses)) == null)
        {
            Logger.Error(this, "Tried sending to destination without pre-looked up IP address(needs a real Peer.getHostname()): null:" + destination.GetPort(), new Exception("error"));
            if ((address = destination.GetAddress(true, allowLocalAddresses)) == null)
            {
                Logger.Error(this, "Tried sending to bad destination address: null:" + destination.GetPort(), new Exception("error"));
                return;
            }
        }
        if (_dropProbability > 0 && dropRandom.NextInt() % _dropProbability == 0)
        {
            Logger.Normal(this, "DROPPED: " + localAddress.Port + " -> " + destination.GetPort());
            return;
        }
        try
        {
            IPAddress ip = address.ToIPAddress();
            if (datagramChannel.DualMode && ip.AddressFamily == AddressFamily.InterNetwork) ip = ip.MapToIPv6();
            datagramChannel.SendTo(blockToSend, new IPEndPoint(ip, port));
            tracker.SentPacketTo(destination);
            ioStatistics.ReportSentBytes(address, GetHeadersLength(address) + blockToSend.Length);
            if (logMINOR) Logger.Minor(this, "Sent packet length " + blockToSend.Length + " to " + address + ':' + port);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or ArgumentException)
        {
            if (address is Inet6Address) Logger.Normal(this, "Error while sending packet to IPv6 address: " + destination + ": " + e);
            else Logger.Error(this, "Error while sending packet to " + destination + ": " + e, e);
        }
    }

    // CompuServe use 1400 MTU; AOL claim 1450; DFN@home use 1448. Officially GRE is 1476 and
    // PPPoE is 1492; unofficially PPPoE (and sometimes PPPoATM) is often 1472.
    internal const int MAX_ALLOWED_MTU = 1492;
    internal const int UDPv4_HEADERS_LENGTH = 28;
    internal const int UDPv6_HEADERS_LENGTH = 48;
    /// <summary>Conservative estimate when the address family is not known.</summary>
    public const int UDP_HEADERS_LENGTH = UDPv6_HEADERS_LENGTH;
    internal const int MIN_IPv4_MTU = 576;
    internal const int MIN_IPv6_MTU = 1280;
    /// <summary>Conservative estimate when the address family is not known.</summary>
    public const int MIN_MTU = MIN_IPv4_MTU;

    private volatile int maxPacketSize = MAX_ALLOWED_MTU;

    public int GetMaxPacketSize() => maxPacketSize;

    public int CalculateMaxPacketSize()
    {
        int oldSize = maxPacketSize;
        int newSize = InnerCalculateMaxPacketSize();
        maxPacketSize = newSize;
        if (oldSize != newSize) Console.WriteLine("Max packet size: " + newSize);
        return maxPacketSize;
    }

    internal int InnerCalculateMaxPacketSize()
    {
        int minAdvertisedMTU = node.GetMinimumMTU();
        return maxPacketSize = Math.Min(MAX_ALLOWED_MTU, minAdvertisedMTU) - UDP_HEADERS_LENGTH;
    }

    public int GetPacketSendThreshold() => GetMaxPacketSize() - 100;

    public void Start()
    {
        if (!_active) return;
        lock (this)
        {
            _started = true;
            startTime = Java.CurrentTimeMillis();
        }
        node.GetExecutor().Execute(this, "UdpSocketHandler for port " + localAddress.Port);
    }

    public void Close()
    {
        Logger.Normal(this, "Closing.", new Exception("error"));
        lock (this)
        {
            _active = false;
            try
            {
                datagramChannel.Dispose();
            }
            catch (SocketException e)
            {
                Logger.Error(this, "Error closing DatagramChannel", e);
            }
            if (!_started) return;
            while (!_isDone) Monitor.Wait(this, 2000);
        }
        tracker.StoreData(node.GetBootId(), node.RunDir(), localAddress.Port);
    }

    public int GetDropProbability() => _dropProbability;

    public void SetDropProbability(int dropProbability) => _dropProbability = dropProbability;

    public int GetPortNumber() => ((IPEndPoint?)datagramChannel.LocalEndPoint)?.Port ?? localAddress.Port;

    public override string ToString() => "/" + InetAddress.FromIPAddress(localAddress.Address).GetHostAddress() + ":" + localAddress.Port;

    public int GetHeadersLength() => UDP_HEADERS_LENGTH;

    public int GetHeadersLength(Peer peer) => GetHeadersLength(peer.GetAddress(false));

    internal int GetHeadersLength(InetAddress? addr) => addr == null || addr is Inet6Address ? UDPv6_HEADERS_LENGTH : UDPv4_HEADERS_LENGTH;

    public AddressTracker GetAddressTracker() => tracker;

    public void RescanPortForward() => tracker.Rescan();

    public AddressTracker.Status GetDetectedConnectivityStatus() => tracker.GetPortForwardStatus();

    public int GetPriority() => NativeThread.MAX_PRIORITY;

    public long GetStartTime() => startTime;
}
