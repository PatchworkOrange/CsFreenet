using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.IO.Tests;

public class MessageTest
{
    private const string BOOLEAN = "boolean";
    private const string BYTE = "byte";
    private const string SHORT = "short";
    private const string INT = "int";
    private const string LONG = "long";
    private const string DOUBLE = "double";
    private const string FLOAT = "float";
    private const string DOUBLE_ARRAY = "double[]";
    private const string FLOAT_ARRAY = "float[]";

    private static readonly MessageType test = new MessageType("test", DMT.PRIORITY_LOW).With(t =>
    {
        t.AddField(BOOLEAN, typeof(bool));
        t.AddField(BYTE, typeof(byte));
        t.AddField(SHORT, typeof(short));
        t.AddField(INT, typeof(int));
        t.AddField(LONG, typeof(long));
        t.AddField(DOUBLE, typeof(double));
        t.AddField(FLOAT, typeof(float));
        t.AddField(DOUBLE_ARRAY, typeof(double[]));
        t.AddField(FLOAT_ARRAY, typeof(float[]));
    });

    private static Message MakeTestMessage()
    {
        var msg = new Message(test);
        msg.Set(BOOLEAN, true);
        msg.Set(BYTE, (byte)123);
        msg.Set(SHORT, (short)456);
        msg.Set(INT, 78912);
        msg.Set(LONG, 3456789123L);
        msg.Set(DOUBLE, Math.PI);
        msg.Set(FLOAT, 0.12345f);
        msg.Set(DOUBLE_ARRAY, new[] { Math.PI, Math.E });
        msg.Set(FLOAT_ARRAY, new[] { 1234.5678f, 912345.6789f });
        return msg;
    }

    /// <summary>Different types can be set and retrieved.</summary>
    [Fact]
    public void Test()
    {
        Message msg = MakeTestMessage();
        assertEquals(true, msg.GetBoolean(BOOLEAN));
        assertEquals((byte)123, msg.GetByte(BYTE));
        assertEquals((short)456, msg.GetShort(SHORT));
        assertEquals(78912, msg.GetInt(INT));
        assertEquals(3456789123L, msg.GetLong(LONG));
        assertEquals(Math.PI, msg.GetDouble(DOUBLE), 0);
        assertEquals(0.12345f, msg.GetFloat(FLOAT), 0);
        assertArrayEquals(new[] { Math.PI, Math.E }, msg.GetDoubleArray(DOUBLE_ARRAY));
        assertArrayEquals(new[] { 1234.5678f, 912345.6789f }, msg.GetFloatArray(FLOAT_ARRAY));
    }

    [Fact]
    public void EncodeDecodeRoundTrip()
    {
        Message msg = MakeTestMessage();
        msg.AddSubMessage(DMT.CreateFNPRealTimeFlag(true));
        byte[] buf = msg.EncodeToPacket();
        Message? back = Message.DecodeMessageLax(buf, null, 0);
        assertNotNull(back);
        assertSame(test, back!.GetSpec());
        assertEquals(3456789123L, back.GetLong(LONG));
        assertArrayEquals(new[] { 1234.5678f, 912345.6789f }, back.GetFloatArray(FLOAT_ARRAY));
        assertTrue(DMT.GetRealTimeFlag(back));
        assertArrayEquals(buf, back.EncodeToPacket());
        // Truncated: decoding fails cleanly.
        assertNull(Message.DecodeMessageLax(buf.AsSpan(0, 20).ToArray(), null, 0));
        // Unknown type.
        assertNull(Message.DecodeMessageLax(new byte[] { 1, 2, 3, 4 }, null, 0));
    }

    [Fact]
    public void WireFormatIsJavas()
    {
        // FNPAccepted { uid }: the type id is "FNPAccepted".hashCode() (Java), then the long, big-endian.
        Message m = DMT.CreateFNPAccepted(0x0102030405060708L);
        int id = Java.StringHashCode("FNPAccepted");
        byte[] expected = [(byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id, 1, 2, 3, 4, 5, 6, 7, 8];
        assertArrayEquals(expected, m.EncodeToPacket());
        // Strings are an int length then UTF-16 chars; booleans one byte.
        Message s = DMT.CreateFNPBulkReceiveAborted(42L);
        assertEquals(4 + 8, s.EncodeToPacket().Length);
        Message r = DMT.CreateFNPRejectedOverload(7L, true);
        byte[] rb = r.EncodeToPacket();
        assertEquals(4 + 8 + 1, rb.Length);
        assertEquals(1, rb[12]);
        // A string field.
        var t = new MessageType("stringTest", DMT.PRIORITY_LOW).With(x => x.AddField("s", typeof(string)));
        try
        {
            var sm = new Message(t);
            sm.Set("s", "hé");
            byte[] sb = sm.EncodeToPacket();
            assertArrayEquals(new byte[] { 0, 0, 0, 2, 0, (byte)'h', 0, 0xe9 }, sb.AsSpan(4).ToArray());
        }
        finally
        {
            t.Unregister();
        }
    }

    [Fact]
    public void TypeChecking()
    {
        var msg = new Message(test);
        Assert.Throws<IncorrectTypeException>(() => msg.Set(LONG, 5)); // int, not long
        Assert.Throws<IncorrectTypeException>(() => msg.Set(INT, (object?)null));
        Assert.Throws<InvalidOperationException>(() => msg.Set("nonexistent", 5));
        Assert.Throws<Message.FieldNotSetException>(() => msg.GetFromPayload(LONG));
        Assert.Throws<InvalidOperationException>(() => new MessageType("test", DMT.PRIORITY_LOW));
    }

    [Fact]
    public void DmtMessagesEncode()
    {
        // Touching DMT registers every type: a duplicate name would throw here.
        var key = new NodeCHK(new byte[32], Key.ALGO_AES_CTR_256_SHA256);
        Message req = DMT.CreateFNPCHKDataRequest(99L, 18, key);
        Message back = Message.DecodeMessageLax(req.EncodeToPacket(), null, 0)!;
        assertEquals(key, back.GetObject(DMT.FREENET_ROUTING_KEY));
        assertEquals((short)18, back.GetShort(DMT.HTL));
        assertTrue(DMT.IsLoadLimitedRequest(back));
        Message peer = DMT.CreateFNPDetectedIPAddress(new Peer(InetAddress.GetByName("1.2.3.4"), 1234));
        Message peerBack = Message.DecodeMessageLax(peer.EncodeToPacket(), null, 0)!;
        assertEquals("1.2.3.4:1234", peerBack.GetObject(DMT.EXTERNAL_ADDRESS)!.ToString());
        Message bitArray = DMT.CreatePacketTransmit(5L, 3, new BitArray(10), new Freenet.Support.Buffer(new byte[] { 1, 2, 3 }), true);
        assertEquals(DMT.PRIORITY_BULK_DATA - 1, bitArray.GetPriority());
        Message btBack = Message.DecodeMessageLax(bitArray.EncodeToPacket(), null, 0)!;
        assertEquals(new BitArray(10), btBack.GetObject(DMT.SENT));
        assertEquals(new Freenet.Support.Buffer(new byte[] { 1, 2, 3 }), btBack.GetObject(DMT.DATA));
        // As in Java, the size estimate leaves out the Buffer's 4-byte length prefix.
        assertEquals(DMT.PacketTransmitSize(3, 10) + 4, bitArray.EncodeToPacket().Length);
        assertEquals((byte)10, DMT.BandwidthClassForCapacityUsage(1000 * 1024 * 1024));
        assertEquals((byte)1, DMT.BandwidthClassForCapacityUsage(0));
        Message probe = DMT.CreateProbeRequest(5, 77L, Freenet.Node.Probe.ProbeType.STORE_SIZE);
        assertEquals((byte)5, Message.DecodeMessageLax(probe.EncodeToPacket(), null, 0)!.GetByte(DMT.TYPE));
        Message lengths = DMT.CreateProbeLinkLengths(1L, new[] { 0.1f, 0.2f });
        assertArrayEquals(new[] { 0.1f, 0.2f }, Message.DecodeMessageLax(lengths.EncodeToPacket(), null, 0)!.GetFloatArray(DMT.LINK_LENGTHS));
        Message best = DMT.CreateFNPBestRoutesNotTaken(new[] { 0.25, 0.5 });
        assertEquals(2 * 8, Message.DecodeMessageLax(best.EncodeToPacket(), null, 0)!.GetShortBufferBytes(DMT.BEST_LOCATIONS_NOT_VISITED).Length);
        assertTrue(DMT.GetDataInsertRejectedReason(99).Contains("Unknown reason code"));
    }
}

public class MessageCoreTest
{
    private sealed class FakePeer : IPeerContext
    {
        private readonly WeakReference<IPeerContext> weak;
        public bool connected = true;
        public long bootID = 1;
        public readonly List<Message> sent = [];

        public FakePeer()
        {
            weak = new WeakReference<IPeerContext>(this);
        }

        public Peer? GetPeer() => null;
        public void ForceDisconnect() => connected = false;
        public bool IsConnected() => connected;
        public bool IsRoutable() => true;
        public int GetVersionNumber() => 1500;

        public MessageItem SendAsync(Message msg, IAsyncMessageCallback? cb, IByteCounter? ctr)
        {
            lock (sent) sent.Add(msg);
            return new MessageItem(msg, cb == null ? null : [cb], ctr);
        }

        public long GetBootID() => bootID;
        public PacketThrottle? GetThrottle() => null;
        public ISocketHandler GetSocketHandler() => throw new NotSupportedException();
        public IOutgoingPacketMangler GetOutgoingMangler() => throw new NotSupportedException();
        public WeakReference<IPeerContext> GetWeakRef() => weak;
        public string ShortToString() => "fake";
        public void TransferFailed(string reason, bool realTime) { }
        public bool UnqueueMessage(MessageItem item) => false;
        public void ReportThrottledPacketSendTime(long time, bool realTime) { }
        public int GetThrottleWindowSize() => 1;
    }

    private sealed class InlineExecutor : Freenet.Support.IExecutor
    {
        public void Execute(IRunnable job) => job.Run();
        public void Execute(IRunnable job, string jobName) => job.Run();
        public void Execute(IRunnable job, string jobName, bool fromTicker) => job.Run();
        public int[] WaitingThreads() => [];
        public int[] RunningThreads() => [];
        public int GetWaitingThreadsCount() => 0;
    }

    private sealed class Callback : IAsyncMessageFilterCallback
    {
        public Message? matched;
        public bool timedOut, disconnected;
        public void OnMatched(Message m) => matched = m;
        public bool ShouldTimeout() => false;
        public void OnTimeout() => timedOut = true;
        public void OnDisconnect(IPeerContext ctx) => disconnected = true;
        public void OnRestarted(IPeerContext ctx) => disconnected = true;
    }

    private static Message Received(Message m, IPeerContext from) => Message.DecodeMessageFromPacket(m.EncodeToPacket(), 0, m.EncodeToPacket().Length, from, 0)!;

    [Fact]
    public void WaitForMatchesUnclaimedAndLaterMessages()
    {
        var core = new MessageCore(new InlineExecutor());
        var peer = new FakePeer();
        // Arrives before anyone waits: kept as unclaimed.
        core.CheckFilters(Received(DMT.CreateFNPAccepted(1L), peer), null);
        assertEquals(1, core.GetUnclaimedFIFOSize());
        Message? got = core.WaitFor(MessageFilter.Create().SetType(DMT.FNPAccepted).SetField(DMT.UID, 1L).SetSource(peer).SetTimeout(1000), null);
        assertNotNull(got);
        assertSame(peer, got!.GetSource());
        assertEquals(0, core.GetUnclaimedFIFOSize());
        // Arrives while waiting.
        var t = new Thread(() =>
        {
            Thread.Sleep(100);
            core.CheckFilters(Received(DMT.CreateFNPAccepted(2L), peer), null);
        });
        t.Start();
        got = core.WaitFor(MessageFilter.Create().SetType(DMT.FNPAccepted).SetField(DMT.UID, 2L).SetTimeout(5000), null);
        t.Join();
        assertEquals(2L, got!.GetLong(DMT.UID));
        // Times out.
        long start = Java.CurrentTimeMillis();
        assertNull(core.WaitFor(MessageFilter.Create().SetType(DMT.FNPAccepted).SetField(DMT.UID, 3L).SetTimeout(200), null));
        assertTrue(Java.CurrentTimeMillis() - start >= 150);
        // Wrong field value does not match: stays unclaimed.
        core.CheckFilters(Received(DMT.CreateFNPAccepted(4L), peer), null);
        assertNull(core.WaitFor(MessageFilter.Create().SetType(DMT.FNPAccepted).SetField(DMT.UID, 5L).SetTimeout(50), null));
        assertEquals(1, core.GetUnclaimedFIFOSize());
        assertEquals(1, core.GetUnclaimedFIFOMessageCounts()["FNPAccepted"]);
    }

    [Fact]
    public void OrFiltersAndAsyncCallbacks()
    {
        var core = new MessageCore(new InlineExecutor());
        var peer = new FakePeer();
        var cb = new Callback();
        MessageFilter accepted = MessageFilter.Create().SetType(DMT.FNPAccepted).SetField(DMT.UID, 9L).SetSource(peer).SetTimeout(5000);
        MessageFilter rejected = MessageFilter.Create().SetType(DMT.FNPRejectedLoop).SetField(DMT.UID, 9L).SetSource(peer).SetTimeout(5000);
        core.AddAsyncFilter(accepted.Or(rejected), cb, null);
        core.CheckFilters(Received(DMT.CreateFNPRejectedLoop(9L), peer), null);
        assertNotNull(cb.matched);
        assertSame(DMT.FNPRejectedLoop, cb.matched!.GetSpec());
        // Disconnection.
        var cb2 = new Callback();
        core.AddAsyncFilter(MessageFilter.Create().SetType(DMT.FNPAccepted).SetSource(peer).SetTimeout(5000), cb2, null);
        core.OnDisconnect(peer);
        assertTrue(cb2.disconnected);
        // Already disconnected: throws.
        peer.connected = false;
        Assert.Throws<DisconnectedException>(() => core.AddAsyncFilter(MessageFilter.Create().SetType(DMT.FNPAccepted).SetSource(peer).SetTimeout(5000), new Callback(), null));
        Assert.Throws<DisconnectedException>(() => core.WaitFor(MessageFilter.Create().SetType(DMT.FNPAccepted).SetSource(peer).SetTimeout(5000), null));
        // Timed out filters are removed by the periodic sweep.
        var cb3 = new Callback();
        core.AddAsyncFilter(MessageFilter.Create().SetType(DMT.FNPAccepted).SetTimeout(10), cb3, null);
        Thread.Sleep(30);
        core.RemoveTimedOutFilters(long.MaxValue);
        assertTrue(cb3.timedOut);
        // Waiting needs a timeout.
        Assert.Throws<InvalidOperationException>(() => core.WaitFor(MessageFilter.Create().SetType(DMT.FNPAccepted), null));
        // Sending goes through the peer.
        peer.connected = true;
        core.Send(peer, DMT.CreateFNPAccepted(1L), null);
        assertEquals(1, peer.sent.Count);
    }

    [Fact]
    public void DispatcherGetsUnmatchedMessages()
    {
        var core = new MessageCore(new InlineExecutor());
        var handled = new List<Message>();
        core.SetDispatcher(new Dispatcher(m => { handled.Add(m); return true; }));
        core.CheckFilters(Received(DMT.CreateFNPAccepted(1L), new FakePeer()), null);
        assertEquals(1, handled.Count);
        assertEquals(0, core.GetUnclaimedFIFOSize());
    }

    private sealed class Dispatcher(Func<Message, bool> f) : IDispatcher
    {
        public bool HandleMessage(Message m) => f(m);
    }
}

public class PeerTest
{
    [Fact]
    public void ParseAndSerialise()
    {
        var p = new Peer("1.2.3.4:5678", false);
        assertEquals("1.2.3.4:5678", p.ToString());
        assertFalse(p.GetFreenetAddress().HasHostname());
        var ms = new MemoryStream();
        p.WriteToDataOutputStream(new DataOutputStream(ms));
        // Type byte 0 (IPv4), the address, an empty UTF host name, the port.
        assertArrayEquals(new byte[] { 0, 1, 2, 3, 4, 0, 0, 0, 0, 0x16, 0x2e }, ms.ToArray());
        assertEquals(p, new Peer(new DataInputStream(new MemoryStream(ms.ToArray()))));
        // IPv6: Java's textual form, and type byte 255.
        var p6 = new Peer("[fe80::1]:99".Replace("[", "").Replace("]", ""), false);
        assertEquals("fe80:0:0:0:0:0:0:1:99", p6.ToString());
        assertTrue(p6.IsIPv6(false));
        ms = new MemoryStream();
        p6.WriteToDataOutputStream(new DataOutputStream(ms));
        assertEquals(255, ms.ToArray()[0]);
        assertEquals(1 + 16 + 2 + 4, ms.Length);
        // Old format (bare IPv4) is accepted only by the lenient reader.
        byte[] old = [10, 0, 0, 1, 0, 0, 0, 0, 0, 80];
        Assert.Throws<IOException>(() => new Peer(new DataInputStream(new MemoryStream(old))));
        assertEquals("10.0.0.1:80", new Peer(new DataInputStream(new MemoryStream(old)), false).ToString());
        // Host names are kept and looked up lazily.
        var named = new Peer("example.invalid:1234", true);
        assertTrue(named.GetFreenetAddress().HasHostname());
        assertEquals("example.invalid:1234", named.ToString());
        assertEquals(named, new Peer("EXAMPLE.invalid:1234", true));
        assertFalse(named.Equals(new Peer("example.invalid:1235", true)));
        Assert.Throws<PeerParseException>(() => new Peer("1.2.3.4", false));
        Assert.Throws<PeerParseException>(() => new Peer("1.2.3.4:99999", false));
        Assert.Throws<PeerParseException>(() => new Peer("1.2.3.4:x", false));
        // Mapped IPv4 addresses read as IPv4.
        assertTrue(InetAddress.GetByAddress(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xff, 0xff, 1, 2, 3, 4 }) is Inet4Address);
        assertEquals("1.2.3.4", InetAddress.GetByName("::ffff:1.2.3.4").GetHostAddress());
        assertEquals("127.0.0.1", InetAddress.GetByName("127.1").GetHostAddress());
    }

    [Fact]
    public void AddressValidityAndOrdering()
    {
        assertFalse(Freenet.Support.Transport.IP.IPUtil.IsValidAddress(InetAddress.GetByName("192.168.1.1"), false));
        assertTrue(Freenet.Support.Transport.IP.IPUtil.IsValidAddress(InetAddress.GetByName("192.168.1.1"), true));
        assertFalse(Freenet.Support.Transport.IP.IPUtil.IsValidAddress(InetAddress.GetByName("0.1.2.3"), true));
        assertFalse(Freenet.Support.Transport.IP.IPUtil.IsValidAddress(InetAddress.GetByName("224.0.0.1"), true));
        assertTrue(Freenet.Support.Transport.IP.IPUtil.IsValidAddress(InetAddress.GetByName("8.8.8.8"), false));
        assertTrue(Freenet.Support.Transport.IP.IPUtil.IsSiteLocalAddress(InetAddress.GetByName("fd00::1")));
        assertFalse(Freenet.Support.Transport.IP.IPUtil.IsValidAddress(InetAddress.GetByName("fd00::1"), false));
        var list = new List<InetAddress?> { InetAddress.GetByName("127.0.0.1"), InetAddress.GetByName("8.8.8.8"), InetAddress.GetByName("2001:db8::1"), null };
        list.Sort(Freenet.Support.IO.InetAddressIpv6FirstComparator.COMPARATOR);
        assertEquals("2001:db8:0:0:0:0:0:1", list[0]!.GetHostAddress());
        assertEquals("8.8.8.8", list[1]!.GetHostAddress());
        assertEquals("127.0.0.1", list[2]!.GetHostAddress());
        assertNull(list[3]);
        // Java's hash codes.
        assertEquals(0x01020304, InetAddress.GetByName("1.2.3.4").GetHashCode());
        assertEquals(1, InetAddress.GetByName("::1").GetHashCode());
    }

    [Fact]
    public void AllowedHostsParsing()
    {
        var hosts = new AllowedHosts("127.0.0.1,192.168.0.0/16,::1,bogus");
        assertTrue(hosts.Allowed(InetAddress.GetByName("192.168.4.5")));
        assertTrue(hosts.Allowed(InetAddress.GetByName("::1")));
        assertFalse(hosts.Allowed(InetAddress.GetByName("10.0.0.1")));
        assertEquals("127.0.0.1,192.168.0.0/255.255.0.0,0:0:0:0:0:0:0:1", hosts.GetAllowedHosts());
        assertEquals("*", new AllowedHosts("*").GetAllowedHosts());
        assertTrue(new AllowedHosts(null).Allowed(InetAddress.GetByName("127.0.0.1")));
    }

    [Fact]
    public void AddressTrackerRoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fntracker" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var runDir = new ProgramDirectory();
            runDir.Move(dir);
            AddressTracker t = AddressTracker.Create(42, runDir, 1234);
            var peer = new Peer(InetAddress.GetByName("8.8.8.8"), 99);
            t.SentPacketTo(peer);
            t.ReceivedPacketFrom(peer);
            assertEquals(1, t.GetPeerAddressTrackerItems().Length);
            assertEquals(1L, t.GetPeerAddressTrackerItems()[0].PacketsSent());
            assertEquals(AddressTracker.Status.DONT_KNOW, t.GetPortForwardStatus());
            t.StoreData(42, runDir, 1234);
            AddressTracker loaded = AddressTracker.Create(42, runDir, 1234);
            assertEquals(1, loaded.GetPeerAddressTrackerItems().Length);
            assertEquals(peer, loaded.GetPeerAddressTrackerItems()[0].peer);
            assertEquals(1, loaded.GetInetAddressTrackerItems().Length);
            // A different boot ID means an unclean shutdown: start afresh.
            assertEquals(0, AddressTracker.Create(43, runDir, 1234).GetPeerAddressTrackerItems().Length);
            t.SetBroken();
            assertEquals(AddressTracker.Status.DEFINITELY_NATED, t.GetPortForwardStatus());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ThrottleAndTrafficClass()
    {
        var th = new PacketThrottle(1024);
        assertEquals(2.0, th.GetWindowSize(), 0);
        th.NotifyOfPacketAcknowledged(100);
        assertTrue(th.GetWindowSize() > 2.0);
        th.NotifyOfPacketsLost(1);
        assertTrue(th.GetWindowSize() >= 1.0);
        th.SetRoundTripTime(5);
        assertEquals(10L, th.GetRoundTripTime());
        assertSame(TrafficClass.DSCP_CS1, TrafficClass.GetDefault());
        assertSame(TrafficClass.DSCP_AF11, TrafficClass.FromNameOrValue("dscp_af11"));
        assertSame(TrafficClass.DSCP_CRITICAL, TrafficClass.FromNameOrValue("184"));
        Assert.Throws<ArgumentException>(() => TrafficClass.FromNameOrValue("nope"));
        assertEquals("GONE_TO_TURTLE_MODE:x", new RetrievalException(13, "x").ToString());
        assertEquals("SENDER_DIED:SENDER_DIED", new RetrievalException(5, "null").Message);
    }
}
