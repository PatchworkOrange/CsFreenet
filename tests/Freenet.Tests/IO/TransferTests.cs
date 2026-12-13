using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.IO.Tests;

/// <summary>Two message cores joined by a fake link: what one side sends, the other receives (encoded and decoded).</summary>
internal sealed class LinkedPeer : IPeerContext
{
    private readonly WeakReference<IPeerContext> weak;
    public LinkedPeer? other;
    public MessageCore? remoteCore;
    public volatile bool connected = true;
    public volatile int dropEvery; // drop every Nth packetTransmit, to test resends
    private int sentCount;
    public readonly string name;

    public LinkedPeer(string name)
    {
        this.name = name;
        weak = new WeakReference<IPeerContext>(this);
    }

    public static (LinkedPeer aToB, LinkedPeer bToA) Link(MessageCore a, MessageCore b)
    {
        var aToB = new LinkedPeer("A->B") { remoteCore = b };
        var bToA = new LinkedPeer("B->A") { remoteCore = a };
        aToB.other = bToA;
        bToA.other = aToB;
        return (aToB, bToA);
    }

    public Peer? GetPeer() => null;
    public void ForceDisconnect() => connected = false;
    public bool IsConnected() => connected;
    public bool IsRoutable() => true;
    public int GetVersionNumber() => 1500;

    public MessageItem SendAsync(Message msg, IAsyncMessageCallback? cb, IByteCounter? ctr)
    {
        if (!connected) throw new NotConnectedException();
        var item = new MessageItem(msg, cb == null ? null : [cb], ctr);
        byte[] buf = msg.EncodeToPacket();
        int n = Interlocked.Increment(ref sentCount);
        bool drop = dropEvery > 0 && msg.GetSpec() == DMT.packetTransmit && n % dropEvery == 0;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            cb?.Sent();
            cb?.Acknowledged();
            if (drop) return;
            Message? received = Message.DecodeMessageFromPacket(buf, 0, buf.Length, other!, 0);
            remoteCore!.CheckFilters(received!, null);
        });
        return item;
    }

    public long GetBootID() => 1;
    public Freenet.IO.Xfer.PacketThrottle? GetThrottle() => null;
    public ISocketHandler GetSocketHandler() => throw new NotSupportedException();
    public IOutgoingPacketMangler GetOutgoingMangler() => throw new NotSupportedException();
    public WeakReference<IPeerContext> GetWeakRef() => weak;
    public string ShortToString() => name;
    public void TransferFailed(string reason, bool realTime) { }
    public bool UnqueueMessage(MessageItem item) => true;
    public void ReportThrottledPacketSendTime(long time, bool realTime) { }
    public int GetThrottleWindowSize() => 10;
    public override string ToString() => name;
}

internal sealed class CountingByteCounter : IByteCounter
{
    public long sent, received, payload;
    public void SentBytes(int x) => Interlocked.Add(ref sent, x);
    public void ReceivedBytes(int x) => Interlocked.Add(ref received, x);
    public void SentPayload(int x) => Interlocked.Add(ref payload, x);
}

public class TransferTests : IDisposable
{
    private readonly PooledExecutor executor = new();
    private readonly TrivialTicker ticker;

    public TransferTests()
    {
        executor.Start();
        ticker = new TrivialTicker(executor);
    }

    public void Dispose() { }

    private sealed class ReceiverDone : BlockReceiver.IBlockReceiverCompletion
    {
        public readonly TaskCompletionSource<byte[]?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RetrievalException? error;
        public void BlockReceived(byte[] buf) => done.TrySetResult(buf);
        public void BlockReceiveFailed(RetrievalException e)
        {
            error = e;
            done.TrySetResult(null);
        }
    }

    private sealed class TransmitterDone : BlockTransmitter.IBlockTransmitterCompletion
    {
        public readonly TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockTransferFinished(bool success) => done.TrySetResult(success);
    }

    [Fact]
    public void BlockTransferEndToEnd()
    {
        var coreA = new MessageCore(executor);
        var coreB = new MessageCore(executor);
        coreA.Start(ticker);
        coreB.Start(ticker);
        var (aToB, bToA) = LinkedPeer.Link(coreA, coreB);
        byte[] data = new byte[32 * 1024];
        new Random(1).NextBytes(data);
        var source = new PartiallyReceivedBlock(32, 1024, data);
        var target = new PartiallyReceivedBlock(32, 1024);
        var ctrA = new CountingByteCounter();
        var recvDone = new ReceiverDone();
        var sendDone = new TransmitterDone();
        var receiver = new BlockReceiver(coreB, bToA, 12345L, target, new CountingByteCounter(), ticker, false, true, null, false);
        receiver.Receive(recvDone);
        var transmitter = new BlockTransmitter(coreA, ticker, aToB, 12345L, source, ctrA, BlockTransmitter.NEVER_CASCADE, sendDone, true, null);
        transmitter.SendAsync();
        assertTrue(recvDone.done.Task.Wait(20000));
        assertArrayEquals(data, recvDone.done.Task.Result);
        assertTrue(sendDone.done.Task.Wait(20000));
        assertTrue(sendDone.done.Task.Result);
        assertEquals(32L * DMT.PacketTransmitSize(1024, 32), ctrA.payload);
    }

    [Fact]
    public void BlockTransferAbortedBySender()
    {
        var coreA = new MessageCore(executor);
        var coreB = new MessageCore(executor);
        var (aToB, bToA) = LinkedPeer.Link(coreA, coreB);
        // The source only has half the block; then the upstream transfer fails.
        var source = new PartiallyReceivedBlock(32, 1024);
        for (int i = 0; i < 16; i++) source.AddPacket(i, new Freenet.Support.Buffer(new byte[1024]));
        var target = new PartiallyReceivedBlock(32, 1024);
        var recvDone = new ReceiverDone();
        var sendDone = new TransmitterDone();
        new BlockReceiver(coreB, bToA, 7L, target, null, ticker, false, true, null, false).Receive(recvDone);
        new BlockTransmitter(coreA, ticker, aToB, 7L, source, new CountingByteCounter(), BlockTransmitter.NEVER_CASCADE, sendDone, true, null).SendAsync();
        Thread.Sleep(200);
        source.Abort(RetrievalException.SENDER_DIED, "upstream died", false);
        assertTrue(recvDone.done.Task.Wait(20000));
        assertNull(recvDone.done.Task.Result);
        assertEquals(RetrievalException.SENDER_DIED, recvDone.error!.GetReason());
        assertTrue(target.IsAborted());
        assertTrue(sendDone.done.Task.Wait(20000));
        assertFalse(sendDone.done.Task.Result);
    }

    [Fact]
    public void BulkTransferEndToEnd()
    {
        var coreA = new MessageCore(executor);
        var coreB = new MessageCore(executor);
        var (aToB, bToA) = LinkedPeer.Link(coreA, coreB);
        byte[] data = new byte[10000];
        new Random(2).NextBytes(data);
        var srcBuf = new ByteArrayRandomAccessBuffer((byte[])data.Clone());
        var dstBuf = new ByteArrayRandomAccessBuffer(new byte[data.Length]);
        var prbA = new PartiallyReceivedBulk(coreA, data.Length, 1024, srcBuf, true);
        var prbB = new PartiallyReceivedBulk(coreB, data.Length, 1024, dstBuf, false);
        var receiver = new BulkReceiver(prbB, bToA, 99L, null);
        var transmitter = new BulkTransmitter(prbA, aToB, 99L, false, new CountingByteCounter(), false);
        Task<bool> recv = Task.Factory.StartNew(receiver.Receive, TaskCreationOptions.LongRunning);
        Task<bool> send = Task.Factory.StartNew(transmitter.Send, TaskCreationOptions.LongRunning);
        assertTrue(recv.Wait(20000));
        assertTrue(recv.Result);
        assertTrue(send.Wait(20000));
        assertTrue(send.Result);
        byte[] got = new byte[data.Length];
        dstBuf.Pread(0, got, 0, got.Length);
        assertArrayEquals(data, got);
        assertTrue(prbB.HasWholeFile());
        long[] stats = BulkTransmitter.TransferSuccess();
        assertTrue(stats[1] >= 1);
    }

    [Fact]
    public void BulkTransferCancelledByReceiver()
    {
        var coreA = new MessageCore(executor);
        var coreB = new MessageCore(executor);
        var (aToB, bToA) = LinkedPeer.Link(coreA, coreB);
        // The source has none of the data yet, so the transmitter waits.
        var prbA = new PartiallyReceivedBulk(coreA, 5000, 1024, new ByteArrayRandomAccessBuffer(new byte[5000]), false);
        var prbB = new PartiallyReceivedBulk(coreB, 5000, 1024, new ByteArrayRandomAccessBuffer(new byte[5000]), false);
        var receiver = new BulkReceiver(prbB, bToA, 5L, null);
        var transmitter = new BulkTransmitter(prbA, aToB, 5L, false, new CountingByteCounter(), false);
        Task<bool> send = Task.Factory.StartNew(transmitter.Send, TaskCreationOptions.LongRunning);
        Thread.Sleep(100);
        prbB.Abort(RetrievalException.CANCELLED_BY_RECEIVER, "cancelled");
        assertTrue(send.Wait(20000));
        assertFalse(send.Result);
        assertEquals("Other side sent FNPBulkReceiveAborted", transmitter.GetCancelReason());
    }
}
