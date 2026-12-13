using Freenet.Compat;
using Freenet.Node;
using Freenet.Support;
using MATCHED = Freenet.IO.Comm.MessageFilter.MATCHED;

namespace Freenet.IO.Comm;

/// <summary>
/// Matches incoming messages against waiting filters, passes unmatched ones to the dispatcher, and
/// keeps the unclaimed ones for a while in case a filter for them is added soon.
/// </summary>
public class MessageCore
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static MessageCore()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(MessageCore));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(MessageCore));
        }));
    }

    private IDispatcher? _dispatcher;
    private readonly IExecutor _executor;
    /// <summary>_filters serves as the lock for both lists.</summary>
    private readonly LinkedList<MessageFilter> _filters = new();
    private readonly LinkedList<Message> _unclaimed = new();
    private const int MAX_UNMATCHED_FIFO_SIZE = 50000;
    private static readonly long MAX_UNCLAIMED_FIFO_ITEM_LIFETIME = 10 * 60 * 1000L;
    private static readonly long MAX_FILTER_REMOVE_TIME = 10 * 1000L;
    private static readonly long MIN_FILTER_REMOVE_TIME = 1000L;
    private long startedTime;

    public long GetStartedTime()
    {
        lock (this) return startedTime;
    }

    public MessageCore(IExecutor executor)
    {
        _executor = executor;
    }

    /// <summary>Decodes a packet from a peer. Can be called by IIncomingPacketFilters.</summary>
    public Message? DecodeSingleMessage(byte[] data, int offset, int length, IPeerContext peer, int overhead)
    {
        try
        {
            return Message.DecodeMessageFromPacket(data, offset, length, peer, overhead);
        }
        catch (Exception t)
        {
            Logger.Error(this, "Could not decode packet: " + t, t);
            return null;
        }
    }

    public void Start(ITicker ticker)
    {
        lock (this) startedTime = Java.CurrentTimeMillis();
        ticker.QueueTimedJob(new FilterRemover(this, ticker), MIN_FILTER_REMOVE_TIME);
    }

    private sealed class FilterRemover(MessageCore core, ITicker ticker) : IRunnable
    {
        public void Run()
        {
            long now = Java.CurrentTimeMillis();
            long nextRun = now + MAX_FILTER_REMOVE_TIME;
            try
            {
                nextRun = core.RemoveTimedOutFilters(nextRun);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Failed to remove timed out filters: " + t, t);
            }
            finally
            {
                ticker.QueueTimedJob(this, Math.Max(MIN_FILTER_REMOVE_TIME, nextRun - Java.CurrentTimeMillis()));
            }
        }
    }

    /// <summary>Removes timed out filters; returns the earliest timeout of a remaining filter with a callback.</summary>
    internal long RemoveTimedOutFilters(long nextTimeout)
    {
        // Extra millisecond to give WaitFor() a chance to remove the filter.
        long tStart = Java.CurrentTimeMillis() + 1;
        if (logMINOR) Logger.Minor(this, "Removing timed out filters");
        HashSet<MessageFilter>? timedOutFilters = null;
        lock (_filters)
        {
            for (LinkedListNode<MessageFilter>? node = _filters.First; node != null;)
            {
                LinkedListNode<MessageFilter>? next = node.Next;
                MessageFilter f = node.Value;
                if (f.TimedOut(tStart))
                {
                    if (logMINOR) Logger.Minor(this, "Removing " + f);
                    _filters.Remove(node);
                    timedOutFilters ??= [];
                    if (!timedOutFilters.Add(f)) Logger.Error(this, "Filter " + f + " is in filter list twice!");
                    if (logMINOR)
                    {
                        foreach (Message m in _unclaimed)
                        {
                            if (f.Match(m, true, tStart) == MATCHED.MATCHED)
                            {
                                // Don't match it: we timed out; two-level timeouts etc may want it for the next filter.
                                Logger.Error(this, "Timed out but should have matched in _unclaimed: " + m + " for " + f);
                                break;
                            }
                        }
                    }
                }
                else if (f.HasCallback() && nextTimeout > f.GetTimeout())
                {
                    nextTimeout = f.GetTimeout();
                }
                // Don't stop at the first live filter: some may be timed out by their callbacks.
                node = next;
            }
        }
        if (timedOutFilters != null)
        {
            foreach (MessageFilter f in timedOutFilters)
            {
                f.SetMessage(null);
                f.OnTimedOut(_executor);
            }
        }
        long tEnd = Java.CurrentTimeMillis();
        if (tEnd - tStart > 50)
        {
            if (tEnd - tStart > 3000) Logger.Error(this, "removeTimedOutFilters took " + (tEnd - tStart) + "ms");
            else if (logMINOR) Logger.Minor(this, "removeTimedOutFilters took " + (tEnd - tStart) + "ms");
        }
        return nextTimeout;
    }

    // Scans the filters for a match; collects and removes timed out ones. Caller holds _filters.
    private MessageFilter? ScanFilters(Message m, long tStart, bool removePreMatched, ref List<MessageFilter>? timedOut)
    {
        for (LinkedListNode<MessageFilter>? node = _filters.First; node != null;)
        {
            LinkedListNode<MessageFilter>? next = node.Next;
            MessageFilter f = node.Value;
            if (removePreMatched && f.Matched())
            {
                Logger.Error(this, "removed pre-matched message filter found in _filters: " + f);
                _filters.Remove(node);
                node = next;
                continue;
            }
            MATCHED status = f.Match(m, false, tStart);
            if (status == MATCHED.TIMED_OUT || status == MATCHED.TIMED_OUT_AND_MATCHED)
            {
                timedOut ??= [];
                timedOut.Add(f);
                _filters.Remove(node);
            }
            else if (status == MATCHED.MATCHED)
            {
                _filters.Remove(node);
                // SetMessage() inside the lock, so that WaitFor() sees it even if it times out.
                f.SetMessage(m);
                return f; // Only one match permitted per message
            }
            else if (logDEBUG)
            {
                Logger.Minor(this, "Did not match " + f);
            }
            node = next;
        }
        return null;
    }

    /// <summary>Dispatches a message to a waiting filter, or to the dispatcher if none match.</summary>
    public void CheckFilters(Message m, IPacketSocketHandler? from)
    {
        long tStart = Java.CurrentTimeMillis();
        if (logMINOR) Logger.Minor(this, "checkFilters: " + m + " from " + m.GetSource());
        if (m.GetSource() is PeerNode pn) pn.AddToLocalNodeReceivedMessagesFromStatistic(m);
        bool matched = false;
        if (logMINOR && !m.GetSpec().Equals(DMT.packetTransmit))
            Logger.Minor(this, "" + (Java.CurrentTimeMillis() % 60000) + ' ' + from + " <- " + m.GetSource() + " : " + m);
        MessageFilter? match;
        List<MessageFilter>? timedOut = null;
        lock (_filters)
        {
            match = ScanFilters(m, tStart, true, ref timedOut);
            if (match != null)
            {
                matched = true;
                if (logMINOR) Logger.Minor(this, "Matched (1): " + match);
            }
        }
        if (timedOut != null)
        {
            foreach (MessageFilter f in timedOut)
            {
                if (logMINOR) Logger.Minor(this, "Timed out " + f);
                f.SetMessage(null);
                f.OnTimedOut(_executor);
            }
        }
        match?.OnMatched(_executor);
        // Feed unmatched messages to the dispatcher
        if (!matched && _dispatcher != null)
        {
            try
            {
                if (logMINOR) Logger.Minor(this, "Feeding to dispatcher: " + m);
                matched = _dispatcher.HandleMessage(m);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Dispatcher threw " + t, t);
            }
        }
        timedOut?.Clear();
        // Keep the last few unclaimed messages in case the intended receiver isn't receiving yet.
        if (!matched)
        {
            if (logMINOR) Logger.Minor(this, "Unclaimed: " + m);
            // Rechecking the filters and adding to _unclaimed must be atomic, or a filter added while
            // the dispatcher was running could miss the message and time out.
            match = null;
            lock (_filters)
            {
                if (logMINOR) Logger.Minor(this, "Rechecking filters and adding message");
                match = ScanFilters(m, tStart, false, ref timedOut);
                if (match != null)
                {
                    matched = true;
                    if (logMINOR) Logger.Minor(this, "Matched (2): " + match);
                }
                else
                {
                    while (_unclaimed.Count > MAX_UNMATCHED_FIFO_SIZE)
                    {
                        Message removed = _unclaimed.First!.Value;
                        _unclaimed.RemoveFirst();
                        long messageLifeTime = Java.CurrentTimeMillis() - removed.localInstantiationTime;
                        if (removed.GetSource() is PeerNode)
                            Logger.Normal(this, "Dropping unclaimed from " + removed.GetSource()!.GetPeer() + ", lived " + TimeUtil.FormatTime(messageLifeTime, 2, true) + " (quantity)" + ": " + removed);
                        else
                            Logger.Normal(this, "Dropping unclaimed, lived " + TimeUtil.FormatTime(messageLifeTime, 2, true) + " (quantity)" + ": " + removed);
                    }
                    _unclaimed.AddLast(m);
                    if (logMINOR) Logger.Minor(this, "Done");
                }
            }
            match?.OnMatched(_executor);
            if (timedOut != null)
            {
                foreach (MessageFilter f in timedOut)
                {
                    f.SetMessage(null);
                    f.OnTimedOut(_executor);
                }
            }
        }
        long dT = Java.CurrentTimeMillis() - tStart;
        if (dT > 50)
        {
            if (dT > 3000) Logger.Error(this, "checkFilters took " + dT + "ms with unclaimedFIFOSize of " + _unclaimed.Count + " for matched: " + matched);
            else if (logMINOR) Logger.Minor(this, "checkFilters took " + dT + "ms with unclaimedFIFOSize of " + _unclaimed.Count + " for matched: " + matched);
        }
    }

    private List<MessageFilter>? RemoveMatching(Func<MessageFilter, bool> pred)
    {
        List<MessageFilter>? dropped = null;
        lock (_filters)
        {
            for (LinkedListNode<MessageFilter>? node = _filters.First; node != null;)
            {
                LinkedListNode<MessageFilter>? next = node.Next;
                if (pred(node.Value))
                {
                    dropped ??= [];
                    dropped.Add(node.Value);
                    _filters.Remove(node);
                }
                node = next;
            }
        }
        return dropped;
    }

    /// <summary>The packet filter calls this when a node is disconnected.</summary>
    public void OnDisconnect(IPeerContext ctx)
    {
        List<MessageFilter>? droppedFilters = RemoveMatching(f => f.MatchesDroppedConnection(ctx));
        if (droppedFilters == null) return;
        foreach (MessageFilter mf in droppedFilters) mf.OnDroppedConnection(ctx, _executor);
    }

    /// <summary>The packet filter calls this when a node connects with a new boot ID.</summary>
    public void OnRestart(IPeerContext ctx)
    {
        List<MessageFilter>? droppedFilters = RemoveMatching(f => f.MatchesRestartedConnection(ctx));
        if (droppedFilters == null) return;
        foreach (MessageFilter mf in droppedFilters) mf.OnRestartedConnection(ctx, _executor);
    }

    // Looks for a match in _unclaimed, dropping messages that are too old. Caller holds _filters.
    private Message? MatchUnclaimed(MessageFilter filter, long matchTime, long now)
    {
        long messageDropTime = now - MAX_UNCLAIMED_FIFO_ITEM_LIFETIME;
        if (logMINOR) Logger.Minor(this, "Checking _unclaimed");
        for (LinkedListNode<Message>? node = _unclaimed.First; node != null;)
        {
            LinkedListNode<Message>? next = node.Next;
            Message m = node.Value;
            // These messages have already arrived, so we can match against them even if we are timed out.
            if (filter.Match(m, true, matchTime) == MATCHED.MATCHED)
            {
                _unclaimed.Remove(node);
                if (logMINOR) Logger.Minor(this, "Matching from _unclaimed");
                return m;
            }
            if (m.localInstantiationTime < messageDropTime)
            {
                _unclaimed.Remove(node);
                long messageLifeTime = now - m.localInstantiationTime;
                if (m.GetSource() is PeerNode)
                    Logger.Normal(this, "Dropping unclaimed from " + m.GetSource()!.GetPeer() + ", lived " + TimeUtil.FormatTime(messageLifeTime, 2, true) + " (age)" + ": " + m);
                else
                    Logger.Normal(this, "Dropping unclaimed, lived " + TimeUtil.FormatTime(messageLifeTime, 2, true) + " (age)" + ": " + m);
            }
            node = next;
        }
        return null;
    }

    // Inserts the filter into the list in order of timeout. Caller holds _filters.
    private void InsertFilter(MessageFilter filter)
    {
        long timeout = filter.GetTimeout();
        for (LinkedListNode<MessageFilter>? node = _filters.First; node != null; node = node.Next)
        {
            if (node.Value.GetTimeout() > timeout)
            {
                _filters.AddBefore(node, filter);
                if (logMINOR) Logger.Minor(this, "Added in middle - mf timeout=" + node.Value.GetTimeout() + " - my timeout=" + timeout + " filter " + filter);
                return;
            }
        }
        _filters.AddLast(filter);
        if (logMINOR) Logger.Minor(this, "Added at end " + filter);
    }

    /// <summary>Adds a filter whose callback is called on a match, timeout or disconnection.</summary>
    public void AddAsyncFilter(MessageFilter filter, IAsyncMessageFilterCallback callback, IByteCounter? ctr)
    {
        filter.SetAsyncCallback(callback, ctr);
        if (filter.Matched())
        {
            Logger.Error(this, "addAsyncFilter() on a filter which is already matched: " + filter, new Exception("error"));
            filter.ClearMatched();
        }
        filter.OnStartWaiting(false);
        if (logMINOR) Logger.Minor(this, "Adding async filter " + filter + " for " + callback);
        if (filter.AnyConnectionsDropped()) throw new DisconnectedException();
        long now = Java.CurrentTimeMillis();
        long timeout = filter.GetTimeout();
        Message? ret;
        lock (_filters)
        {
            // We may have disconnected between the check above and locking, so check again.
            if (filter.AnyConnectionsDropped()) throw new DisconnectedException();
            ret = MatchUnclaimed(filter, now, now);
            if (ret == null && timeout >= Java.CurrentTimeMillis())
            {
                if (logMINOR) Logger.Minor(this, "Not in _unclaimed");
                InsertFilter(filter);
                return;
            }
        }
        if (ret != null)
        {
            filter.SetMessage(ret);
            filter.OnMatched(_executor);
            filter.ClearMatched();
        }
        else
        {
            filter.OnTimedOut(_executor);
        }
    }

    /// <summary>
    /// Waits for a filter (which must not have a callback) to match, time out, or for the peer to
    /// disconnect. Returns the message, or null on timeout; throws DisconnectedException if the peer disconnects.
    /// </summary>
    public Message? WaitFor(MessageFilter filter, IByteCounter? ctr)
    {
        if (logDEBUG) Logger.Debug(this, "Waiting for " + filter);
        if (filter.HasCallback()) throw new ArgumentException("waitFor called with a filter that has a callback");
        long startTime = Java.CurrentTimeMillis();
        if (filter.Matched())
        {
            Logger.Error(this, "waitFor() on a filter which is already matched: " + filter, new Exception("error"));
            filter.ClearMatched();
        }
        filter.OnStartWaiting(true);
        if (filter.AnyConnectionsDropped())
        {
            filter.OnDroppedConnection(filter.DroppedConnection()!, _executor);
            throw new DisconnectedException();
        }
        long now = Java.CurrentTimeMillis();
        Message? ret;
        lock (_filters)
        {
            ret = MatchUnclaimed(filter, startTime, now);
            if (ret == null)
            {
                if (logMINOR) Logger.Minor(this, "Not in _unclaimed");
                InsertFilter(filter);
            }
        }
        long tEnd = Java.CurrentTimeMillis();
        if (tEnd - now > 50)
        {
            if (tEnd - now > 3000) Logger.Error(this, "waitFor _unclaimed iteration took " + (tEnd - now) + "ms with unclaimedFIFOSize of " + _unclaimed.Count + " for ret of " + ret);
            else if (logMINOR) Logger.Minor(this, "waitFor _unclaimed iteration took " + (tEnd - now) + "ms with unclaimedFIFOSize of " + _unclaimed.Count + " for ret of " + ret);
        }
        // Waiting on the filter won't release the outer lock, so it is released first.
        if (ret == null)
        {
            if (logMINOR) Logger.Minor(this, "Waiting...");
            lock (filter)
            {
                try
                {
                    // The filter may have been matched between being added to _filters and here.
                    while (!(filter.Matched() || filter.DroppedConnection() != null || filter.ReallyTimedOut(now = Java.CurrentTimeMillis())))
                    {
                        long wait = filter.GetTimeout() - now;
                        if (wait <= 0) break;
                        Monitor.Wait(filter, TimeSpan.FromMilliseconds(Math.Min(wait, int.MaxValue)));
                    }
                    if (filter.DroppedConnection() != null) throw new DisconnectedException();
                }
                catch (ThreadInterruptedException)
                {
                    // Ignore
                }
                ret = filter.GetMessage();
            }
            if (logMINOR) Logger.Minor(this, "Returning " + ret + " from " + filter);
        }
        lock (_filters)
        {
            // The filter can be matched and time out at the same time: make sure it hasn't been matched before removing it.
            if (ret == null && filter.Matched()) ret = filter.GetMessage();
            filter.ClearMatched();
            // It must be removed before we return, or when re-added it would be in the list twice.
            _filters.Remove(filter);
            // A filter being waited for cannot have callbacks, so OnMatched() is not needed.
        }
        if (logDEBUG) Logger.Debug(this, "Returning in " + (Java.CurrentTimeMillis() - startTime) + "ms");
        if (ctr != null && ret != null) ctr.ReceivedBytes(ret._receivedByteCount);
        return ret;
    }

    /// <summary>Sends a message; throws NotConnectedException if not connected to the node.</summary>
    public void Send(IPeerContext destination, Message m, IByteCounter? ctr)
    {
        if (m.GetSpec().IsInternalOnly())
        {
            Logger.Error(this, "Trying to send internal-only message " + m + " of spec " + m.GetSpec(), new Exception("debug"));
            return;
        }
        destination.SendAsync(m, null, ctr);
    }

    public void SetDispatcher(IDispatcher? d) => _dispatcher = d;

    /// <summary>The number of received messages that are currently unclaimed.</summary>
    public int GetUnclaimedFIFOSize()
    {
        lock (_filters) return _unclaimed.Count;
    }

    public Dictionary<string, int> GetUnclaimedFIFOMessageCounts()
    {
        var messageCounts = new Dictionary<string, int>();
        lock (_filters)
        {
            foreach (Message m in _unclaimed)
            {
                string messageName = m.GetSpec().GetName();
                messageCounts[messageName] = messageCounts.GetValueOrDefault(messageName) + 1;
            }
        }
        return messageCounts;
    }

    public IExecutor GetExecutor() => _executor;
}
