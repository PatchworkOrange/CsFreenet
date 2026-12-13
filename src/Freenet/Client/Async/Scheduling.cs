using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Async;

/// <summary>Sends a SendableGet's chosen block (port of freenet.node.SendableGetRequestSender).</summary>
public class SendableGetRequestSender : ISendableRequestSender
{
    public bool SendIsBlocking() => false;

    /// <summary>Do the request. Called by RequestStarter.</summary>
    /// <returns>True if a request was executed.</returns>
    public bool Send(NodeClientCore core, IRequestScheduler sched, ClientContext context, ChosenBlock req)
    {
        object keyNum = req.token;
        ClientKey? key = req.ckey;
        if (key == null)
        {
            Logger.Error(typeof(SendableGet), "Key is null in send(): keyNum = " + keyNum + " for " + req);
            return false;
        }
        if (req.IsCancelled())
        {
            req.OnFailure(new LowLevelGetException(LowLevelGetException.CANCELLED), context);
            return false;
        }
        try
        {
            Key k = key.GetNodeKey(false);
            core.AsyncGet(k, false, new Listener(req, context), !req.ignoreStore, req.canWriteClientCache, req.realTimeFlag, req.localRequestOnly, req.ignoreStore);
        }
        catch (Exception t)
        {
            Logger.Error(this, "Caught " + t, t);
            req.OnFailure(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR), context);
        }
        return true;
    }

    private sealed class Listener(ChosenBlock req, ClientContext context) : IRequestCompletionListener
    {
        public void OnSucceeded() => req.OnFetchSuccess(context);

        public void OnFailed(LowLevelGetException e) => req.OnFailure(e, context);
    }
}

/// <summary>
/// Checks the datastore for the keys of newly registered requests before they are sent to the
/// network (port of freenet.client.async.DatastoreChecker).
/// </summary>
public class DatastoreChecker : IPrioRunnable
{
    /// <summary>True to start the DatastoreChecker thread lazily (mostly for simulations).</summary>
    private readonly bool lazy;
    /// <summary>True if lazy is true and the datastore checker thread is running.</summary>
    private bool running;
    private readonly IExecutor executor;
    private readonly string threadName;

    private sealed class QueueItem(Key[]? keys, SendableGet getter, IBlockSet? blockSet)
    {
        internal readonly SendableGet getter = getter;
        internal readonly Key[]? keys = keys;
        internal readonly IBlockSet? blockSet = blockSet;
    }

    /// <summary>List of requests to check the datastore for, by priority.</summary>
    private readonly LinkedList<QueueItem>[] queue;
    private ClientContext? context;
    private readonly Node.Node node;

    public void SetContext(ClientContext context)
    {
        lock (this) this.context = context;
    }

    public DatastoreChecker(Node.Node node, bool lazyStart, IExecutor executor, string threadName)
    {
        this.node = node;
        lazy = lazyStart;
        this.executor = executor;
        this.threadName = threadName;
        queue = new LinkedList<QueueItem>[RequestStarter.NUMBER_OF_PRIORITY_CLASSES];
        for (int i = 0; i < queue.Length; i++) queue[i] = new LinkedList<QueueItem>();
    }

    public void QueueRequest(SendableGet getter, IBlockSet? blocks)
    {
        Key[] checkKeys = getter.ListKeys();
        short prio = getter.GetPriorityClass();
        lock (this)
        {
            var queueItem = new QueueItem((Key[])checkKeys.Clone(), getter, blocks);
            if (Logger.ShouldLog(LogLevel.MINOR, this) && queue[prio].Any(q => q.getter == getter))
            {
                Logger.Error(this, "Transient request " + getter + " is already queued!");
                return;
            }
            queue[prio].AddLast(queueItem);
            WakeUp();
        }
    }

    public void Run()
    {
        while (true)
        {
            try
            {
                if (RealRun()) return; // Lazy termination.
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught " + t + " in datastore checker thread", t);
            }
        }
    }

    /// <summary>Process a single job, waiting if necessary.</summary>
    /// <returns>True if lazy=true and there are no jobs to run.</returns>
    private bool RealRun()
    {
        Key[]? keys = null;
        SendableGet? getter = null;
        IBlockSet? blocks = null;
        lock (this)
        {
            while (true)
            {
                for (int prio = 0; prio < queue.Length; prio++)
                {
                    LinkedListNode<QueueItem>? first = queue[prio].First;
                    if (first != null)
                    {
                        queue[prio].RemoveFirst();
                        keys = first.Value.keys;
                        getter = first.Value.getter;
                        blocks = first.Value.blockSet;
                        break;
                    }
                }
                if (keys != null) break;
                if (lazy)
                {
                    running = false;
                    return true;
                }
                // Wait for anything.
                Monitor.Wait(this, TimeSpan.FromSeconds(100));
            }
        }
        ClientRequestScheduler sched = getter!.GetScheduler(context!);
        bool anyValid = false;
        foreach (Key key in keys)
        {
            IKeyBlock? block = blocks != null ? blocks.Get(key) : node.Fetch(key, true, true, false, false, null);
            if (block != null) sched.TripPendingKey(block);
            else anyValid = true;
        }
        if (getter.Persistent())
        {
            SendableGet get = getter;
            bool valid = anyValid;
            try
            {
                context!.jobRunner.Queue(new PersistentJob(ctx =>
                {
                    try
                    {
                        sched.FinishRegister([get], true, valid);
                    }
                    catch (Exception t)
                    {
                        Logger.Error(this, "Failed to register " + get + ": " + t, t);
                        try
                        {
                            get.OnFailure(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR, "Internal error: " + t, t), null!, ctx);
                        }
                        catch (Exception)
                        {
                            Logger.Error(this, "Failed to fail: " + t, t);
                        }
                    }
                    return false;
                }), NativeThread.NORM_PRIORITY);
            }
            catch (PersistenceDisabledException)
            {
                // Impossible
            }
        }
        else sched.FinishRegister([getter], false, anyValid);
        return false;
    }

    internal void WakeUp()
    {
        lock (this)
        {
            if (lazy && !running)
            {
                Start();
                return;
            }
            Monitor.PulseAll(this);
        }
    }

    public void Start()
    {
        lock (this)
        {
            if (lazy)
            {
                if (IsEmpty()) return;
                if (running) return;
            }
            running = true;
            executor.Execute(this, threadName);
        }
    }

    private bool IsEmpty()
    {
        lock (this) return queue.All(q => q.Count == 0);
    }

    public int GetPriority() => NativeThread.NORM_PRIORITY;

    public void RemoveRequest(SendableGet request, bool persistent, ClientContext context, short prio)
    {
        lock (this)
        {
            for (LinkedListNode<QueueItem>? n = queue[prio].First; n != null; n = n.Next)
            {
                if (n.Value.getter == request)
                {
                    queue[prio].Remove(n);
                    return;
                }
            }
        }
    }
}

/// <summary>
/// All the keys at a given priority which we have received key offers from other nodes for
/// (port of freenet.client.async.OfferedKeysList).
/// </summary>
public class OfferedKeysList : BaseSendableGet, IRequestClient
{
    private readonly HashSet<Key> keys = [];
    private readonly List<Key> keysList = []; // O(1) remove random element the way we use it, see ChooseKey().
    private readonly RandomSource random;
    private readonly short priorityClass;
    private readonly bool isSSK;

    internal OfferedKeysList(NodeClientCore? core, RandomSource random, short priorityClass, bool isSSK, bool realTimeFlag) : base(false, realTimeFlag)
    {
        this.random = random;
        this.priorityClass = priorityClass;
        this.isSSK = isSSK;
    }

    /// <summary>Called when a key is found, when it no longer belongs to this list etc.</summary>
    public void Remove(Key key)
    {
        lock (this)
        {
            if (keys.Remove(key)) ListUtils.RemoveBySwapLast(keysList, key);
        }
    }

    public bool IsEmpty()
    {
        lock (this) return keys.Count == 0;
    }

    public override long CountAllKeys(ClientContext context) => throw new NotSupportedException();

    public override long CountSendableKeys(ClientContext context) => throw new NotSupportedException();

    private sealed class MySendableRequestItem(Key key) : ISendableRequestItem, ISendableRequestItemKey
    {
        internal readonly Key key = key;

        public void Dump()
        {
            // Ignore, we will be GC'ed
        }

        public ISendableRequestItemKey GetKey() => this;
    }

    public override ISendableRequestItem? ChooseKey(IKeysFetchingLocally fetching, ClientContext context)
    {
        lock (this)
        {
            if (keys.Count == 1)
            {
                // Shortcut the common case
                Key k = keysList[0];
                if (fetching.HasKey(k, null)) return null;
                // Ignore RecentlyFailed because an offered key overrides it.
                keys.Remove(k);
                keysList.RemoveAt(0);
                keysList.TrimExcess();
                return new MySendableRequestItem(k);
            }
            for (int i = 0; i < 10; i++)
            {
                // Pick a random key
                if (keysList.Count == 0) return null;
                int ptr = random.NextInt(keysList.Count);
                // Avoid shuffling penalty by swapping the chosen element with the end.
                Key k = keysList[ptr];
                if (fetching.HasKey(k, null)) continue;
                ListUtils.RemoveBySwapLast(keysList, ptr);
                keys.Remove(k);
                return new MySendableRequestItem(k);
            }
            return null;
        }
    }

    public override IRequestClient GetClient() => this;

    public override ClientRequester GetClientRequest() => null!;

    public override short GetPriorityClass() => priorityClass;

    public override void InternalError(Exception t, IRequestScheduler sched, ClientContext context, bool persistent) =>
        Logger.Error(this, "Internal error: " + t, t);

    public override ISendableRequestSender GetSender(ClientContext context) => new OfferedKeySender(realTimeFlag);

    private sealed class OfferedKeySender(bool realTimeFlag) : ISendableRequestSender
    {
        public bool Send(NodeClientCore core, IRequestScheduler sched, ClientContext context, ChosenBlock req)
        {
            Key key = ((MySendableRequestItem)req.token).key;
            // Have to cache it in order to propagate it; FIXME
            // Don't let a node force us to start a real request for a specific key.
            // We check the datastore, take up offers if any (on a short timeout), and then quit if we still haven't fetched the data.
            core.AsyncGet(key, true, new Listener(sched, key), true, false, realTimeFlag, false, false);
            return true;
        }

        public bool SendIsBlocking() => false;

        private sealed class Listener(IRequestScheduler sched, Key key) : IRequestCompletionListener
        {
            // We don't use ChosenBlockImpl so have to remove the keys from the fetching set ourselves.
            public void OnSucceeded()
            {
                sched.RemoveFetchingKey(key);
                sched.WakeStarter();
            }

            public void OnFailed(LowLevelGetException e)
            {
                sched.RemoveFetchingKey(key);
                // Something might be waiting for a request to complete (e.g. if we have two requests for the same key), so wake the starter thread.
                sched.WakeStarter();
            }
        }
    }

    public override bool IsCancelled() => false;

    public void QueueKey(Key key)
    {
        lock (this)
        {
            if (keys.Add(key)) keysList.Add(key);
        }
    }

    public override Key? GetNodeKey(ISendableRequestItem token) => ((MySendableRequestItem)token).key;

    public override bool IsSSK() => isSSK;

    public override bool IsInsert() => false;

    public override ClientRequestScheduler GetScheduler(ClientContext context) =>
        isSSK ? context.GetSskFetchScheduler(realTimeFlag) : context.GetChkFetchScheduler(realTimeFlag);

    public override bool PreRegister(ClientContext context, bool toNetwork) => false;

    public override long GetWakeupTime(ClientContext context, long now) => IsEmpty() ? long.MaxValue : 0;

    bool IRequestClient.Persistent() => Persistent();

    bool IRequestClient.RealTimeFlag() => RealTimeFlag();
}

/// <summary>
/// Tracks the keys wanted by requests, and matches blocks that arrive (from anywhere) to the
/// requests that want them (port of freenet.client.async.KeyListenerTracker).
/// </summary>
internal class KeyListenerTracker : IKeySalter
{
    /// <summary>Minimum number of retries before a key is only checked on the cooldown queue.</summary>
    private const int MIN_RETRY_COUNT = 3;

    internal readonly bool isInsertScheduler;
    internal readonly bool isSSKScheduler;
    internal readonly bool isRTScheduler;
    protected readonly ClientRequestScheduler sched;
    /// <summary>Generic key listeners (wanting more than one key).</summary>
    protected readonly List<IKeyListener> keyListeners = [];
    /// <summary>Listeners wanting a single key: a KeyListener or a KeyListener[] per salted key.</summary>
    protected readonly Dictionary<ByteArrayWrapper, object> singleKeyListeners = new();
    internal readonly bool persistent;
    public byte[] globalSalt;

    public bool Persistent() => persistent;

    internal KeyListenerTracker(bool forInserts, bool forSSKs, bool forRT, RandomSource random, ClientRequestScheduler sched, byte[]? globalSalt, bool persistent)
    {
        isInsertScheduler = forInserts;
        isSSKScheduler = forSSKs;
        isRTScheduler = forRT;
        this.sched = sched;
        if (globalSalt == null)
        {
            globalSalt = new byte[32];
            random.NextBytes(globalSalt);
        }
        this.globalSalt = globalSalt;
        this.persistent = persistent;
    }

    protected static int FixRetryCount(int retryCount) => Math.Max(0, retryCount - MIN_RETRY_COUNT);

    private static bool Contains(IKeyListener[] listeners, IKeyListener listener) => listeners.Any(l => ReferenceEquals(l, listener));

    public void AddPendingKeys(IKeyListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        byte[]? wantedKey = listener.GetWantedKey();
        ByteArrayWrapper? wrapper = wantedKey != null ? new ByteArrayWrapper(SaltKey(wantedKey)) : null;
        lock (this)
        {
            // We have to register before checking the disk, so it may well get registered twice.
            if (wrapper != null)
            {
                singleKeyListeners.TryGetValue(wrapper, out object? o);
                if (o == null) singleKeyListeners[wrapper] = listener;
                else if (o is IKeyListener single)
                {
                    if (ReferenceEquals(listener, single)) return;
                    singleKeyListeners[wrapper] = new[] { single, listener };
                }
                else
                {
                    var listeners = (IKeyListener[])o;
                    if (Contains(listeners, listener)) return;
                    singleKeyListeners[wrapper] = (IKeyListener[])[.. listeners, listener];
                }
            }
            else
            {
                if (keyListeners.Contains(listener)) return;
                keyListeners.Add(listener);
            }
        }
    }

    public bool RemovePendingKeys(IKeyListener listener)
    {
        bool ret = false;
        byte[]? wantedKey = listener.GetWantedKey();
        ByteArrayWrapper? wrapper = wantedKey != null ? new ByteArrayWrapper(SaltKey(wantedKey)) : null;
        lock (this)
        {
            if (wrapper != null)
            {
                singleKeyListeners.TryGetValue(wrapper, out object? o);
                if (o == null)
                {
                    // do nothing
                }
                else if (o is IKeyListener single)
                {
                    if (ret = ReferenceEquals(listener, single)) singleKeyListeners.Remove(wrapper);
                }
                else
                {
                    var listeners = (IKeyListener[])o;
                    var newListeners = new IKeyListener[listeners.Length - 1];
                    int x = 0;
                    foreach (IKeyListener l in listeners)
                    {
                        if (ReferenceEquals(listener, l))
                        {
                            ret = true;
                            continue;
                        }
                        if (x == newListeners.Length) break;
                        newListeners[x++] = l;
                    }
                    if (ret)
                    {
                        if (newListeners.Length == 0) singleKeyListeners.Remove(wrapper);
                        else if (newListeners.Length == 1) singleKeyListeners[wrapper] = newListeners[0];
                        else singleKeyListeners[wrapper] = newListeners;
                    }
                }
            }
            else ret = keyListeners.Remove(listener);
            listener.OnRemove();
        }
        listener.OnRemove(); // fred calls this twice; listeners treat it as idempotent.
        return ret;
    }

    public bool RemovePendingKeys(IHasKeyListener hasListener)
    {
        bool ret = false;
        byte[]? wantedKey = hasListener.GetWantedKey();
        ByteArrayWrapper? wrapper = wantedKey != null ? new ByteArrayWrapper(SaltKey(wantedKey)) : null;
        lock (this)
        {
            if (wrapper != null)
            {
                singleKeyListeners.TryGetValue(wrapper, out object? o);
                if (o == null)
                {
                    // do nothing
                }
                else if (o is IKeyListener single)
                {
                    if (ret = single.GetHasKeyListener() == hasListener)
                    {
                        singleKeyListeners.Remove(wrapper);
                        single.OnRemove();
                    }
                }
                else
                {
                    var listeners = (IKeyListener[])o;
                    var newListeners = new IKeyListener[listeners.Length - 1];
                    int x = 0;
                    foreach (IKeyListener l in listeners)
                    {
                        if (l.GetHasKeyListener() == hasListener)
                        {
                            ret = true;
                            l.OnRemove();
                            continue;
                        }
                        if (x == newListeners.Length) break;
                        newListeners[x++] = l;
                    }
                    if (ret)
                    {
                        if (x < newListeners.Length) Array.Resize(ref newListeners, x);
                        if (newListeners.Length == 0) singleKeyListeners.Remove(wrapper);
                        else if (newListeners.Length == 1) singleKeyListeners[wrapper] = newListeners[0];
                        else singleKeyListeners[wrapper] = newListeners;
                    }
                }
                return ret;
            }
            for (int i = keyListeners.Count - 1; i >= 0; i--)
            {
                IKeyListener listener = keyListeners[i];
                if (listener.GetHasKeyListener() == hasListener)
                {
                    ret = true;
                    keyListeners.RemoveAt(i);
                    listener.OnRemove();
                }
            }
        }
        return ret;
    }

    private List<IKeyListener>? ProbablyMatches(Key key, byte[] saltedKey)
    {
        lock (this)
        {
            List<IKeyListener>? matches = null;
            singleKeyListeners.TryGetValue(new ByteArrayWrapper(saltedKey), out object? o);
            if (o is IKeyListener single)
            {
                if (single.ProbablyWantKey(key, saltedKey)) (matches ??= []).Add(single);
            }
            else if (o is IKeyListener[] listeners)
            {
                foreach (IKeyListener listener in listeners)
                    if (listener.ProbablyWantKey(key, saltedKey)) (matches ??= []).Add(listener);
            }
            foreach (IKeyListener listener in keyListeners)
                if (listener.ProbablyWantKey(key, saltedKey)) (matches ??= []).Add(listener);
            return matches;
        }
    }

    public short GetKeyPrio(Key key, short priority, ClientContext context)
    {
        byte[] saltedKey = SaltKey(key);
        List<IKeyListener>? matches = ProbablyMatches(key, saltedKey);
        if (matches == null) return priority;
        foreach (IKeyListener listener in matches)
        {
            short prio;
            try
            {
                prio = listener.DefinitelyWantKey(key, saltedKey, sched.clientContext);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Error in definitelyWantKey callback for " + listener, t);
                continue;
            }
            if (prio == -1) continue;
            if (prio < priority) priority = prio;
        }
        return priority;
    }

    public long CountWaitingKeys()
    {
        lock (this)
        {
            long count = 0;
            foreach (object o in singleKeyListeners.Values)
            {
                if (o is IKeyListener single) count += single.CountKeys();
                else foreach (IKeyListener listener in (IKeyListener[])o) count += listener.CountKeys();
            }
            foreach (IKeyListener listener in keyListeners)
            {
                try
                {
                    count += listener.CountKeys();
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Error in countKeys callback for " + listener, t);
                }
            }
            return count;
        }
    }

    public bool AnyWantKey(Key key, ClientContext context)
    {
        byte[] saltedKey = SaltKey(key);
        foreach (IKeyListener listener in ProbablyWantKey(key, saltedKey))
        {
            try
            {
                if (listener.DefinitelyWantKey(key, saltedKey, sched.clientContext) >= 0) return true;
            }
            catch (Exception t)
            {
                Logger.Error(this, "Error in definitelyWantKey callback for " + listener, t);
            }
        }
        return false;
    }

    public bool AnyProbablyWantKey(Key key, ClientContext context)
    {
        lock (this)
        {
            byte[] saltedKey = SaltKey(key);
            singleKeyListeners.TryGetValue(new ByteArrayWrapper(saltedKey), out object? o);
            if (o is IKeyListener single)
            {
                if (single.ProbablyWantKey(key, saltedKey)) return true;
            }
            else if (o is IKeyListener[] listeners)
            {
                foreach (IKeyListener listener in listeners)
                    if (listener.ProbablyWantKey(key, saltedKey)) return true;
            }
            foreach (IKeyListener listener in keyListeners)
            {
                try
                {
                    if (listener.ProbablyWantKey(key, saltedKey)) return true;
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Error in probablyWantKey callback for " + listener, t);
                }
            }
            return false;
        }
    }

    public bool TripPendingKey(Key key, IKeyBlock block, ClientContext context)
    {
        if ((key is NodeSSK) != isSSKScheduler)
        {
            Logger.Error(this, "Key " + key + " on scheduler ssk=" + isSSKScheduler, new Exception("debug"));
            return false;
        }
        byte[] saltedKey = SaltKey(key);
        List<IKeyListener>? matches = ProbablyMatches(key, saltedKey);
        bool ret = false;
        if (matches != null)
        {
            foreach (IKeyListener listener in matches)
            {
                try
                {
                    if (listener.HandleBlock(key, saltedKey, block, context)) ret = true;
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Error in handleBlock callback for " + listener, t);
                }
                if (listener.IsEmpty())
                {
                    try
                    {
                        RemovePendingKeys(listener);
                    }
                    catch (Exception t)
                    {
                        Logger.Error(this, "Error while removing " + listener, t);
                    }
                }
            }
        }
        return ret;
    }

    public SendableGet[]? RequestsForKey(Key key, ClientContext context)
    {
        var list = new List<SendableGet>();
        byte[] saltedKey = SaltKey(key);
        foreach (IKeyListener listener in ProbablyWantKey(key, saltedKey))
        {
            SendableGet[]? reqs;
            try
            {
                reqs = listener.GetRequestsForKey(key, saltedKey, context);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Error in getRequestsForKey callback for " + listener, t);
                continue;
            }
            if (reqs != null) list.AddRange(reqs);
        }
        return list.Count == 0 ? null : list.ToArray();
    }

    public override string ToString() => base.ToString() + ":" + (isInsertScheduler ? "insert:" : "") + (isSSKScheduler ? "SSK" : "CHK");

    public byte[] SaltKey(Key key) => SaltKey(key is NodeSSK ssk ? ssk.GetPubKeyHash() : key.GetRoutingKey());

    private byte[] SaltKey(byte[] key)
    {
        if (isSSKScheduler) return key;
        MessageDigest md = SHA256.GetMessageDigest();
        md.Update(key);
        md.Update(globalSalt);
        return md.Digest();
    }

    protected void HintGlobalSalt(byte[] globalSalt2)
    {
        if (globalSalt == null) globalSalt = globalSalt2;
    }

    /// <summary>
    /// Generic listeners that probably want the key. Like fred, this does not look at the
    /// single-key listeners (only AnyWantKey and RequestsForKey use it).
    /// </summary>
    private List<IKeyListener> ProbablyWantKey(Key key, byte[] saltedKey)
    {
        var matches = new List<IKeyListener>();
        lock (this)
        {
            foreach (IKeyListener listener in keyListeners)
            {
                try
                {
                    if (!listener.ProbablyWantKey(key, saltedKey)) continue;
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Error in probablyWantKey callback for " + listener, t);
                    continue;
                }
                matches.Add(listener);
            }
        }
        return matches;
    }
}
