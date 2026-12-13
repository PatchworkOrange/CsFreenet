using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.IO;
using Freenet.Support.Transport.IP;

namespace Freenet.IO.Comm;

/// <summary>Thrown when a string cannot be parsed to a Peer.</summary>
public class PeerParseException : Exception
{
    public PeerParseException() { }
    public PeerParseException(string message) : base(message) { }
    public PeerParseException(Exception e) : base(e.ToString(), e) { }
}

/// <summary>
/// Long-term InetAddress. If created with an IP address, the IP address is primary. If created
/// with a name, the name is primary and the IP address can change (it is looked up lazily, which
/// suits dynamic DNS). equals() propagates the IP address but not the host name; hashCode() is
/// based on the host name when there is one, so neither changes it.
/// </summary>
public class FreenetInetAddress
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static FreenetInetAddress()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FreenetInetAddress));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(FreenetInetAddress));
        }));
    }

    // Only set if we were created with a host name and not an address.
    private readonly string? hostname;
    private InetAddress? _address;

    /// <summary>From the serialised form: a type byte (0 = IPv4, 255 = IPv6), the address, then the host name as UTF.</summary>
    public FreenetInetAddress(IDataInput dis)
    {
        int firstByte = dis.ReadUnsignedByte();
        byte[] ba;
        if (firstByte == 255)
        {
            if (logMINOR) Logger.Minor(this, "New format IPv6 address");
            ba = new byte[16];
            dis.ReadFully(ba);
        }
        else if (firstByte == 0)
        {
            if (logMINOR) Logger.Minor(this, "New format IPv4 address");
            ba = new byte[4];
            dis.ReadFully(ba);
        }
        else
        {
            throw new IOException("Unknown type byte (old form? corrupt stream? too short/long prev field?): " + firstByte);
        }
        _address = InetAddress.GetByAddress(ba);
        string s = dis.ReadUTF();
        hostname = s.Length != 0 ? s : null;
    }

    /// <summary>From the serialised form, also accepting the old form (a bare IPv4 address).</summary>
    public FreenetInetAddress(IDataInput dis, bool checkHostnameOrIPSyntax)
    {
        int firstByte = dis.ReadUnsignedByte();
        byte[] ba;
        if (firstByte == 255)
        {
            if (logMINOR) Logger.Minor(this, "New format IPv6 address");
            ba = new byte[16];
            dis.ReadFully(ba);
        }
        else if (firstByte == 0)
        {
            if (logMINOR) Logger.Minor(this, "New format IPv4 address");
            ba = new byte[4];
            dis.ReadFully(ba);
        }
        else
        {
            // Old format IPv4 address
            ba = new byte[4];
            ba[0] = (byte)firstByte;
            dis.ReadFully(ba, 1, 3);
        }
        _address = InetAddress.GetByAddress(ba);
        string s = dis.ReadUTF();
        hostname = s.Length != 0 ? s : null;
        if (checkHostnameOrIPSyntax && hostname != null && !HostnameUtil.IsValidHostname(hostname, true))
            throw new HostnameSyntaxException();
    }

    /// <summary>The IP address is primary, i.e. fixed.</summary>
    public FreenetInetAddress(InetAddress address)
    {
        _address = address;
        hostname = null;
    }

    public FreenetInetAddress(string? host, bool allowUnknown)
    {
        InetAddress? addr = null;
        if (host != null)
        {
            if (host.StartsWith('/')) host = host.Substring(1);
            host = host.JavaTrim();
        }
        // An explicit IP address is used as such.
        AddressIdentifier.AddressType addressType = AddressIdentifier.GetAddressType(host!);
        if (logDEBUG) Logger.Debug(this, "Address type of '" + host + "' appears to be '" + addressType + '\'');
        if (addressType != AddressIdentifier.AddressType.OTHER)
        {
            // Don't catch UnknownHostException here: if it happens there's a bug in AddressIdentifier.
            addr = InetAddress.GetByName(host);
            if (logDEBUG) Logger.Debug(this, "host is '" + host + "' and addr.getHostAddress() is '" + addr.GetHostAddress() + '\'');
            host = null;
        }
        if (addr == null && logDEBUG) Logger.Debug(this, '\'' + host + "' does not look like an IP address");
        _address = addr;
        hostname = host;
        // Created with a host name: the lookup is delayed until needed, which works better with dynamic DNS.
    }

    public FreenetInetAddress(string? host, bool allowUnknown, bool checkHostnameOrIPSyntax)
    {
        InetAddress? addr = null;
        if (host != null)
        {
            if (host.StartsWith('/')) host = host.Substring(1);
            host = host.JavaTrim();
        }
        AddressIdentifier.AddressType addressType = AddressIdentifier.GetAddressType(host!);
        if (logDEBUG) Logger.Debug(this, "Address type of '" + host + "' appears to be '" + addressType + '\'');
        if (addressType != AddressIdentifier.AddressType.OTHER)
        {
            try
            {
                addr = InetAddress.GetByName(host);
            }
            catch (UnknownHostException)
            {
                if (!allowUnknown) throw;
                addr = null;
            }
            if (logDEBUG) Logger.Debug(this, "host is '" + host + "' and addr.getHostAddress() is '" + (addr != null ? addr.GetHostAddress() + '\'' : ""));
            if (addr != null && addr.GetHostAddress() == host)
            {
                if (logDEBUG) Logger.Debug(this, '\'' + host + "' looks like an IP address");
                host = null;
            }
            else
            {
                addr = null;
            }
        }
        if (addr == null && logDEBUG) Logger.Debug(this, '\'' + host + "' does not look like an IP address");
        _address = addr;
        hostname = host;
        if (checkHostnameOrIPSyntax && hostname != null && !HostnameUtil.IsValidHostname(hostname, true))
            throw new HostnameSyntaxException();
    }

    private bool PropagateSameHostname(FreenetInetAddress addr)
    {
        // Same host name, so the IP can be propagated...
        if (_address != null && addr._address == null) addr._address = _address;
        if (addr._address != null && _address == null) _address = addr._address;
        // ...except if we actually have two different looked-up IPs.
        return !(addr._address != null && _address != null && !addr._address.Equals(_address));
    }

    public bool LaxEquals(FreenetInetAddress addr)
    {
        if (hostname != null)
        {
            if (addr.hostname == null)
            {
                if (_address == null) return false; // No basis for comparison.
                if (addr._address != null) return _address.Equals(addr._address);
            }
            else
            {
                if (!hostname.Equals(addr.hostname, StringComparison.OrdinalIgnoreCase)) return false;
                return PropagateSameHostname(addr);
            }
        }
        // His hostname might not be null. Not a problem.
        return _address!.Equals(addr._address);
    }

    public override bool Equals(object? o)
    {
        if (o is not FreenetInetAddress addr) return false;
        if (hostname != null)
        {
            if (addr.hostname == null) return false;
            if (!hostname.Equals(addr.hostname, StringComparison.OrdinalIgnoreCase)) return false;
            return PropagateSameHostname(addr);
        }
        if (addr.hostname != null) return false;
        // No hostname, go by address.
        return _address!.Equals(addr._address);
    }

    public bool StrictEquals(FreenetInetAddress addr)
    {
        if (hostname != null)
        {
            if (addr.hostname == null) return false;
            if (!hostname.Equals(addr.hostname, StringComparison.OrdinalIgnoreCase)) return false;
            return PropagateSameHostname(addr);
        }
        if (addr.hostname != null) return false;
        // No hostname, go by address.
        string? reverseHostNameISee = GetHostName(_address);
        string? reverseHostNameTheySee = GetHostName(addr._address);
        return reverseHostNameISee != null && reverseHostNameISee.Equals(reverseHostNameTheySee, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The IP address, looked up if never looked up before.</summary>
    public InetAddress? GetAddress() => GetAddress(true);

    /// <summary>The IP address; looked up only if allowed and never looked up before.</summary>
    public InetAddress? GetAddress(bool doDNSRequest)
    {
        if (_address != null) return _address;
        if (!doDNSRequest) return null;
        InetAddress? addr = GetHandshakeAddress();
        if (addr != null) _address = addr;
        return addr;
    }

    /// <summary>
    /// The IP address, looking up the host name again if it is primary. Typically called on a
    /// reconnect attempt, when the dyndns address may have changed.
    /// </summary>
    public InetAddress? GetHandshakeAddress()
    {
        if (_address != null && hostname == null)
        {
            if (logMINOR) Logger.Minor(this, "hostname is null, returning " + _address);
            return _address;
        }
        if (logMINOR) Logger.Minor(this, "Looking up '" + hostname + "' in DNS", new Exception("debug"));
        try
        {
            InetAddress[] addresses = InetAddress.GetAllByName(hostname);
            if (logMINOR) Logger.Minor(this, "Look up got '" + addresses + '\'');
            if (addresses.Length > 1)
            {
                // Sort by IPv6 first, and cache the answer.
                Array.Sort(addresses, InetAddressIpv6FirstComparator.COMPARATOR);
                _address = InetAddress.GetByAddress(addresses[0].GetAddress());
                if (logMINOR) Logger.Minor(this, "Setting address to " + _address);
            }
            return addresses[0];
        }
        catch (UnknownHostException)
        {
            if (logMINOR) Logger.Minor(this, "DNS said hostname '" + hostname + "' is an unknown host, returning null");
            return null;
        }
    }

    /// <summary>Java's hash: the host name's String.hashCode if set (fixed at creation), else the address's.</summary>
    public override int GetHashCode() => hostname != null ? Java.StringHashCode(hostname) : _address!.GetHashCode();

    public override string ToString() => hostname ?? _address!.GetHostAddress();

    public string? ToStringPrefNumeric() => _address != null ? _address.GetHostAddress() : hostname;

    public void WriteToDataOutputStream(DataOutputStream dos)
    {
        InetAddress addr = GetAddress() ?? throw new UnknownHostException();
        byte[] data = addr.GetAddress();
        dos.Write(data.Length == 4 ? 0 : 255);
        dos.Write(data);
        dos.WriteUTF(hostname ?? "");
    }

    /// <summary>The known host name of the address, or its textual form; never a reverse lookup.</summary>
    public static string? GetHostName(InetAddress? primaryIPAddress)
    {
        if (primaryIPAddress == null) return null;
        string? addr = primaryIPAddress.HostNameOrNull?.JavaTrim();
        return string.IsNullOrEmpty(addr) ? primaryIPAddress.GetHostAddress() : addr;
    }

    public bool IsRealInternetAddress(bool lookup, bool defaultVal, bool allowLocalAddresses)
    {
        if (_address != null) return IPUtil.IsValidAddress(_address, allowLocalAddresses);
        if (lookup)
        {
            InetAddress? a = GetAddress();
            if (a != null) return IPUtil.IsValidAddress(a, allowLocalAddresses);
        }
        return defaultVal;
    }

    /// <summary>A copy without the host name, or null if no IP address is known.</summary>
    public FreenetInetAddress? DropHostname()
    {
        if (_address == null)
        {
            Logger.Error(this, "Can't dropHostname() if no address!");
            return null;
        }
        return hostname != null ? new FreenetInetAddress(_address) : this;
    }

    public bool HasHostname() => !string.IsNullOrEmpty(hostname);

    public bool HasHostnameNoIP() => HasHostname() && _address == null;

    public bool IsIPv6(bool defaultValue) => _address == null ? defaultValue : _address is Inet6Address;
}

/// <summary>An address and port.</summary>
public class Peer : IWritableToDataOutputStream
{
    public class LocalAddressException : Exception
    {
    }

    public static readonly PeerComparator PEER_COMPARATOR = new();

    private readonly FreenetInetAddress addr;
    private readonly int _port;

    public Peer(IDataInput dis)
    {
        addr = new FreenetInetAddress(dis);
        _port = dis.ReadInt();
        if (_port > 65535 || _port < 0) throw new IOException("bogus port");
    }

    public Peer(IDataInput dis, bool checkHostnameOrIPSyntax)
    {
        addr = new FreenetInetAddress(dis, checkHostnameOrIPSyntax);
        _port = dis.ReadInt();
        if (_port > 65535 || _port < 0) throw new IOException("bogus port");
    }

    public Peer(InetAddress address, int port)
    {
        addr = new FreenetInetAddress(address);
        _port = port;
        if (_port > 65535 || _port < 0) throw new ArgumentException("bogus port");
    }

    /// <summary>Parses "host:port"; the last ':' separates the port, so IPv6 addresses work.</summary>
    public Peer(string physical, bool allowUnknown)
    {
        int offset = physical.LastIndexOf(':');
        if (offset < 0) throw new PeerParseException();
        addr = new FreenetInetAddress(physical.Substring(0, offset), allowUnknown);
        _port = ParsePort(physical.Substring(offset + 1));
    }

    public Peer(string physical, bool allowUnknown, bool checkHostnameOrIPSyntax)
    {
        int offset = physical.LastIndexOf(':');
        if (offset < 0) throw new PeerParseException("No port number: \"" + physical + "\"");
        addr = new FreenetInetAddress(physical.Substring(0, offset), allowUnknown, checkHostnameOrIPSyntax);
        _port = ParsePort(physical.Substring(offset + 1));
    }

    private static int ParsePort(string strport)
    {
        int port;
        try
        {
            port = Java.ParseInt(strport);
        }
        catch (FormatException e)
        {
            throw new PeerParseException(e);
        }
        if (port < 0 || port > 65535) throw new PeerParseException("Invalid port " + port);
        return port;
    }

    public Peer(FreenetInetAddress addr, int port)
    {
        this.addr = addr ?? throw new NullReferenceException();
        _port = port;
        if (_port > 65535 || _port < 0) throw new ArgumentException("bogus port");
    }

    public bool IsNull() => _port == 0;

    public bool LaxEquals(object? o)
    {
        if (ReferenceEquals(this, o)) return true;
        return o is Peer peer && _port == peer._port && addr.LaxEquals(peer.addr);
    }

    public override bool Equals(object? o)
    {
        if (ReferenceEquals(this, o)) return true;
        return o is Peer peer && _port == peer._port && addr.Equals(peer.addr);
    }

    public bool StrictEquals(object? o)
    {
        if (ReferenceEquals(this, o)) return true;
        return o is Peer peer && _port == peer._port && addr.StrictEquals(peer.addr);
    }

    public InetAddress? GetAddress() => GetAddress(true);

    public InetAddress? GetAddress(bool doDNSRequest) => addr.GetAddress(doDNSRequest);

    public InetAddress? GetAddress(bool doDNSRequest, bool allowLocal)
    {
        InetAddress? a = addr.GetAddress(doDNSRequest);
        if (a == null) return null;
        if (allowLocal || IPUtil.IsValidAddress(a, false)) return a;
        throw new LocalAddressException();
    }

    public InetAddress? GetHandshakeAddress() => addr.GetHandshakeAddress();

    public override int GetHashCode() => addr.GetHashCode() + _port;

    public int GetPort() => _port;

    public override string ToString() => addr.ToString() + ':' + _port;

    public void WriteToDataOutputStream(DataOutputStream dos)
    {
        addr.WriteToDataOutputStream(dos);
        dos.WriteInt(_port);
    }

    public FreenetInetAddress GetFreenetAddress() => addr;

    public bool IsRealInternetAddress(bool lookup, bool defaultVal, bool allowLocalAddresses) =>
        addr.IsRealInternetAddress(lookup, defaultVal, allowLocalAddresses);

    public string ToStringPrefNumeric() => addr.ToStringPrefNumeric() + ':' + _port;

    public Peer? DropHostName()
    {
        FreenetInetAddress? newAddr = addr.DropHostname();
        if (newAddr == null) return null;
        return !ReferenceEquals(addr, newAddr) ? new Peer(newAddr, _port) : this;
    }

    public bool IsIPv6(bool defaultValue) => addr == null ? defaultValue : addr.IsIPv6(defaultValue);

    /// <summary>Host names first, then IPv6, then by InetAddressIpv6FirstComparator.</summary>
    public class PeerComparator : IComparer<Peer>
    {
        public int Compare(Peer? p0, Peer? p1)
        {
            bool hasHostnameP0 = p0!.GetFreenetAddress().HasHostname();
            bool hasHostnameP1 = p1!.GetFreenetAddress().HasHostname();
            bool isIpv6P0 = p0.IsIPv6(false);
            bool isIpv6P1 = p1.IsIPv6(false);
            if (hasHostnameP0 && !hasHostnameP1) return -1;
            if (!hasHostnameP0 && hasHostnameP1) return 1;
            if (hasHostnameP0) return 0;
            if (isIpv6P0 && !isIpv6P1) return -1;
            if (!isIpv6P0 && isIpv6P1) return 1;
            return InetAddressIpv6FirstComparator.COMPARATOR.Compare(p0.GetAddress(), p1.GetAddress());
        }
    }
}
