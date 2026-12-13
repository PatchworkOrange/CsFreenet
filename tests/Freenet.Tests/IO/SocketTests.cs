using System.Net;
using System.Net.Sockets;
using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Mathematics;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.IO.Tests;

public class SocketTests
{
    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public void NetworkInterfaceAcceptsAllowedHosts()
    {
        var executor = new PooledExecutor();
        executor.Start();
        int port = FreePort();
        using NetworkInterface iface = NetworkInterface.Create(port, "127.0.0.1", "127.0.0.1", executor, true);
        assertTrue(iface.IsBound());
        iface.SetSoTimeout(5000);
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        Socket? accepted = iface.Accept();
        assertNotNull(accepted);
        using (Stream s = iface.GetStream(accepted!))
        {
            client.GetStream().Write([1, 2, 3]);
            byte[] buf = new byte[3];
            s.ReadExactly(buf);
            assertArrayEquals(new byte[] { 1, 2, 3 }, buf);
        }
        // Not allowed: the connection is closed and Accept() times out.
        iface.SetAllowedHosts("10.0.0.1");
        iface.SetSoTimeout(300);
        using var denied = new TcpClient();
        denied.Connect(IPAddress.Loopback, port);
        assertNull(iface.Accept());
        assertEquals("10.0.0.1", iface.GetAllowedHosts());
        // Rebinding to an address we cannot use reports it.
        string[]? failed = iface.SetBindTo("203.0.113.1", false);
        assertNotNull(failed);
        assertFalse(iface.IsBound());
    }

    private sealed class Context(string dir) : IUdpSocketHandlerContext
    {
        private readonly ProgramDirectory runDir = MakeDir(dir);

        private static ProgramDirectory MakeDir(string dir)
        {
            var pd = new ProgramDirectory();
            pd.Move(dir);
            return pd;
        }

        public TrafficClass GetTrafficClass() => TrafficClass.GetDefault();
        public JavaRandom GetFastWeakRandom() => new MersenneTwister(1);
        public long GetLastBootId() => 1;
        public long GetBootId() => 2;
        public ProgramDirectory RunDir() => runDir;
        public int GetMinimumMTU() => 1400;
        public IExecutor GetExecutor() => executor;
        public readonly PooledExecutor executor = StartExecutor();

        private static PooledExecutor StartExecutor()
        {
            var e = new PooledExecutor();
            e.Start();
            return e;
        }
    }

    private sealed class CapturingFilter : IIncomingPacketFilter
    {
        public readonly TaskCompletionSource<(byte[], Peer)> got = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IIncomingPacketFilter.DECODED Process(byte[] buf, int offset, int length, Peer peer, long now)
        {
            got.TrySetResult((buf.AsSpan(offset, length).ToArray(), peer));
            return IIncomingPacketFilter.DECODED.DECODED;
        }

        public bool IsDisconnected(IPeerContext? context) => false;
    }

    [Fact]
    public void UdpPacketsRoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fnudp" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var ctx = new Context(dir);
            var stats = new IOStatisticCollector();
            var a = new UdpSocketHandler(0, InetAddress.GetByName("127.0.0.1"), ctx, Java.CurrentTimeMillis(), "a", stats);
            var b = new UdpSocketHandler(0, InetAddress.GetByName("127.0.0.1"), ctx, Java.CurrentTimeMillis(), "b", stats);
            var filter = new CapturingFilter();
            b.SetLowLevelFilter(filter);
            a.SetLowLevelFilter(new CapturingFilter());
            a.Start();
            b.Start();
            var dest = new Peer(InetAddress.GetByName("127.0.0.1"), b.GetPortNumber());
            a.SendPacket([9, 8, 7, 6], dest, true);
            assertTrue(filter.got.Task.Wait(5000));
            var (data, from) = filter.got.Task.Result;
            assertArrayEquals(new byte[] { 9, 8, 7, 6 }, data);
            assertEquals(a.GetPortNumber(), from.GetPort());
            assertEquals("127.0.0.1", from.GetAddress()!.GetHostAddress());
            // Local addresses are refused unless allowed.
            Assert.Throws<Peer.LocalAddressException>(() => a.SendPacket([1], dest, false));
            assertEquals(1400 - UdpSocketHandler.UDP_HEADERS_LENGTH, a.CalculateMaxPacketSize());
            assertEquals(1, a.GetAddressTracker().GetPeerAddressTrackerItems().Length);
            a.Close();
            b.Close();
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
