using Freenet.Compat;
using Freenet.IO;

namespace Freenet.Support.Transport.IP;

public class HostnameSyntaxException : Exception
{
}

public static class IPUtil
{
    public static bool IsSiteLocalAddress(InetAddress i)
    {
        if (i is Inet6Address)
        {
            byte[] addr = i.GetAddress();
            return (addr[0] & 0xfe) == 0xfc // unique local: fc00::/7
                || (addr[0] == 0xfe && (addr[1] & 0xc0) == 0xc0); // deprecated site local: fec0::/10
        }
        return i.IsSiteLocalAddress();
    }

    /// <summary>Is this a valid address for a noderef?</summary>
    public static bool IsValidAddress(InetAddress i, bool includeLocalAddressesInNoderefs)
    {
        if (i.IsAnyLocalAddress()) return false; // Wildcard address, 0.0.0.0
        if (i.IsLinkLocalAddress() || i.IsLoopbackAddress() || IsSiteLocalAddress(i)) return includeLocalAddressesInNoderefs;
        if (i.IsMulticastAddress()) return false;
        byte[] ipAddressBytes = i.GetAddress();
        // 0.0.0.0/8 has been reserved since at least RFC 790.
        if (ipAddressBytes.Length == 4 && ipAddressBytes[0] == 0) return false;
        return true;
    }
}

public static class HostnameUtil
{
    private static readonly System.Text.RegularExpressions.Regex HostnamePattern =
        new("\\A(?:(?:[-!#\\$%&'\\*+\\\\/0-9=?A-Z^_`a-z{|}]+\\.)+[a-zA-Z]{2,6})\\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Java compares the address type's name with "Other" while the enum constant is "OTHER", so
    /// with allowIPAddress set every string is accepted. That behaviour is kept, so that the same
    /// noderefs are accepted as by Java nodes.
    /// </summary>
    public static bool IsValidHostname(string hn, bool allowIPAddress)
    {
        if (allowIPAddress)
        {
            AddressIdentifier.AddressType addressType = AddressIdentifier.GetAddressType(hn, true);
            if (addressType.ToString() != "Other") return true;
        }
        if (!HostnamePattern.IsMatch(hn))
        {
            Console.Error.WriteLine("Failed to match " + hn + " as a hostname or IPv4/IPv6 IP address");
            return false;
        }
        return true;
    }
}
