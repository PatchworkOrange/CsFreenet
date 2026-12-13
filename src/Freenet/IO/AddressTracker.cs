using System.Text;
using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.L10n;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.IO;

/// <summary>
/// Tracks packets sent to and received from each IP address and peer, to work out whether we are
/// behind a NAT: a long gap between sending and receiving means our port is forwarded.
/// </summary>
public class AddressTracker
{
    private readonly Dictionary<Peer, PeerAddressTrackerItem> peerTrackers;
    private readonly Dictionary<InetAddress, InetAddressAddressTrackerItem> ipTrackers;
    private int MAX_ITEMS = DEFAULT_MAX_ITEMS;
    internal const int DEFAULT_MAX_ITEMS = 1000;
    internal const int SEED_MAX_ITEMS = 10000;
    private long timeDefinitelyNoPacketsReceivedIP;
    private long timeDefinitelyNoPacketsSentIP;
    private long timeDefinitelyNoPacketsReceivedPeer;
    private long timeDefinitelyNoPacketsSentPeer;
    private long brokenTime;
    private long timePresumeGuilty = -1;

    public static AddressTracker Create(long lastBootID, ProgramDirectory runDir, int port)
    {
        string data = runDir.File("packets-" + port + ".dat").FullName;
        string dataBak = runDir.File("packets-" + port + ".bak").FullName;
        try
        {
            System.IO.File.Delete(dataBak);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try
        {
            using var fis = new FileStream(data, FileMode.Open, FileAccess.Read);
            using var br = new StreamReader(new BufferedStream(fis), new UTF8Encoding(false));
            var fs = new SimpleFieldSet(br, false, true);
            return new AddressTracker(fs, lastBootID);
        }
        catch (FSParseException e)
        {
            Logger.Warning(typeof(AddressTracker), "Failed to load from disk for port " + port + ": " + e, e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ignore
        }
        return new AddressTracker();
    }

    private AddressTracker()
    {
        long now = Java.CurrentTimeMillis();
        timeDefinitelyNoPacketsReceivedIP = now;
        timeDefinitelyNoPacketsSentIP = now;
        timeDefinitelyNoPacketsReceivedPeer = now;
        timeDefinitelyNoPacketsSentPeer = now;
        peerTrackers = new Dictionary<Peer, PeerAddressTrackerItem>();
        ipTrackers = new Dictionary<InetAddress, InetAddressAddressTrackerItem>();
    }

    private AddressTracker(SimpleFieldSet fs, long lastBootID)
    {
        int version = fs.GetInt("Version");
        if (version != 2) throw new FSParseException("Unknown Version " + version);
        long savedBootID = fs.GetLong("BootID");
        if (savedBootID != lastBootID)
            throw new FSParseException("Unable to load address tracker table, assuming an unclean shutdown: Last ID was " + lastBootID + " but stored " + savedBootID);
        // If we have a valid boot ID, we can't have received packets since then.
        timeDefinitelyNoPacketsReceivedPeer = Java.CurrentTimeMillis();
        timeDefinitelyNoPacketsReceivedIP = Java.CurrentTimeMillis();
        timeDefinitelyNoPacketsSentPeer = fs.GetLong("TimeDefinitelyNoPacketsSentPeer");
        timeDefinitelyNoPacketsSentIP = fs.GetLong("TimeDefinitelyNoPacketsSentIP");
        peerTrackers = new Dictionary<Peer, PeerAddressTrackerItem>();
        SimpleFieldSet? peers = fs.Subset("Peers");
        if (peers != null)
        {
            foreach (string name in peers.NamesOfDirectSubsets())
            {
                var item = new PeerAddressTrackerItem(peers.Subset(name)!);
                peerTrackers[item.peer] = item;
            }
        }
        ipTrackers = new Dictionary<InetAddress, InetAddressAddressTrackerItem>();
        SimpleFieldSet? ips = fs.Subset("IPs");
        if (ips != null)
        {
            foreach (string name in ips.NamesOfDirectSubsets())
            {
                var item = new InetAddressAddressTrackerItem(ips.Subset(name)!);
                ipTrackers[item.addr] = item;
            }
        }
    }

    public void SentPacketTo(Peer peer) => PacketTo(peer, true);

    public void ReceivedPacketFrom(Peer peer) => PacketTo(peer, false);

    private void PacketTo(Peer peer, bool sent)
    {
        Peer? peer2 = peer.DropHostName();
        if (peer2 == null)
        {
            Logger.Error(this, "Impossible: No host name in AddressTracker.packetTo for " + peer);
            return;
        }
        peer = peer2;
        InetAddress ip = peer.GetAddress()!;
        long now = Java.CurrentTimeMillis();
        lock (this)
        {
            if (!peerTrackers.TryGetValue(peer, out PeerAddressTrackerItem? peerItem))
            {
                peerItem = new PeerAddressTrackerItem(timeDefinitelyNoPacketsReceivedPeer, timeDefinitelyNoPacketsSentPeer, peer);
                if (peerTrackers.Count > MAX_ITEMS)
                {
                    Logger.Error(this, "Clearing peer trackers on " + this);
                    peerTrackers.Clear();
                    ipTrackers.Clear();
                    timeDefinitelyNoPacketsReceivedPeer = now;
                    timeDefinitelyNoPacketsSentPeer = now;
                }
                peerTrackers[peer] = peerItem;
            }
            if (sent) peerItem.SentPacket(now);
            else peerItem.ReceivedPacket(now);
            if (!ipTrackers.TryGetValue(ip, out InetAddressAddressTrackerItem? ipItem))
            {
                ipItem = new InetAddressAddressTrackerItem(timeDefinitelyNoPacketsReceivedIP, timeDefinitelyNoPacketsSentIP, ip);
                if (ipTrackers.Count > MAX_ITEMS)
                {
                    Logger.Error(this, "Clearing IP trackers on " + this);
                    peerTrackers.Clear();
                    ipTrackers.Clear();
                    timeDefinitelyNoPacketsReceivedIP = now;
                    timeDefinitelyNoPacketsSentIP = now;
                }
                ipTrackers[ip] = ipItem;
            }
            if (sent) ipItem.SentPacket(now);
            else ipItem.ReceivedPacket(now);
        }
    }

    public void StartReceive(long now)
    {
        lock (this)
        {
            timeDefinitelyNoPacketsReceivedIP = now;
            timeDefinitelyNoPacketsReceivedPeer = now;
        }
    }

    public void StartSend(long now)
    {
        lock (this)
        {
            timeDefinitelyNoPacketsSentIP = now;
            timeDefinitelyNoPacketsSentPeer = now;
        }
    }

    public PeerAddressTrackerItem[] GetPeerAddressTrackerItems()
    {
        lock (this) return peerTrackers.Values.ToArray();
    }

    public InetAddressAddressTrackerItem[] GetInetAddressTrackerItems()
    {
        lock (this) return ipTrackers.Values.ToArray();
    }

    public enum Status
    {
        // Note: Order is important! We compare by ordinal.
        DEFINITELY_NATED,
        MAYBE_NATED,
        DONT_KNOW,
        MAYBE_PORT_FORWARDED,
        DEFINITELY_PORT_FORWARDED,
    }

    /// <summary>If the minimum gap is at least this, we might be port forwarded.</summary>
    public static readonly long MAYBE_TUNNEL_LENGTH = (5 * 60 + 1) * 1000L;

    /// <summary>If the minimum gap is at least this, we are almost certainly port forwarded.</summary>
    public static readonly long DEFINITELY_TUNNEL_LENGTH = (12 * 60 * 60 + 60) * 1000L;

    /// <summary>Time over which to check for gaps.</summary>
    public static readonly long HORIZON = 24 * 60 * 60 * 1000L;

    /// <summary>The longest gap seen in the last HORIZON between sending a packet to a peer and receiving one back.</summary>
    public long GetLongestSendReceiveGap() => GetLongestSendReceiveGap(HORIZON);

    public long GetLongestSendReceiveGap(long horizon)
    {
        long longestGap = -1;
        long now = Java.CurrentTimeMillis();
        foreach (PeerAddressTrackerItem item in GetPeerAddressTrackerItems())
        {
            if (item.PacketsReceived() <= 0) continue;
            if (!item.peer.IsRealInternetAddress(false, false, false)) continue;
            longestGap = Math.Max(longestGap, item.LongestGap(horizon, now));
        }
        return longestGap;
    }

    public Status GetPortForwardStatus()
    {
        long minGap = GetLongestSendReceiveGap(HORIZON);
        if (minGap > DEFINITELY_TUNNEL_LENGTH) return Status.DEFINITELY_PORT_FORWARDED;
        if (minGap > MAYBE_TUNNEL_LENGTH) return Status.MAYBE_PORT_FORWARDED;
        lock (this)
        {
            if (IsBroken()) return Status.DEFINITELY_NATED;
            if (minGap == 0 && timePresumeGuilty > 0 && Java.CurrentTimeMillis() > timePresumeGuilty) return Status.MAYBE_NATED;
        }
        return Status.DONT_KNOW;
    }

    private bool IsBroken() => Java.CurrentTimeMillis() - brokenTime < HORIZON;

    public static string StatusString(Status status) => NodeL10n.GetBase().GetString("ConnectivityToadlet.status." + status);

    public void StoreData(long bootID, ProgramDirectory runDir, int port)
    {
        if (IsBroken()) return;
        string data = runDir.File("packets-" + port + ".dat").FullName;
        string dataBak = runDir.File("packets-" + port + ".bak").FullName;
        try
        {
            System.IO.File.Delete(dataBak);
            using (var fos = new FileStream(dataBak, FileMode.Create, FileAccess.Write))
            using (var bw = new StreamWriter(new BufferedStream(fos), new UTF8Encoding(false)))
            {
                GetFieldset(bootID).WriteTo(bw);
            }
            FileUtil.MoveTo(dataBak, data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Error(this, "Cannot store packet tracker to disk");
        }
    }

    private SimpleFieldSet GetFieldset(long bootID)
    {
        lock (this)
        {
            var sfs = new SimpleFieldSet(true);
            sfs.Put("Version", 2);
            sfs.Put("BootID", bootID);
            sfs.Put("TimeDefinitelyNoPacketsReceivedPeer", timeDefinitelyNoPacketsReceivedPeer);
            sfs.Put("TimeDefinitelyNoPacketsReceivedIP", timeDefinitelyNoPacketsReceivedIP);
            sfs.Put("TimeDefinitelyNoPacketsSentPeer", timeDefinitelyNoPacketsSentPeer);
            sfs.Put("TimeDefinitelyNoPacketsSentIP", timeDefinitelyNoPacketsSentIP);
            PeerAddressTrackerItem[] peerItems = GetPeerAddressTrackerItems();
            var items = new SimpleFieldSet(true);
            if (peerItems.Length > 0)
            {
                for (int i = 0; i < peerItems.Length; i++) items.Put(i.ToString(), peerItems[i].ToFieldSet());
                sfs.Put("Peers", items);
            }
            InetAddressAddressTrackerItem[] inetItems = GetInetAddressTrackerItems();
            items = new SimpleFieldSet(true);
            if (inetItems.Length > 0)
            {
                for (int i = 0; i < inetItems.Length; i++) items.Put(i.ToString(), inetItems[i].ToFieldSet());
                sfs.Put("IPs", items);
            }
            return sfs;
        }
    }

    /// <summary>Called when something changes at a higher level suggesting the port may be broken.</summary>
    public void Rescan()
    {
        // Do nothing for now, as we don't have any config changes to watch for.
    }

    /// <summary>Called when we have proof that our port forwarding is broken.</summary>
    public void SetBroken()
    {
        lock (this) brokenTime = Java.CurrentTimeMillis();
    }

    public void SetPresumedGuiltyAt(long l)
    {
        lock (this)
        {
            if (timePresumeGuilty <= 0) timePresumeGuilty = l;
        }
    }

    public void SetPresumedInnocent()
    {
        lock (this) timePresumeGuilty = -1;
    }

    public void SetHugeTracker()
    {
        lock (this) MAX_ITEMS = SEED_MAX_ITEMS;
    }
}

/// <summary>Tracks packets sent to and received from one address, and the long gaps between them.</summary>
public class AddressTrackerItem
{
    private long timeFirstReceivedPacket;
    private long timeFirstSentPacket;
    private readonly long timeDefinitelyNoPacketsReceived;
    private readonly long timeDefinitelyNoPacketsSent;
    private long timeLastReceivedPacket;
    private long timeLastSentPacket;
    private long packetsSent;
    private long packetsReceived;
    public const int TRACK_GAPS = 5;
    private readonly long[] gapLengths;
    private readonly long[] gapLengthRecvTimes;
    private static readonly long GAP_THRESHOLD = AddressTracker.MAYBE_TUNNEL_LENGTH;
    internal const bool INCLUDE_RECEIVED_PACKETS = true;

    public AddressTrackerItem(long timeDefinitelyNoPacketsReceived, long timeDefinitelyNoPacketsSent)
    {
        timeFirstReceivedPacket = -1;
        timeFirstSentPacket = -1;
        timeLastReceivedPacket = -1;
        timeLastSentPacket = -1;
        this.timeDefinitelyNoPacketsReceived = timeDefinitelyNoPacketsReceived;
        this.timeDefinitelyNoPacketsSent = timeDefinitelyNoPacketsSent;
        gapLengths = new long[TRACK_GAPS];
        gapLengthRecvTimes = new long[TRACK_GAPS];
    }

    public AddressTrackerItem(SimpleFieldSet fs)
    {
        timeFirstReceivedPacket = fs.GetLong("TimeFirstReceivedPacket");
        timeFirstSentPacket = fs.GetLong("TimeFirstSentPacket");
        timeDefinitelyNoPacketsSent = fs.GetLong("TimeDefinitelyNoPacketsSent");
        timeDefinitelyNoPacketsReceived = fs.GetLong("TimeDefinitelyNoPacketsReceived");
        timeLastReceivedPacket = fs.GetLong("TimeLastReceivedPacket");
        timeLastSentPacket = fs.GetLong("TimeLastSentPacket");
        packetsSent = fs.GetLong("PacketsSent");
        packetsReceived = fs.GetLong("PacketsReceived");
        SimpleFieldSet gaps = fs.GetSubset("Gaps");
        gapLengths = new long[TRACK_GAPS];
        gapLengthRecvTimes = new long[TRACK_GAPS];
        for (int i = 0; i < TRACK_GAPS; i++)
        {
            SimpleFieldSet? gap = gaps.Subset(i.ToString());
            if (gap == null)
            {
                Logger.Normal(this, "No more gaps at i=" + i + " - TRACK_GAPS changed??");
                break;
            }
            gapLengths[i] = gap.GetLong("Length");
            gapLengthRecvTimes[i] = gap.GetLong("Received");
        }
    }

    public void SentPacket(long now)
    {
        lock (this)
        {
            packetsSent++;
            if (timeFirstSentPacket < 0) timeFirstSentPacket = now;
            timeLastSentPacket = now;
        }
    }

    public void ReceivedPacket(long now)
    {
        lock (this)
        {
            packetsReceived++;
            if (timeFirstReceivedPacket < 0) timeFirstReceivedPacket = now;
            long oldTimeLastReceivedPacket = timeLastReceivedPacket;
            timeLastReceivedPacket = now;
            // Gap from the last sent packet (or startup) to this received one.
            long startTime = timeLastSentPacket;
            startTime = Math.Max(startTime, timeDefinitelyNoPacketsSent);
            if (INCLUDE_RECEIVED_PACKETS)
            {
                startTime = Math.Max(startTime, oldTimeLastReceivedPacket);
                startTime = Math.Max(startTime, timeDefinitelyNoPacketsReceived);
            }
            if (startTime <= 0) return; // No information
            if (now - startTime > GAP_THRESHOLD)
            {
                // Not a new gap if the last one was received after the last packet was sent.
                if (timeLastSentPacket >= gapLengthRecvTimes[0])
                {
                    Array.Copy(gapLengths, 0, gapLengths, 1, TRACK_GAPS - 1);
                    Array.Copy(gapLengthRecvTimes, 0, gapLengthRecvTimes, 1, TRACK_GAPS - 1);
                }
                gapLengths[0] = now - startTime;
                gapLengthRecvTimes[0] = now;
            }
        }
    }

    public bool HasLongTunnel(long horizon)
    {
        lock (this) return gapLengthRecvTimes[0] > Java.CurrentTimeMillis() - horizon;
    }

    public long LongestGap(long horizon, long now)
    {
        long longestGap = -1;
        for (int i = 0; i < TRACK_GAPS; i++)
        {
            if (gapLengthRecvTimes[i] < now - horizon) break;
            longestGap = Math.Max(longestGap, gapLengths[i]);
        }
        return longestGap;
    }

    public class Gap
    {
        public readonly long gapLength;
        public readonly long receivedPacketAt;

        internal Gap(long gapLength, long receivedPacketAt)
        {
            this.gapLength = gapLength;
            this.receivedPacketAt = receivedPacketAt;
        }
    }

    public Gap[] GetGaps()
    {
        lock (this)
        {
            var gaps = new Gap[TRACK_GAPS];
            for (int i = 0; i < TRACK_GAPS; i++) gaps[i] = new Gap(gapLengths[i], gapLengthRecvTimes[i]);
            return gaps;
        }
    }

    public long FirstReceivedPacket() { lock (this) return timeFirstReceivedPacket; }
    public long FirstSentPacket() { lock (this) return timeFirstSentPacket; }
    public long LastReceivedPacket() { lock (this) return timeLastReceivedPacket; }
    public long LastSentPacket() { lock (this) return timeLastSentPacket; }
    public long TimeDefinitelyNoPacketsSent() { lock (this) return timeDefinitelyNoPacketsSent; }
    public long TimeDefinitelyNoPacketsReceived() { lock (this) return timeDefinitelyNoPacketsReceived; }
    public long PacketsSent() { lock (this) return packetsSent; }
    public long PacketsReceived() { lock (this) return packetsReceived; }

    public bool WeSentFirst()
    {
        lock (this)
        {
            if (timeFirstReceivedPacket == -1) return true;
            if (timeFirstSentPacket == -1) return false;
            return timeFirstSentPacket < timeFirstReceivedPacket;
        }
    }

    public long TimeFromStartupToFirstSentPacket()
    {
        lock (this) return packetsSent == 0 ? -1 : timeFirstSentPacket - timeDefinitelyNoPacketsSent;
    }

    public long TimeFromStartupToFirstReceivedPacket()
    {
        lock (this) return packetsReceived == 0 ? -1 : timeFirstReceivedPacket - timeDefinitelyNoPacketsReceived;
    }

    public virtual SimpleFieldSet ToFieldSet()
    {
        var fs = new SimpleFieldSet(true);
        fs.Put("TimeFirstReceivedPacket", timeFirstReceivedPacket);
        fs.Put("TimeFirstSentPacket", timeFirstSentPacket);
        fs.Put("TimeDefinitelyNoPacketsSent", timeDefinitelyNoPacketsSent);
        fs.Put("TimeDefinitelyNoPacketsReceived", timeDefinitelyNoPacketsReceived);
        fs.Put("TimeLastReceivedPacket", timeLastReceivedPacket);
        fs.Put("TimeLastSentPacket", timeLastSentPacket);
        fs.Put("PacketsSent", packetsSent);
        fs.Put("PacketsReceived", packetsReceived);
        var gaps = new SimpleFieldSet(true);
        for (int i = 0; i < TRACK_GAPS; i++)
        {
            var gap = new SimpleFieldSet(true);
            gap.Put("Length", gapLengths[i]);
            gap.Put("Received", gapLengthRecvTimes[i]);
            gaps.Put(i.ToString(), gap);
        }
        fs.Put("Gaps", gaps);
        return fs;
    }
}

public class InetAddressAddressTrackerItem : AddressTrackerItem
{
    public readonly InetAddress addr;

    public InetAddressAddressTrackerItem(long timeDefinitelyNoPacketsReceived, long timeDefinitelyNoPacketsSent, InetAddress addr)
        : base(timeDefinitelyNoPacketsReceived, timeDefinitelyNoPacketsSent)
    {
        this.addr = addr;
    }

    public InetAddressAddressTrackerItem(SimpleFieldSet fs) : base(fs)
    {
        try
        {
            addr = InetAddress.GetByName(fs.GetString("Address"));
        }
        catch (UnknownHostException e)
        {
            throw new FSParseException("Unknown domain name in Address: " + e);
        }
    }

    public override SimpleFieldSet ToFieldSet()
    {
        SimpleFieldSet fs = base.ToFieldSet();
        fs.PutOverwrite("Address", addr.GetHostAddress());
        return fs;
    }
}

public class PeerAddressTrackerItem : AddressTrackerItem
{
    public readonly Peer peer;

    public PeerAddressTrackerItem(long timeDefinitelyNoPacketsReceived, long timeDefinitelyNoPacketsSent, Peer peer)
        : base(timeDefinitelyNoPacketsReceived, timeDefinitelyNoPacketsSent)
    {
        this.peer = peer;
    }

    public PeerAddressTrackerItem(SimpleFieldSet fs) : base(fs)
    {
        try
        {
            peer = new Peer(fs.GetString("Address"), false);
        }
        catch (UnknownHostException e)
        {
            throw new FSParseException("Unknown domain name in Address: " + e);
        }
        catch (PeerParseException e)
        {
            throw new FSParseException(e);
        }
    }

    public override SimpleFieldSet ToFieldSet()
    {
        SimpleFieldSet fs = base.ToFieldSet();
        fs.PutOverwrite("Address", peer.ToStringPrefNumeric());
        return fs;
    }
}
