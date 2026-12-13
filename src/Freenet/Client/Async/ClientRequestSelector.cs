using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;

namespace Freenet.Client.Async;

/// <summary>
/// The global request queue (port of freenet.client.async.ClientRequestSelector). Both transient
/// and persistent requests are kept on this in-RAM structure, which supports choosing a request
/// to run. See KeyListenerTracker for matching fetched blocks to whoever wants them.
/// <para>
/// Each node in the tree (priority, client, request) keeps a "wakeup time": until then there is
/// no point checking the requests below it. LOCKING: we lock on the ClientRequestSelector when
/// using the tree, including the wakeup times.
/// </para>
/// </summary>
public class ClientRequestSelector : IKeysFetchingLocally
{
    internal readonly bool isInsertScheduler;
    internal readonly bool isSSKScheduler;
    internal readonly bool isRTScheduler;
    internal readonly ClientRequestScheduler? sched;

    // Root: SRGA of SRGAs (for a priority), descend by RequestClient.
    // Layer 1: SRGA of RGAs (for a RequestClient), descend by ClientRequestSchedulerGroup.
    // Layer 2: RGAs (for a ClientRequestSchedulerGroup), contain SendableRequest's.
    // Layer 3: SendableRequest's.
    internal sealed class ClientRequestRGANode(IRequestClient @object, IRemoveRandomParent parent, ClientRequestSelector root)
        : SectoredRandomGrabArraySimple<IRequestClient, IClientRequestSchedulerGroup>(@object, parent, root);

    internal sealed class RequestClientRGANode(IRemoveRandomParent? parent, ClientRequestSelector root)
        : SectoredRandomGrabArray<IRequestClient, ClientRequestRGANode>(parent, root);

    /// <summary>The base of the tree.</summary>
    internal RequestClientRGANode?[] priorities;
    internal readonly LinkedList<BaseSendableGet>? recentSuccesses;

    /// <summary>
    /// All Keys we are currently fetching. Locally originated requests only. LOCKING: always lock this LAST.
    /// </summary>
    private readonly HashSet<Key>? keysFetching;
    private readonly Dictionary<Key, WeakReference<BaseSendableGet>[]>? transientRequestsWaitingForKeysFetching;
    private readonly HashSet<ISendableRequestItemKey>? runningInserts;

    internal ClientRequestSelector(bool isInsertScheduler, bool isSSKScheduler, bool isRTScheduler, ClientRequestScheduler? sched)
    {
        this.sched = sched;
        this.isInsertScheduler = isInsertScheduler;
        this.isSSKScheduler = isSSKScheduler;
        this.isRTScheduler = isRTScheduler;
        if (!isInsertScheduler)
        {
            keysFetching = [];
            transientRequestsWaitingForKeysFetching = new();
            runningInserts = null;
            recentSuccesses = new();
        }
        else
        {
            keysFetching = null;
            runningInserts = [];
            recentSuccesses = null;
        }
        priorities = new RequestClientRGANode?[RequestStarter.NUMBER_OF_PRIORITY_CLASSES];
    }

    private static bool LogMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientRequestSelector));

    /// <summary>Choose a priority to start requests from.</summary>
    /// <returns>The priority chosen or the time at which a priority will have requests to send.</returns>
    private long ChoosePriority(int fuzz, RandomSource random, ClientContext context, long now)
    {
        lock (this)
        {
            long wakeupTime = long.MaxValue;
            short iteration = 0, priority;
            // we loop to ensure we try every possibilities ( n + 1)
            // PRIO will do 0,1,2,3,4,5,6,0
            // TWEAKED will do rand%6,0,1,2,3,4,5,6
            while (iteration++ < RequestStarter.NUMBER_OF_PRIORITY_CLASSES + 1)
            {
                priority = fuzz < 0 ? tweakedPrioritySelector[random.NextInt(tweakedPrioritySelector.Length)] : prioritySelector[Math.Abs(fuzz % prioritySelector.Length)];
                RequestClientRGANode? result = priorities[priority];
                if (result != null)
                {
                    long cooldownTime = result.GetWakeupTime(context, now);
                    if (cooldownTime > 0)
                    {
                        if (cooldownTime < wakeupTime) wakeupTime = cooldownTime;
                        result = null;
                    }
                }
                if (priority > RequestStarter.MINIMUM_FETCHABLE_PRIORITY_CLASS)
                {
                    fuzz++;
                    continue; // Don't return because first round may be higher with soft scheduling
                }
                if (result != null && !result.IsEmpty()) return priority;
                fuzz++;
            }
            //FIXME: implement NONE
            return wakeupTime;
        }
    }

    /// <summary>
    /// Choose a request to run and create the ChosenBlock for it. A request chosen by
    /// ChooseRequestInner() may not be runnable, so we may need to try repeatedly.
    /// </summary>
    internal ChosenBlock? ChooseRequest(int fuzz, RandomSource random, OfferedKeysList? offeredKeys, IRandomGrabArrayItemExclusionList starter, bool realTime, ClientContext context)
    {
        long now = Compat.Java.CurrentTimeMillis();
        for (int i = 0; i < 5; i++)
        {
            SelectorReturn r = ChooseRequestInner(fuzz, random, offeredKeys, starter, realTime, context, now);
            SendableRequest? req = r.req;
            if (req == null)
            {
                if (r.wakeupTime != long.MaxValue && r.wakeupTime > now)
                {
                    // Wake up later.
                    ClientRequestScheduler s = sched!;
                    s.clientContext.ticker.QueueTimedJob(new Compat.Runnable(s.WakeStarter), r.wakeupTime - now);
                }
                continue;
            }
            if (isInsertScheduler && req is SendableGet)
            {
                var e = new InvalidOperationException("removeFirstInner returned a SendableGet on an insert scheduler!!");
                req.InternalError(e, sched!, context, req.Persistent());
                throw e;
            }
            ChosenBlock? block = MaybeMakeChosenRequest(req, context, now);
            if (block != null) return block;
        }
        return null;
    }

    public ChosenBlock? MaybeMakeChosenRequest(SendableRequest? req, ClientContext context, long now)
    {
        if (req == null) return null;
        if (req.IsCancelled()) return null;
        // Race condition. We don't need to add a wake-up job.
        if (req.GetWakeupTime(context, now) != 0) return null;
        ISendableRequestItem? token = req.ChooseKey(this, context);
        if (token == null) return null;
        Key? key;
        ClientKey? ckey;
        if (isInsertScheduler)
        {
            key = null;
            ckey = null;
        }
        else
        {
            key = ((BaseSendableGet)req).GetNodeKey(token);
            ckey = req is SendableGet g ? g.GetKey(token) : null;
        }
        if (key != null && key.GetRoutingKey() == null) throw new NullReferenceException();
        bool localRequestOnly;
        bool ignoreStore;
        bool canWriteClientCache;
        bool forkOnCacheable;
        bool realTimeFlag;
        if (req is SendableGet sg)
        {
            FetchContext ctx = sg.GetContext();
            localRequestOnly = ctx.localRequestOnly;
            ignoreStore = ctx.ignoreStore;
            canWriteClientCache = ctx.canWriteClientCache;
            realTimeFlag = sg.RealTimeFlag();
            forkOnCacheable = false;
        }
        else
        {
            if (req is SendableInsert si)
            {
                canWriteClientCache = si.CanWriteClientCache();
                forkOnCacheable = si.ForkOnCacheable();
                localRequestOnly = si.LocalRequestOnly();
                realTimeFlag = si.RealTimeFlag();
            }
            else
            {
                canWriteClientCache = false;
                forkOnCacheable = Node.Node.FORK_ON_CACHEABLE_DEFAULT;
                localRequestOnly = false;
                realTimeFlag = false;
            }
            ignoreStore = false;
        }
        return new ChosenBlockImpl(req, token, key, ckey, localRequestOnly, ignoreStore, canWriteClientCache, forkOnCacheable, realTimeFlag, sched!, req.Persistent());
    }

    public sealed class SelectorReturn
    {
        public readonly SendableRequest? req;
        public readonly long wakeupTime;

        internal SelectorReturn(SendableRequest req)
        {
            this.req = req;
            wakeupTime = -1;
        }

        internal SelectorReturn(long wakeupTime)
        {
            this.wakeupTime = wakeupTime;
            req = null;
        }
    }

    /// <summary>
    /// Choose a request to run. Does not check whether the SendableRequest is actually runnable.
    /// </summary>
    /// <returns>Either a chosen request or the time at which we should try again.</returns>
    internal SelectorReturn ChooseRequestInner(int fuzz, RandomSource random, OfferedKeysList? offeredKeys, IRandomGrabArrayItemExclusionList starter, bool realTime, ClientContext context, long now)
    {
        // Priorities start at 0
        bool tryOfferedKeys = offeredKeys != null && random.NextBoolean();
        if (tryOfferedKeys && offeredKeys!.GetWakeupTime(context, now) == 0) return new SelectorReturn(offeredKeys);
        long l = ChoosePriority(fuzz, random, context, now);
        if (l > int.MaxValue) return new SelectorReturn(l);
        int choosenPriorityClass = (int)l;
        if (choosenPriorityClass == -1)
        {
            if (!tryOfferedKeys && offeredKeys != null && offeredKeys.GetWakeupTime(context, now) == 0)
                return new SelectorReturn(offeredKeys);
            // No requests queued at all.
            return new SelectorReturn(long.MaxValue);
        }
        long wakeupTime = long.MaxValue;
        for (; choosenPriorityClass <= RequestStarter.MINIMUM_FETCHABLE_PRIORITY_CLASS; choosenPriorityClass++)
        {
            RequestClientRGANode? chosenTracker = priorities[choosenPriorityClass];
            if (chosenTracker == null) continue; // Try next priority
            while (true)
            {
                long cooldownTime = chosenTracker.GetWakeupTime(context, now);
                if (cooldownTime > 0)
                {
                    if (cooldownTime < wakeupTime) wakeupTime = cooldownTime;
                    Logger.Normal(this, "Priority " + choosenPriorityClass + " is in cooldown for another " + (cooldownTime - now) + " " + TimeUtil.FormatTime(cooldownTime - now));
                    goto nextPriority;
                }
                RemoveRandomReturn? val;
                lock (this)
                {
                    // We must hold the overall lock, just as in AddToGrabArray, to keep the wakeup times consistent.
                    val = chosenTracker.RemoveRandom(starter, context, now);
                }
                SendableRequest req;
                if (val == null)
                {
                    Logger.Normal(this, "Priority " + choosenPriorityClass + " returned null - nothing to schedule, should remove priority");
                    goto nextPriority;
                }
                if (val.item == null)
                {
                    if (val.wakeupTime == -1)
                        Logger.Normal(this, "Priority " + choosenPriorityClass + " returned cooldown time of -1 - nothing to schedule, should remove priority");
                    else
                    {
                        Logger.Normal(this, "Priority " + choosenPriorityClass + " returned cooldown time of " + (val.wakeupTime - now) + " = " + TimeUtil.FormatTime(val.wakeupTime - now));
                        if (val.wakeupTime > 0 && val.wakeupTime < wakeupTime) wakeupTime = val.wakeupTime;
                    }
                    goto nextPriority;
                }
                req = (SendableRequest)val.item;
                if (req.GetPriorityClass() != choosenPriorityClass)
                {
                    // Reinsert it : shouldn't happen if we are calling reregisterAll.
                    Logger.Normal(this, "In wrong priority class: " + req + " (req.prio=" + req.GetPriorityClass() + " but chosen=" + choosenPriorityClass + ')');
                    // Remove it.
                    ClientRequestRGANode? clientGrabber = chosenTracker.GetGrabber(req.GetClient());
                    if (clientGrabber != null)
                    {
                        RandomGrabArray? baseRGA = clientGrabber.GetGrabber(req.GetSchedulerGroup());
                        if (baseRGA != null)
                        {
                            // Must synchronize to avoid nasty race conditions with cooldown.
                            lock (this) baseRGA.Remove(req, context);
                        }
                    }
                    else Logger.Error(this, "Could not find client grabber for client " + req.GetClient() + " from " + chosenTracker);
                    InnerRegister(req, context, null);
                    continue;
                }
                // Check recentSuccesses: 50% chance of using a recently succeeded request, if there is one.
                if (!isInsertScheduler)
                {
                    BaseSendableGet? altReq = null;
                    lock (recentSuccesses!)
                    {
                        if (recentSuccesses.Count > 0 && random.NextBoolean())
                        {
                            altReq = recentSuccesses.First!.Value;
                            recentSuccesses.RemoveFirst();
                        }
                    }
                    if (altReq != null && altReq.IsCancelled()) altReq = null;
                    // fred only drops a cooling-down recent success when MINOR logging is enabled
                    // (the assignment is inside its logging block); we always drop it.
                    if (altReq != null && altReq.GetWakeupTime(context, now) != 0) altReq = null;
                    if (altReq != null && altReq != req)
                    {
                        int prio = altReq.GetPriorityClass();
                        if (prio <= choosenPriorityClass)
                        {
                            // Use the recent one instead. Don't need to reregister, because RemoveRandom doesn't actually remove!
                            req = altReq;
                        }
                        else
                        {
                            lock (recentSuccesses) recentSuccesses.AddLast(altReq);
                        }
                    }
                }
                // Now we have chosen a request.
                System.Diagnostics.Debug.Assert(req.RealTimeFlag() == realTime);
                return new SelectorReturn(req);
            }
        nextPriority:;
        }
        return new SelectorReturn(wakeupTime);
    }

    private static readonly short[] tweakedPrioritySelector =
    [
        RequestStarter.MAXIMUM_PRIORITY_CLASS, RequestStarter.MAXIMUM_PRIORITY_CLASS, RequestStarter.MAXIMUM_PRIORITY_CLASS,
        RequestStarter.MAXIMUM_PRIORITY_CLASS, RequestStarter.MAXIMUM_PRIORITY_CLASS, RequestStarter.MAXIMUM_PRIORITY_CLASS,
        RequestStarter.MAXIMUM_PRIORITY_CLASS,
        RequestStarter.INTERACTIVE_PRIORITY_CLASS, RequestStarter.INTERACTIVE_PRIORITY_CLASS, RequestStarter.INTERACTIVE_PRIORITY_CLASS,
        RequestStarter.INTERACTIVE_PRIORITY_CLASS, RequestStarter.INTERACTIVE_PRIORITY_CLASS, RequestStarter.INTERACTIVE_PRIORITY_CLASS,
        RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS, RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS, RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS,
        RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS, RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS,
        RequestStarter.UPDATE_PRIORITY_CLASS, RequestStarter.UPDATE_PRIORITY_CLASS, RequestStarter.UPDATE_PRIORITY_CLASS,
        RequestStarter.UPDATE_PRIORITY_CLASS,
        RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS,
        RequestStarter.PREFETCH_PRIORITY_CLASS, RequestStarter.PREFETCH_PRIORITY_CLASS,
    ];

    private static readonly short[] prioritySelector =
    [
        RequestStarter.MAXIMUM_PRIORITY_CLASS,
        RequestStarter.INTERACTIVE_PRIORITY_CLASS,
        RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS,
        RequestStarter.UPDATE_PRIORITY_CLASS,
        RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS,
        RequestStarter.PREFETCH_PRIORITY_CLASS,
    ];

    /// <returns>True unless the key was already present.</returns>
    public bool AddToFetching(Key key)
    {
        lock (keysFetching!)
        {
            bool retval = keysFetching.Add(key);
            if (!retval) Logger.Normal(this, "Already in keysFetching: " + key);
            return retval;
        }
    }

    public bool HasKey(Key key, BaseSendableGet? getterWaiting)
    {
        if (keysFetching == null) throw new NullReferenceException();
        lock (keysFetching)
        {
            if (!keysFetching.Contains(key)) return false;
            // It is being fetched. Add the BaseSendableGet to the wait list so it gets woken up when the request finishes.
            if (getterWaiting != null)
            {
                if (!transientRequestsWaitingForKeysFetching!.TryGetValue(key, out WeakReference<BaseSendableGet>[]? waiting))
                    transientRequestsWaitingForKeysFetching[key] = [new WeakReference<BaseSendableGet>(getterWaiting)];
                else
                {
                    foreach (WeakReference<BaseSendableGet> r in waiting)
                        if (r.TryGetTarget(out BaseSendableGet? g) && g == getterWaiting) return true;
                    transientRequestsWaitingForKeysFetching[key] = [.. waiting, new WeakReference<BaseSendableGet>(getterWaiting)];
                }
            }
            return true;
        }
    }

    /// <summary>LOCKING: Caller should hold as few locks as possible.</summary>
    public void RemoveFetchingKey(Key? key)
    {
        if (key == null) return;
        WeakReference<BaseSendableGet>[]? transientWaiting;
        lock (keysFetching!)
        {
            keysFetching.Remove(key);
            transientRequestsWaitingForKeysFetching!.Remove(key, out transientWaiting);
        }
        if (transientWaiting != null)
        {
            foreach (WeakReference<BaseSendableGet> r in transientWaiting)
                if (r.TryGetTarget(out BaseSendableGet? get)) get.ClearWakeupTime(sched!.GetContext());
        }
    }

    public bool HasInsert(ISendableRequestItemKey token)
    {
        lock (runningInserts!) return runningInserts.Contains(token);
    }

    public bool AddRunningInsert(ISendableRequestItemKey token)
    {
        lock (runningInserts!)
        {
            bool retval = runningInserts.Add(token);
            // This shouldn't happen often, because the chooseBlock()'s should check for it...
            if (!retval) Logger.Error(this, "Already in runningInserts: " + token);
            return retval;
        }
    }

    public void RemoveRunningInsert(ISendableRequestItemKey token)
    {
        lock (runningInserts!) runningInserts.Remove(token);
    }

    public long CheckRecentlyFailed(Key key, bool realTime) => sched!.GetNode().GetClientCore().CheckRecentlyFailed(key, realTime);

    /// <summary>Add a request (or insert) to the request selection tree.</summary>
    internal void AddToGrabArray(short priorityClass, IRequestClient client, IClientRequestSchedulerGroup cr, SendableRequest req, ClientContext context)
    {
        if (priorityClass > RequestStarter.PAUSED_PRIORITY_CLASS || priorityClass < RequestStarter.MAXIMUM_PRIORITY_CLASS)
            throw new InvalidOperationException("Invalid priority: " + priorityClass + " - range is " + RequestStarter.MAXIMUM_PRIORITY_CLASS + " (most important) to " + RequestStarter.PAUSED_PRIORITY_CLASS + " (least important)");
        lock (this)
        {
            ClientRequestRGANode requestGrabber = MakeSRGAForClient(priorityClass, client, context);
            requestGrabber.Add(cr, req, context);
        }
        sched!.WakeStarter();
    }

    private ClientRequestRGANode MakeSRGAForClient(short priorityClass, IRequestClient client, ClientContext context)
    {
        RequestClientRGANode? clientGrabber = priorities[priorityClass];
        if (clientGrabber == null)
        {
            clientGrabber = new RequestClientRGANode(null, this);
            priorities[priorityClass] = clientGrabber;
        }
        ClientRequestRGANode? requestGrabber = clientGrabber.GetGrabber(client);
        if (requestGrabber == null)
        {
            requestGrabber = new ClientRequestRGANode(client, clientGrabber, this);
            clientGrabber.AddGrabber(client, requestGrabber, context);
            clientGrabber.ClearWakeupTime(context);
        }
        return requestGrabber;
    }

    public void ReregisterAll(ClientRequester request, IRequestScheduler @lock, ClientContext context, short oldPrio)
    {
        IRequestClient client = request.GetClient();
        short newPrio = request.GetPriorityClass();
        if (newPrio == oldPrio)
        {
            Logger.Error(this, "Changing priority from " + oldPrio + " to " + newPrio + " for " + request);
            return;
        }
        IClientRequestSchedulerGroup group = request.GetSchedulerGroup();
        lock (this)
        {
            RequestClientRGANode? clientGrabber = priorities[oldPrio];
            // Normal as most of the schedulers aren't relevant to any given insert/request.
            if (clientGrabber == null) return;
            ClientRequestRGANode? requestGrabber = clientGrabber.GetGrabber(client);
            if (requestGrabber == null) return;
            RandomGrabArrayWithObject<IClientRequestSchedulerGroup>? rga = requestGrabber.GetGrabber(group);
            if (rga == null) return;
            requestGrabber.MaybeRemove(rga, context);
            requestGrabber = MakeSRGAForClient(newPrio, client, context);
            if (requestGrabber.GetGrabber(group) != null)
            {
                Logger.Error(this, "RGA already exists for " + request + " : " + requestGrabber.GetGrabber(group) + " but want to insert " + rga, new Exception("error"));
                requestGrabber.MaybeRemove(rga, context);
            }
            requestGrabber.AddGrabber(group, rga, context);
        }
    }

    public long CountQueuedRequests(ClientContext context)
    {
        lock (this)
        {
            long total = 0;
            for (int i = 0; i < priorities.Length; i++)
            {
                RequestClientRGANode? prio = priorities[i];
                if (prio == null || prio.IsEmpty())
                {
                    Console.WriteLine("Priority " + i + " : empty");
                    continue;
                }
                Console.WriteLine("Priority " + i + " : " + prio.Size());
                Console.WriteLine("Clients: " + prio.Size() + " for " + prio);
                for (int k = 0; k < prio.Size(); k++)
                {
                    IRequestClient client = prio.GetClient(k);
                    Console.WriteLine("Client " + k + " : " + client);
                    ClientRequestRGANode requestGrabber = prio.GetGrabber(client)!;
                    Console.WriteLine("SRGA for client: " + requestGrabber);
                    for (int l = 0; l < requestGrabber.Size(); l++)
                    {
                        IClientRequestSchedulerGroup cr = requestGrabber.GetClient(l);
                        Console.WriteLine("Request " + l + " : " + cr);
                        RandomGrabArray rga = requestGrabber.GetGrabber(cr)!;
                        Console.WriteLine("Queued SendableRequests: " + rga.Size() + " on " + rga);
                        long sendable = 0;
                        long all = 0;
                        for (int m = 0; m < rga.Size(); m++)
                        {
                            if (rga.Get(m) is not SendableRequest req) continue;
                            sendable += req.CountSendableKeys(context);
                            all += req.CountAllKeys(context);
                        }
                        Console.WriteLine("Sendable keys: " + sendable + " all keys " + all + " diff " + (all - sendable));
                        total += all;
                    }
                }
            }
            return total;
        }
    }

    internal void InnerRegister(SendableRequest req, ClientContext context, SendableRequest[]? maybeActive)
    {
        if (isInsertScheduler && req is BaseSendableGet)
            throw new ArgumentException("Adding a SendableGet to an insert scheduler!!");
        if (!isInsertScheduler && req is SendableInsert)
            throw new ArgumentException("Adding a SendableInsert to a request scheduler!!");
        if (isInsertScheduler != req.IsInsert())
            throw new ArgumentException("Request isInsert=" + req.IsInsert() + " but my isInsertScheduler=" + isInsertScheduler + "!!");
        AddToGrabArray(req.GetPriorityClass(), req.GetClient(), req.GetSchedulerGroup(), req, context);
    }

    public void Succeeded(BaseSendableGet succeeded)
    {
        if (isInsertScheduler) return;
        if (succeeded.IsCancelled()) return;
        lock (recentSuccesses!)
        {
            while (recentSuccesses.Count >= 8) recentSuccesses.RemoveFirst();
            recentSuccesses.AddLast(succeeded);
        }
    }

    public void WakeUp(ClientContext context)
    {
        // Break out of locks. Can be called within RGAs etc!
        context.GetMainExecutor().Execute(new Compat.Runnable(() => sched!.WakeStarter()));
    }
}
