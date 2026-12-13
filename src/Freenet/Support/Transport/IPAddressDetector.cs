/* -*- Mode: java; c-basic-indent: 4; tab-width: 4 -*- */
// Hand port of freenet.support.transport.ip.IPAddressDetector. Java enumerates
// java.net.NetworkInterface; here System.Net.NetworkInformation supplies interfaces, MTUs and
// addresses.
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Freenet.Compat;
using Freenet.IO;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;
using SysNetworkInterface = System.Net.NetworkInformation.NetworkInterface;

namespace Freenet.Support.Transport.IP;

/// <summary>Detects the local IP addresses (all interfaces), reporting MTUs to the NodeIPDetector.</summary>
public partial class IPAddressDetector : IRunnable
{
    private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(IPAddressDetector));

    private readonly long interval;
    private readonly NodeIPDetector detector;

    internal InetAddress[]? lastAddressList;
    internal long lastDetectedTime = -1;
    internal bool old;

    public IPAddressDetector(long interval, NodeIPDetector detector)
    {
        this.interval = interval;
        this.detector = detector;
    }

    public virtual string GetCheckpointName() => "Autodetection of IP addresses";

    public virtual long NextCheckpoint() => Java.CurrentTimeMillis() + interval;

    public virtual InetAddress[] GetAddressNoCallback()
    {
        if (Java.CurrentTimeMillis() > lastDetectedTime + interval) Checkpoint();
        return lastAddressList ?? [];
    }

    public virtual InetAddress[] GetAddress(IExecutor executor)
    {
        if (Java.CurrentTimeMillis() > lastDetectedTime + interval)
        {
            if (Checkpoint()) executor.Execute(new Runnable(() => detector.RedetectAddress()));
        }
        return lastAddressList ?? [];
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
    protected internal virtual bool Checkpoint()
    {
        var addrs = new List<InetAddress?>();
        SysNetworkInterface[]? interfaces = null;
        try
        {
            interfaces = SysNetworkInterface.GetAllNetworkInterfaces();
        }
        catch (Exception e) when (e is NetworkInformationException || e is PlatformNotSupportedException)
        {
            Logger.Error(this, "SocketException trying to detect NetworkInterfaces: " + e, e);
            addrs.Add(OldDetect());
            old = true;
        }

        if (!old && interfaces != null)
        {
            foreach (var iface in interfaces)
            {
                if (iface.OperationalStatus != OperationalStatus.Up && iface.OperationalStatus != OperationalStatus.Unknown) continue;
                if (logDEBUG) Logger.Debug(this, "Scanning NetworkInterface " + iface.Description);
                int ifaceMTU = 0;
                IPInterfaceProperties? props = null;
                try
                {
                    props = iface.GetIPProperties();
                    if (iface.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    {
                        ifaceMTU = InterfaceMtu(props);
                        if (logDEBUG) Logger.Debug(this, "MTU = " + ifaceMTU);
                    }
                }
                catch (Exception e) when (e is NetworkInformationException || e is PlatformNotSupportedException)
                {
                    Logger.Error(this, "SocketException trying to retrieve the MTU NetworkInterfaces: " + e, e);
                    ifaceMTU = 0;
                }
                if (props == null) continue;
                foreach (var ua in props.UnicastAddresses)
                {
                    var ip = ua.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork && ip.AddressFamily != AddressFamily.InterNetworkV6) continue;
                    InetAddress addr = InetAddress.FromIPAddress(ip);
                    if (ifaceMTU > 0) detector.ReportMTU(ifaceMTU, addr is Inet6Address);
                    if (addr is Inet6Address && !(addr.IsLinkLocalAddress() || IPUtil.IsSiteLocalAddress(addr)))
                    {
                        // strip scope_id from global addresses
                        addr = InetAddress.GetByAddress(addr.GetAddress());
                    }
                    addrs.Add(addr);
                    if (logDEBUG) Logger.Debug(this, "Adding address " + addr + " from " + iface.Description);
                }
                if (logDEBUG) Logger.Debug(this, "Finished scanning interface " + iface.Description);
            }
            if (logDEBUG) Logger.Debug(this, "Finished scanning interfaces");
        }

        InetAddress[]? oldAddressList = lastAddressList;
        OnGetAddresses(addrs);
        lastDetectedTime = Java.CurrentTimeMillis();
        return AddressListChanged(oldAddressList, lastAddressList);
    }

    private static int InterfaceMtu(IPInterfaceProperties props)
    {
        try
        {
            var v4 = props.GetIPv4Properties();
            if (v4 != null && v4.Mtu > 0) return v4.Mtu;
        }
        catch (Exception) { }
        try
        {
            var v6 = props.GetIPv6Properties();
            if (v6 != null && v6.Mtu > 0) return v6.Mtu;
        }
        catch (Exception) { }
        return 0;
    }

    private static bool AddressListChanged(InetAddress[]? oldList, InetAddress[]? newList)
    {
        if (oldList == null) return newList != null;
        if (ReferenceEquals(oldList, newList)) return false;
        if (newList == null || oldList.Length != newList.Length) return true;
        var a = (InetAddress[])oldList.Clone();
        var b = (InetAddress[])newList.Clone();
        JavaArrays.Sort(a, InetAddressComparator.COMPARATOR);
        JavaArrays.Sort(b, InetAddressComparator.COMPARATOR);
        for (int i = 0; i < a.Length; i++)
            if (!a[i].Equals(b[i])) return true;
        return false;
    }

    /// <summary>The address a UDP socket "connected" to a root server would use (no packets are sent).</summary>
    protected internal virtual InetAddress? OldDetect()
    {
        if (logDEBUG) Logger.Debug(this, "Running old style detection code");
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // The ip is a.root-servers.net, 53 is DNS
            s.Connect(System.Net.IPAddress.Parse("198.41.0.4"), 53);
            return s.LocalEndPoint is System.Net.IPEndPoint ep ? InetAddress.FromIPAddress(ep.Address) : null;
        }
        catch (SocketException e)
        {
            Logger.Error(this, "SocketException", e);
            return null;
        }
    }

    /// <summary>Keeps usable addresses: drops wildcard, multicast and ISATAP ones.</summary>
    protected internal virtual void OnGetAddresses(IList<InetAddress?> addrs)
    {
        var output = new List<InetAddress>();
        if (logDEBUG) Logger.Debug(this, "onGetAddresses found " + addrs.Count + " potential addresses)");
        if (addrs.Count == 0)
        {
            Logger.Error(this, "No addresses found!");
            lastAddressList = null;
            return;
        }
        for (int x = 0; x < addrs.Count; x++)
        {
            InetAddress? i = addrs[x];
            if (i == null) continue;
            if (logDEBUG) Logger.Debug(this, "Address " + x + ": " + i);
            if (i.IsAnyLocalAddress())
            {
                // Wildcard address, 0.0.0.0, ignore.
            }
            else if (i.IsLinkLocalAddress() || i.IsLoopbackAddress() || i.IsSiteLocalAddress())
            {
                output.Add(i); // Will be filtered out later if necessary.
            }
            else if (i.IsMulticastAddress())
            {
                // Ignore
            }
            else if (!AddressIdentifier.IsAnISATAPIPv6Address(i.ToString()))
            {
                output.Add(i);
            }
        }
        lastAddressList = output.ToArray();
    }

    public virtual void Run()
    {
        while (true)
        {
            try { Thread.Sleep(TimeSpan.FromMilliseconds(interval)); }
            catch (ThreadInterruptedException) { }
            try
            {
                if (Checkpoint()) detector.RedetectAddress();
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught " + t, t);
            }
        }
    }

    public virtual void ClearCached()
    {
        lastAddressList = null;
        lastDetectedTime = -1;
    }
}
