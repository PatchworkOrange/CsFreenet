using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using BitArray = Freenet.Support.BitArray;

namespace Freenet.IO.Xfer;

/// <summary>
/// A bulk transfer (e.g. a jar or a noderef) being received into a RandomAccessBuffer, in blocks
/// that can arrive in any order, and possibly forwarded to other peers as it arrives.
/// </summary>
public class PartiallyReceivedBulk
{
    internal readonly long size;
    internal readonly int blockSize;
    private readonly IRandomAccessBuffer raf;
    private readonly BitArray blocksReceived;
    internal readonly int blocks;
    private BulkTransmitter[]? transmitters;
    internal readonly MessageCore usm;
    internal BulkReceiver? recv;
    private int blocksReceivedCount;
    internal bool _aborted;
    internal int _abortReason;
    internal string? _abortDescription;

    private static volatile bool logMINOR;

    static PartiallyReceivedBulk()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PartiallyReceivedBulk))));
    }

    /// <param name="initialState">True if the buffer already holds all the data (we are the source).</param>
    public PartiallyReceivedBulk(MessageCore usm, long size, int blockSize, IRandomAccessBuffer raf, bool initialState)
    {
        this.size = size;
        this.blockSize = blockSize;
        this.raf = raf;
        this.usm = usm;
        long nblocks = (size + blockSize - 1) / blockSize;
        if (nblocks > int.MaxValue) throw new ArgumentException("Too big");
        blocks = (int)nblocks;
        blocksReceived = new BitArray(blocks);
        if (initialState)
        {
            blocksReceived.SetAllOnes();
            blocksReceivedCount = blocks;
        }
        System.Diagnostics.Debug.Assert(raf.Size() >= size);
    }

    internal BitArray CloneBlocksReceived()
    {
        lock (this) return new BitArray(blocksReceived);
    }

    internal void Add(BulkTransmitter bt)
    {
        lock (this)
        {
            if (transmitters == null)
            {
                transmitters = [bt];
            }
            else
            {
                Array.Resize(ref transmitters, transmitters.Length + 1);
                transmitters[^1] = bt;
            }
        }
    }

    internal void Received(int blockNum, byte[] data, int offset, int length)
    {
        if (blockNum > blocks)
        {
            Logger.Error(this, "Received block " + blockNum + " of " + blocks + " !");
            return;
        }
        if (logMINOR) Logger.Minor(this, "Received block " + blockNum);
        BulkTransmitter[]? notifyBTs;
        long fileOffset = (long)blockNum * blockSize;
        int bs = (int)Math.Min(blockSize, size - fileOffset);
        if (length < bs)
        {
            string err = "Data too short! Should be " + bs + " actually " + length;
            Logger.Error(this, err + " for " + this);
            Abort(RetrievalException.PREMATURE_EOF, err);
            return;
        }
        lock (this)
        {
            if (blocksReceived.BitAt(blockNum)) return; // ignore
            blocksReceived.SetBit(blockNum, true); // assume the rest succeeds
            blocksReceivedCount++;
            notifyBTs = transmitters;
        }
        try
        {
            raf.Pwrite(fileOffset, data, offset, bs);
        }
        catch (Exception t)
        {
            Logger.Error(this, "Failed to store received block " + blockNum + " on " + this + " : " + t, t);
            Abort(RetrievalException.IO_ERROR, t.ToString());
        }
        if (notifyBTs == null) return;
        foreach (BulkTransmitter notifyBT in notifyBTs) notifyBT.BlockReceived(blockNum);
    }

    public void Abort(int errCode, string why)
    {
        if (logMINOR) Logger.Normal(this, "Aborting " + this + ": " + errCode + " : " + why + " first missing is " + blocksReceived.FirstZero(0), new Exception("debug"));
        BulkTransmitter[]? notifyBTs;
        BulkReceiver? notifyBR;
        lock (this)
        {
            _aborted = true;
            _abortReason = errCode;
            _abortDescription = why;
            notifyBTs = transmitters;
            notifyBR = recv;
        }
        if (notifyBTs != null)
            foreach (BulkTransmitter notifyBT in notifyBTs) notifyBT.OnAborted();
        notifyBR?.OnAborted();
        raf.Close();
    }

    public bool IsAborted()
    {
        lock (this) return _aborted;
    }

    public bool HasWholeFile() => blocksReceivedCount >= blocks;

    public byte[]? GetBlockData(int blockNum)
    {
        long fileOffset = (long)blockNum * blockSize;
        int bs = (int)Math.Min(blockSize, size - fileOffset);
        byte[] data = new byte[bs];
        try
        {
            raf.Pread(fileOffset, data, 0, bs);
        }
        catch (IOException e)
        {
            Logger.Error(this, "Failed to read stored block " + blockNum + " on " + this + " : " + e, e);
            Abort(RetrievalException.IO_ERROR, e.ToString());
            return null;
        }
        return data;
    }

    public void Remove(BulkTransmitter remove)
    {
        lock (this)
        {
            if (transmitters == null || Array.IndexOf(transmitters, remove) < 0) return;
            transmitters = transmitters.Where(t => t != remove).ToArray();
        }
    }

    public int GetAbortReason() => _abortReason;

    public string? GetAbortDescription() => _abortDescription;
}

/// <summary>Receives a bulk transfer from a peer.</summary>
public class BulkReceiver
{
    internal static readonly long TIMEOUT = 60 * 1000L;

    internal readonly PartiallyReceivedBulk prb;
    internal readonly IPeerContext peer;
    internal readonly long uid;
    private bool sentCancel;
    /// <summary>Not persistent over reboots.</summary>
    internal readonly long peerBootID;
    private readonly IByteCounter? ctr;

    public BulkReceiver(PartiallyReceivedBulk prb, IPeerContext peer, long uid, IByteCounter? ctr)
    {
        this.prb = prb;
        this.peer = peer;
        this.uid = uid;
        peerBootID = peer.GetBootID();
        this.ctr = ctr;
        prb.recv = this;
    }

    public void OnAborted()
    {
        lock (this)
        {
            if (sentCancel) return;
            sentCancel = true;
        }
        try
        {
            peer.SendAsync(DMT.CreateFNPBulkReceiveAborted(uid), null, ctr);
        }
        catch (NotConnectedException)
        {
            // Ignore
        }
    }

    /// <summary>Receives the file; true on success.</summary>
    public bool Receive()
    {
        while (true)
        {
            MessageFilter mfSendKilled = MessageFilter.Create().SetSource(peer).SetType(DMT.FNPBulkSendAborted).SetField(DMT.UID, uid).SetTimeout(TIMEOUT);
            MessageFilter mfPacket = MessageFilter.Create().SetSource(peer).SetType(DMT.FNPBulkPacketSend).SetField(DMT.UID, uid).SetTimeout(TIMEOUT);
            if (prb.HasWholeFile())
            {
                try
                {
                    peer.SendAsync(DMT.CreateFNPBulkReceivedAll(uid), null, ctr);
                }
                catch (NotConnectedException)
                {
                    // Ignore, we have the data.
                }
                return true;
            }
            Message? m;
            try
            {
                m = prb.usm.WaitFor(mfSendKilled.Or(mfPacket), ctr);
            }
            catch (DisconnectedException)
            {
                prb.Abort(RetrievalException.SENDER_DISCONNECTED, "Sender disconnected");
                return false;
            }
            if (peer.GetBootID() != peerBootID)
            {
                prb.Abort(RetrievalException.SENDER_DIED, "Sender restarted");
                return false;
            }
            if (m == null)
            {
                prb.Abort(RetrievalException.TIMED_OUT, "Sender timeout");
                return false;
            }
            if (m.GetSpec() == DMT.FNPBulkSendAborted)
            {
                prb.Abort(RetrievalException.SENDER_DIED, "Sender cancelled send");
                return false;
            }
            if (m.GetSpec() == DMT.FNPBulkPacketSend)
            {
                int packetNo = m.GetInt(DMT.PACKET_NO);
                byte[] data = ((ShortBuffer)m.GetObject(DMT.DATA)!).GetData();
                prb.Received(packetNo, data, 0, data.Length);
            }
        }
    }
}

/// <summary>Sends a bulk transfer (all of it, or as it arrives) to a peer.</summary>
public class BulkTransmitter
{
    public interface IAllSentCallback
    {
        void AllSent(BulkTransmitter bulkTransmitter, bool anyFailed);
    }

    /// <summary>If no packets are sent in this period and no completion is received, give up.</summary>
    internal static readonly long TIMEOUT = 5 * 60 * 1000L;
    /// <summary>After this period, give up on the final ack.</summary>
    internal static readonly long FINAL_ACK_TIMEOUT = 10 * 1000L;

    internal readonly IAllSentCallback? allSentCallback;
    internal readonly PartiallyReceivedBulk prb;
    internal readonly IPeerContext peer;
    internal readonly long uid;
    /// <summary>Blocks we have but haven't sent yet. 0 = block sent or not present, 1 = block present but not sent.</summary>
    internal readonly BitArray blocksNotSentButPresent;
    private bool cancelled;
    /// <summary>Not persistent over reboots.</summary>
    internal readonly long peerBootID;
    private bool sentCancel;
    private bool finished;
    /// <summary>Not expecting a response?</summary>
    internal readonly bool noWait;
    private long finishTime = -1;
    private string? cancelReason;
    private readonly IByteCounter ctr;
    private readonly bool realTime;

    private static long transfersCompleted;
    private static long transfersSucceeded;
    private static readonly object statsLock = new();

    private static volatile bool logMINOR;

    static BulkTransmitter()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(BulkTransmitter))));
    }

    public BulkTransmitter(PartiallyReceivedBulk prb, IPeerContext peer, long uid, bool noWait, IByteCounter ctr, bool realTime)
        : this(prb, peer, uid, noWait, ctr, realTime, null) { }

    public BulkTransmitter(PartiallyReceivedBulk prb, IPeerContext peer, long uid, bool noWait, IByteCounter ctr, bool realTime, IAllSentCallback? cb)
    {
        this.prb = prb;
        this.peer = peer;
        this.uid = uid;
        this.noWait = noWait;
        this.ctr = ctr ?? throw new NullReferenceException();
        this.realTime = realTime;
        allSentCallback = cb;
        peerBootID = peer.GetBootID();
        // Lock the prb across both operations: BlockReceived() must not be called until
        // blocksNotSentButPresent has been set, and it must be accurate.
        lock (prb)
        {
            blocksNotSentButPresent = prb.CloneBlocksReceived();
            prb.Add(this);
        }
        try
        {
            prb.usm.AddAsyncFilter(MessageFilter.Create().SetNoTimeout().SetSource(peer).SetType(DMT.FNPBulkReceiveAborted).SetField(DMT.UID, uid), new ReceiveAbortedCallback(this), ctr);
            prb.usm.AddAsyncFilter(MessageFilter.Create().SetNoTimeout().SetSource(peer).SetType(DMT.FNPBulkReceivedAll).SetField(DMT.UID, uid), new ReceivedAllCallback(this), ctr);
        }
        catch (DisconnectedException)
        {
            Cancel("Disconnected");
            throw;
        }
    }

    private sealed class ReceiveAbortedCallback(BulkTransmitter bt) : IAsyncMessageFilterCallback
    {
        public void OnMatched(Message m) => bt.Cancel("Other side sent FNPBulkReceiveAborted");

        public bool ShouldTimeout()
        {
            lock (bt)
            {
                if (bt.cancelled || bt.finished) return true;
            }
            return bt.prb.IsAborted();
        }

        public void OnTimeout() { }
        public void OnDisconnect(IPeerContext ctx) { }
        public void OnRestarted(IPeerContext ctx) { }
    }

    private sealed class ReceivedAllCallback(BulkTransmitter bt) : IAsyncMessageFilterCallback
    {
        public void OnMatched(Message m)
        {
            // Send() will terminate, so SetAllQueued() must be called.
            bt.SetAllQueued();
            bt.Completed();
        }

        public bool ShouldTimeout()
        {
            lock (bt)
            {
                if (bt.cancelled) return true;
                if (bt.finished) return Java.CurrentTimeMillis() - bt.finishTime > FINAL_ACK_TIMEOUT;
            }
            return bt.prb.IsAborted();
        }

        public void OnTimeout() { }
        public void OnDisconnect(IPeerContext ctx) { }
        public void OnRestarted(IPeerContext ctx) { }
    }

    /// <summary>Called when a block has been received and stored.</summary>
    internal void BlockReceived(int block)
    {
        lock (this)
        {
            blocksNotSentButPresent.SetBit(block, true);
            Monitor.PulseAll(this);
        }
    }

    /// <summary>Called when the PRB is aborted.</summary>
    public void OnAborted()
    {
        SendAbortedMessage();
        lock (this) Monitor.PulseAll(this);
    }

    private void SendAbortedMessage()
    {
        lock (this)
        {
            if (sentCancel) return;
            sentCancel = true;
        }
        try
        {
            peer.SendAsync(DMT.CreateFNPBulkSendAborted(uid), null, ctr);
        }
        catch (NotConnectedException)
        {
            // Cool
        }
    }

    public void Cancel(string reason)
    {
        if (logMINOR) Logger.Minor(this, "Cancelling " + this);
        SendAbortedMessage();
        lock (this)
        {
            if (cancelled || finished) return;
            cancelled = true;
            cancelReason = reason;
            Monitor.PulseAll(this);
        }
        prb.Remove(this);
        lock (statsLock) transfersCompleted++;
        // Call the AllSentCallback if necessary; if packets are still waiting, it is called after they are sent or fail.
        SetAllQueued();
    }

    /// <summary>The other side has acknowledged all the data.</summary>
    public void Completed()
    {
        lock (this)
        {
            if (cancelled || finished) return;
            finished = true;
            finishTime = Java.CurrentTimeMillis();
            Monitor.PulseAll(this);
        }
        prb.Remove(this);
        lock (statsLock)
        {
            transfersCompleted++;
            transfersSucceeded++;
        }
        if (logMINOR) Logger.Minor(this, "Completed transfer successfully " + this);
    }

    /// <summary>Sends the file; true on success. Throws DisconnectedException if the peer disconnects or restarts.</summary>
    public bool Send()
    {
        long lastSentPacket = Java.CurrentTimeMillis();
        while (true)
        {
            int max = Math.Min(int.MaxValue, prb.blocks);
            max = Math.Min(max, peer.GetThrottleWindowSize());
            // FIXME a global limit for memory management instead of a hard-coded one for each?
            max = Math.Min(max, 100);
            if (max < 1) max = 1;
            if (prb.IsAborted())
            {
                if (logMINOR) Logger.Minor(this, "Aborted " + this);
                return false;
            }
            int blockNo;
            if (peer.GetBootID() != peerBootID)
            {
                lock (this)
                {
                    cancelled = true;
                    Monitor.PulseAll(this);
                }
                prb.Remove(this);
                if (logMINOR) Logger.Minor(this, "Failed to send " + uid + ": peer restarted: " + peer);
                throw new DisconnectedException();
            }
            lock (this)
            {
                if (finished) return true;
                if (cancelled) return false;
                blockNo = blocksNotSentButPresent.FirstOne(0);
            }
            if (blockNo < 0)
            {
                SetAllQueued();
                if (noWait && prb.HasWholeFile())
                {
                    Completed();
                    return true;
                }
                bool continueOuter = false;
                lock (this)
                {
                    // Wait for all packets to complete
                    while (true)
                    {
                        if (failedPacket)
                        {
                            Cancel("Packet send failed"); // re-entrant, as in Java
                            return false;
                        }
                        if (logMINOR) Logger.Minor(this, "Waiting for packets: remaining: " + inFlightPackets);
                        if (inFlightPackets == 0) break;
                        try
                        {
                            Monitor.Wait(this);
                            if (failedPacket)
                            {
                                Cancel("Packet send failed"); // re-entrant, as in Java
                                return false;
                            }
                            if (inFlightPackets == 0) break;
                            continueOuter = true; // Might be a packet...
                            break;
                        }
                        catch (ThreadInterruptedException)
                        {
                            // Ignore
                        }
                    }
                    // Completed() or Cancel() may have run while the lock was released (Java would
                    // then sleep the full 60 seconds before noticing).
                    if (!continueOuter && (finished || cancelled)) continueOuter = true;
                    if (!continueOuter)
                    {
                        // Wait for a packet to come in, BulkReceivedAll or BulkReceiveAborted
                        try
                        {
                            Monitor.Wait(this, TimeSpan.FromSeconds(60));
                        }
                        catch (ThreadInterruptedException)
                        {
                            continueOuter = true;
                        }
                    }
                }
                if (continueOuter) continue;
                if (Java.CurrentTimeMillis() - lastSentPacket > TIMEOUT)
                {
                    Logger.Error(this, "Send timed out on " + this);
                    Cancel("Timeout awaiting BulkReceivedAll");
                    return false;
                }
                continue;
            }
            // Send a packet
            byte[]? buf = prb.GetBlockData(blockNo);
            if (buf == null)
            {
                if (logMINOR) Logger.Minor(this, "Block " + blockNo + " is null, presumably the send is cancelled: " + this);
                return false; // Already cancelled, quit
            }
            // Congestion control and bandwidth limiting
            try
            {
                if (logMINOR) Logger.Minor(this, "Sending packet " + blockNo);
                Message msg = DMT.CreateFNPBulkPacketSend(uid, blockNo, buf, realTime);
                var tag = new UnsentPacketTag(this);
                peer.SendAsync(msg, tag, ctr);
                lock (this)
                {
                    while (inFlightPackets >= max && !failedPacket)
                    {
                        try
                        {
                            Monitor.Wait(this, 1000);
                        }
                        catch (ThreadInterruptedException)
                        {
                            // Ignore
                        }
                    }
                    blocksNotSentButPresent.SetBit(blockNo, false);
                }
                lastSentPacket = Java.CurrentTimeMillis();
            }
            catch (NotConnectedException)
            {
                Cancel("Disconnected");
                if (logMINOR) Logger.Minor(this, "Cancelled: not connected " + this);
                throw new DisconnectedException();
            }
        }
    }

    private void SetAllQueued()
    {
        if (allSentCallback == null) return;
        bool callAllSent = false;
        bool anyFailed = false;
        lock (this)
        {
            allQueued = true;
            if (unsentPackets == 0 && !calledAllSent)
            {
                if (logMINOR) Logger.Minor(this, "Calling all sent callback on " + this);
                callAllSent = true;
                calledAllSent = true;
                anyFailed = failedPacket;
            }
            else if (!calledAllSent && logMINOR)
            {
                Logger.Minor(this, "Still waiting for " + unsentPackets);
            }
        }
        if (callAllSent) CallAllSentCallbackInner(anyFailed);
    }

    private void CallAllSentCallbackInner(bool anyFailed) =>
        prb.usm.GetExecutor().Execute(new PrioRunnable(() => allSentCallback!.AllSent(this, anyFailed), NativeThread.HIGH_PRIORITY));

    private int inFlightPackets;
    private int unsentPackets;
    private bool failedPacket;
    private bool allQueued;
    private bool calledAllSent;

    private sealed class UnsentPacketTag : IAsyncMessageCallback
    {
        private readonly BulkTransmitter bt;
        private bool finished;
        private bool sent;

        internal UnsentPacketTag(BulkTransmitter bt)
        {
            this.bt = bt;
            lock (bt)
            {
                bt.inFlightPackets++;
                bt.unsentPackets++;
            }
        }

        public void Acknowledged() => Complete(false);

        private void Complete(bool failed)
        {
            lock (this)
            {
                if (finished) return;
                finished = true;
                Monitor.PulseAll(this);
            }
            if (!failed) bt.ctr.SentPayload(bt.prb.blockSize);
            lock (bt)
            {
                if (failed)
                {
                    bt.failedPacket = true;
                    Monitor.PulseAll(bt);
                    if (logMINOR) Logger.Minor(this, "Packet failed for " + bt);
                }
                else
                {
                    bt.inFlightPackets--;
                    Monitor.PulseAll(bt);
                    if (logMINOR) Logger.Minor(this, "Packet sent " + bt + " remaining in flight: " + bt.inFlightPackets);
                }
            }
            Sent(true);
        }

        public void Disconnected() => Complete(true);

        public void FatalError() => Complete(true);

        public void Sent() => Sent(false);

        public void Sent(bool ignoreFinished)
        {
            if (bt.allSentCallback == null) return;
            lock (this)
            {
                if (finished && !ignoreFinished) return;
                if (sent) return;
                sent = true;
                Monitor.PulseAll(this);
            }
            bool anyFailed;
            lock (bt)
            {
                bt.unsentPackets--;
                if (bt.unsentPackets > 0) return;
                if (!bt.allQueued) return;
                if (bt.calledAllSent) return;
                bt.calledAllSent = true;
                anyFailed = bt.failedPacket;
            }
            if (logMINOR) Logger.Minor(this, "Calling all sent callback on " + this);
            bt.CallAllSentCallbackInner(anyFailed);
        }
    }

    public override string ToString() => "BulkTransmitter:" + uid + ":" + peer.ShortToString();

    public string? GetCancelReason() => cancelReason;

    /// <summary>{ transfers completed, transfers succeeded }.</summary>
    public static long[] TransferSuccess()
    {
        lock (statsLock) return [transfersCompleted, transfersSucceeded];
    }
}
