using Freenet.Crypt;
using Freenet.Support.Api;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Async;

/// <summary>
/// Converted from freenet.client.async.ClientContext: the shared context passed to client-layer
/// objects (persistent buckets, requests) when they are resumed after a restart.
/// <para>
/// Only the members needed by the storage layer are declared here; the rest are converted with
/// the client layer (phase 3) in another part of this partial class.
/// </para>
/// </summary>
public partial class ClientContext
{
    /// <summary>Filename generator for persistent temp files.</summary>
    public FilenameGenerator persistentFG;

    /// <summary>Tracks persistent temp files (registering them so they are not deleted on startup).</summary>
    public IPersistentFileTracker persistentFileTracker;

    /// <summary>The persistent temp bucket factory.</summary>
    public PersistentTempBucketFactory persistentBucketFactory;

    /// <summary>A fast, non-cryptographic random source (e.g. for padding).</summary>
    public Freenet.Compat.JavaRandom fastWeakRandom;

    private MasterSecret persistentMasterSecret;

    /// <summary>The master secret for persistent encrypted temp files (set once the client layer starts).</summary>
    public MasterSecret GetPersistentMasterSecret()
    {
        lock (this) return persistentMasterSecret;
    }

    public void SetPersistentMasterSecret(MasterSecret secret)
    {
        lock (this) persistentMasterSecret = secret;
    }
}

// Scheduler and executor members (port of the rest of freenet.client.async.ClientContext).
// The full constructor arrives with NodeClientCore; until then these are set directly.
public partial class ClientContext
{
    private ClientRequestScheduler? sskFetchSchedulerBulk;
    private ClientRequestScheduler? chkFetchSchedulerBulk;
    private ClientRequestScheduler? sskInsertSchedulerBulk;
    private ClientRequestScheduler? chkInsertSchedulerBulk;
    private ClientRequestScheduler? sskFetchSchedulerRT;
    private ClientRequestScheduler? chkFetchSchedulerRT;
    private ClientRequestScheduler? sskInsertSchedulerRT;
    private ClientRequestScheduler? chkInsertSchedulerRT;

    /// <summary>The main executor for the node. Jobs for transient requests run here.</summary>
    public Freenet.Support.IExecutor mainExecutor = null!;

    /// <summary>The job runner for persistent requests.</summary>
    public IPersistentJobRunner jobRunner = null!;

    /// <summary>Runs transient "persistent jobs" immediately on the executor.</summary>
    public IPersistentJobRunner dummyJobRunner = null!;

    public RandomSource random = null!;
    public Freenet.Support.ITicker ticker = null!;
    public DatastoreChecker? checker;
    public long bootID;

    /// <summary>Set the schedulers (port of ClientContext.init(RequestStarterGroup, ...)).</summary>
    public void InitSchedulers(ClientRequestScheduler chkFetchBulk, ClientRequestScheduler sskFetchBulk, ClientRequestScheduler chkInsertBulk, ClientRequestScheduler sskInsertBulk,
        ClientRequestScheduler chkFetchRT, ClientRequestScheduler sskFetchRT, ClientRequestScheduler chkInsertRT, ClientRequestScheduler sskInsertRT)
    {
        chkFetchSchedulerBulk = chkFetchBulk;
        sskFetchSchedulerBulk = sskFetchBulk;
        chkInsertSchedulerBulk = chkInsertBulk;
        sskInsertSchedulerBulk = sskInsertBulk;
        chkFetchSchedulerRT = chkFetchRT;
        sskFetchSchedulerRT = sskFetchRT;
        chkInsertSchedulerRT = chkInsertRT;
        sskInsertSchedulerRT = sskInsertRT;
    }

    public ClientRequestScheduler GetSskFetchScheduler(bool realTime) => (realTime ? sskFetchSchedulerRT : sskFetchSchedulerBulk)!;

    public ClientRequestScheduler GetChkFetchScheduler(bool realTime) => (realTime ? chkFetchSchedulerRT : chkFetchSchedulerBulk)!;

    public ClientRequestScheduler GetSskInsertScheduler(bool realTime) => (realTime ? sskInsertSchedulerRT : sskInsertSchedulerBulk)!;

    public ClientRequestScheduler GetChkInsertScheduler(bool realTime) => (realTime ? chkInsertSchedulerRT : chkInsertSchedulerBulk)!;

    public Freenet.Node.IRequestScheduler GetFetchScheduler(bool ssk, bool realTime) => ssk ? GetSskFetchScheduler(realTime) : GetChkFetchScheduler(realTime);

    public IPersistentJobRunner GetJobRunner(bool persistent) => persistent ? jobRunner : dummyJobRunner;

    public Freenet.Support.IExecutor GetMainExecutor() => mainExecutor;
}

// The remaining members of freenet.client.async.ClientContext (set by NodeClientCore at startup;
// tests set the ones they need directly).
public partial class ClientContext
{
    private Freenet.Node.UserAlerts.UserAlertManager? alerts;
    public ArchiveManager archiveManager = null!;
    public TempBucketFactory tempBucketFactory = null!;
    public ILockableRandomAccessBufferFactory tempRAFFactory = null!;
    public ILockableRandomAccessBufferFactory persistentRAFFactory = null!;
    public IHealingQueue? healingQueue;
    public USKManager uskManager = null!;
    public FilenameGenerator fg = null!;
    public Freenet.Support.Compress.RealCompressor rc = null!;
    public IDownloadCache? downloadCache;
    public Freenet.Support.MemoryLimitedJobRunner memoryLimitedJobRunner = null!;
    public MasterSecret? cryptoSecretTransient;
    public Freenet.Client.Filter.ILinkFilterExceptionProvider? linkFilterExceptionProvider;
    public FetchContext? defaultPersistentFetchContext;
    public InsertContext? defaultPersistentInsertContext;
    public IFileRandomAccessBufferFactory? fileRAFTransient;
    public IFileRandomAccessBufferFactory? fileRAFPersistent;
    public Freenet.Config.Config? config;

    public Freenet.Clients.Fcp.PersistentRequestRoot? persistentRoot;

    /// <summary>For tests: the fields are set directly.</summary>
    public ClientContext() { }

    public ClientContext(long bootID, ClientLayerPersister jobRunner, Freenet.Support.IExecutor mainExecutor,
        ArchiveManager archiveManager, PersistentTempBucketFactory ptbf, TempBucketFactory tbf, IPersistentFileTracker tracker,
        IHealingQueue hq, USKManager uskManager, RandomSource strongRandom, Freenet.Compat.JavaRandom fastWeakRandom,
        Freenet.Support.ITicker ticker, Freenet.Support.MemoryLimitedJobRunner memoryLimitedJobRunner, FilenameGenerator fg, FilenameGenerator persistentFG,
        ILockableRandomAccessBufferFactory rafFactory, ILockableRandomAccessBufferFactory persistentRAFFactory,
        IFileRandomAccessBufferFactory fileRAFTransient, IFileRandomAccessBufferFactory fileRAFPersistent,
        Freenet.Support.Compress.RealCompressor rc, DatastoreChecker checker, Freenet.Clients.Fcp.PersistentRequestRoot persistentRoot, MasterSecret cryptoSecretTransient,
        Freenet.Client.Filter.ILinkFilterExceptionProvider? linkFilterExceptionProvider,
        FetchContext defaultPersistentFetchContext, InsertContext defaultPersistentInsertContext, Freenet.Config.Config config)
    {
        this.bootID = bootID;
        this.jobRunner = jobRunner;
        this.mainExecutor = mainExecutor;
        this.random = strongRandom;
        this.archiveManager = archiveManager;
        this.persistentBucketFactory = ptbf;
        this.persistentFileTracker = ptbf;
        this.tempBucketFactory = tbf;
        this.healingQueue = hq;
        this.uskManager = uskManager;
        this.fastWeakRandom = fastWeakRandom;
        this.ticker = ticker;
        this.fg = fg;
        this.persistentFG = persistentFG;
        this.persistentRAFFactory = persistentRAFFactory;
        this.fileRAFPersistent = fileRAFPersistent;
        this.fileRAFTransient = fileRAFTransient;
        this.rc = rc;
        this.checker = checker;
        this.linkFilterExceptionProvider = linkFilterExceptionProvider;
        this.memoryLimitedJobRunner = memoryLimitedJobRunner;
        this.tempRAFFactory = rafFactory;
        this.persistentRoot = persistentRoot;
        this.dummyJobRunner = new DummyJobRunner(mainExecutor, this);
        this.defaultPersistentFetchContext = defaultPersistentFetchContext;
        this.defaultPersistentInsertContext = defaultPersistentInsertContext;
        this.cryptoSecretTransient = cryptoSecretTransient;
        this.config = config;
    }

    public void Init(Freenet.Node.UserAlerts.UserAlertManager alerts)
    {
        this.alerts = alerts;
    }

    /// <summary>init(RequestStarterGroup, UserAlertManager): take the schedulers from the starters.</summary>
    public void Init(Freenet.Node.RequestStarterGroup starters, Freenet.Node.UserAlerts.UserAlertManager alerts)
    {
        InitSchedulers(starters.chkFetchSchedulerBulk, starters.sskFetchSchedulerBulk, starters.chkPutSchedulerBulk, starters.sskPutSchedulerBulk,
            starters.chkFetchSchedulerRT, starters.sskFetchSchedulerRT, starters.chkPutSchedulerRT, starters.sskPutSchedulerRT);
        this.alerts = alerts;
    }

    /// <summary>Starts an insert: on the job runner if persistent, otherwise now (may throw InsertException).</summary>
    public void Start(ClientPutter inserter)
    {
        if (inserter.Persistent())
        {
            jobRunner.Queue(new PersistentJob(context =>
            {
                try { inserter.Start(false, context); }
                catch (InsertException e) { inserter.client.OnFailure(e, inserter); }
                return true;
            }), NativeThread.NORM_PRIORITY);
        }
        else inserter.Start(false, this);
    }

    /// <summary>Starts a fetch: on the job runner if persistent, otherwise now (may throw FetchException).</summary>
    public void Start(ClientGetter getter)
    {
        if (getter.Persistent())
        {
            jobRunner.Queue(new PersistentJob(context =>
            {
                try { getter.Start(context); }
                catch (FetchException e) { getter.clientCallback.OnFailure(e, getter); }
                return true;
            }), NativeThread.NORM_PRIORITY);
        }
        else getter.Start(this);
    }

    /// <summary>Starts a site insert: on the job runner if persistent, otherwise now.</summary>
    public void Start(BaseManifestPutter inserter)
    {
        if (inserter.Persistent())
        {
            jobRunner.Queue(new PersistentJob(context =>
            {
                try { inserter.Start(context); }
                catch (InsertException e) { inserter.cb.OnFailure(e, inserter); }
                return true;
            }), NativeThread.NORM_PRIORITY);
        }
        else inserter.Start(this);
    }

    /// <summary>The temp bucket factory for a request: persistent (survives restarts) or not.</summary>
    public IBucketFactory GetBucketFactory(bool persistent) => persistent ? persistentBucketFactory : tempBucketFactory;

    public void PostUserAlert(Freenet.Node.UserAlerts.IUserAlert alert)
    {
        if (alerts == null)
            ticker.QueueTimedJob(new Freenet.Compat.Runnable(() => alerts!.Register(alert)), "Post alert", 0L, false, false);
        else
            alerts.Register(alert);
    }

    public void SetDownloadCache(IDownloadCache cache) => downloadCache = cache;

    public FetchContext GetDefaultPersistentFetchContext() => new FetchContext(defaultPersistentFetchContext!, FetchContext.IDENTICAL_MASK);

    public InsertContext GetDefaultPersistentInsertContext() => new InsertContext(defaultPersistentInsertContext!, new Freenet.Client.Events.SimpleEventProducer());

    public IFileRandomAccessBufferFactory? GetFileRandomAccessBufferFactory(bool persistent) => persistent ? fileRAFPersistent : fileRAFTransient;

    public ILockableRandomAccessBufferFactory GetRandomAccessBufferFactory(bool persistent) => persistent ? persistentRAFFactory : tempBucketFactory;

    public Freenet.Config.Config? GetConfig() => config;
}
