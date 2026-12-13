using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using SplitFileFetcherStorageKey = Freenet.Client.Async.SplitFileFetcherStorage.SplitFileFetcherStorageKey;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/** Actually does the splitfile fetch. Only one fetcher object for an entire splitfile.
 * 
 * PERSISTENCE: Not persistent, recreated on startup by SplitFileFetcher. */
public class SplitFileFetcherGet : SendableGet, IHasKeyListener {
    
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileFetcherGet));


    internal SplitFileFetcher parent;
    internal SplitFileFetcherStorage storage;

    public SplitFileFetcherGet(SplitFileFetcher fetcher, SplitFileFetcherStorage storage) : base(fetcher.parent, fetcher.realTimeFlag) {
        this.parent = fetcher;
        this.storage = storage;
    }

    public override ClientKey GetKey(ISendableRequestItem token) {
        SplitFileFetcherStorageKey key = (SplitFileFetcherStorage.SplitFileFetcherStorageKey) token;
        if(key.get != storage) throw new ArgumentException();
        return storage.GetKey(key);
    }

    public override Key[] ListKeys() {
        return storage.ListUnfetchedKeys();
    }

    public override FetchContext GetContext() {
        return parent.blockFetchContext;
    }

    public override void OnFailure(LowLevelGetException e, ISendableRequestItem token,
            ClientContext context) {
        FetchException fe = TranslateException(e);
        if(fe.IsDefinitelyFatal()) {
            // If the error is definitely-fatal it means there is either a serious local problem
            // or the inserted data was corrupt. So we fail the entire splitfile immediately.
            // We don't track which blocks have fatally failed.
            if(logMINOR) Logger.Minor(this, "Fatal failure: "+fe+" for "+token);
            parent.Fail(fe);
        } else {
            SplitFileFetcherStorage.SplitFileFetcherStorageKey key = (SplitFileFetcherStorageKey) token;
            if(key.get != storage) throw new ArgumentException();
            storage.OnFailure(key, fe);
        }
    }
    
    public override long GetWakeupTime(ClientContext context, long now) {
        long wakeTime = storage.GetCooldownWakeupTime(now);
        if(wakeTime == 0) return 0;
        return wakeTime;
    }

    public override long GetCooldownWakeup(ISendableRequestItem token, ClientContext context) {
        SplitFileFetcherStorageKey key = (SplitFileFetcherStorageKey) token;
        return storage.segments[key.segmentNumber].GetCooldownTime(key.blockNumber);
    }

    public override bool PreRegister(ClientContext context, bool toNetwork) {
        if(!toNetwork) return false;
        // Notify clients of all the work we've done checking the datastore.
        if(parent.LocalRequestOnly()) {
            storage.FinishedCheckingDatastoreOnLocalRequest(context);
            return true;
        } else {
            storage.SetHasCheckedStore(context);
        }
        parent.ToNetwork();
        parent.parent.NotifyClients(context);
        return false;
    }

    public override short GetPriorityClass() {
        return parent.GetPriorityClass();
    }

    /** Choose a random key to fetch. Must not modify anything that is persisted. */
    public override ISendableRequestItem ChooseKey(IKeysFetchingLocally keys, ClientContext context) {
        return storage.ChooseRandomKey();
    }

    public override long CountAllKeys(ClientContext context) {
        return storage.CountUnfetchedKeys();
    }

    public override long CountSendableKeys(ClientContext context) {
        return storage.CountSendableKeys();
    }

    public override bool IsCancelled() {
        // FIXME locking on this is a bit different to the old code ... is it safe?
        return parent.HasFinished();
    }

    public override IRequestClient GetClient() {
        return parent.parent.GetClient();
    }

    public override ClientRequester GetClientRequest() {
        return parent.parent;
    }

    public override bool IsSSK() {
        return false;
    }

    /**
     * Schedule the fetch.
     * @param context
     * @param ignoreStore If true, don't check the datastore before re-registering the requests to
     * run. Should be true when rescheduling after a normal cooldown, false after recovering from
     * data corruption (the blocks may still be in the store), false otherwise.
     */
    public virtual void Schedule(ClientContext context, bool ignoreStore) {
        ClientRequestScheduler sched = context.GetChkFetchScheduler(realTimeFlag);
        IBlockSet blocks = parent.blockFetchContext.blocks;
        sched.Register(this, new SendableGet[] { this }, persistent, blocks, ignoreStore);
    }

    public virtual IKeyListener MakeKeyListener(ClientContext context, bool onStartup) {
        return storage.keyListener;
    }

    public virtual void Cancel(ClientContext context) {
        Unregister(context, parent.GetPriorityClass());
    }

    /** Has preRegister() been called? */
    public virtual bool HasQueued() {
        return storage.HasCheckedStore();
    }

    protected override IClientGetState GetClientGetState() {
        return parent;
    }

    public virtual byte[] GetWantedKey() {
        return null;
    }
    
}
