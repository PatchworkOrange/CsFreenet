using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Freenet.Compat;

/// <summary>Raised where Java would throw java.net.UnknownHostException.</summary>
public class UnknownHostException : IOException
{
    public UnknownHostException() : base() { }
    public UnknownHostException(string? message) : base(message) { }
}

/// <summary>Raised where Java would throw java.net.SocketException.</summary>
public class JavaSocketException : IOException
{
    public JavaSocketException(string? message) : base(message) { }
    public JavaSocketException(string? message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// java.net.InetAddress: an IP address with an optional host name. Behaves as the Java class
/// does where it shows on the wire or in files: IPv4-mapped IPv6 addresses become IPv4 addresses,
/// IPv6 text is the uncompressed Java form ("fe80:0:0:0:204:1234:dead:beef"), equality compares
/// only the address bytes, and the hash codes are Java's.
/// </summary>
public abstract class InetAddress
{
    private protected readonly byte[] address;
    private string? hostName;

    private protected InetAddress(byte[] address, string? hostName)
    {
        this.address = address;
        this.hostName = hostName;
    }

    /// <summary>A copy of the raw address: 4 bytes for IPv4, 16 for IPv6.</summary>
    public byte[] GetAddress() => (byte[])address.Clone();

    /// <summary>The host name this address was created with, or the textual address (no reverse lookup).</summary>
    public string GetHostName() => hostName ?? GetHostAddress();

    /// <summary>The host name given when the address was created, or null.</summary>
    public string? HostNameOrNull => hostName;

    public abstract string GetHostAddress();
    public abstract bool IsAnyLocalAddress();
    public abstract bool IsLoopbackAddress();
    public abstract bool IsLinkLocalAddress();
    public abstract bool IsSiteLocalAddress();
    public abstract bool IsMulticastAddress();

    public abstract IPAddress ToIPAddress();

    /// <summary>Java's "hostname/address" form.</summary>
    public override string ToString() => (hostName ?? "") + "/" + GetHostAddress();

    /// <summary>Pings the address (ICMP); false if it does not answer or pinging is not allowed.</summary>
    public bool IsReachable(int timeoutMillis)
    {
        try
        {
            using var ping = new Ping();
            return ping.Send(ToIPAddress(), timeoutMillis).Status == IPStatus.Success;
        }
        catch (Exception e) when (e is PingException or InvalidOperationException or NotSupportedException or SocketException)
        {
            return false;
        }
    }

    // ---- Factories ----

    /// <summary>InetAddress.getByAddress(byte[]): no lookup.</summary>
    public static InetAddress GetByAddress(byte[] addr) => GetByAddress(null, addr);

    /// <summary>InetAddress.getByAddress(String, byte[]): no lookup.</summary>
    public static InetAddress GetByAddress(string? host, byte[] addr)
    {
        if (host != null && host.Length > 0 && host[0] == '[' && host[^1] == ']')
            host = host.Substring(1, host.Length - 2);
        if (addr != null)
        {
            if (addr.Length == 4) return new Inet4Address(host, (byte[])addr.Clone());
            if (addr.Length == 16)
            {
                byte[]? v4 = ConvertFromIPv4MappedAddress(addr);
                if (v4 != null) return new Inet4Address(host, v4);
                return new Inet6Address(host, (byte[])addr.Clone(), 0);
            }
        }
        throw new UnknownHostException("addr is of illegal length");
    }

    /// <summary>From a .NET address, applying Java's IPv4-mapped rule.</summary>
    public static InetAddress FromIPAddress(IPAddress ip, string? host = null)
    {
        byte[] bytes = ip.GetAddressBytes();
        if (bytes.Length == 16)
        {
            byte[]? v4 = ConvertFromIPv4MappedAddress(bytes);
            if (v4 != null) return new Inet4Address(host, v4);
            return new Inet6Address(host, bytes, (int)ip.ScopeId);
        }
        return new Inet4Address(host, bytes);
    }

    /// <summary>InetAddress.getByName: a literal is parsed, anything else is looked up in DNS.</summary>
    public static InetAddress GetByName(string? host) => GetAllByName(host)[0];

    /// <summary>InetAddress.getAllByName.</summary>
    public static InetAddress[] GetAllByName(string? host)
    {
        if (string.IsNullOrEmpty(host)) return [GetLoopbackAddress()];
        bool ipv6Expected = false;
        if (host[0] == '[')
        {
            if (host.Length > 2 && host[^1] == ']')
            {
                host = host.Substring(1, host.Length - 2);
                ipv6Expected = true;
            }
            else
            {
                throw new UnknownHostException(host + ": invalid IPv6 address");
            }
        }
        InetAddress? literal = ParseLiteral(host);
        if (literal != null) return [literal];
        if (ipv6Expected || host.Contains(':')) throw new UnknownHostException(host + ": invalid IPv6 address");
        IPAddress[] found;
        try
        {
            found = Dns.GetHostAddresses(host);
        }
        catch (SocketException e)
        {
            throw new UnknownHostException(host + ": " + e.Message);
        }
        catch (ArgumentException e)
        {
            throw new UnknownHostException(host + ": " + e.Message);
        }
        if (found.Length == 0) throw new UnknownHostException(host);
        var result = new InetAddress[found.Length];
        for (int i = 0; i < found.Length; i++) result[i] = FromIPAddress(found[i], host);
        return result;
    }

    /// <summary>Parses an IPv4 or IPv6 literal (with an optional numeric scope), or null if it is not one.</summary>
    public static InetAddress? ParseLiteral(string host)
    {
        if (host.Length == 0) return null;
        if (host.Contains(':'))
        {
            string addrPart = host;
            int scope = 0;
            int pct = host.IndexOf('%');
            if (pct >= 0)
            {
                addrPart = host.Substring(0, pct);
                if (!int.TryParse(host.AsSpan(pct + 1), System.Globalization.NumberStyles.None, null, out scope)) return null;
            }
            if (!IPAddress.TryParse(addrPart, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetworkV6) return null;
            byte[] bytes = ip.GetAddressBytes();
            byte[]? v4 = ConvertFromIPv4MappedAddress(bytes);
            if (v4 != null) return new Inet4Address(null, v4);
            return new Inet6Address(null, bytes, scope);
        }
        // IPv4, including Java's (and inet_aton's) short forms such as "127.1".
        if (!char.IsAsciiDigit(host[0]) || !char.IsAsciiDigit(host[^1])) return null;
        foreach (char c in host)
            if (!char.IsAsciiDigit(c) && c != '.') return null;
        byte[]? b = TextToNumericFormatV4(host);
        return b == null ? null : new Inet4Address(null, b);
    }

    /// <summary>sun.net.util.IPAddressUtil.textToNumericFormatV4 (decimal only).</summary>
    private static byte[]? TextToNumericFormatV4(string src)
    {
        string[] parts = src.Split('.');
        if (parts.Length > 4) return null;
        var values = new long[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 || parts[i].Length > 10) return null;
            if (!long.TryParse(parts[i], System.Globalization.NumberStyles.None, null, out values[i])) return null;
        }
        var res = new byte[4];
        long val;
        switch (parts.Length)
        {
            case 1:
                val = values[0];
                if (val > 0xffffffffL) return null;
                break;
            case 2:
                if (values[0] > 0xff || values[1] > 0xffffff) return null;
                val = (values[0] << 24) | values[1];
                break;
            case 3:
                if (values[0] > 0xff || values[1] > 0xff || values[2] > 0xffff) return null;
                val = (values[0] << 24) | (values[1] << 16) | values[2];
                break;
            default:
                foreach (long v in values)
                    if (v > 0xff) return null;
                val = (values[0] << 24) | (values[1] << 16) | (values[2] << 8) | values[3];
                break;
        }
        res[0] = (byte)(val >> 24);
        res[1] = (byte)(val >> 16);
        res[2] = (byte)(val >> 8);
        res[3] = (byte)val;
        return res;
    }

    private static byte[]? ConvertFromIPv4MappedAddress(byte[] addr)
    {
        for (int i = 0; i < 10; i++)
            if (addr[i] != 0) return null;
        if (addr[10] != 0xff || addr[11] != 0xff) return null;
        return [addr[12], addr[13], addr[14], addr[15]];
    }

    public static InetAddress GetLoopbackAddress() => new Inet4Address("localhost", [127, 0, 0, 1]);

    /// <summary>The local host. Java looks up the machine's name; the first address found is used.</summary>
    public static InetAddress GetLocalHost()
    {
        string name = Dns.GetHostName();
        try
        {
            return GetAllByName(name)[0];
        }
        catch (UnknownHostException)
        {
            return new Inet4Address(name, [127, 0, 0, 1]);
        }
    }
}

/// <summary>java.net.Inet4Address.</summary>
public sealed class Inet4Address : InetAddress
{
    internal Inet4Address(string? host, byte[] addr) : base(addr, host) { }

    private int AddressInt => (address[0] << 24) | (address[1] << 16) | (address[2] << 8) | address[3];

    public override string GetHostAddress() => address[0] + "." + address[1] + "." + address[2] + "." + address[3];
    public override bool IsAnyLocalAddress() => AddressInt == 0;
    public override bool IsLoopbackAddress() => address[0] == 127;
    public override bool IsLinkLocalAddress() => address[0] == 169 && address[1] == 254;
    public override bool IsSiteLocalAddress() =>
        address[0] == 10 || (address[0] == 172 && (address[1] & 0xF0) == 16) || (address[0] == 192 && address[1] == 168);
    public override bool IsMulticastAddress() => (address[0] & 0xF0) == 0xE0;
    public override IPAddress ToIPAddress() => new(address);

    public override bool Equals(object? obj) => obj is Inet4Address o && o.AddressInt == AddressInt;
    public override int GetHashCode() => AddressInt;
}

/// <summary>java.net.Inet6Address (numeric scope ids only).</summary>
public sealed class Inet6Address : InetAddress
{
    private readonly int scopeId;

    internal Inet6Address(string? host, byte[] addr, int scopeId) : base(addr, host)
    {
        this.scopeId = scopeId;
    }

    public int GetScopeId() => scopeId;

    /// <summary>Java's form: eight groups in lower-case hex, no "::" compression, then "%scope" if set.</summary>
    public override string GetHostAddress()
    {
        var sb = new StringBuilder(39);
        for (int i = 0; i < 8; i++)
        {
            if (i != 0) sb.Append(':');
            sb.Append((((address[i * 2] & 0xff) << 8) | (address[i * 2 + 1] & 0xff)).ToString("x"));
        }
        if (scopeId != 0) sb.Append('%').Append(scopeId);
        return sb.ToString();
    }

    public override bool IsAnyLocalAddress()
    {
        foreach (byte b in address)
            if (b != 0) return false;
        return true;
    }

    public override bool IsLoopbackAddress()
    {
        for (int i = 0; i < 15; i++)
            if (address[i] != 0) return false;
        return address[15] == 1;
    }

    public override bool IsLinkLocalAddress() => address[0] == 0xfe && (address[1] & 0xc0) == 0x80;
    public override bool IsSiteLocalAddress() => address[0] == 0xfe && (address[1] & 0xc0) == 0xc0;
    public override bool IsMulticastAddress() => address[0] == 0xff;

    public bool IsIPv4CompatibleAddress()
    {
        for (int i = 0; i < 12; i++)
            if (address[i] != 0) return false;
        return true;
    }

    public override IPAddress ToIPAddress() => new(address, scopeId);

    public override bool Equals(object? obj) => obj is Inet6Address o && address.AsSpan().SequenceEqual(o.address);

    /// <summary>Java's Inet6Address hash: the sum of the four 32-bit words, built from signed bytes.</summary>
    public override int GetHashCode()
    {
        int hash = 0;
        int i = 0;
        while (i < 16)
        {
            int j = 0;
            int component = 0;
            while (j < 4 && i < 16)
            {
                component = (component << 8) + (sbyte)address[i];
                j++;
                i++;
            }
            hash += component;
        }
        return hash;
    }
}
