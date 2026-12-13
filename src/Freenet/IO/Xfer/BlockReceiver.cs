using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using BitArray = Freenet.Support.BitArray;
using Buffer = Freenet.Support.Buffer;

namespace Freenet.IO.Xfer;

/// <summary>
/// Receives a block (packetTransmit messages) from a peer into a PartiallyReceivedBlock. The
/// receiver can cancel the transfer, which may propagate back to the originator.
/// </summary>
public class BlockReceiver : IAsyncMessageFilterCallback
{
    private static volatile bool logMINOR;

    static BlockReceiver()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(BlockReceiver))));
    }

    public interface IBlockReceiverTimeoutHandler
    {
        /// <summary>
        /// Called after a block times out. Once it returns, we cancel the PRB and wait for a cancel
        /// message or the second timeout: if the problem is on the sending node we get both, if it
        /// is upstream only the first.
        /// </summary>
        void OnFirstTimeout();

        /// <summary>
        /// The second timeout: the node sending the data caused the problem, and we don't know
        /// whether it thinks the transfer is still running.
        /// </summary>
        void OnFatalTimeout(IPeerContext source);
    }

    private sealed class NullTimeoutHandler : IBlockReceiverTimeoutHandler
    {
        public void OnFirstTimeout() { }
        public void OnFatalTimeout(IPeerContext source) { }
    }

    /// <summary>Must be less than 60 seconds, because BlockTransmitter times out after not hearing from us for 60 seconds.</summary>
    public readonly long RECEIPT_TIMEOUT;
    public static readonly long RECEIPT_TIMEOUT_REALTIME = 10 * 1000L;
    public static readonly long RECEIPT_TIMEOUT_BULK = 30 * 1000L;
    public readonly long MAX_ROUND_TRIP_TIME;
    public const int MAX_CONSECUTIVE_MISSING_PACKET_REPORTS = 4;
    public const int MAX_SEND_INTERVAL = 500;
    public static readonly long CLEANUP_TIMEOUT = 5 * 1000L;
    /// <summary>After 15 seconds, the receive is overdue and will cause backoff.</summary>
    public static readonly long TOO_LONG_TIMEOUT = 15 * 1000L;
    /// <summary>sendAborted is not sent at the realtime/bulk priority; most of the two stage timeouts use 60 seconds.</summary>
    public static readonly long ACK_TRANSFER_FAILED_TIMEOUT = 60 * 1000L;

    internal readonly PartiallyReceivedBlock _prb;
    internal readonly IPeerContext _sender;
    internal readonly long _uid;
    internal readonly MessageCore _usm;
    internal readonly IByteCounter? _ctr;
    internal readonly ITicker _ticker;
    internal bool sentAborted;
    private MessageFilter? discardFilter;
    private long discardEndTime;
    private bool senderAborted;
    private readonly bool _realTime;
    private readonly IBlockReceiverTimeoutHandler _timeoutHandler;
    private readonly bool completeAfterAckedAllReceived;
    private readonly IAsyncMessageFilterCallback notificationWaiter;

    /// <param name="completeAfterAckedAllReceived">
    /// If true, completion is called only after the allReceived message is acknowledged. Handlers
    /// usually want to complete early (so the slot can be reused by the other side); senders want
    /// to complete late (so they don't reuse the slot before the handler has completed).
    /// </param>
    public BlockReceiver(MessageCore usm, IPeerContext sender, long uid, PartiallyReceivedBlock prb, IByteCounter? ctr, ITicker ticker, bool doTooLong, bool realTime,
        IBlockReceiverTimeoutHandler? timeoutHandler, bool completeAfterAckedAllReceived)
    {
        _timeoutHandler = timeoutHandler ?? new NullTimeoutHandler();
        _sender = sender;
        _prb = prb;
        _uid = uid;
        _usm = usm;
        _ctr = ctr;
        _ticker = ticker;
        _realTime = realTime;
        this.completeAfterAckedAllReceived = completeAfterAckedAllReceived;
        RECEIPT_TIMEOUT = _realTime ? RECEIPT_TIMEOUT_REALTIME : RECEIPT_TIMEOUT_BULK;
        MAX_ROUND_TRIP_TIME = RECEIPT_TIMEOUT;
        notificationWaiter = new NotificationWaiter(this);
    }

    private void SendAborted(int reason, string? desc)
    {
        lock (this)
        {
            if (sentAborted) return;
            sentAborted = true;
        }
        _usm.Send(_sender, DMT.CreateSendAborted(_uid, reason, desc!), _ctr);
    }

    public interface IBlockReceiverCompletion
    {
        void BlockReceived(byte[] buf);

        void BlockReceiveFailed(RetrievalException e);
    }

    private IBlockReceiverCompletion callback = null!;
    private long startTime;

    /// <summary>
    /// Check for duplicate packets from the sender. Stops malicious or broken nodes from trickling
    /// transfers forever by sending the same packets over and over.
    /// </summary>
    internal const bool CHECK_DUPES = true;

    private bool gotAllSent;

    private sealed class NotificationWaiter(BlockReceiver br) : ISlowAsyncMessageFilterCallback
    {
        public void OnMatched(Message m1)
        {
            if (logMINOR) Logger.Minor(this, "Received " + m1);
            if (m1 != null && m1.GetSpec().Equals(DMT.sendAborted))
            {
                string desc = m1.GetString(DMT.DESCRIPTION)!;
                if (!desc.Contains("Upstream")) desc = "Upstream transmit error: " + desc;
                br._prb.Abort(m1.GetInt(DMT.REASON), desc, false);
                lock (br) br.senderAborted = true;
                br.Complete(m1.GetInt(DMT.REASON), desc);
                return;
            }
            bool truncateTimeout = false;
            if (m1 != null && m1.GetSpec().Equals(DMT.packetTransmit))
            {
                int packetNo = m1.GetInt(DMT.PACKET_NO);
                var sent = (BitArray)m1.GetObject(DMT.SENT)!;
                var data = (Buffer)m1.GetObject(DMT.DATA)!;
                int missing = 0;
                try
                {
                    lock (br)
                    {
                        if (br.completed) return;
                    }
                    if (CHECK_DUPES && br._prb.IsReceived(packetNo))
                    {
                        // The transmitter sent the same packet twice?
                        Logger.Error(this, "Already received the packet - DoS??? on " + this + " uid " + br._uid + " from " + br._sender);
                        // Does not extend timeouts.
                        truncateTimeout = true;
                    }
                    else
                    {
                        br._prb.AddPacket(packetNo, data);
                        if (logMINOR)
                        {
                            lock (br)
                            {
                                long interval = Java.CurrentTimeMillis() - br.timeStartedWaiting;
                                Logger.Minor(this, "Packet interval: " + interval + " = " + TimeUtil.FormatTime(interval, 2, true) + " from " + br._sender);
                            }
                        }
                        // Check that we have what the sender thinks we have
                        for (int x = 0; x < sent.GetSize(); x++)
                            if (sent.BitAt(x) && !br._prb.IsReceived(x)) missing++;
                        if (logMINOR && missing != 0) Logger.Minor(this, "Packets which the sender says it has sent but we have not received: " + missing);
                    }
                }
                catch (AbortedException e)
                {
                    Logger.Error(this, "Caught in receive - probably a bug as receive sets it: " + e, e);
                    br.Complete(RetrievalException.UNKNOWN, "Aborted?");
                    return;
                }
            }
            else if (m1 != null && m1.GetSpec().Equals(DMT.allSent))
            {
                lock (br)
                {
                    if (br.completed) return;
                    // Multiple allSent's don't extend the timeouts.
                    if (br.gotAllSent) truncateTimeout = true;
                    br.gotAllSent = true;
                }
            }
            try
            {
                if (br._prb.AllReceived())
                {
                    try
                    {
                        Message m = DMT.CreateAllReceived(br._uid);
                        if (br.completeAfterAckedAllReceived)
                        {
                            try
                            {
                                // FIXME layer violation; make asynchronous
                                ((PeerNode)br._sender).SendSync(m, br._ctr, br._realTime);
                            }
                            catch (SyncSendWaitedTooLongException)
                            {
                                // Complete anyway.
                            }
                        }
                        else
                        {
                            br._usm.Send(br._sender, m, br._ctr);
                        }
                        br.discardEndTime = Java.CurrentTimeMillis() + CLEANUP_TIMEOUT;
                        br.discardFilter = br.RelevantMessages(CLEANUP_TIMEOUT);
                        br.MaybeResetDiscardFilter();
                    }
                    catch (NotConnectedException)
                    {
                        // Ignore, we've got it.
                        if (logMINOR) Logger.Minor(this, "Got data but can't send allReceived to " + br._sender + " as is disconnected");
                    }
                    long transferTime = Java.CurrentTimeMillis() - br.startTime;
                    if (logMINOR)
                    {
                        avgTimeTaken.Report(transferTime);
                        Logger.Minor(this, "Block transfer took " + transferTime + "ms - average is " + Java.DoubleToString(avgTimeTaken.CurrentValue()));
                    }
                    br.Complete(br._prb.GetBlock());
                    return;
                }
            }
            catch (AbortedException e1)
            {
                Logger.Error(this, "Caught in receive - probably a bug as receive sets it: " + e1, e1);
                br.Complete(RetrievalException.UNKNOWN, "Aborted?");
                return;
            }
            try
            {
                // Even if timeout <= 0, we still add the filter, to receive any messages that are already buffered.
                br.WaitNotification(truncateTimeout);
            }
            catch (DisconnectedException)
            {
                OnDisconnect(null!);
            }
        }

        public bool ShouldTimeout() => br.completed;

        public void OnTimeout()
        {
            lock (this)
            {
                if (br.completed) return;
            }
            try
            {
                if (br._prb.AllReceived()) return;
                br._prb.Abort(RetrievalException.SENDER_DIED, "Sender unresponsive to resend requests", false);
                br.Complete(RetrievalException.SENDER_DIED, "Sender unresponsive to resend requests");
                br._timeoutHandler.OnFirstTimeout();
                // If upstream caused the problem, the sender will itself time out and tell us, so wait.
                // For load management both sides must agree on the number of transfers, so we don't
                // complete until the other side has acknowledged that the transfer has been cancelled.
                MessageFilter mfSendAborted = MessageFilter.Create().SetTimeout(ACK_TRANSFER_FAILED_TIMEOUT).SetType(DMT.sendAborted).SetField(DMT.UID, br._uid).SetSource(br._sender);
                try
                {
                    br._usm.AddAsyncFilter(mfSendAborted, new AckWaiter(br), br._ctr);
                }
                catch (DisconnectedException)
                {
                    // Ignore
                }
            }
            catch (AbortedException e)
            {
                Logger.Error(this, "Caught in receive - probably a bug as receive sets it: " + e, e);
                br.Complete(RetrievalException.UNKNOWN, "Aborted?");
            }
        }

        public void OnDisconnect(IPeerContext ctx) =>
            br.Complete(RetrievalException.SENDER_DISCONNECTED, RetrievalException.GetErrString(RetrievalException.SENDER_DISCONNECTED));

        public void OnRestarted(IPeerContext ctx) =>
            br.Complete(RetrievalException.SENDER_DISCONNECTED, RetrievalException.GetErrString(RetrievalException.SENDER_DISCONNECTED));

        public int GetPriority() => NativeThread.NORM_PRIORITY;
    }

    private sealed class AckWaiter(BlockReceiver br) : ISlowAsyncMessageFilterCallback
    {
        public void OnMatched(Message m)
        {
            if (logMINOR) Logger.Minor(this, "Transfer cancel acknowledged");
        }

        public bool ShouldTimeout() => false;

        public void OnTimeout()
        {
            Logger.Error(this, "Other side did not acknowlege transfer failure on " + br);
            br._timeoutHandler.OnFatalTimeout(br._sender);
        }

        public void OnDisconnect(IPeerContext ctx) { }

        public void OnRestarted(IPeerContext ctx) { }

        public int GetPriority() => NativeThread.NORM_PRIORITY;
    }

    private volatile bool completed;

    private void Complete(int reason, string description)
    {
        lock (this)
        {
            if (completed)
            {
                if (logMINOR) Logger.Minor(this, "Already completed");
                return;
            }
            completed = true;
        }
        if (logMINOR) Logger.Minor(this, "Transfer failed: (" + (_realTime ? "realtime" : "bulk") + ") " + reason + " : " + description + " on " + _uid + " from " + _sender);
        _prb.RemoveListener(myListener!);
        byte[]? block = _prb.Abort(reason, description, false);
        if (block == null)
        {
            // Expected. Send the abort whether we have received one or not: if we are cancelling, the
            // sender must stop sending; if the sender told us to, we acknowledge it.
            try
            {
                SendAborted(_prb._abortReason, _prb._abortDescription);
            }
            catch (NotConnectedException)
            {
                // Ignore at this point.
            }
            callback.BlockReceiveFailed(new RetrievalException(reason, description));
        }
        else
        {
            Logger.Error(this, "Succeeded in complete(" + reason + "," + description + ") on " + this, new Exception("error"));
            callback.BlockReceived(block);
        }
        DecRunningBlockReceives();
    }

    private void Complete(byte[] ret)
    {
        lock (this)
        {
            if (completed)
            {
                if (logMINOR) Logger.Minor(this, "Already completed");
                return;
            }
            completed = true;
        }
        _prb.RemoveListener(myListener!);
        callback.BlockReceived(ret);
        DecRunningBlockReceives();
    }

    private long timeStartedWaiting = -1;

    private void WaitNotification(bool truncateTimeout)
    {
        long timeout;
        long now = Java.CurrentTimeMillis();
        lock (this)
        {
            if (truncateTimeout)
            {
                timeout = (int)Math.Min(timeStartedWaiting + RECEIPT_TIMEOUT - now, RECEIPT_TIMEOUT);
            }
            else
            {
                timeStartedWaiting = now;
                timeout = RECEIPT_TIMEOUT;
            }
        }
        _usm.AddAsyncFilter(RelevantMessages(timeout), notificationWaiter, _ctr);
    }

    private MessageFilter RelevantMessages(long timeout)
    {
        MessageFilter mfPacketTransmit = MessageFilter.Create().SetTimeout(timeout).SetType(DMT.packetTransmit).SetField(DMT.UID, _uid).SetSource(_sender);
        MessageFilter mfAllSent = MessageFilter.Create().SetTimeout(timeout).SetType(DMT.allSent).SetField(DMT.UID, _uid).SetSource(_sender);
        MessageFilter mfSendAborted = MessageFilter.Create().SetTimeout(timeout).SetType(DMT.sendAborted).SetField(DMT.UID, _uid).SetSource(_sender);
        return mfSendAborted.Or(mfAllSent.Or(mfPacketTransmit));
    }

    private PartiallyReceivedBlock.IPacketReceivedListener? myListener;

    private sealed class AbortListener(BlockReceiver br) : PartiallyReceivedBlock.IPacketReceivedListener
    {
        public void PacketReceived(int packetNo) { }

        public void ReceiveAborted(int reason, string description) => br.Complete(reason, description);
    }

    public void Receive(IBlockReceiverCompletion callback)
    {
        startTime = Java.CurrentTimeMillis();
        this.callback = callback;
        lock (_prb)
        {
            try
            {
                _prb.AddListener(myListener = new AbortListener(this));
            }
            catch (AbortedException)
            {
                try
                {
                    callback.BlockReceived(_prb.GetBlock());
                    return;
                }
                catch (AbortedException) { }
                callback.BlockReceiveFailed(new RetrievalException(_prb._abortReason, _prb._abortDescription));
                return;
            }
        }
        IncRunningBlockReceives();
        try
        {
            WaitNotification(false);
        }
        catch (DisconnectedException)
        {
            var retrievalException = new RetrievalException(RetrievalException.SENDER_DISCONNECTED);
            // Kind of cancelled locally; it shouldn't count towards the stats anyway.
            _prb.Abort(retrievalException.GetReason(), retrievalException.ToString(), true);
            callback.BlockReceiveFailed(retrievalException);
            DecRunningBlockReceives();
        }
        catch
        {
            DecRunningBlockReceives();
            throw;
        }
    }

    private static readonly IRunningAverage avgTimeTaken = new TrivialRunningAverage();

    private void MaybeResetDiscardFilter()
    {
        long timeleft = discardEndTime - Java.CurrentTimeMillis();
        if (timeleft <= 0) return;
        try
        {
            discardFilter!.SetTimeout((int)timeleft);
            _usm.AddAsyncFilter(discardFilter, this, _ctr);
        }
        catch (DisconnectedException)
        {
            // ignore
        }
    }

    /// <summary>
    /// Discards leftover messages, usually packetTransmit and allSent: allSent is common, as
    /// Receive() usually finishes as soon as all packets are in.
    /// </summary>
    public void OnMatched(Message m)
    {
        if (logMINOR) Logger.Minor(this, "discarding message post-receive: " + m);
        MaybeResetDiscardFilter();
    }

    public bool ShouldTimeout() => false;

    public void OnTimeout() { }

    public void OnDisconnect(IPeerContext ctx) { }

    public void OnRestarted(IPeerContext ctx) { }

    public bool SenderAborted()
    {
        lock (this) return senderAborted;
    }

    private static int runningBlockReceives;
    private static readonly object runningLock = new();

    private void IncRunningBlockReceives()
    {
        if (logMINOR) Logger.Minor(this, "Starting block receive " + _uid);
        lock (runningLock)
        {
            runningBlockReceives++;
            if (logMINOR) Logger.Minor(typeof(BlockTransmitter), "Started a block receive, running: " + runningBlockReceives);
        }
    }

    private void DecRunningBlockReceives()
    {
        if (logMINOR) Logger.Minor(this, "Stopping block receive " + _uid);
        lock (runningLock)
        {
            runningBlockReceives--;
            if (logMINOR) Logger.Minor(typeof(BlockTransmitter), "Finished a block receive, running: " + runningBlockReceives);
        }
    }

    public static int GetRunningReceives()
    {
        lock (runningLock) return runningBlockReceives;
    }

    public override string ToString() => Atomic.ObjectToString(this) + ":" + _uid + ":" + _sender.ShortToString();
}
