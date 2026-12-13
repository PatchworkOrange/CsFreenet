using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Async;

/// <summary>
/// Every X seconds, the RequestSender calls the ClientRequestScheduler to ask for a request to
/// start. A request is then started, in its own separate thread (port of
/// freenet.client.async.ClientRequestScheduler).
/// </summary>
public class ClientRequestScheduler : IRequestScheduler
{
    /// <summary>Tracks persistent KeyListeners. Created by StartCore().</summary>
    private KeyListenerTracker? schedCore;
    /// <summary>Tracks transient KeyListeners.</summary>
    internal readonly KeyListenerTracker schedTransient;
    internal readonly ClientRequestSelector selector;
    private readonly OfferedKeysList? offeredKeys;
    // we have one for inserts and one for requests
    internal readonly bool isInsertScheduler;
    internal readonly bool isSSKScheduler;
    internal readonly bool isRTScheduler;
    internal readonly RandomSource random;
    private readonly RequestStarter starter;
    private readonly Node.Node node;
    public readonly string name;
    internal readonly DatastoreChecker? datastoreChecker;
    public readonly ClientContext clientContext;
    internal readonly IPersistentJobRunner jobRunner;

    public const string PRIORITY_NONE = "NONE";
    public const string PRIORITY_SOFT = "SOFT";
    public const string PRIORITY_HARD = "HARD";
    private string choosenPriorityScheduler;

    public ClientRequestScheduler(bool forInserts, bool forSSKs, bool forRT, RandomSource random, RequestStarter starter, Node.Node node, NodeClientCore core, string name, ClientContext context)
    {
        isInsertScheduler = forInserts;
        isSSKScheduler = forSSKs;
        isRTScheduler = forRT;
        schedTransient = new KeyListenerTracker(forInserts, forSSKs, forRT, random, this, null, false);
        datastoreChecker = core.GetStoreChecker();
        this.starter = starter;
        this.random = random;
        this.node = node;
        clientContext = context;
        selector = new ClientRequestSelector(forInserts, forSSKs, forRT, this);
        this.name = name;
        choosenPriorityScheduler = PRIORITY_HARD; // Will be reset later.
        offeredKeys = !forInserts ? new OfferedKeysList(core, random, 0, forSSKs, forRT) : null;
        jobRunner = clientContext.jobRunner;
    }

    public void StartCore(byte[] globalSaltPersistent) =>
        schedCore = new KeyListenerTracker(isInsertScheduler, isSSKScheduler, isRTScheduler, random, this, globalSaltPersistent, true);

    public void SetPriorityScheduler(string val)
    {
        lock (this) choosenPriorityScheduler = val;
    }

    internal const int QUEUE_THRESHOLD = 100;

    public void RegisterInsert(SendableRequest req, bool persistent)
    {
        if (!isInsertScheduler) throw new ArgumentException("Adding a SendableInsert to a request scheduler!!");
        selector.InnerRegister(req, clientContext, null);
        starter.WakeUp();
    }

    /// <summary>Register a group of requests (not inserts): a HasKeyListener and/or a set of SendableGet's.</summary>
    /// <param name="noCheckStore">If true, don't check the datastore before re-registering the requests to run.</param>
    public void Register(IHasKeyListener? hasListener, SendableGet[]? getters, bool persistent, IBlockSet? blocks, bool noCheckStore)
    {
        if (isInsertScheduler) throw new InvalidOperationException("finishRegister on an insert scheduler");
        if (hasListener != null)
        {
            IKeyListener? listener = hasListener.MakeKeyListener(clientContext, false);
            if (listener != null) (persistent ? schedCore! : schedTransient).AddPendingKeys(listener);
            else Logger.Normal(this, "No KeyListener for " + hasListener);
        }
        if (getters != null && !noCheckStore)
        {
            foreach (SendableGet getter in getters) datastoreChecker!.QueueRequest(getter, blocks);
        }
        else
        {
            bool anyValid = false;
            foreach (SendableGet getter in getters!)
                if (!(getter.IsCancelled() || getter.GetWakeupTime(clientContext, Compat.Java.CurrentTimeMillis()) != 0)) anyValid = true;
            FinishRegister(getters, false, anyValid);
        }
    }

    internal void FinishRegister(SendableGet[] getters, bool persistent, bool anyValid)
    {
        if (isInsertScheduler)
        {
            var e = new InvalidOperationException("finishRegister on an insert scheduler");
            foreach (SendableGet getter in getters) getter.InternalError(e, this, clientContext, persistent);
            throw e;
        }
        if (persistent)
        {
            // Add to the persistent registration queue
            if (anyValid)
            {
                bool wereAnyValid = false;
                foreach (SendableGet getter in getters)
                {
                    // Just check isCancelled, we have already checked the cooldown.
                    if (!getter.IsCancelled())
                    {
                        wereAnyValid = true;
                        if (!getter.PreRegister(clientContext, true)) selector.InnerRegister(getter, clientContext, getters);
                    }
                    else getter.PreRegister(clientContext, false);
                }
                if (!wereAnyValid) Logger.Normal(this, "No requests valid");
            }
            else Logger.Normal(this, "No valid requests passed in");
        }
        else
        {
            // Register immediately.
            foreach (SendableGet getter in getters)
            {
                if (!anyValid || getter.IsCancelled())
                {
                    getter.PreRegister(clientContext, false);
                    continue;
                }
                if (getter.PreRegister(clientContext, true)) continue;
                if (!getter.IsCancelled()) selector.InnerRegister(getter, clientContext, getters);
            }
            starter.WakeUp();
        }
    }

    /// <summary>All persistent SendableRequest's currently running (either actually in flight, or just selected).</summary>
    private readonly IdentityHashSet<SendableRequest> runningPersistentRequests = new();

    public void RemoveRunningRequest(SendableRequest request)
    {
        lock (runningPersistentRequests) runningPersistentRequests.Remove(request);
        // We *DO* need to call clearCooldown here because it only becomes runnable for persistent requests after it has been removed from starterQueue.
        request.ClearWakeupTime(clientContext);
    }

    public bool IsRunningOrQueuedPersistentRequest(SendableRequest request)
    {
        lock (runningPersistentRequests) return runningPersistentRequests.Contains(request);
    }

    public ChosenBlock? GrabRequest()
    {
        short fuzz = -1;
        if (PRIORITY_SOFT == choosenPriorityScheduler) fuzz = -1;
        else if (PRIORITY_HARD == choosenPriorityScheduler) fuzz = 0;
        return selector.ChooseRequest(fuzz, random, offeredKeys, starter, isRTScheduler, clientContext);
    }

    public void RemovePendingKeys(IKeyListener getter, bool complain)
    {
        bool found = schedTransient.RemovePendingKeys(getter);
        if (schedCore != null) found |= schedCore.RemovePendingKeys(getter);
        if (complain && !found) Logger.Error(this, "Listener not found when removing: " + getter);
    }

    public void RemovePendingKeys(IHasKeyListener getter, bool complain)
    {
        bool found = schedTransient.RemovePendingKeys(getter);
        if (schedCore != null) found |= schedCore.RemovePendingKeys(getter);
        if (complain && !found) Logger.Error(this, "Listener not found when removing: " + getter);
    }

    public void ReregisterAll(ClientRequester request, short oldPrio)
    {
        selector.ReregisterAll(request, this, clientContext, oldPrio);
        starter.WakeUp();
    }

    public string GetChoosenPriorityScheduler() => choosenPriorityScheduler;

    internal const int TRIP_PENDING_PRIORITY = NativeThread.HIGH_PRIORITY - 1;

    public void Succeeded(BaseSendableGet succeeded, bool persistent)
    {
        lock (this) selector.Succeeded(succeeded);
    }

    public void TripPendingKey(IKeyBlock block)
    {
        offeredKeys?.Remove(block.GetKey());
        Key key = block.GetKey();
        if (schedTransient.AnyProbablyWantKey(key, clientContext))
            clientContext.GetMainExecutor().Execute(new PrioRunnable(() => schedTransient.TripPendingKey(key, block, clientContext), TRIP_PENDING_PRIORITY), "Trip pending key (transient)");
        if (schedCore == null) return;
        if (schedCore.AnyProbablyWantKey(key, clientContext))
        {
            try
            {
                // This is definitely NOT an internal job. It can wait until after the next checkpoint if necessary. So use Queue().
                jobRunner.Queue(new PersistentJob(_ =>
                {
                    schedCore.TripPendingKey(key, block, clientContext);
                    return false;
                }), TRIP_PENDING_PRIORITY);
            }
            catch (PersistenceDisabledException)
            {
                // Nothing to do
            }
        }
    }

    public bool WantKey(Key key)
    {
        if (schedTransient.AnyProbablyWantKey(key, clientContext)) return true;
        if (schedCore != null && schedCore.AnyProbablyWantKey(key, clientContext)) return true;
        return false;
    }

    /// <summary>Queue the offered key.</summary>
    public void QueueOfferedKey(Key key, bool realTime)
    {
        offeredKeys!.QueueKey(key);
        starter.WakeUp();
    }

    public void DequeueOfferedKey(Key key) => offeredKeys!.Remove(key);

    public long CountQueuedRequests() => selector.CountQueuedRequests(clientContext);

    public IKeysFetchingLocally FetchingKeys() => selector;

    /// <summary>Don't need to call ClearWakeupTime(), because the selector will do it for each request blocked on the key.</summary>
    public void RemoveFetchingKey(Key key) => selector.RemoveFetchingKey(key);

    public void RemoveRunningInsert(SendableInsert insert, ISendableRequestItemKey token)
    {
        selector.RemoveRunningInsert(token);
        // Must remove here, because blocks selection and therefore creates cooldown cache entries.
        insert.ClearWakeupTime(clientContext);
    }

    public void CallFailure(SendableGet get, LowLevelGetException e, int prio, bool persistent)
    {
        if (!persistent)
        {
            get.OnFailure(e, null!, clientContext);
            return;
        }
        try
        {
            jobRunner.Queue(new PersistentJob(_ =>
            {
                get.OnFailure(e, null!, clientContext);
                return false;
            }), prio);
        }
        catch (PersistenceDisabledException)
        {
            Logger.Error(this, "callFailure() on a persistent request but database disabled", new Exception("error"));
        }
    }

    public void CallFailure(SendableInsert insert, LowLevelPutException e, int prio, bool persistent)
    {
        if (!persistent)
        {
            insert.OnFailure(e, null!, clientContext);
            return;
        }
        try
        {
            jobRunner.Queue(new PersistentJob(ctx =>
            {
                insert.OnFailure(e, null!, ctx);
                return false;
            }), prio);
        }
        catch (PersistenceDisabledException)
        {
            Logger.Error(this, "callFailure() on a persistent request but database disabled", new Exception("error"));
        }
    }

    public ClientContext GetContext() => clientContext;

    public bool AddToFetching(Key key) => selector.AddToFetching(key);

    public bool AddRunningInsert(SendableInsert insert, ISendableRequestItemKey token) => selector.AddRunningInsert(token);

    public bool HasFetchingKey(Key key, BaseSendableGet? getterWaiting, bool persistent) => selector.HasKey(key, null);

    public long CountPersistentWaitingKeys() => schedCore?.CountWaitingKeys() ?? 0;

    public bool IsInsertScheduler() => isInsertScheduler;

    public void WakeStarter() => starter.WakeUp();

    public byte[] SaltKey(bool persistent, Key key) => persistent ? schedCore!.SaltKey(key) : schedTransient.SaltKey(key);

    internal Node.Node GetNode() => node;

    public IKeySalter GetGlobalKeySalter(bool persistent) => persistent ? schedCore! : schedTransient;

    public ClientRequestSelector GetSelector() => selector;
}
