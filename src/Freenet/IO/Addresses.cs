using System.Text;
using System.Text.RegularExpressions;
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.IO;

/// <summary>
/// Identifies numeric IP addresses: IPv4 unabridged (a.b.c.d) and abridged (a.b.d, a.d), IPv6
/// unabridged (a:b:c:d:e:f:g:h) and abridged (a::b:c:d:e).
/// </summary>
public static class AddressIdentifier
{
    public static readonly Regex ipv4Pattern, ipv6Pattern, ipv6PatternWithPercentScopeID, ipv6ISATAPPattern;

    static AddressIdentifier()
    {
        const string byteRegex = "(?>2[0-4][0-9]|25[0-5]|[01]?[0-9]?[0-9]?)";
        string ipv4AddressRegex = byteRegex + "\\.(?>" + byteRegex + "\\.)?(?>" + byteRegex + "\\.)?" + byteRegex;
        ipv4Pattern = Whole(ipv4AddressRegex, RegexOptions.None);
        const string wordRegex = "(?>[0-9a-f]{1,4})";
        const string percentScopeIDRegex = "(?>%[0-9]{1,3})?";
        string ipv6AddressRegex = "::(?>(?>X:){0,6}X)?|X::(?>(?>X:){0,5}X)?|X:X::(?>(?>X:){0,4}X)?|X:X:X::(?>(?>X:){0,3}X)?|(?>X:){4}:(?>(?>X:){0,2}X)?|(?>X:){5}:(?>X:)?X?|(?>X:){6}:X?|(?>X:){7}(?>X|:)";
        ipv6AddressRegex = ipv6AddressRegex.Replace("X", wordRegex);
        string ipv6ISATAPAddressRegex = ":(?>(?>:X){1,3}:0{1,4}|:0{1,4}|):5EFE:X:X|X:(?>:0{1,4}|:(?>X:){1,2}0{1,4}|):5EFE:X:X|X:X:(?>:0{1,4}|:(?>X:)?0{1,4}|):5EFE:X:X|X:X:X:(?>X:0{1,4}|:0{1,4}|X:|):5EFE:X:X|(?>X:){4}0{1,4}:5EFE:(?>X:X|:X?|X::)";
        ipv6ISATAPAddressRegex = ipv6ISATAPAddressRegex.Replace("X", wordRegex);
        ipv6Pattern = Whole(ipv6AddressRegex, RegexOptions.IgnoreCase);
        ipv6PatternWithPercentScopeID = Whole("(?>" + ipv6AddressRegex + ")" + percentScopeIDRegex, RegexOptions.IgnoreCase);
        ipv6ISATAPPattern = Whole("(?>" + ipv6ISATAPAddressRegex + ")" + percentScopeIDRegex, RegexOptions.IgnoreCase);
    }

    // Java's Matcher.matches() matches the whole input.
    private static Regex Whole(string re, RegexOptions opts) =>
        new("\\A(?:" + re + ")\\z", opts | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public enum AddressType
    {
        OTHER, IPv4, IPv6
    }

    public static AddressType GetAddressType(string address) => GetAddressType(address, true);

    /// <summary>OTHER for a host name, otherwise IPv4 or IPv6.</summary>
    public static AddressType GetAddressType(string address, bool allowIPv6PercentScopeID)
    {
        if (ipv4Pattern.IsMatch(address)) return AddressType.IPv4;
        if ((allowIPv6PercentScopeID ? ipv6PatternWithPercentScopeID : ipv6Pattern).IsMatch(address)) return AddressType.IPv6;
        return AddressType.OTHER;
    }

    /// <summary>See RFC 4214.</summary>
    public static bool IsAnISATAPIPv6Address(string address) => ipv6ISATAPPattern.IsMatch(address);
}

/// <summary>Matches addresses against a pattern.</summary>
public interface IAddressMatcher
{
    bool Matches(InetAddress address);
    string GetHumanRepresentation();
}

/// <summary>Matches every address ("*").</summary>
public class EverythingMatcher : IAddressMatcher
{
    public bool Matches(InetAddress address) => true;
    public string GetHumanRepresentation() => "*";
}

/// <summary>Matches IPv4 addresses against a CIDR pattern (a.b.c.d, a.b.c.d/bits or a.b.c.d/mask).</summary>
public class Inet4AddressMatcher : IAddressMatcher
{
    private readonly int address;
    private readonly int networkMask;

    public Inet4AddressMatcher(string cidrHostname)
    {
        int slashPosition = cidrHostname.IndexOf('/');
        if (slashPosition == -1)
        {
            address = ConvertToBytes(cidrHostname);
            networkMask = unchecked((int)0xffffffff);
        }
        else
        {
            address = ConvertToBytes(cidrHostname.Substring(0, slashPosition));
            string maskPart = cidrHostname.Substring(slashPosition + 1);
            if (maskPart.IndexOf('.') == -1)
            {
                int bits = Java.ParseInt(maskPart);
                if (bits > 32 || bits < 0)
                    throw new ArgumentException("Mask bits out of range: " + bits + " (" + maskPart + ")");
                // Java's shift count is taken mod 32, as in C#; /0 is handled below.
                networkMask = unchecked((int)0xffffffff) << (32 - bits);
                if (bits == 0) networkMask = 0;
            }
            else
            {
                networkMask = ConvertToBytes(maskPart);
            }
        }
    }

    public static int ConvertToBytes(string address)
    {
        List<string> t = Java.Tokenize(address, ".");
        if (t.Count < 4) throw new InvalidOperationException("NoSuchElementException"); // java.util.NoSuchElementException
        return Java.ParseInt(t[0]) << 24 | Java.ParseInt(t[1]) << 16 | Java.ParseInt(t[2]) << 8 | Java.ParseInt(t[3]);
    }

    public bool Matches(InetAddress inetAddress)
    {
        if (inetAddress is not Inet4Address) return false;
        int matchAddress = ConvertToBytes(inetAddress.GetHostAddress());
        return (matchAddress & networkMask) == (address & networkMask);
    }

    public static bool Matches(string cidrHostname, InetAddress address) => new Inet4AddressMatcher(cidrHostname).Matches(address);

    public string GetHumanRepresentation() =>
        networkMask == -1 ? ConvertToString(address) : ConvertToString(address) + '/' + ConvertToString(networkMask);

    private static string ConvertToString(int addr)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 4; i++)
        {
            int x = (int)((uint)addr >> 24);
            addr <<= 8;
            if (i != 0) sb.Append('.');
            sb.Append(x);
        }
        return sb.ToString();
    }
}

/// <summary>Matches IPv6 addresses against a pattern (address, address/bits or address/mask).</summary>
public class Inet6AddressMatcher : IAddressMatcher
{
    private static readonly byte[] FULL_MASK = Enumerable.Repeat((byte)0xff, 16).ToArray();

    private readonly byte[] address;
    private readonly byte[] netmask;

    public AddressIdentifier.AddressType GetAddressType() => AddressIdentifier.AddressType.IPv6;

    public Inet6AddressMatcher(string pattern)
    {
        if (pattern.IndexOf('/') != -1)
        {
            address = ConvertToBytes(pattern.Substring(0, pattern.IndexOf('/')));
            string netmaskString = pattern.Substring(pattern.IndexOf('/') + 1).JavaTrim();
            if (netmaskString.IndexOf(':') != -1)
            {
                netmask = ConvertToBytes(netmaskString);
            }
            else
            {
                netmask = new byte[16];
                int bits = Java.ParseInt(netmaskString);
                if (bits > 128 || bits < 0)
                    throw new ArgumentException("Mask bits out of range: " + bits + " (" + netmaskString + ")");
                for (int index = 0; index < 16; index++)
                {
                    netmask[index] = (byte)(255 << (8 - Math.Min(bits, 8)));
                    bits = Math.Max(bits - 8, 0);
                }
            }
            if (netmask.AsSpan().SequenceEqual(FULL_MASK)) netmask = FULL_MASK;
        }
        else
        {
            address = ConvertToBytes(pattern);
            netmask = FULL_MASK;
        }
        if (address.Length != 16) throw new ArgumentException("address is not IPv6");
    }

    private static byte[] ConvertToBytes(string address)
    {
        string[] addressTokens = address.Split(':'); // keeps trailing empty strings, like split(":", -1)
        int tokenPosition = 0;
        byte[] addressBytes = new byte[16];
        byte[] addressBytesEnd = new byte[16];
        int count = 0;
        int endCount = -1;
        if (address.StartsWith(':'))
        {
            if (address.StartsWith("::"))
            {
                tokenPosition = 2;
                endCount = 0;
            }
            else
            {
                throw new ArgumentException(address + " is not an IPv6 address.");
            }
        }
        while (tokenPosition < addressTokens.Length)
        {
            string token = addressTokens[tokenPosition];
            tokenPosition++;
            if (token.Length != 0)
            {
                int addressWord;
                try
                {
                    addressWord = Java.ParseInt(token, 16);
                }
                catch (FormatException)
                {
                    throw new ArgumentException(address + " is not an IPv6 address.");
                }
                if (addressWord < 0 || addressWord > 0xffff) throw new ArgumentException(address + " is not an IPv6 address.");
                if (endCount == -1)
                {
                    if (count >= 8) throw new ArgumentException(address + " is not an IPv6 address.");
                    addressBytes[count * 2] = (byte)((addressWord >> 8) & 0xff);
                    addressBytes[count * 2 + 1] = (byte)(addressWord & 0xff);
                    count++;
                }
                else
                {
                    if (count + endCount >= 7) throw new ArgumentException(address + " is not an IPv6 address.");
                    addressBytesEnd[endCount * 2] = (byte)((addressWord >> 8) & 0xff);
                    addressBytesEnd[endCount * 2 + 1] = (byte)(addressWord & 0xff);
                    endCount++;
                }
            }
            else if (endCount == -1)
            {
                if (count >= 8 || tokenPosition == addressTokens.Length)
                    throw new ArgumentException(address + " is not an IPv6 address.");
                endCount = 0;
            }
            else if (endCount > 0 || tokenPosition != addressTokens.Length)
            {
                throw new ArgumentException(address + " is not an IPv6 address.");
            }
        }
        if (endCount != -1)
        {
            for (int index = count; index < 8 - endCount; index++)
            {
                addressBytes[index * 2] = 0;
                addressBytes[index * 2 + 1] = 0;
            }
            for (int index = 0; index < endCount; index++)
            {
                addressBytes[(8 - endCount + index) * 2] = addressBytesEnd[index * 2];
                addressBytes[(8 - endCount + index) * 2 + 1] = addressBytesEnd[index * 2 + 1];
            }
        }
        return addressBytes;
    }

    public bool Matches(InetAddress address)
    {
        if (address is not Inet6Address) return false;
        byte[] addressBytes = address.GetAddress();
        for (int index = 0; index < 16; index++)
            if ((addressBytes[index] & netmask[index]) != (this.address[index] & netmask[index])) return false;
        return true;
    }

    public static bool Matches(string pattern, InetAddress address) => new Inet6AddressMatcher(pattern).Matches(address);

    public string GetHumanRepresentation() =>
        ReferenceEquals(netmask, FULL_MASK) ? ConvertToString(address) : ConvertToString(address) + '/' + ConvertToString(netmask);

    private static string ConvertToString(byte[] addr)
    {
        var sb = new StringBuilder(4 * 8 + 7);
        for (int i = 0; i < 8; i++)
        {
            if (i != 0) sb.Append(':');
            int token = ((addr[i * 2] & 0xff) << 8) + (addr[i * 2 + 1] & 0xff);
            sb.Append(token.ToString("x"));
        }
        return sb.ToString();
    }
}

/// <summary>A comma-separated list of allowed hosts: IPv4/IPv6 addresses or ranges, or "*".</summary>
public class AllowedHosts
{
    /// <summary>NetworkInterface.DEFAULT_BIND_TO.</summary>
    public const string DEFAULT_BIND_TO = "127.0.0.1,0:0:0:0:0:0:0:1";

    protected readonly List<IAddressMatcher> addressMatchers = [];

    public AllowedHosts(string? allowedHosts)
    {
        SetAllowedHosts(allowedHosts);
    }

    public void SetAllowedHosts(string? allowedHosts)
    {
        if (string.IsNullOrEmpty(allowedHosts)) allowedHosts = DEFAULT_BIND_TO;
        var newAddressMatchers = new List<IAddressMatcher>();
        foreach (string token in Java.Tokenize(allowedHosts, ","))
        {
            string allowedHost = token.JavaTrim();
            string hostname = allowedHost;
            if (allowedHost.IndexOf('/') != -1) hostname = allowedHost.Substring(0, allowedHost.IndexOf('/'));
            AddressIdentifier.AddressType addressType = AddressIdentifier.GetAddressType(hostname);
            if (addressType == AddressIdentifier.AddressType.IPv4) newAddressMatchers.Add(new Inet4AddressMatcher(allowedHost));
            else if (addressType == AddressIdentifier.AddressType.IPv6) newAddressMatchers.Add(new Inet6AddressMatcher(allowedHost));
            else if (allowedHost == "*") newAddressMatchers.Add(new EverythingMatcher());
            else Logger.Error(typeof(AllowedHosts), "Ignoring invalid allowedHost: " + allowedHost);
        }
        lock (this)
        {
            addressMatchers.Clear();
            addressMatchers.AddRange(newAddressMatchers);
        }
    }

    public bool Allowed(InetAddress clientAddress) =>
        Allowed(AddressIdentifier.GetAddressType(clientAddress.GetHostAddress()), clientAddress);

    public bool Allowed(AddressIdentifier.AddressType clientAddressType, InetAddress clientAddress)
    {
        lock (this)
        {
            foreach (IAddressMatcher matcher in addressMatchers)
                if (matcher.Matches(clientAddress)) return true;
            return false;
        }
    }

    public string GetAllowedHosts()
    {
        lock (this)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < addressMatchers.Count; i++)
            {
                IAddressMatcher matcher = addressMatchers[i];
                if (matcher is EverythingMatcher) return "*";
                if (i != 0) sb.Append(',');
                sb.Append(matcher.GetHumanRepresentation());
            }
            return sb.ToString();
        }
    }
}
