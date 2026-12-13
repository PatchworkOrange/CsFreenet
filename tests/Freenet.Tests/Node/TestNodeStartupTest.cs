using System.Net;
using System.Text;
using System.Net.Sockets;
using Freenet.Crypt;
using Freenet.Support;
using Xunit;

namespace Freenet.Node.Tests;

/// <summary>Starts real (test-mode) nodes: config, RAM store, UDP socket, packet layer.</summary>
public class TestNodeStartupTest
{
    internal static readonly FileInfo BaseDir = new(Path.Combine(Path.GetTempPath(), "fcs-testnodes-" + Environment.ProcessId));

    internal static int FreeUdpPort()
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)s.LocalEndPoint!).Port;
    }

    internal static Node MakeNode(RandomSource random, int port, bool slashdotCache = false)
    {
        NodeStarter.GlobalTestInit(BaseDir, false, LogLevel.ERROR, Environment.GetEnvironmentVariable("FCS_LOG") ?? "", true, random);
        var p = new NodeStarter.TestNodeParameters
        {
            port = port,
            baseDirectory = BaseDir,
            maxHTL = 5,
            random = random,
            executor = new PooledExecutor(),
            storeSize = 1024 * 1024,
            ramStore = true,
            enableSwapping = false,
            enableARKs = false,
            enableULPRs = true,
            enablePerNodeFailureTables = true,
            enableSwapQueueing = false,
            enablePacketCoalescing = true,
            ipAddressOverride = "127.0.0.1",
            useSlashdotCache = slashdotCache,
        };
        return NodeStarter.CreateTestNode(p);
    }

    [Fact]
    public void CreateStartAndStopATestNode()
    {
        var random = new DummyRandomSource(3142);
        int port = FreeUdpPort();
        Node node = MakeNode(random, port);
        try
        {
            node.Start(true);
            Assert.Equal(port, node.GetDarknetPortNumber());
            // the node's UDP socket is bound: binding the port again fails
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            Assert.Throws<SocketException>(() => probe.Bind(new IPEndPoint(IPAddress.Any, port)));
            // a darknet noderef with the fields a peer needs
            SimpleFieldSet fs = node.ExportDarknetPublicFieldSet();
            Assert.NotNull(fs.Get("identity"));
            Assert.NotNull(fs.Subset("ecdsa.P256"));
            Assert.Equal(port.ToString(), fs.Get("physical.udp")!.Split(':')[^1]);
        }
        finally
        {
            node.Park();
        }
    }

    [Fact]
    public void TwoNodesConnectAsDarknetPeers()
    {
        var random = new DummyRandomSource(2718);
        Node a = MakeNode(random, FreeUdpPort());
        Node b = MakeNode(random, FreeUdpPort());
        try
        {
            a.Start(true);
            b.Start(true);
            a.Connect(b, DarknetPeerNode.FRIEND_TRUST.HIGH, DarknetPeerNode.FRIEND_VISIBILITY.YES);
            b.Connect(a, DarknetPeerNode.FRIEND_TRUST.HIGH, DarknetPeerNode.FRIEND_VISIBILITY.YES);
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline && (a.GetPeers().CountConnectedPeers() < 1 || b.GetPeers().CountConnectedPeers() < 1))
                Thread.Sleep(200);
            Assert.Equal(1, a.GetPeers().CountConnectedPeers());
            Assert.Equal(1, b.GetPeers().CountConnectedPeers());
            PeerNode bSeenByA = a.GetConnectedPeers()[0];
            Assert.Equal(b.GetDarknetPortNumber(), bSeenByA.GetPeer()!.GetPort());
        }
        finally
        {
            a.Park();
            b.Park();
        }
    }

    [Fact]
    public void InsertOnOneNodeFetchFromTheOther()
    {
        var random = new DummyRandomSource(1618);
        Node a = MakeNode(random, FreeUdpPort(), true);
        Node b = MakeNode(random, FreeUdpPort(), true);
        try
        {
            a.Start(true);
            b.Start(true);
            a.Connect(b, DarknetPeerNode.FRIEND_TRUST.HIGH, DarknetPeerNode.FRIEND_VISIBILITY.YES);
            b.Connect(a, DarknetPeerNode.FRIEND_TRUST.HIGH, DarknetPeerNode.FRIEND_VISIBILITY.YES);
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline && (a.GetPeers().CountConnectedPeers() < 1 || b.GetPeers().CountConnectedPeers() < 1))
                Thread.Sleep(200);
            Assert.Equal(1, a.GetPeers().CountConnectedPeers());

            byte[] data = new byte[1000];
            new Freenet.Compat.JavaRandom(99).NextBytes(data);
            var block = Freenet.Keys.ClientCHKBlock.Encode(data, false, false, -1, data.Length, null);
            // insert at a (stored locally and sent on to b)
            try
            {
                a.GetClientCore().RealPut(block.GetBlock(), false, Node.FORK_ON_CACHEABLE_DEFAULT, false, false, false);
            }
            catch (LowLevelPutException e) when (e.code == LowLevelPutException.ROUTE_NOT_FOUND)
            {
                // Expected in a two-node network, as in fred: after b there is nowhere left to
                // route, so the insert "runs out of nodes" with HTL to spare. b stored it anyway.
            }
            // As in fred, an insert this close to its origin (high HTL) is not written to the
            // datastore or cache; with the slashdot cache on, b keeps a short-term copy.
            // a never stores its own insert, so fetching at a has to get the block from b.
            var got = a.GetClientCore().RealGetKey(block.GetClientKey(), false, false, false, false);
            Assert.NotNull(got);
            Assert.Equal(data, ((Freenet.Keys.ClientCHKBlock)got).MemoryDecode());
            // and b answers from its own copy
            var local = b.GetClientCore().RealGetKey(block.GetClientKey(), true, false, false, false);
            Assert.Equal(data, ((Freenet.Keys.ClientCHKBlock)local).MemoryDecode());
        }
        finally
        {
            a.Park();
            b.Park();
        }
    }

    [Fact]
    public void KskInsertAndFetchAcrossTwoNodes()
    {
        var random = new DummyRandomSource(1414);
        Node a = MakeNode(random, FreeUdpPort(), true);
        Node b = MakeNode(random, FreeUdpPort(), true);
        try
        {
            a.Start(true);
            b.Start(true);
            a.Connect(b, DarknetPeerNode.FRIEND_TRUST.HIGH, DarknetPeerNode.FRIEND_VISIBILITY.YES);
            b.Connect(a, DarknetPeerNode.FRIEND_TRUST.HIGH, DarknetPeerNode.FRIEND_VISIBILITY.YES);
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline && (a.GetPeers().CountConnectedPeers() < 1 || b.GetPeers().CountConnectedPeers() < 1))
                Thread.Sleep(200);
            Assert.Equal(1, a.GetPeers().CountConnectedPeers());

            byte[] data = Encoding.UTF8.GetBytes("Hello from a C# node");
            var testKey = new Freenet.Keys.FreenetURI("KSK", "fcs-two-node-test");
            var insertKey = Freenet.Keys.InsertableClientSSK.Create(testKey);
            var block = insertKey.Encode(new Freenet.Support.IO.ArrayBucket(data), false, false, -1, data.Length, random, null);
            try
            {
                a.GetClientCore().RealPut(block.GetBlock(), false, Node.FORK_ON_CACHEABLE_DEFAULT, false, false, false);
            }
            catch (LowLevelPutException e) when (e.code == LowLevelPutException.ROUTE_NOT_FOUND)
            {
                // normal on a two-node network (see InsertOnOneNodeFetchFromTheOther)
            }
            var got = a.GetClientCore().RealGetKey(Freenet.Keys.ClientKSK.Create(testKey), false, false, false, false);
            Assert.NotNull(got);
            Assert.Equal(data, ((Freenet.Keys.ClientSSKBlock)got).MemoryDecode());
        }
        finally
        {
            a.Park();
            b.Park();
        }
    }
}
