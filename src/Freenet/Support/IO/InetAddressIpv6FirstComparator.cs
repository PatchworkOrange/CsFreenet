using Freenet.Compat;

namespace Freenet.Support.IO;

/// <summary>Orders addresses by usefulness: real, non-local addresses first, IPv6 before IPv4.</summary>
public class InetAddressIpv6FirstComparator : IComparer<InetAddress?>
{
    /// <summary>NodeStats.DEFAULT_MAX_PING_TIME.</summary>
    private const int DEFAULT_MAX_PING_TIME = 1500;

    // Avoids doing N log N reachability checks in the worst case.
    public LRUCache<int, bool?> reachabilityCache = new(1000, 300000);

    public static readonly InetAddressIpv6FirstComparator COMPARATOR = new();

    public int Compare(InetAddress? arg0, InetAddress? arg1)
    {
        if (Equals(arg0, arg1)) return 0;
        int c;
        if ((c = Prefer(arg0, arg1, a => a != null)) != 0) return c;
        if ((c = -Prefer(arg0, arg1, a => a!.IsAnyLocalAddress())) != 0) return c;
        if ((c = -Prefer(arg0, arg1, a => a!.IsLoopbackAddress())) != 0) return c;
        if ((c = -Prefer(arg0, arg1, a => a!.IsLinkLocalAddress())) != 0) return c;
        if ((c = Prefer(arg0, arg1, IsReachableSiteLocalAddress)) != 0) return c;
        if ((c = Prefer(arg0, arg1, a => a is Inet6Address)) != 0) return c;
        if ((c = (arg0?.GetHashCode() ?? 0).CompareTo(arg1?.GetHashCode() ?? 0)) != 0) return c;
        return Fields.CompareBytes(arg0!.GetAddress(), arg1!.GetAddress());
    }

    // Boolean.compare(!p(a), !p(b)): addresses matching the predicate sort first.
    private static int Prefer(InetAddress? a, InetAddress? b, Func<InetAddress?, bool> pred) =>
        (!pred(a)).CompareTo(!pred(b));

    private bool IsReachableSiteLocalAddress(InetAddress? inetAddress) =>
        inetAddress!.IsSiteLocalAddress() && IsReachable(inetAddress);

    private bool IsReachable(InetAddress inetAddress)
    {
        int hashCode = inetAddress.GetHashCode();
        lock (reachabilityCache)
        {
            bool? cached = reachabilityCache.Get(hashCode);
            if (cached != null) return cached.Value;
        }
        bool reachable = inetAddress.IsReachable(DEFAULT_MAX_PING_TIME);
        lock (reachabilityCache) reachabilityCache.Put(hashCode, reachable);
        return reachable;
    }
}
