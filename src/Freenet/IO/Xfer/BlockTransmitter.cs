using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using BitArray = Freenet.Support.BitArray;

namespace Freenet.IO.Xfer;

/// <summary>Implemented by byte counters of requests that know whether their HTL is high.</summary>
public interface IHighHtlAware
{
    bool IsHighHtl();
}

/// <summary>
/// Sends a PartiallyReceivedBlock to another node (to be received by BlockReceiver). A PRB can be
/// sent to many peers at once, so this class never aborts the PRB.
/// SECURITY: we keep sending even if the receiver is too slow to accept the data, or a malicious
/// node could make us spend much more bandwidth than it does.
/// </summary>
public class BlockTransmitter
{
    /// <summary>Maximum of the wait time for packets 31 and 32 (empirical).</summary>
    private const int MAX_ARTIFICIAL_FINAL_PACKETS_DELAY = 1000;

    private static volatile bool logMINOR;

    static BlockTransmitter()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(BlockTransmitter))));
    }

    public const int SEND_TIMEOUT = 60000;

    internal readonly MessageCore _usm;
    internal readonly IPeerContext _destination;
    private bool _sentSendAborted;
    internal readonly long _uid;
    private readonly bool realTime;
    internal readonly PartiallyReceivedBlock _prb;
    private LinkedList<int> _unsent = null!;
    private readonly BlockSenderJob _senderThread;
    private readonly BitArray _sentPackets = null!;
    private long timeAllSent = -1;
    internal readonly IByteCounter _ctr;
    internal readonly int PACKET_SIZE;
    private readonly IReceiverAbortHandler abortHandler;
    private readonly HashSet<MessageItem> itemsPending = [];
    private readonly ITicker _ticker;
    private readonly IExecutor _executor;
    private readonly IBlockTransmitterCompletion? _callback;

    public interface IBlockTimeCallback
    {
        void BlockTime(long interval, bool realtime);
    }

    private readonly IBlockTimeCallback? blockTimeCallback;

    /// <summary>Have we received a completion acknowledgement from the other side (sendAborted or allReceived)?</summary>
    private bool _receivedSendCompletion;
    /// <summary>Was it an allReceived?</summary>
    private bool _receivedSendSuccess;
    /// <summary>Have we completed, i.e. called the callback?</summary>
    private bool _completed;
    /// <summary>Have we failed, e.g. due to PRB abort or disconnection?</summary>
    private bool _failed;

    private static int runningBlockTransmits;
    private static readonly object runningLock = new();

    private sealed class BlockSenderJob(BlockTransmitter bt) : IPrioRunnable
    {
        private const int STATE_IDLE = 0; // not running
        private const int STATE_RUNNING = 1; // currently running
        private const int STATE_WAITING = 2; // waiting for a scheduled delay
        private int state;
        private int count;

        public void Run()
        {
            if (Interlocked.CompareExchange(ref state, STATE_RUNNING, STATE_IDLE) != STATE_IDLE) return;
            try
            {
                while (Volatile.Read(ref state) == STATE_RUNNING)
                {
                    int packetNo;
                    BitArray copy;
                    lock (this)
                    {
                        if (bt._failed || bt._receivedSendCompletion || bt._completed) return;
                        // Wait for the PRB callback to tell us we have more packets.
                        if (bt._unsent.Count == 0) return;
                        packetNo = bt._unsent.First!.Value;
                        bt._unsent.RemoveFirst();
                        if (bt._sentPackets.BitAt(packetNo))
                        {
                            Logger.Error(this, "Already sent packet in run(): " + packetNo + " for " + this + " unsent is " + string.Join(", ", bt._unsent) + " sent is " + bt._sentPackets, new Exception("error"));
                            continue;
                        }
                        copy = bt._sentPackets.Copy();
                        bt._sentPackets.SetBit(packetNo, true);
                        // A random delay between the 30th and 31st, and the 31st and 32nd packets, at high HTL.
                        count++;
                        if (bt.IsHighHtl() && count >= Freenet.Node.Node.PACKETS_IN_BLOCK - 2)
                        {
                            Volatile.Write(ref state, STATE_WAITING);
                            long delayMillis = (long)(Random.Shared.NextDouble() * MAX_ARTIFICIAL_FINAL_PACKETS_DELAY);
                            bt._ticker.QueueTimedJob(new FastRunnable(Schedule), delayMillis);
                        }
                    }
                    if (!InnerRun(packetNo, copy)) return;
                }
            }
            finally
            {
                Interlocked.CompareExchange(ref state, STATE_IDLE, STATE_RUNNING);
            }
        }

        internal void Schedule()
        {
            Interlocked.CompareExchange(ref state, STATE_IDLE, STATE_WAITING);
            if (bt._failed || bt._receivedSendCompletion || bt._completed)
            {
                if (logMINOR)
                    Logger.Minor(this, "Not scheduling for " + bt._uid + " to " + bt._destination + " :" + (bt._failed ? "(failed) " : "") +
                        (bt._receivedSendCompletion ? "(receivedSendCompletion) " : "") + (bt._completed ? "(completed) " : ""));
                return;
            }
            bt._executor.Execute(this, "BlockTransmitter block sender for " + bt._uid + " to " + bt._destination);
        }

        /// <returns>True if there are more blocks to send.</returns>
        private bool InnerRun(int packetNo, BitArray copied)
        {
            try
            {
                Message msg = DMT.CreatePacketTransmit(bt._uid, packetNo, copied, bt._prb.GetPacket(packetNo), bt.realTime);
                var cb = new MyAsyncMessageCallback(bt);
                // Everything is throttled.
                MessageItem item = bt._destination.SendAsync(msg, cb, bt._ctr);
                lock (bt.itemsPending) bt.itemsPending.Add(item);
            }
            catch (NotConnectedException)
            {
                bt.OnDisconnect();
                return false;
            }
            catch (AbortedException e)
            {
                Logger.Normal(this, "Terminating send due to abort: " + e);
                // The PRB callback will deal with this.
                return false;
            }
            bool success = false;
            bool complete = false;
            lock (this)
            {
                if (bt._unsent.Count == 0 && bt.GetNumSent() == bt._prb._packets)
                {
                    // No unsent packets, no unreceived packets
                    bt.SendAllSentNotification();
                    if (!bt.MaybeAllSent() || !bt.MaybeComplete()) return false;
                    complete = true;
                    success = bt._receivedSendSuccess;
                }
            }
            if (complete)
            {
                bt.CallCallback(success);
                return false; // No more blocks to send.
            }
            return true;
        }

        public int GetPriority() => NativeThread.HIGH_PRIORITY;
    }

    public BlockTransmitter(MessageCore usm, ITicker ticker, IPeerContext destination, long uid, PartiallyReceivedBlock source, IByteCounter ctr,
        IReceiverAbortHandler abortHandler, IBlockTransmitterCompletion? callback, bool realTime, IBlockTimeCallback? blockTimes)
    {
        this.realTime = realTime;
        _ticker = ticker;
        _executor = _ticker.GetExecutor();
        _callback = callback;
        this.abortHandler = abortHandler;
        _usm = usm;
        _destination = destination;
        _uid = uid;
        _prb = source;
        _ctr = ctr ?? throw new NullReferenceException();
        _senderThread = new BlockSenderJob(this);
        PACKET_SIZE = DMT.PacketTransmitSize(_prb._packetSize, _prb._packets);
        try
        {
            _sentPackets = new BitArray(_prb.GetNumPackets());
        }
        catch (AbortedException)
        {
            Logger.Error(this, "Aborted during setup");
            // Will throw on running
        }
        blockTimeCallback = blockTimes;
        if (logMINOR) Logger.Minor(this, "Starting block transmit for " + uid + " to " + destination.ShortToString() + " realtime=" + realTime);
    }

    private IRunnable? timeoutJob;

    public void ScheduleTimeoutAfterBlockSends()
    {
        lock (_senderThread)
        {
            if (_receivedSendCompletion) return;
            if (timeoutJob != null) return;
            if (logMINOR) Logger.Minor(this, "Scheduling timeout on " + this);
            timeoutJob = new PrioRunnable(() =>
            {
                IFuture fail;
                lock (_senderThread)
                {
                    if (_completed) return;
                    bool hadSendCompletion = _receivedSendCompletion;
                    if (!_receivedSendCompletion)
                    {
                        _receivedSendCompletion = true;
                        _receivedSendSuccess = false;
                    }
                    // SEND_TIMEOUT (one minute) after all packets have been transmitted, terminate the send.
                    string abortReason;
                    if (_failed)
                    {
                        // Already failed, we were just waiting for the acknowledgement sendAborted.
                        if (!hadSendCompletion)
                        {
                            Logger.Warning(this, "Terminating send after failure on " + this);
                            abortReason = "Already failed and no acknowledgement";
                        }
                        else
                        {
                            if (logMINOR) Logger.Minor(this, "Trying to terminate send after timeout");
                            abortReason = "Already failed";
                        }
                    }
                    else
                    {
                        string timeString = TimeUtil.FormatTime(Java.CurrentTimeMillis() - timeAllSent, 2, true);
                        Logger.Warning(this, "Terminating send " + _uid + " to " + _destination + " from " + _destination.GetSocketHandler() + " as we haven't heard from receiver in " + timeString + '.');
                        abortReason = "Haven't heard from you (receiver) in " + timeString;
                    }
                    fail = MaybeFail(RetrievalException.RECEIVER_DIED, abortReason);
                }
                fail.Execute();
            }, NativeThread.NORM_PRIORITY);
            _ticker.QueueTimedJob(timeoutJob, "Timeout for " + this, SEND_TIMEOUT, false, false);
        }
    }

    /// <summary>
    /// True if everything has been sent and we are now just waiting for an acknowledgement or
    /// timeout from the other side. LOCKING: called with _senderThread held.
    /// </summary>
    public bool MaybeAllSent()
    {
        if (blockSendsPending == 0 && _unsent.Count == 0 && GetNumSent() == _prb._packets)
        {
            timeAllSent = Java.CurrentTimeMillis();
            if (logMINOR) Logger.Minor(this, "Sent all blocks, none unsent on " + this);
            _senderThread.Schedule();
            return true;
        }
        if (blockSendsPending == 0 && _failed)
        {
            timeAllSent = Java.CurrentTimeMillis();
            if (logMINOR) Logger.Minor(this, "Sent blocks and failed on " + this);
            return true;
        }
        if (logMINOR) Logger.Minor(this, "maybeAllSent: block sends pending = " + blockSendsPending + " unsent = " + _unsent.Count + " sent = " + GetNumSent() + " on " + this);
        return false;
    }

    /// <summary>
    /// Completes once, after MaybeAllSent() returned true and the other side acknowledged.
    /// LOCKING: called with _senderThread held. If true, the caller calls the callback outside the lock.
    /// </summary>
    public bool MaybeComplete()
    {
        if (!_receivedSendCompletion)
        {
            if (logMINOR) Logger.Minor(this, "maybeComplete() not completing because send not completed on " + this);
            // All the block sends have completed: wait for the other side to acknowledge, or time out.
            ScheduleTimeoutAfterBlockSends();
            return false;
        }
        if (_completed)
        {
            if (logMINOR) Logger.Minor(this, "maybeComplete() already completed on " + this);
            return false;
        }
        if (logMINOR) Logger.Minor(this, "maybeComplete() completing on " + this);
        _completed = true;
        DecRunningBlockTransmits();
        return true;
    }

    public interface IFuture
    {
        void Execute();
    }

    private sealed class Future(Action a) : IFuture
    {
        public void Execute() => a();
    }

    private static readonly IFuture nullFuture = new Future(() => { });

    /// <summary>
    /// Fails once, on a drastic failure (e.g. disconnection). LOCKING: called inside the
    /// _senderThread lock; the caller executes the returned future outside it.
    /// </summary>
    public IFuture MaybeFail(int reason, string description)
    {
        if (_completed)
        {
            if (logMINOR) Logger.Minor(this, "maybeFail() already completed on " + this);
            return nullFuture;
        }
        _failed = true;
        if (!_receivedSendCompletion)
        {
            // Don't time out until the transfer cancel has been acknowledged: needed to keep
            // track of how many transfers are really running, for load management.
            if (logMINOR) Logger.Minor(this, "maybeFail() waiting for acknowledgement on " + this);
            if (_sentSendAborted)
            {
                ScheduleTimeoutAfterBlockSends();
                return nullFuture; // Waiting for timeout.
            }
            _sentSendAborted = true;
            // Send the aborted, then wait.
            return new Future(() =>
            {
                try
                {
                    InnerSendAborted(reason, description);
                    ScheduleTimeoutAfterBlockSends();
                }
                catch (NotConnectedException)
                {
                    OnDisconnect();
                }
            });
        }
        if (blockSendsPending != 0)
        {
            if (logMINOR) Logger.Minor(this, "maybeFail() waiting for " + blockSendsPending + " block sends on " + this);
            if (_sentSendAborted) return nullFuture; // Wait for blockSendsPending to reach 0
            _sentSendAborted = true;
            // They sent us a cancel, but we still need to send them an ack or they will do a fatal timeout.
            return new Future(() =>
            {
                try
                {
                    InnerSendAborted(reason, description);
                }
                catch (NotConnectedException)
                {
                    OnDisconnect();
                }
            });
        }
        if (logMINOR) Logger.Minor(this, "maybeFail() completing on " + this);
        _completed = true;
        DecRunningBlockTransmits();
        bool sendAborted = _sentSendAborted;
        _sentSendAborted = true;
        return new Future(() =>
        {
            if (!sendAborted)
            {
                try
                {
                    InnerSendAborted(reason, description);
                }
                catch (NotConnectedException)
                {
                    OnDisconnect();
                }
            }
            CallCallback(false);
        });
    }

    public void InnerSendAborted(int reason, string desc) => _usm.Send(_destination, DMT.CreateSendAborted(_uid, reason, desc), _ctr);

    private void SendAllSentNotification()
    {
        try
        {
            _usm.Send(_destination, DMT.CreateAllSent(_uid, realTime), _ctr);
        }
        catch (NotConnectedException)
        {
            Logger.Normal(this, "disconnected for allSent()");
        }
    }

    public interface IReceiverAbortHandler
    {
        /// <summary>True to cancel the PRB and so cascade the cancel to the downstream transfer.</summary>
        bool OnAbort();
    }

    private sealed class ConstAbortHandler(bool value) : IReceiverAbortHandler
    {
        public bool OnAbort() => value;
    }

    public static readonly IReceiverAbortHandler ALWAYS_CASCADE = new ConstAbortHandler(true);
    public static readonly IReceiverAbortHandler NEVER_CASCADE = new ConstAbortHandler(false);

    public interface IBlockTransmitterCompletion
    {
        void BlockTransferFinished(bool success);
    }

    private PartiallyReceivedBlock.IPacketReceivedListener? myListener;

    private sealed class AllReceivedCallback(BlockTransmitter bt) : ISlowAsyncMessageFilterCallback
    {
        public void OnMatched(Message m)
        {
            if (logMINOR)
            {
                long transferTime = Java.CurrentTimeMillis() - bt.startTime;
                avgTimeTaken.Report(transferTime);
                Logger.Minor(this, "Block send took " + transferTime + " : average " + Java.DoubleToString(avgTimeTaken.CurrentValue()) + " on " + bt);
            }
            lock (bt._senderThread)
            {
                bt._receivedSendCompletion = true;
                bt._receivedSendSuccess = true;
                if (!bt.MaybeAllSent()) return;
                if (!bt.MaybeComplete()) return;
            }
            bt.CallCallback(true);
        }

        public bool ShouldTimeout()
        {
            // Completion is set on timeout as well as on receiving a message. We might want the
            // allReceived after setting _failed, so don't time out on that; _completed means everything is finished.
            lock (bt._senderThread) return bt._receivedSendCompletion || bt._completed;
        }

        public void OnTimeout() { }

        public void OnDisconnect(IPeerContext ctx) => bt.OnDisconnect();

        public void OnRestarted(IPeerContext ctx) => bt.OnDisconnect();

        public int GetPriority() => NativeThread.NORM_PRIORITY;
    }

    private sealed class SendAbortedCallback(BlockTransmitter bt) : ISlowAsyncMessageFilterCallback
    {
        public void OnMatched(Message msg)
        {
            if (!bt._prb.IsAborted() && bt.abortHandler.OnAbort())
                bt._prb.Abort(RetrievalException.CANCELLED_BY_RECEIVER, "Cascading cancel from receiver", true);
            IFuture fail;
            lock (bt._senderThread)
            {
                bt._receivedSendCompletion = true;
                bt._receivedSendSuccess = false;
                fail = bt.MaybeFail(msg.GetInt(DMT.REASON), msg.GetString(DMT.DESCRIPTION)!);
                if (logMINOR) Logger.Minor(this, "Transfer got sendAborted on " + bt);
            }
            fail.Execute();
            bt.CancelItemsPending();
        }

        public bool ShouldTimeout()
        {
            // Don't time out on _failed: we can set it, send sendAborted, then wait for the acknowledging sendAborted.
            lock (bt._senderThread) return bt._receivedSendCompletion || bt._completed;
        }

        public void OnTimeout() { }

        public void OnDisconnect(IPeerContext ctx) => bt.OnDisconnect();

        public void OnRestarted(IPeerContext ctx) => bt.OnDisconnect();

        public int GetPriority() => NativeThread.NORM_PRIORITY;
    }

    private void OnDisconnect()
    {
        Logger.Normal(this, "Terminating send " + _uid + " to " + _destination + " from " + _destination.GetSocketHandler() + " because node disconnected while waiting");
        // They disconnected, so we can't send them an abort.
        IFuture fail;
        lock (_senderThread)
        {
            _receivedSendCompletion = true; // effectively
            blockSendsPending = 0; // effectively
            _sentSendAborted = true; // effectively
            fail = MaybeFail(RetrievalException.SENDER_DISCONNECTED, "Sender disconnected");
        }
        fail.Execute();
        // Sometimes disconnect doesn't clear the message queue, so unqueue the messages.
        CancelItemsPending();
    }

    private void OnAborted(int reason, string? description)
    {
        if (logMINOR) Logger.Minor(this, "Aborting on " + this);
        IFuture fail;
        lock (_senderThread)
        {
            timeAllSent = -1;
            _failed = true;
            _senderThread.Schedule();
            fail = MaybeFail(reason, description!);
        }
        fail.Execute();
        CancelItemsPending();
    }

    private long startTime;

    private sealed class PacketListener(BlockTransmitter bt) : PartiallyReceivedBlock.IPacketReceivedListener
    {
        public void PacketReceived(int packetNo)
        {
            lock (bt._senderThread)
            {
                if (logMINOR) Logger.Minor(this, "Got packet " + packetNo + " for " + bt._uid + " to " + bt._destination);
                if (bt._unsent.Contains(packetNo))
                {
                    Logger.Error(this, "Already in unsent: " + packetNo + " for " + this + " unsent is " + string.Join(", ", bt._unsent), new Exception("error"));
                    return;
                }
                if (bt._sentPackets.BitAt(packetNo))
                {
                    Logger.Error(this, "Already sent packet in packetReceived: " + packetNo + " for " + this + " unsent is " + string.Join(", ", bt._unsent) + " sent is " + bt._sentPackets, new Exception("error"));
                    return;
                }
                bt._unsent.AddLast(packetNo);
                bt.timeAllSent = -1;
                bt._senderThread.Schedule();
            }
        }

        public void ReceiveAborted(int reason, string description) => bt.OnAborted(reason, description);
    }

    /// <summary>Sends the data, off-thread.</summary>
    public void SendAsync()
    {
        startTime = Java.CurrentTimeMillis();
        if (logMINOR) Logger.Minor(this, "Starting async send on " + this);
        IncRunningBlockTransmits();
        try
        {
            lock (_prb)
            {
                _unsent = _prb.AddListener(myListener = new PacketListener(this));
            }
            // If all 32 packets are ready, shuffle them to mix the order.
            if (IsHighHtl() && _unsent.Count == Freenet.Node.Node.PACKETS_IN_BLOCK)
            {
                int[] temp = _unsent.ToArray();
                _unsent.Clear();
                Random.Shared.Shuffle(temp);
                foreach (int i in temp) _unsent.AddLast(i);
            }
            _senderThread.Schedule();
            MessageFilter mfAllReceived = MessageFilter.Create().SetType(DMT.allReceived).SetField(DMT.UID, _uid).SetSource(_destination).SetNoTimeout();
            MessageFilter mfSendAborted = MessageFilter.Create().SetType(DMT.sendAborted).SetField(DMT.UID, _uid).SetSource(_destination).SetNoTimeout();
            try
            {
                _usm.AddAsyncFilter(mfAllReceived, new AllReceivedCallback(this), _ctr);
                _usm.AddAsyncFilter(mfSendAborted, new SendAbortedCallback(this), _ctr);
            }
            catch (DisconnectedException)
            {
                OnDisconnect();
            }
        }
        catch (AbortedException)
        {
            OnAborted(_prb._abortReason, _prb._abortDescription);
        }
    }

    private void CancelItemsPending()
    {
        MessageItem[] items;
        lock (itemsPending)
        {
            items = itemsPending.ToArray();
            itemsPending.Clear();
        }
        foreach (MessageItem item in items)
        {
            // Race condition, can happen
            if (!_destination.UnqueueMessage(item) && logMINOR) Logger.Minor(this, "Message not queued ?!?!?!? on " + this + " : " + item);
        }
    }

    internal long timeLastBlockSendCompleted = -1;

    private static void IncRunningBlockTransmits()
    {
        lock (runningLock)
        {
            runningBlockTransmits++;
            if (logMINOR) Logger.Minor(typeof(BlockTransmitter), "Started a block transmit, running: " + runningBlockTransmits);
        }
    }

    private static void DecRunningBlockTransmits()
    {
        lock (runningLock)
        {
            runningBlockTransmits--;
            if (logMINOR) Logger.Minor(typeof(BlockTransmitter), "Finished a block transmit, running: " + runningBlockTransmits);
        }
    }

    private void Cleanup()
    {
        // The filters time out through ShouldTimeout().
        if (myListener != null) _prb.RemoveListener(myListener);
    }

    private sealed class MyAsyncMessageCallback : IAsyncMessageCallback
    {
        private readonly BlockTransmitter bt;
        private bool completed;

        internal MyAsyncMessageCallback(BlockTransmitter bt)
        {
            this.bt = bt;
            lock (bt._senderThread) bt.blockSendsPending++;
        }

        public void Sent()
        {
            if (logMINOR) Logger.Minor(this, "Sent block on " + bt);
            // Wait for acknowledged
        }

        public void Acknowledged() => Complete(false);

        public void Disconnected() => Complete(true);

        public void FatalError() => Complete(true);

        private void Complete(bool failed)
        {
            if (logMINOR) Logger.Minor(this, "Completed send on a block for " + bt);
            bool success = false;
            long now = Java.CurrentTimeMillis();
            bool callCallback = false;
            long delta = -1;
            lock (bt._senderThread)
            {
                if (completed) return;
                completed = true;
                if (bt.lastSentPacket > 0)
                {
                    delta = now - bt.lastSentPacket;
                    long threshold = bt.realTime ? BlockReceiver.RECEIPT_TIMEOUT_REALTIME : BlockReceiver.RECEIPT_TIMEOUT_BULK;
                    string msg = "Time between packets on " + bt + " : " + TimeUtil.FormatTime(delta, 2, true) + " ( " + delta + "ms) realtime=" + (bt.realTime ? "true" : "false");
                    if (delta > threshold) Logger.Warning(this, msg);
                    else if (delta > threshold / 5) Logger.Normal(this, msg);
                    else if (logMINOR) Logger.Minor(this, msg);
                }
                bt.lastSentPacket = now;
                bt.blockSendsPending--;
                if (logMINOR) Logger.Minor(this, "Pending: " + bt.blockSendsPending);
                if (bt.MaybeAllSent() && bt.MaybeComplete())
                {
                    callCallback = true;
                    success = bt._receivedSendSuccess;
                }
            }
            // Everything is throttled, but payload is not reported.
            if (!failed) bt._ctr.SentPayload(bt.PACKET_SIZE);
            if (callCallback) bt.CallCallback(success);
            if (delta > 0) bt.blockTimeCallback?.BlockTime(delta, bt.realTime);
        }
    }

    private int blockSendsPending;
    private long lastSentPacket = -1;
    private static readonly IRunningAverage avgTimeTaken = new TrivialRunningAverage();

    /// <summary>LOCKING: called with _senderThread held.</summary>
    private int GetNumSent()
    {
        int ret = 0;
        for (int x = 0; x < _sentPackets.GetSize(); x++)
            if (_sentPackets.BitAt(x)) ret++;
        return ret;
    }

    public void CallCallback(bool success)
    {
        if (_callback != null)
        {
            _executor.Execute(new Runnable(() =>
            {
                try
                {
                    _callback.BlockTransferFinished(success);
                }
                finally
                {
                    Cleanup();
                }
            }), "BlockTransmitter completion callback for " + this);
        }
        else
        {
            Cleanup();
        }
    }

    public IPeerContext GetDestination() => _destination;

    public override string ToString() => "BlockTransmitter for " + _uid + " to " + _destination.ShortToString();

    public static int GetRunningSends()
    {
        lock (runningLock) return runningBlockTransmits;
    }

    private bool IsHighHtl() => _ctr is IHighHtlAware h && h.IsHighHtl();
}
