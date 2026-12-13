using Freenet.Compat;
using Freenet.Node;
using Freenet.Support;

namespace Freenet.IO.Comm;

/// <summary>
/// Matches incoming messages by type, source and field values, with a timeout. Filters can be
/// chained with Or(); a filter is matched (or times out) once.
/// </summary>
public sealed class MessageFilter
{
    private static volatile bool logMINOR;

    static MessageFilter()
    {
        Logger.RegisterClass(typeof(MessageFilter));
    }

    private bool _matched;
    private IPeerContext? _droppedConnection;
    private MessageType? _type;
    private readonly List<object> _fields = [];
    private readonly List<string> _fieldNames = [];
    private IPeerContext? _source;
    private long _timeout;
    /// <summary>If true, timeouts are relative to the start of waiting, if false, to the time of calling SetTimeout().</summary>
    private bool _timeoutFromWait;
    private long _initialTimeout;
    private MessageFilter? _or;
    private Message? _message;
    private long _oldBootID;
    private IAsyncMessageFilterCallback? _callback;
    private IByteCounter? _ctr;
    private bool _setTimeout;

    private MessageFilter()
    {
        _timeoutFromWait = true;
    }

    public static MessageFilter Create() => new();

    internal void OnStartWaiting(bool waitFor)
    {
        lock (this)
        {
            // We cannot wait on a MessageFilter with a callback, because OnMatched() calls ClearMatched() if we have one.
            if (waitFor && _callback != null) throw new InvalidOperationException("Cannot wait on a MessageFilter with a callback!");
            if (!_setTimeout) throw new InvalidOperationException("No timeout set on filter " + this + "; cannot wait.");
            if (_initialTimeout > 0 && _timeoutFromWait) _timeout = Java.CurrentTimeMillis() + _initialTimeout;
        }
        _or?.OnStartWaiting(waitFor);
    }

    /// <summary>If b is true, the timeout is relative to SetTimeout(); otherwise to the start of WaitFor().</summary>
    public MessageFilter SetTimeoutRelativeToCreation(bool b)
    {
        _timeoutFromWait = !b;
        return this;
    }

    /// <summary>The filter expires after this many ms. Where several filters match a message, the nearest expiry wins.</summary>
    public MessageFilter SetTimeout(long timeout)
    {
        _setTimeout = true;
        _initialTimeout = timeout;
        _timeout = Java.CurrentTimeMillis() + timeout;
        return this;
    }

    public MessageFilter SetNoTimeout()
    {
        _setTimeout = true;
        _timeout = long.MaxValue;
        _initialTimeout = 0;
        return this;
    }

    public MessageFilter SetType(MessageType type)
    {
        _type = type;
        return this;
    }

    public MessageFilter SetSource(IPeerContext? source)
    {
        _source = source;
        if (source != null) _oldBootID = source.GetBootID();
        return this;
    }

    /// <summary>The source that this filter (or chain) matches.</summary>
    public IPeerContext? GetSource() => _source;

    public MessageFilter SetField(string fieldName, bool value) => SetField(fieldName, (object)value);
    public MessageFilter SetField(string fieldName, byte value) => SetField(fieldName, (object)value);
    public MessageFilter SetField(string fieldName, short value) => SetField(fieldName, (object)value);
    public MessageFilter SetField(string fieldName, int value) => SetField(fieldName, (object)value);
    public MessageFilter SetField(string fieldName, long value) => SetField(fieldName, (object)value);

    public MessageFilter SetField(string fieldName, object fieldValue)
    {
        if (_type != null && !_type.CheckType(fieldName, fieldValue))
            throw new IncorrectTypeException("Got " + fieldValue.GetType() + ", expected " + _type.TypeOf(fieldName) + " for " + _type.GetName());
        lock (_fields)
        {
            int i = _fieldNames.IndexOf(fieldName);
            if (i >= 0)
            {
                _fields[i] = fieldValue;
            }
            else
            {
                _fieldNames.Add(fieldName);
                _fields.Add(fieldValue);
            }
        }
        return this;
    }

    /// <summary>
    /// The filter matches if either it or the argument matches. Nest for more: f1.Or(f2.Or(f3)).
    /// f2 is checked before f1, so put the most common last.
    /// </summary>
    public MessageFilter Or(MessageFilter or)
    {
        if (or != null && _or != null && or != _or)
            throw new InvalidOperationException("Setting a second .or() on the same filter will replace the existing one, not add another. " + _or + " would be replaced by " + or + ".");
        if (or!._initialTimeout != _initialTimeout)
            Logger.Error(this, "Message filters being or()ed have different timeouts! This is very dangerous! This is " + this + " or is " + or);
        _or = or;
        return this;
    }

    public MessageFilter SetAsyncCallback(IAsyncMessageFilterCallback? cb, IByteCounter? ctr)
    {
        _callback = cb;
        _ctr = ctr;
        return this;
    }

    public enum MATCHED
    {
        MATCHED,
        TIMED_OUT,
        TIMED_OUT_AND_MATCHED,
        NONE,
    }

    public MATCHED Match(Message m, long now) => Match(m, false, now);

    public MATCHED Match(Message m, bool noTimeout, long now)
    {
        if (_or != null)
        {
            MATCHED matched = _or.Match(m, noTimeout, now);
            if (matched != MATCHED.NONE) return matched; // Matched once only, including timeouts.
        }
        MATCHED resultNoMatch = _timeout < now ? MATCHED.TIMED_OUT : MATCHED.NONE;
        if ((_type != null && !_type.Equals(m.GetSpec())) || (_source != null && !_source.Equals(m.GetSource())))
        {
            // Timeout immediately, but don't check the callback, so we still need the periodic check.
            return resultNoMatch;
        }
        lock (_fields)
        {
            for (int i = 0; i < _fieldNames.Count; i++)
            {
                string fieldName = _fieldNames[i];
                if (!m.IsSet(fieldName)) return resultNoMatch;
                object fieldValue = _fields[i];
                object messageValue = m.GetFromPayload(fieldName);
                // The cheaper hash first: this is one of the most frequently called methods.
                if (fieldValue.GetHashCode() != messageValue.GetHashCode() || !fieldValue.Equals(messageValue)) return resultNoMatch;
            }
        }
        if (!noTimeout && ReallyTimedOut(now))
        {
            if (logMINOR) Logger.Minor(this, "Matched but timed out: " + this);
            return MATCHED.TIMED_OUT_AND_MATCHED;
        }
        return MATCHED.MATCHED;
    }

    public bool Matched() => _matched;

    /// <summary>Which connection dropped or was restarted?</summary>
    public IPeerContext? DroppedConnection() => _droppedConnection;

    internal bool ReallyTimedOut(long time)
    {
        if (_callback != null && _callback.ShouldTimeout()) _timeout = -1; // timeout immediately
        return _timeout < time;
    }

    /// <summary>True if the filter has timed out or been matched already; the caller then removes it.</summary>
    internal bool TimedOut(long time)
    {
        if (_matched)
        {
            Logger.Error(this, "Impossible: filter already matched in timedOut(): " + this, new Exception("error"));
            return true; // Remove it.
        }
        return ReallyTimedOut(time);
    }

    public Message? GetMessage() => _message;

    public void SetMessage(Message? message)
    {
        lock (this)
        {
            _message = message;
            // Avoids races where it is removed from the filter list because of a timeout but not woken up.
            _matched = true;
            Monitor.PulseAll(this);
        }
    }

    public long GetInitialTimeout() => _initialTimeout;

    public long GetTimeout() => _timeout;

    public override string ToString() => Atomic.ObjectToString(this) + ":" + _type?.GetName();

    public void ClearMatched()
    {
        // If the filter matched in an _or and is re-used, all the _or's must be cleared.
        MessageFilter? or;
        lock (this)
        {
            _matched = false;
            _message = null;
            or = _or;
        }
        or?.ClearMatched();
    }

    public void ClearOr() => _or = null;

    public bool MatchesDroppedConnection(IPeerContext ctx)
    {
        if (_source == ctx) return true;
        return _or != null && _or.MatchesDroppedConnection(ctx);
    }

    public bool MatchesRestartedConnection(IPeerContext ctx)
    {
        if (_source == ctx) return true;
        return _or != null && _or.MatchesRestartedConnection(ctx);
    }

    private static void RunCallback(IAsyncMessageFilterCallback cb, IExecutor executor, Action action, string? name = null)
    {
        if (cb is ISlowAsyncMessageFilterCallback slow)
        {
            var job = new PrioRunnable(action, slow.GetPriority());
            if (name != null) executor.Execute(job, name);
            else executor.Execute(job);
        }
        else
        {
            action();
        }
    }

    /// <summary>Notifies because of a dropped connection. The caller has checked MatchesDroppedConnection.</summary>
    public void OnDroppedConnection(IPeerContext ctx, IExecutor executor)
    {
        IAsyncMessageFilterCallback? cb;
        lock (this)
        {
            cb = _callback;
            _droppedConnection = ctx;
            Monitor.PulseAll(this);
            _ctr = null;
        }
        if (cb != null) RunCallback(cb, executor, () => cb.OnDisconnect(ctx));
    }

    /// <summary>Notifies because of a restarted connection. The caller has checked MatchesRestartedConnection.</summary>
    public void OnRestartedConnection(IPeerContext ctx, IExecutor executor)
    {
        IAsyncMessageFilterCallback? cb;
        lock (this)
        {
            _droppedConnection = ctx;
            cb = _callback;
            Monitor.PulseAll(this);
            _ctr = null;
        }
        if (cb != null) RunCallback(cb, executor, () => cb.OnRestarted(ctx));
    }

    /// <summary>Notifies waiters that we have been matched. Ideally no locks are held by the caller.</summary>
    public void OnMatched(IExecutor executor)
    {
        Message? msg;
        IAsyncMessageFilterCallback? cb;
        IByteCounter? ctr;
        lock (this)
        {
            msg = _message;
            cb = _callback;
            ctr = _ctr;
            // Clear matched before calling the callback in case we are re-added.
            if (_callback != null) ClearMatched();
        }
        if (cb != null)
        {
            RunCallback(cb, executor, () => cb.OnMatched(msg!), "Slow callback for " + cb);
            ctr?.ReceivedBytes(msg!._receivedByteCount);
        }
    }

    /// <summary>Notifies waiters that we have timed out.</summary>
    public void OnTimedOut(IExecutor executor)
    {
        IAsyncMessageFilterCallback? cb;
        lock (this)
        {
            Monitor.PulseAll(this);
            cb = _callback;
        }
        if (cb != null) RunCallback(cb, executor, cb.OnTimeout);
    }

    /// <summary>True if a connection related to this filter has been dropped or restarted.</summary>
    public bool AnyConnectionsDropped()
    {
        if (_matched) return false;
        if (_source != null)
        {
            if (!_source.IsConnected()) return true;
            if (_source.GetBootID() != _oldBootID) return true; // Counts as a disconnect.
        }
        return _or != null && _or.AnyConnectionsDropped();
    }

    public bool HasCallback()
    {
        lock (this) return _callback != null;
    }
}
