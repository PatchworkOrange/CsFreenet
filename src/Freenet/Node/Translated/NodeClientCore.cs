using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using static Freenet.Compat.TimeUnit;
using PHYSICAL_THREAT_LEVEL = Freenet.Node.SecurityLevels.PHYSICAL_THREAT_LEVEL;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/**
 * The connection between the node and the client layer.
 */
public partial class NodeClientCore : IPersistable {
	// max number of healing inserts. If a 320 MiB file succeeds just barely,
	// it has about 10.000 blocks eligible for healing (10_000 x 32 kiB).
	// lifetime of large files is currently 7-14 days, so at 10_000 max keys,
	// a 320 MiB file stays alive if one person accesses it every 10 days.
	// a 3GiB file stays alive if it is downloaded by one person per day.
	// 8k means that up to 250 MiB of memory are needed
	// when a file of 250MiB or more succeeds just barely.
	private const int MAX_RUNNING_HEALING_INSERTS = 8192;
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeClientCore));


	/**
	 * @deprecated Use {@link #getBandwidthStatsPutter()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly PersistentStatsPutter bandwidthStatsPutter;

	/**
	 * @deprecated Use {@link #getUskManager()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly USKManager uskManager;
	public readonly ArchiveManager archiveManager;

	/**
	 * @deprecated Use {@link #getRequestStarters()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly RequestStarterGroup requestStarters;
	private readonly IHealingQueue healingQueue;
	public readonly MemoryLimitedJobRunner memoryLimitedJobRunner;
	/**
	 * <p>Must be included as a hidden field in order for any dangerous HTTP operation to complete successfully.</p>
	 * <p>The name of the variable is badly chosen: formPassword is an <a href="https://www.owasp.org/index.php/Cross-Site_Request_Forgery_%28CSRF%29">
	 * anti-CSRF token</a>. As for when to use one, two rules:</p>
	 * <p>1) if you're changing server side state, you need a POST request</p>
	 * <p>2) all POST requests need an anti-CSRF token (the exception being a login page, where credentials -that are unpredictable to an attacker-
	 * are exchanged).</p>
	 * <p>In practice this means that you must use POST whenever the request can change anything such as your database contents. Other words for this would
	 * be requests which change your database or "write" requests. Read-only requests can be GET.
	 * When processing the POST-request, you MUST validate that the received password matches this variable. If it does not, you must NOT process the request.
	 * In particular, you must NOT modify anything.</p>
	 * <p>To produce a form which already contains the password, use {@link PluginRespirator#addFormChild(freenet.support.HTMLNode, String, String)}.</p>
	 * <p>To validate that the right password was received, use {@link WebInterfaceToadlet#isFormPassword(HTTPRequest)}.</p>
	 * @deprecated Use {@link #getFormPassword()} instead of accessing this directly
	 */
	public readonly string formPassword;

	internal ProgramDirectory downloadsDir;
	private FileInfo[] downloadAllowedDirs;
	private bool includeDownloadDir;
	private bool downloadAllowedEverywhere;
	private bool downloadDisabled;
	private FileInfo[] uploadAllowedDirs;
	private bool uploadAllowedEverywhere;

	/**
	 * @deprecated Use {@link #getTempFilenameGenerator()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly FilenameGenerator tempFilenameGenerator;

	/**
	 * @deprecated Use {@link #getPersistentFilenameGenerator()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly FilenameGenerator persistentFilenameGenerator;

	/**
	 * @deprecated Use {@link #getTempBucketFactory()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly TempBucketFactory tempBucketFactory;

	/**
	 * @deprecated Use {@link #getPersistentTempBucketFactory()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly PersistentTempBucketFactory persistentTempBucketFactory;
	private readonly DiskSpaceCheckingRandomAccessBufferFactory persistentDiskChecker;
	public readonly MaybeEncryptedRandomAccessBufferFactory persistentRAFFactory;

	/**
	 * @deprecated Use {@link #getClientLayerPersister()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly ClientLayerPersister clientLayerPersister;

	/**
	 * @deprecated Use {@link #getNode()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly Freenet.Node.Node node;
	public readonly RequestTracker tracker;

	/**
	 * @deprecated Use {@link #getNodeStats()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	internal NodeStats nodeStats;

	/**
	 * @deprecated Use {@link #getRandom()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly RandomSource random;
	internal ProgramDirectory tempDir;	// Persistent temporary buckets
	internal ProgramDirectory persistentTempDir;

	/**
	 * @deprecated Use {@link #getAlerts()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly UserAlertManager alerts;
	internal TextModeClientInterfaceServer tmci;

	/**
	 * @deprecated Use {@link #getDirectTMCI()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	internal TextModeClientInterface directTMCI;
	private readonly PersistentRequestRoot fcpPersistentRoot;
	internal FCPServer fcpServer;
	internal FProxyToadlet fproxyServlet;
	internal SimpleToadletServer toadletContainer;
	public readonly RealCompressor compressor;
	/** If true, requests are resumed lazily i.e. startup does not block waiting for them. */
	protected internal readonly Persister persister;

	/**
	 * @deprecated Use {@link #getStoreChecker()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly DatastoreChecker storeChecker;
	/** How much disk space must be free when starting a long-term, unpredictable duration job such
	 * as a big download? */
	private long minDiskFreeLongTerm;
	/** How much disk space must be free when starting a quick but disk-heavy job such as
	 * completing a download? */
	private long minDiskFreeShortTerm;
	private readonly MasterSecret cryptoSecretTransient;

	/**
	 * @deprecated Use {@link #getClientContext()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but directly accessing it is. */
	public readonly ClientContext clientContext;

	private static int maxBackgroundUSKFetchers;	// Client stuff that needs to be configged - FIXME
	internal const int MAX_ARCHIVE_HANDLERS = 200; // don't take up much RAM... FIXME
	internal static readonly long MAX_CACHED_ARCHIVE_DATA = 32 * 1024 * 1024; // make a fixed fraction of the store by default? FIXME
	internal static readonly long MAX_ARCHIVED_FILE_SIZE = 1024 * 1024; // arbitrary... FIXME
	internal static readonly int MAX_CACHED_ELEMENTS = 256 * 1024; // equally arbitrary! FIXME hopefully we can cache many of these though
	private IUserAlert startingUpAlert;
	private bool alwaysCommit;
	private readonly PluginStores pluginStores;
	private bool lazyStartDatastoreChecker;

	private bool finishedInitStorage;
	private bool finishingInitStorage;

	internal NodeClientCore(Freenet.Node.Node node, Freenet.Config.Config config, SubConfig nodeConfig, SubConfig installConfig, int portNumber, int sortOrder, SimpleFieldSet oldConfig, SubConfig fproxyConfig, SimpleToadletServer toadlets, DatabaseKey databaseKey, MasterSecret persistentSecret) {
		this.node = node;
		this.tracker = node.GetTracker();
		this.nodeStats = node.GetNodeStats();
		this.random = node.GetRandom();
		this.pluginStores = new PluginStores(node, installConfig);

		nodeConfig.Register("lazyStartDatastoreChecker", false, sortOrder++, true, false,
				    "NodeClientCore.lazyStartDatastoreChecker",
				    "NodeClientCore.lazyStartDatastoreCheckerLong",
				    new BooleanCallback_Anon1(this));
		lazyStartDatastoreChecker = nodeConfig.GetBoolean("lazyStartDatastoreChecker");

		storeChecker =
				new DatastoreChecker(node, lazyStartDatastoreChecker, node.GetExecutor(),
						     "Datastore checker");
		byte[] pwdBuf = new byte[16];
		random.NextBytes(pwdBuf);
		compressor = new RealCompressor();
		this.formPassword = Base64.Encode(pwdBuf);
		alerts = new UserAlertManager(this);
		persister =
				new ConfigurablePersister(this, nodeConfig, "clientThrottleFile",
							  "client-throttle.dat", sortOrder++, true,
							  false,
							  "NodeClientCore.fileForClientStats",
							  "NodeClientCore.fileForClientStatsLong",
							  node.GetTicker(), node.GetRunDir());

		SimpleFieldSet throttleFS = persister.JRead();
		if (logMINOR)
			Logger.Minor(this, "Read throttleFS:\n" + throttleFS);

		if (logMINOR)
			Logger.Minor(this, "Serializing RequestStarterGroup from:\n" + throttleFS);

		// Temp files

		this.tempDir =
				node.SetupProgramDir(installConfig, "tempDir",
						     node.RunDir().File("temp").ToString(),
						     "NodeClientCore.tempDir",
						     "NodeClientCore.tempDirLong", nodeConfig);

		// FIXME remove back compatibility hack.
		FileInfo oldTemp = node.RunDir().File("temp-" + node.GetDarknetPortNumber());
		if (oldTemp.JExists() && oldTemp.IsDirectory() && !FileUtil
				.JEquals(tempDir.dir, oldTemp)) {
			Console.Error.WriteLine("Deleting old temporary dir: " + oldTemp);
			try {
				FileUtil.SecureDeleteAll(oldTemp);
			} catch (IOException e) {
				// Ignore.
			}
		}

		FileUtil.SetOwnerRWX(GetTempDir());

		try {
			tempFilenameGenerator =
					new FilenameGenerator(random, true, GetTempDir().FullName, "temp-");
		} catch (IOException e) {
			string
					msg =
					"Could not find or create temporary directory (filename generator)";
			throw new NodeInitException(NodeInitException.EXIT_BAD_DIR, msg);
		}

		uskManager = new USKManager(this);

		// Persistent temp files
		nodeConfig.Register("encryptPersistentTempBuckets", true, sortOrder++, true, false,
				    "NodeClientCore.encryptPersistentTempBuckets",
				    "NodeClientCore.encryptPersistentTempBucketsLong",
				    new BooleanCallback_Anon2(this));

		this.persistentTempDir =
				node.SetupProgramDir(installConfig, "persistentTempDir",
						     node.UserDir().File("persistent-temp")
								     .ToString(),
						     "NodeClientCore.persistentTempDir",
						     "NodeClientCore.persistentTempDirLong",
						     nodeConfig);

		fcpPersistentRoot = new PersistentRequestRoot();
		try {
			this.persistentTempBucketFactory =
					new PersistentTempBucketFactory(persistentTempDir.Dir(),
									"freenet-temp-",
									node.GetRandom(),
									node.GetFastWeakRandom(),
									nodeConfig.GetBoolean(
											"encryptPersistentTempBuckets"));
			this.persistentFilenameGenerator = persistentTempBucketFactory.fg;
		} catch (IOException e) {
			string
					msg =
					"Could not find or create persistent temporary directory: "
					+ e;
			e.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_BAD_DIR, msg);
		}

		// Delete the old blob file. We don't use it now, and it uses a lot of disk space.
		// Hopefully it will free up enough space for auto-migration...
		FileInfo oldBlobFile = JavaIO.NewFile(persistentTempDir.Dir(), "persistent-blob.tmp");
		if (oldBlobFile.JExists()) {
			Console.Error.WriteLine("Deleting " + oldBlobFile);
			if (persistentTempBucketFactory.IsEncrypting()) {
				try {
					FileUtil.SecureDelete(oldBlobFile);
				} catch (IOException e) {
					Console.Error.WriteLine("Unable to delete old blob file "
							   + oldBlobFile + " : error: " + e);
					Console.Error.WriteLine("Please delete " + oldBlobFile
							   + " yourself.");
				}
			} else {
				oldBlobFile.JDelete();
			}
		}

		// Allocate 10% of the RAM to the RAMBucketPool by default
		int defaultRamBucketPoolSize;
		long maxMemory = NodeStarter.GetMemoryLimitMB();
		if (maxMemory < 0)
			defaultRamBucketPoolSize = 10;
		else {
			// 10% of memory above 64MB, with a minimum of 1MB.
			defaultRamBucketPoolSize =
					(int) Math.Min(int.MaxValue, ((maxMemory - 64) / 10));
			if (defaultRamBucketPoolSize <= 0)
				defaultRamBucketPoolSize = 1;
		}

		// Max bucket size 5% of the total, minimum 32KB (one block, vast majority of buckets)
		long maxBucketSize = Math.Max((int)32768, (defaultRamBucketPoolSize * 1024 * 1024) / 20);

		nodeConfig.Register("maxRAMBucketSize",
				    SizeUtil.FormatSizeWithoutSpace(maxBucketSize), sortOrder++,
				    true, false, "NodeClientCore.maxRAMBucketSize",
				    "NodeClientCore.maxRAMBucketSizeLong", new LongCallback_Anon1(this), true);

		nodeConfig.Register("RAMBucketPoolSize", defaultRamBucketPoolSize + "MiB",
				    sortOrder++, true, false, "NodeClientCore.ramBucketPoolSize",
				    "NodeClientCore.ramBucketPoolSizeLong", new LongCallback_Anon2(this), true);

		nodeConfig.Register("encryptTempBuckets", true, sortOrder++, true, false,
				    "NodeClientCore.encryptTempBuckets",
				    "NodeClientCore.encryptTempBucketsLong", new BooleanCallback_Anon3(this));

		InitDiskSpaceLimits(nodeConfig, sortOrder);

		cryptoSecretTransient = new MasterSecret();
		tempBucketFactory =
				new TempBucketFactory(node.GetExecutor(), tempFilenameGenerator,
						      nodeConfig.GetLong("maxRAMBucketSize"),
						      nodeConfig.GetLong("RAMBucketPoolSize"),
						      node.GetFastWeakRandom(),
						      nodeConfig.GetBoolean("encryptTempBuckets"),
						      minDiskFreeShortTerm, cryptoSecretTransient);

		bandwidthStatsPutter = new PersistentStatsPutter();

		clientLayerPersister = new ClientLayerPersister(node.GetExecutor(), node.GetTicker(),
								node, this,
								persistentTempBucketFactory,
								tempBucketFactory,
								bandwidthStatsPutter);

		SemiOrderedShutdownHook shutdownHook = SemiOrderedShutdownHook.Get();

		shutdownHook.AddEarlyJob(new NativeThread_Anon1(this));

		shutdownHook.AddEarlyJob(
				new NativeThread_Anon2(this));

		shutdownHook.AddLateJob(
				new NativeThread_Anon3(this));

		archiveManager =
				new ArchiveManager(MAX_ARCHIVE_HANDLERS, MAX_CACHED_ARCHIVE_DATA,
						   MAX_ARCHIVED_FILE_SIZE, MAX_CACHED_ELEMENTS,
						   tempBucketFactory);

		healingQueue = new SimpleHealingQueue(
				new InsertContext(
						0, 2, 0, 0, new SimpleEventProducer(),
						false, Node.FORK_ON_CACHEABLE_DEFAULT, false,
						ICompressor.DEFAULT_COMPRESSORDESCRIPTOR, 0, 0,
						InsertContext.CompatibilityMode.COMPAT_DEFAULT),
				RequestStarter.PREFETCH_PRIORITY_CLASS, MAX_RUNNING_HEALING_INSERTS,
				new HealingDecisionSupplier(node.GetLocation, node.IsOpennetEnabled));

		PooledFileRandomAccessBufferFactory raff =
				new PooledFileRandomAccessBufferFactory(persistentFilenameGenerator,
									node.GetFastWeakRandom());
		persistentDiskChecker =
				new DiskSpaceCheckingRandomAccessBufferFactory(raff,
									       persistentTempDir
											       .Dir(),
									       minDiskFreeLongTerm
									       + tempBucketFactory
											       .GetMaxRamUsed());
		persistentRAFFactory =
				new MaybeEncryptedRandomAccessBufferFactory(persistentDiskChecker,
									    nodeConfig.GetBoolean(
											    "encryptPersistentTempBuckets"));
		persistentTempBucketFactory.SetDiskSpaceChecker(persistentDiskChecker);
		IHighLevelSimpleClient client = MakeClient((short) 0, false, false);
		FetchContext defaultFetchContext = client.GetFetchContext();
		InsertContext defaultInsertContext = client.GetInsertContext(false);
		int
				maxMemoryLimitedJobThreads =
				Environment.ProcessorCount
				/ 2; // Some disk I/O ... tunable REDFLAG
		maxMemoryLimitedJobThreads =
				Math.Min(maxMemoryLimitedJobThreads,
					 node.GetNodeStats().GetThreadLimit() / 20);
		maxMemoryLimitedJobThreads = Math.Max((int)1, maxMemoryLimitedJobThreads);
		// FIXME review thread limits. This isn't just memory, it's CPU and disk as well, so we don't want it too big??
		// FIXME l10n the errors?
		nodeConfig.Register("memoryLimitedJobThreadLimit", maxMemoryLimitedJobThreads,
				    sortOrder++, true, false,
				    "NodeClientCore.memoryLimitedJobThreadLimit",
				    "NodeClientCore.memoryLimitedJobThreadLimitLong",
				    new IntCallback_Anon1(this), false);
		long defaultMemoryLimitedJobMemoryLimit = FECCodec.MIN_MEMORY_ALLOCATION;
		long overallMemoryLimit = NodeStarter.GetMemoryLimitBytes();
		if (overallMemoryLimit > 512 * 1024 * 1024) {
			// FIXME review default memory limits
			defaultMemoryLimitedJobMemoryLimit +=
					(overallMemoryLimit - 512 * 1024 * 1024) / 20;
		}
		nodeConfig.Register("memoryLimitedJobMemoryLimit",
				    defaultMemoryLimitedJobMemoryLimit, sortOrder++, true, false,
				    "NodeClientCore.memoryLimitedJobMemoryLimit",
				    "NodeClientCore.memoryLimitedJobMemoryLimitLong",
				    new LongCallback_Anon3(this), true);
		memoryLimitedJobRunner =
				new MemoryLimitedJobRunner(
						nodeConfig.GetLong("memoryLimitedJobMemoryLimit"),
						nodeConfig.GetInt("memoryLimitedJobThreadLimit"),
						node.GetExecutor(),
						RequestStarter.NUMBER_OF_PRIORITY_CLASSES);
		shutdownHook.AddEarlyJob(
				new NativeThread_Anon4(this));
		shutdownHook.AddLateJob(
				new NativeThread_Anon5(this));
		clientContext = new ClientContext(node.GetBootId(), clientLayerPersister, node.GetExecutor(),
						  archiveManager, persistentTempBucketFactory,
						  tempBucketFactory,
						  persistentTempBucketFactory, healingQueue,
						  uskManager, random, node.GetFastWeakRandom(),
						  node.GetTicker(), memoryLimitedJobRunner,
						  tempFilenameGenerator,
						  persistentFilenameGenerator, tempBucketFactory,
						  persistentRAFFactory,
						  tempBucketFactory.GetUnderlyingRAFFactory(),
						  persistentDiskChecker,
						  compressor, storeChecker, fcpPersistentRoot,
						  cryptoSecretTransient, toadlets,
						  defaultFetchContext, defaultInsertContext, config);
		compressor.SetClientContext(clientContext);
		storeChecker.SetContext(clientContext);
		clientLayerPersister.Start(clientContext);

		try {
			requestStarters =
					new RequestStarterGroup(node, this, portNumber, random,
								config, throttleFS, clientContext);
		} catch (InvalidConfigValueException e1) {
			throw new NodeInitException(NodeInitException.EXIT_BAD_CONFIG,
						    e1.ToString());
		}

		clientContext.Init(requestStarters, alerts);

		if (persistentSecret != null) {
			SetupMasterSecret(persistentSecret);
		}

		try {
			InitStorage(databaseKey);
		} catch (MasterKeysWrongPasswordException e) {
			Console.Error.WriteLine(
					"Cannot load persistent requests, awaiting password ...");
			node.SetDatabaseAwaitingPassword();
		}

		node.GetSecurityLevels().AddPhysicalThreatLevelListener(
				new SecurityLevelListener_Anon1(this));

		// Downloads directory

		this.downloadsDir =
				node.SetupProgramDir(nodeConfig, "downloadsDir",
						     node.UserDir().File("downloads").GetPath(),
						     "NodeClientCore.downloadsDir",
						     "NodeClientCore.downloadsDirLong",
						     L10n("couldNotFindOrCreateDir"),
						     (SubConfig) null);

		// Downloads allowed, uploads allowed

		nodeConfig.Register("downloadAllowedDirs", new string[]{"all"}, sortOrder++, true,
				    true, "NodeClientCore.downloadAllowedDirs",
				    "NodeClientCore.downloadAllowedDirsLong",
				    new StringArrCallback_Anon1(this));
		SetDownloadAllowedDirs(nodeConfig.GetStringArr("downloadAllowedDirs"));

		nodeConfig.Register("uploadAllowedDirs", new string[]{"all"}, sortOrder++, true,
				    true, "NodeClientCore.uploadAllowedDirs",
				    "NodeClientCore.uploadAllowedDirsLong",
				    new StringArrCallback_Anon2(this));
		SetUploadAllowedDirs(nodeConfig.GetStringArr("uploadAllowedDirs"));

		Logger.Normal(this, "Initializing USK Manager");
		Console.WriteLine("Initializing USK Manager");
		uskManager.Init(clientContext);

		nodeConfig.Register("maxBackgroundUSKFetchers", "64", sortOrder++, true, false,
				    "NodeClientCore.maxUSKFetchers",
				    "NodeClientCore.maxUSKFetchersLong", new IntCallback_Anon2(this), false);

		maxBackgroundUSKFetchers = nodeConfig.GetInt("maxBackgroundUSKFetchers");

		// This is all part of construction, not of start().
		// Some plugins depend on it, so it needs to be *created* before they are started.

		// TMCI
		try {
			tmci = TextModeClientInterfaceServer.MaybeCreate(node, this, config);
		} catch (IOException e) {
			e.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_TMCI,
						    "Could not start TMCI: " + e);
		}

		// FCP (including persistent requests so needs to start before FProxy)
		try {
			fcpServer =
					FCPServer.MaybeCreate(node, this, node.GetConfig(),
							      fcpPersistentRoot);
			clientContext.SetDownloadCache(fcpServer);
			if (!KilledDatabase())
				fcpServer.Load();
		} catch (IOException e) {
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_FCP,
						    "Could not start FCP: " + e);
		} catch (InvalidConfigValueException e) {
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_FCP,
						    "Could not start FCP: " + e);
		}

		// FProxy
		// FIXME this is a hack, the real way to do this is plugins
		this.alerts.Register(
				startingUpAlert =
						new SimpleUserAlert(true, L10n("startingUpTitle"),
								    L10n("startingUp"),
								    L10n("startingUpShort"),
								    IUserAlert.ERROR));
		this.alerts.Register(new SimpleUserAlert_Anon1(this, node));
		toadletContainer = toadlets;
		toadletContainer.SetBucketFactory(tempBucketFactory);

		nodeConfig.Register("alwaysCommit", false, sortOrder++, true, false,
				    "NodeClientCore.alwaysCommit",
				    "NodeClientCore.alwaysCommitLong",
				    new BooleanCallback_Anon4(this));
		alwaysCommit = nodeConfig.GetBoolean("alwaysCommit");
		alerts.Register(new DiskSpaceUserAlert(this));
		alerts.Register(new DatastoreTooSmallAlert(this));
	}

	protected internal virtual void UpdatePersistentRAFSpaceLimit() {
	    // The temp bucket factory may have to migrate everything to disk.
	    // So we add the RAM limit for the temp factory to the disk limit for the persistent one.
        if(persistentRAFFactory != null) {
            long size;
            lock (this) {
                size = minDiskFreeLongTerm;
            }
            size += tempBucketFactory.GetMaxRamUsed();
            persistentDiskChecker.SetMinDiskSpace(size);
        }
    }

    private void InitDiskSpaceLimits(SubConfig nodeConfig, int sortOrder) {
        nodeConfig.Register("minDiskFreeLongTerm", "1G", sortOrder++, true, true, "NodeClientCore.minDiskFreeLongTerm", "NodeClientCore.minDiskFreeLongTermLong", new LongCallback_Anon4(this), true);
        minDiskFreeLongTerm = nodeConfig.GetLong("minDiskFreeLongTerm");

        nodeConfig.Register("minDiskFreeShortTerm", "512M", sortOrder++, true, true, "NodeClientCore.minDiskFreeShortTerm", "NodeClientCore.minDiskFreeShortTermLong", new LongCallback_Anon5(this), true);
        minDiskFreeShortTerm = nodeConfig.GetLong("minDiskFreeShortTerm");
        // Do not register the UserAlert yet, since we haven't finished constructing stuff it uses.
    }

	internal virtual bool LateInitDatabase(DatabaseKey databaseKey) {
		Console.WriteLine("Late database initialisation: starting middle phase");
		try {
		    InitStorage(databaseKey);
		} catch (MasterKeysWrongPasswordException e) {
		    Logger.Error(this, "Impossible: can't load even though have key? "+(databaseKey != null));
		    return true;
		}
		// Don't actually start the database thread yet, messy concurrency issues.
		fcpServer.Load();
		Console.WriteLine("Late database initialisation completed.");
		return true;
	}

	/** Give ClientLayerPersister a filename and possibly an encryption key. May cause it to load,
	 * but can also be called afterwards to change where to write to.
	 * @param databaseKey The encryption key.
	 * @throws MasterKeysWrongPasswordException If it needs an encryption key.
	 */
	private void InitStorage(DatabaseKey databaseKey) {
	    clientLayerPersister.SetFilesAndLoad(node.GetNodeDir(), "client.dat",
	            node.WantEncryptedDatabase(), node.WantNoPersistentDatabase(), databaseKey, clientContext, requestStarters, random);
	}

	/** Must only be called after we have loaded master.keys */
	private void FinishInitStorage() {
	    bool success = false;
	    lock (this) {
	        if(finishedInitStorage || finishingInitStorage) return;
	        finishingInitStorage = true;
	    }
	    try {
	        persistentTempBucketFactory.CompletedInit(); // Only GC persistent-temp after a successful load.
	        success = true;
	    } finally {
	        lock (this) {
	            finishingInitStorage = false;
	            if(success)
	                finishedInitStorage = true;
	        }
	    }
    }

    private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("NodeClientCore." + key);
	}

    private static string L10n(string key, string pattern, string value) {
        return NodeL10n.GetBase().GetString("NodeClientCore." + key, pattern, value);
    }

	public virtual bool IsDownloadDisabled() {
		return downloadDisabled;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual void SetDownloadAllowedDirs(string[] val) {
		int x = 0;
		downloadAllowedEverywhere = false;
		includeDownloadDir = false;
		downloadDisabled = false;
		int i = 0;
		downloadAllowedDirs = new FileInfo[val.Length];
		for(i = 0; i < downloadAllowedDirs.Length; i++) {
			string s = val[i];
			if(s.JEquals("downloads")) includeDownloadDir = true;
			else if(s.JEquals("all")) downloadAllowedEverywhere = true;
			else downloadAllowedDirs[x++] = new FileInfo(val[i]);
		}
		if(x != i) {
			downloadAllowedDirs = JavaArrays.CopyOf(downloadAllowedDirs, x);
		}
		if(i == 0) {
			downloadDisabled = true;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual void SetUploadAllowedDirs(string[] val) {
		int x = 0;
		int i = 0;
		uploadAllowedEverywhere = false;
		uploadAllowedDirs = new FileInfo[val.Length];
		for(i = 0; i < uploadAllowedDirs.Length; i++) {
			string s = val[i];
			if(s.JEquals("all"))
				uploadAllowedEverywhere = true;
			else
				uploadAllowedDirs[x++] = new FileInfo(val[i]);
		}
		if(x != i) {
			uploadAllowedDirs = JavaArrays.CopyOf(uploadAllowedDirs, x);
		}
	}

	public virtual void Start(Freenet.Config.Config config) {

		persister.Start();

		requestStarters.Start();

		storeChecker.Start();
		if(fcpServer != null)
			fcpServer.MaybeStart();
        node.GetPluginManager().Start();
        node.GetIpDetector().ipDetectorManager.Start();
		if(tmci != null)
			tmci.Start();

		node.GetExecutor().Execute(new PrioRunnable_Anon1(this), "Startup completion thread");

	}

	public partial interface ISimpleRequestSenderCompletionListener {

		public void Completed(bool success);
	}

	/** UID -1 is used internally, so never generate it.
	 * It is not however a problem if a node does use it; it will slow its messages down
	 * by them being round-robin'ed in PeerMessageQueue with messages with no UID, that's
	 * all. */
	internal virtual long MakeUID() {
		while(true) {
			long uid = random.NextLong();
			if(uid != -1) return uid;
		}
	}

	/** Start an asynchronous fetch for the key, which will complete by calling
	 * tripPendingKey() if successful, as well as calling the listener in most cases.
	 * @param key The key to fetch.
	 * @param offersOnly If true, only fetch the key from nodes that have offered it, using GetOfferedKeys,
	 * don't do a normal fetch for it.
	 * @param listener The listener is called if we start a request and fail to fetch, and also in most
	 * cases on success or on not starting one. FIXME it may not always be called e.g. on fetching the data
	 * from the datastore - is this a problem?
	 * @param canReadClientCache Can this request read the client-cache?
	 * @param canWriteClientCache Can this request write the client-cache?
	 * @param realTimeFlag Is this a real-time request? False = this is a bulk request.
	 * @param localOnly If true, only check the datastore, don't create a request if nothing is found.
	 * @param ignoreStore If true, don't check the datastore, create a request immediately.
	 */
	public virtual void AsyncGet(Key key, bool offersOnly, IRequestCompletionListener listener, bool canReadClientCache, bool canWriteClientCache, bool realTimeFlag, bool localOnly, bool ignoreStore) {
		if(loopback != null) { LoopbackAsyncGet(key, listener, realTimeFlag); return; } // loopback
		long uid = MakeUID();
		bool isSSK = key is NodeSSK;
		RequestTag tag = new RequestTag(isSSK, RequestTag.START.ASYNC_GET, null, realTimeFlag, uid, node);
		if(!tracker.LockUID(uid, isSSK, false, false, true, realTimeFlag, tag)) {
			Logger.Error(this, "Could not lock UID just randomly generated: " + uid + " - probably indicates broken PRNG");
			listener.OnFailed(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR, "Could not lock random UID - serious PRNG problem???"));
			return;
		}
		tag.SetAccepted();
		short htl = node.MaxHTL();
		// If another node requested it within the ULPR period at a lower HTL, that may allow
		// us to cache it in the datastore. Find the lowest HTL fetching the key in that period,
		// and use that for purposes of deciding whether to cache it in the store.
		if(offersOnly) {
			htl = node.GetFailureTable().MinOfferedHTL(key, htl);
			if(logMINOR) Logger.Minor(this, "Using old HTL for GetOfferedKey: "+htl);
		}
		long startTime = Java.CurrentTimeMillis();
		AsyncGet(key, offersOnly, uid, new RequestSenderListener_Anon1(this, isSSK, key, listener, realTimeFlag, startTime, tag), tag, canReadClientCache, canWriteClientCache, htl, realTimeFlag, localOnly, ignoreStore);
	}

	/**
	 * Start an asynchronous fetch of the key in question, which will complete to the datastore.
	 * It will not decode the data because we don't provide a ClientKey. It will not return
	 * anything and will run asynchronously. Caller is responsible for unlocking the UID.
	 * @param key The key being fetched.
	 * @param offersOnly If true, only fetch the key from nodes that have offered it, using GetOfferedKeys,
	 * don't do a normal fetch for it.
	 * @param uid The UID of the request. This should already be locked, see the tag.
	 * @param tag The RequestTag for the request. In case of an error when starting it we will unlock it,
	 * but in other cases the listener should unlock it.
	 * @param listener Will be called by the request sender, if a request is started.
	 * However, for example, if we fetch it from the store, it will be returned via the
	 * tripPendingKeys mechanism.
	 * @param canReadClientCache Can this request read the client-cache?
	 * @param canWriteClientCache Can this request write the client-cache?
	 * @param htl The HTL to start the request at. See the caller, this can be modified in the case of
	 * fetching an offered key.
	 * @param realTimeFlag Is this a real-time request? False = this is a bulk request.
	 * @param localOnly If true, only check the datastore, don't create a request if nothing is found.
	 * @param ignoreStore If true, don't check the datastore, create a request immediately.
	 */
	internal virtual void AsyncGet(Key key, bool offersOnly, long uid, IRequestSenderListener listener, RequestTag tag, bool canReadClientCache, bool canWriteClientCache, short htl, bool realTimeFlag, bool localOnly, bool ignoreStore) {
		try {
			object o = node.MakeRequestSender(key, htl, uid, tag, null, localOnly, ignoreStore, offersOnly, canReadClientCache, canWriteClientCache, realTimeFlag);
			if(o is IKeyBlock) {
				tag.SetServedFromDatastore();
				listener.OnDataFoundLocally();
				return; // Already have it.
			}
			if(o == null) {
				listener.OnNotStarted(false);
				tag.UnlockHandler();
				return;
			}
			RequestSender rs = (RequestSender) o;
			rs.AddListener(listener);
			if(rs.uid != uid)
				tag.UnlockHandler();
			// Else it has started a request.
			if(logMINOR)
				Logger.Minor(this, "Started " + o + " for " + uid + " for " + key);
		} catch(Exception e) {
			Logger.Error(this, "Caught error trying to start request: " + e, e);
			listener.OnNotStarted(true);
		}
	}

	public virtual IClientKeyBlock RealGetKey(ClientKey key, bool localOnly, bool ignoreStore, bool canWriteClientCache, bool realTimeFlag) {
		if(key is ClientCHK)
			return RealGetCHK((ClientCHK) key, localOnly, ignoreStore, canWriteClientCache, realTimeFlag);
		else if(key is ClientSSK)
			return RealGetSSK((ClientSSK) key, localOnly, ignoreStore, canWriteClientCache, realTimeFlag);
		else
			throw new ArgumentException("Not a CHK or SSK: " + key);
	}

	/**
	 * Fetch a CHK.
	 * @param key
	 * @param localOnly
	 * @param ignoreStore
	 * @param canWriteClientCache Can we write to the client cache? This is a local request, so
	 * we can always read from it, but some clients will want to override to avoid polluting it.
	 * @return The fetched block.
	 * @throws LowLevelGetException
	 */
	internal virtual ClientCHKBlock RealGetCHK(ClientCHK key, bool localOnly, bool ignoreStore, bool canWriteClientCache, bool realTimeFlag) {
		long startTime = Java.CurrentTimeMillis();
		long uid = MakeUID();
		RequestTag tag = new RequestTag(false, RequestTag.START.LOCAL, null, realTimeFlag, uid, node);
		if(!tracker.LockUID(uid, false, false, false, true, realTimeFlag, tag)) {
			Logger.Error(this, "Could not lock UID just randomly generated: " + uid + " - probably indicates broken PRNG");
			throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
		}
		tag.SetAccepted();
		RequestSender rs = null;
		try {
			object o = node.MakeRequestSender(key.GetNodeCHK(), node.MaxHTL(), uid, tag, null, localOnly, ignoreStore, false, true, canWriteClientCache, realTimeFlag);
			if(o is CHKBlock)
				try {
					tag.SetServedFromDatastore();
					return new ClientCHKBlock((CHKBlock) o, key);
				} catch(CHKVerifyException e) {
					Logger.Error(this, "Does not verify: " + e, e);
					throw new LowLevelGetException(LowLevelGetException.DECODE_FAILED);
				}
			if(o == null)
				throw new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND_IN_STORE);
			rs = (RequestSender) o;
			bool rejectedOverload = false;
			short waitStatus = 0;
			while(true) {
				waitStatus = rs.WaitUntilStatusChange(waitStatus);
				if((!rejectedOverload) && (waitStatus & RequestSender.WAIT_REJECTED_OVERLOAD) != 0) {
					// See below; inserts count both
					requestStarters.RejectedOverload(false, false, realTimeFlag);
					rejectedOverload = true;
				}

				int status = rs.GetStatus();

				if(status == RequestSender.NOT_FINISHED)
					continue;

				if(status != RequestSender.TIMED_OUT && status != RequestSender.GENERATED_REJECTED_OVERLOAD && status != RequestSender.INTERNAL_ERROR) {
					if(logMINOR)
						Logger.Minor(this, "CHK fetch cost " + rs.GetTotalSentBytes() + '/' + rs.GetTotalReceivedBytes() + " bytes (" + status + ')');
					nodeStats.localChkFetchBytesSentAverage.Report(rs.GetTotalSentBytes());
					nodeStats.localChkFetchBytesReceivedAverage.Report(rs.GetTotalReceivedBytes());
					if(status == RequestSender.SUCCESS)
						// See comments above declaration of successful* : We don't report sent bytes here.
						//nodeStats.successfulChkFetchBytesSentAverage.report(rs.getTotalSentBytes());
						nodeStats.successfulChkFetchBytesReceivedAverage.Report(rs.GetTotalReceivedBytes());
				}

				if((status == RequestSender.TIMED_OUT) ||
					(status == RequestSender.GENERATED_REJECTED_OVERLOAD)) {
					if(!rejectedOverload) {
						// See below
						requestStarters.RejectedOverload(false, false, realTimeFlag);
						rejectedOverload = true;
						long rtt = Java.CurrentTimeMillis() - startTime;
						double targetLocation=key.GetNodeCHK().ToNormalizedDouble();
						node.GetNodeStats().ReportCHKOutcome(rtt, false, targetLocation, realTimeFlag);
					}
				} else
					if(rs.HasForwarded() &&
						((status == RequestSender.DATA_NOT_FOUND) ||
						(status == RequestSender.RECENTLY_FAILED) ||
						(status == RequestSender.SUCCESS) ||
						(status == RequestSender.ROUTE_NOT_FOUND) ||
						(status == RequestSender.VERIFY_FAILURE) ||
						(status == RequestSender.GET_OFFER_VERIFY_FAILURE))) {
						long rtt = Java.CurrentTimeMillis() - startTime;
						double targetLocation=key.GetNodeCHK().ToNormalizedDouble();
						if(!rejectedOverload)
							requestStarters.RequestCompleted(false, false, key.GetNodeKey(true), realTimeFlag);
						// Count towards RTT even if got a RejectedOverload - but not if timed out.
						requestStarters.GetThrottle(false, false, realTimeFlag).SuccessfulCompletion(rtt);
						node.GetNodeStats().ReportCHKOutcome(rtt, status == RequestSender.SUCCESS, targetLocation, realTimeFlag);
						if(status == RequestSender.SUCCESS) {
							Logger.Minor(this, "Successful CHK fetch took "+rtt);
						}
					}

				if(status == RequestSender.SUCCESS)
					try {
						return new ClientCHKBlock(rs.GetPRB().GetBlock(), rs.GetHeaders(), key, true);
					} catch(CHKVerifyException e) {
						Logger.Error(this, "Does not verify: " + e, e);
						throw new LowLevelGetException(LowLevelGetException.DECODE_FAILED);
					} catch(AbortedException e) {
						Logger.Error(this, "Impossible: " + e, e);
						throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
					}
				else {
					switch(status) {
						case RequestSender.NOT_FINISHED:
							Logger.Error(this, "RS still running in getCHK!: " + rs);
							throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
						case RequestSender.DATA_NOT_FOUND:
							throw new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND);
						case RequestSender.RECENTLY_FAILED:
							throw new LowLevelGetException(LowLevelGetException.RECENTLY_FAILED);
						case RequestSender.ROUTE_NOT_FOUND:
							throw new LowLevelGetException(LowLevelGetException.ROUTE_NOT_FOUND);
						case RequestSender.TRANSFER_FAILED:
						case RequestSender.GET_OFFER_TRANSFER_FAILED:
							throw new LowLevelGetException(LowLevelGetException.TRANSFER_FAILED);
						case RequestSender.VERIFY_FAILURE:
						case RequestSender.GET_OFFER_VERIFY_FAILURE:
							throw new LowLevelGetException(LowLevelGetException.VERIFY_FAILED);
						case RequestSender.GENERATED_REJECTED_OVERLOAD:
						case RequestSender.TIMED_OUT:
							throw new LowLevelGetException(LowLevelGetException.REJECTED_OVERLOAD);
						case RequestSender.INTERNAL_ERROR:
							throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
						default:
							Logger.Error(this, "Unknown RequestSender code in getCHK: " + status + " on " + rs);
							throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
					}
				}
			}
		} finally {
			tag.UnlockHandler();
		}
	}

	internal virtual ClientSSKBlock RealGetSSK(ClientSSK key, bool localOnly, bool ignoreStore, bool canWriteClientCache, bool realTimeFlag) {
		long startTime = Java.CurrentTimeMillis();
		long uid = MakeUID();
		RequestTag tag = new RequestTag(true, RequestTag.START.LOCAL, null, realTimeFlag, uid, node);
		if(!tracker.LockUID(uid, true, false, false, true, realTimeFlag, tag)) {
			Logger.Error(this, "Could not lock UID just randomly generated: " + uid + " - probably indicates broken PRNG");
			throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
		}
		tag.SetAccepted();
		RequestSender rs = null;
		try {
			object o = node.MakeRequestSender(key.GetNodeKey(true), node.MaxHTL(), uid, tag, null, localOnly, ignoreStore, false, true, canWriteClientCache, realTimeFlag);
			if(o is SSKBlock)
				try {
					tag.SetServedFromDatastore();
					SSKBlock block = (SSKBlock) o;
					key.SetPublicKey(block.GetPubKey());
					return ClientSSKBlock.Construct(block, key);
				} catch(SSKVerifyException e) {
					Logger.Error(this, "Does not verify: " + e, e);
					throw new LowLevelGetException(LowLevelGetException.DECODE_FAILED);
				}
			if(o == null)
				throw new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND_IN_STORE);
			rs = (RequestSender) o;
			bool rejectedOverload = false;
			short waitStatus = 0;
			while(true) {
				waitStatus = rs.WaitUntilStatusChange(waitStatus);
				if((!rejectedOverload) && (waitStatus & RequestSender.WAIT_REJECTED_OVERLOAD) != 0) {
					requestStarters.RejectedOverload(true, false, realTimeFlag);
					rejectedOverload = true;
				}

				int status = rs.GetStatus();

				if(status == RequestSender.NOT_FINISHED)
					continue;

				if(status != RequestSender.TIMED_OUT && status != RequestSender.GENERATED_REJECTED_OVERLOAD && status != RequestSender.INTERNAL_ERROR) {
					if(logMINOR)
						Logger.Minor(this, "SSK fetch cost " + rs.GetTotalSentBytes() + '/' + rs.GetTotalReceivedBytes() + " bytes (" + status + ')');
					nodeStats.localSskFetchBytesSentAverage.Report(rs.GetTotalSentBytes());
					nodeStats.localSskFetchBytesReceivedAverage.Report(rs.GetTotalReceivedBytes());
					if(status == RequestSender.SUCCESS)
						// See comments above successfulSskFetchBytesSentAverage : we don't relay the data, so
						// reporting the sent bytes would be inaccurate.
						//nodeStats.successfulSskFetchBytesSentAverage.report(rs.getTotalSentBytes());
						nodeStats.successfulSskFetchBytesReceivedAverage.Report(rs.GetTotalReceivedBytes());
				}

				long rtt = Java.CurrentTimeMillis() - startTime;
				if((status == RequestSender.TIMED_OUT) ||
					(status == RequestSender.GENERATED_REJECTED_OVERLOAD)) {
					if(!rejectedOverload) {
						requestStarters.RejectedOverload(true, false, realTimeFlag);
						rejectedOverload = true;
					}
					node.GetNodeStats().ReportSSKOutcome(rtt, false, realTimeFlag);
				} else
					if(rs.HasForwarded() &&
						((status == RequestSender.DATA_NOT_FOUND) ||
						(status == RequestSender.RECENTLY_FAILED) ||
						(status == RequestSender.SUCCESS) ||
						(status == RequestSender.ROUTE_NOT_FOUND) ||
						(status == RequestSender.VERIFY_FAILURE) ||
						(status == RequestSender.GET_OFFER_VERIFY_FAILURE))) {

						if(!rejectedOverload)
							requestStarters.RequestCompleted(true, false, key.GetNodeKey(true), realTimeFlag);
						// Count towards RTT even if got a RejectedOverload - but not if timed out.
						requestStarters.GetThrottle(true, false, realTimeFlag).SuccessfulCompletion(rtt);
						node.GetNodeStats().ReportSSKOutcome(rtt, status == RequestSender.SUCCESS, realTimeFlag);
					}

				if(rs.GetStatus() == RequestSender.SUCCESS)
					try {
						SSKBlock block = rs.GetSSKBlock();
						key.SetPublicKey(block.GetPubKey());
						return ClientSSKBlock.Construct(block, key);
					} catch(SSKVerifyException e) {
						Logger.Error(this, "Does not verify: " + e, e);
						throw new LowLevelGetException(LowLevelGetException.DECODE_FAILED);
					}
				else
					switch(rs.GetStatus()) {
						case RequestSender.NOT_FINISHED:
							Logger.Error(this, "RS still running in getCHK!: " + rs);
							throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
						case RequestSender.DATA_NOT_FOUND:
							throw new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND);
						case RequestSender.RECENTLY_FAILED:
							throw new LowLevelGetException(LowLevelGetException.RECENTLY_FAILED);
						case RequestSender.ROUTE_NOT_FOUND:
							throw new LowLevelGetException(LowLevelGetException.ROUTE_NOT_FOUND);
						case RequestSender.TRANSFER_FAILED:
						case RequestSender.GET_OFFER_TRANSFER_FAILED:
							Logger.Error(this, "WTF? Transfer failed on an SSK? on " + uid);
							throw new LowLevelGetException(LowLevelGetException.TRANSFER_FAILED);
						case RequestSender.VERIFY_FAILURE:
						case RequestSender.GET_OFFER_VERIFY_FAILURE:
							throw new LowLevelGetException(LowLevelGetException.VERIFY_FAILED);
						case RequestSender.GENERATED_REJECTED_OVERLOAD:
						case RequestSender.TIMED_OUT:
							throw new LowLevelGetException(LowLevelGetException.REJECTED_OVERLOAD);
						case RequestSender.INTERNAL_ERROR:
						default:
							Logger.Error(this, "Unknown RequestSender code in getCHK: " + rs.GetStatus() + " on " + rs);
							throw new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR);
					}
			}
		} finally {
			tag.UnlockHandler();
		}
	}

	/**
	 * Start a local request to insert a block. Note that this is a KeyBlock not a ClientKeyBlock
	 * mainly because of random reinserts.
	 * @param block
	 * @param canWriteClientCache
	 * @throws LowLevelPutException
	 */
	public virtual void RealPut(IKeyBlock block, bool canWriteClientCache, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) {
		if(loopback != null) { loopback.Put(block); return; } // loopback
		if(block is CHKBlock)
			RealPutCHK((CHKBlock) block, canWriteClientCache, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
		else if(block is SSKBlock)
			RealPutSSK((SSKBlock) block, canWriteClientCache, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
		else
			throw new ArgumentException("Unknown put type " + block.GetType());
	}

	public virtual void RealPutCHK(CHKBlock block, bool canWriteClientCache, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) {
		byte[] data = block.GetData();
		byte[] headers = block.GetHeaders();
		PartiallyReceivedBlock prb = new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE, data);
		CHKInsertSender @is;
		long uid = MakeUID();
		InsertTag tag = new InsertTag(false, InsertTag.START.LOCAL, null, realTimeFlag, uid, node);
		if(!tracker.LockUID(uid, false, true, false, true, realTimeFlag, tag)) {
			Logger.Error(this, "Could not lock UID just randomly generated: " + uid + " - probably indicates broken PRNG");
			throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
		}
		tag.SetAccepted();
		try {
			long startTime = Java.CurrentTimeMillis();
			@is = node.MakeInsertSender(block.GetKey(),
				node.MaxHTL(), uid, tag, null, headers, prb, false, canWriteClientCache, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
			bool hasReceivedRejectedOverload = false;
			// Wait for status
			while(true) {
				lock (@is) {
					if(@is.GetStatus() == CHKInsertSender.NOT_FINISHED)
						try {
							Monitor.Wait(@is, (int)Math.Min(int.MaxValue, ((long)(5) * 1000)));
						} catch(ThreadInterruptedException e) {
							// Ignore
						}
					if(@is.GetStatus() != CHKInsertSender.NOT_FINISHED)
						break;
				}
				if((!hasReceivedRejectedOverload) && @is.ReceivedRejectedOverload()) {
					hasReceivedRejectedOverload = true;
					requestStarters.RejectedOverload(false, true, realTimeFlag);
				}
			}

			// Wait for completion
			while(true) {
				lock (@is) {
					if(@is.Completed())
						break;
					try {
						Monitor.Wait(@is, (int)Math.Min(int.MaxValue, ((long)(10) * 1000)));
					} catch(ThreadInterruptedException e) {
						// Go around again
					}
				}
				if(@is.AnyTransfersFailed() && (!hasReceivedRejectedOverload)) {
					hasReceivedRejectedOverload = true; // not strictly true but same effect
					requestStarters.RejectedOverload(false, true, realTimeFlag);
				}
			}

			if(logMINOR)
				Logger.Minor(this, "Completed " + uid + " overload=" + hasReceivedRejectedOverload + ' ' + @is.GetStatusString());

			// Finished?
			if(!hasReceivedRejectedOverload)
				// Is it ours? Did we send a request?
				if(@is.SentRequest() && (@is.uid == uid) && ((@is.GetStatus() == CHKInsertSender.ROUTE_NOT_FOUND) || (@is.GetStatus() == CHKInsertSender.SUCCESS))) {
					// It worked!
					long endTime = Java.CurrentTimeMillis();
					long len = endTime - startTime;

					// RejectedOverload requests count towards RTT (timed out ones don't).
					requestStarters.GetThrottle(false, true, realTimeFlag).SuccessfulCompletion(len);
					requestStarters.RequestCompleted(false, true, block.GetKey(), realTimeFlag);
				}

			// Get status explicitly, *after* completed(), so that it will be RECEIVE_FAILED if the receive failed.
			int status = @is.GetStatus();
			if(status != CHKInsertSender.TIMED_OUT && status != CHKInsertSender.GENERATED_REJECTED_OVERLOAD && status != CHKInsertSender.INTERNAL_ERROR && status != CHKInsertSender.ROUTE_REALLY_NOT_FOUND) {
				int sent = @is.GetTotalSentBytes();
				int received = @is.GetTotalReceivedBytes();
				if(logMINOR)
					Logger.Minor(this, "Local CHK insert cost " + sent + '/' + received + " bytes (" + status + ')');
				nodeStats.localChkInsertBytesSentAverage.Report(sent);
				nodeStats.localChkInsertBytesReceivedAverage.Report(received);
				if(status == CHKInsertSender.SUCCESS)
					// Only report Sent bytes because we did not receive the data.
					nodeStats.successfulChkInsertBytesSentAverage.Report(sent);
			}

			bool deep = node.ShouldStoreDeep(block.GetKey(), null, @is == null ? new PeerNode[0] : @is.GetRoutedTo());
			try {
				node.Store(block, deep, canWriteClientCache, false, false);
			} catch (KeyCollisionException e) {
				// CHKs don't collide
			}

			if(status == CHKInsertSender.SUCCESS) {
				Logger.Normal(this, "Succeeded inserting " + block);
				return;
			} else {
				string msg = "Failed inserting " + block + " : " + @is.GetStatusString();
				if(status == CHKInsertSender.ROUTE_NOT_FOUND)
					msg += " - this is normal on small networks; the data will still be propagated, but it can't find the 20+ nodes needed for full success";
				if(@is.GetStatus() != CHKInsertSender.ROUTE_NOT_FOUND)
					Logger.Error(this, msg);
				else
					Logger.Normal(this, msg);
				switch(@is.GetStatus()) {
					case CHKInsertSender.NOT_FINISHED:
						Logger.Error(this, "IS still running in putCHK!: " + @is);
						throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
					case CHKInsertSender.GENERATED_REJECTED_OVERLOAD:
					case CHKInsertSender.TIMED_OUT:
						throw new LowLevelPutException(LowLevelPutException.REJECTED_OVERLOAD);
					case CHKInsertSender.ROUTE_NOT_FOUND:
						throw new LowLevelPutException(LowLevelPutException.ROUTE_NOT_FOUND);
					case CHKInsertSender.ROUTE_REALLY_NOT_FOUND:
						throw new LowLevelPutException(LowLevelPutException.ROUTE_REALLY_NOT_FOUND);
					case CHKInsertSender.INTERNAL_ERROR:
						throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
					default:
						Logger.Error(this, "Unknown CHKInsertSender code in putCHK: " + @is.GetStatus() + " on " + @is);
						throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
				}
			}
		} finally {
			tag.UnlockHandler();
		}
	}

	public virtual void RealPutSSK(SSKBlock block, bool canWriteClientCache, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) {
		SSKInsertSender @is;
		long uid = MakeUID();
		InsertTag tag = new InsertTag(true, InsertTag.START.LOCAL, null, realTimeFlag, uid, node);
		if(!tracker.LockUID(uid, true, true, false, true, realTimeFlag, tag)) {
			Logger.Error(this, "Could not lock UID just randomly generated: " + uid + " - probably indicates broken PRNG");
			throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
		}
		tag.SetAccepted();
		try {
			long startTime = Java.CurrentTimeMillis();
			// Be consistent: use the client cache to check for collisions as this is a local insert.
			SSKBlock altBlock = node.Fetch(block.GetKey(), false, true, canWriteClientCache, false, false, null);
			if(altBlock != null && !altBlock.JEquals(block))
				throw new LowLevelPutException(altBlock);
			@is = node.MakeInsertSender(block,
				node.MaxHTL(), uid, tag, null, false, canWriteClientCache, false, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
			bool hasReceivedRejectedOverload = false;
			// Wait for status
			while(true) {
				lock (@is) {
					if(@is.GetStatus() == SSKInsertSender.NOT_FINISHED)
						try {
							Monitor.Wait(@is, (int)Math.Min(int.MaxValue, ((long)(5) * 1000)));
						} catch(ThreadInterruptedException e) {
							// Ignore
						}
					if(@is.GetStatus() != SSKInsertSender.NOT_FINISHED)
						break;
				}
				if((!hasReceivedRejectedOverload) && @is.ReceivedRejectedOverload()) {
					hasReceivedRejectedOverload = true;
					requestStarters.RejectedOverload(true, true, realTimeFlag);
				}
			}

			// Wait for completion
			while(true) {
				lock (@is) {
					if(@is.GetStatus() != SSKInsertSender.NOT_FINISHED)
						break;
					try {
						Monitor.Wait(@is, (int)Math.Min(int.MaxValue, ((long)(10) * 1000)));
					} catch(ThreadInterruptedException e) {
						// Go around again
					}
				}
			}

			if(logMINOR)
				Logger.Minor(this, "Completed " + uid + " overload=" + hasReceivedRejectedOverload + ' ' + @is.GetStatusString());

			// Finished?
			if(!hasReceivedRejectedOverload)
				// Is it ours? Did we send a request?
				if(@is.SentRequest() && (@is.uid == uid) && ((@is.GetStatus() == SSKInsertSender.ROUTE_NOT_FOUND) || (@is.GetStatus() == SSKInsertSender.SUCCESS))) {
					// It worked!
					long endTime = Java.CurrentTimeMillis();
					long rtt = endTime - startTime;
					requestStarters.RequestCompleted(true, true, block.GetKey(), realTimeFlag);
					requestStarters.GetThrottle(true, true, realTimeFlag).SuccessfulCompletion(rtt);
				}

			int status = @is.GetStatus();

			if(status != CHKInsertSender.TIMED_OUT && status != CHKInsertSender.GENERATED_REJECTED_OVERLOAD && status != CHKInsertSender.INTERNAL_ERROR && status != CHKInsertSender.ROUTE_REALLY_NOT_FOUND) {
				int sent = @is.GetTotalSentBytes();
				int received = @is.GetTotalReceivedBytes();
				if(logMINOR)
					Logger.Minor(this, "Local SSK insert cost " + sent + '/' + received + " bytes (" + status + ')');
				nodeStats.localSskInsertBytesSentAverage.Report(sent);
				nodeStats.localSskInsertBytesReceivedAverage.Report(received);
				if(status == SSKInsertSender.SUCCESS)
					// Only report Sent bytes as we haven't received anything.
					nodeStats.successfulSskInsertBytesSentAverage.Report(sent);
			}

			bool deep = node.ShouldStoreDeep(block.GetKey(), null, @is == null ? new PeerNode[0] : @is.GetRoutedTo());

			if(@is.HasCollided()) {
				SSKBlock collided = @is.GetBlock();
				// Store it locally so it can be fetched immediately, and overwrites any locally inserted.
				try {
					// Has collided *on the network*, not locally.
					node.StoreInsert(collided, deep, true, canWriteClientCache, false);
				} catch(KeyCollisionException e) {
					// collision race?
					// should be impossible.
					Logger.Normal(this, "collision race? is="+@is, e);
				}
				throw new LowLevelPutException(collided);
			} else
				try {
					node.StoreInsert(block, deep, false, canWriteClientCache, false);
				} catch(KeyCollisionException e) {
					LowLevelPutException failed = new LowLevelPutException(LowLevelPutException.COLLISION);
					NodeSSK key = block.GetKey();
					IKeyBlock collided = node.Fetch(key, true, canWriteClientCache, false, false, null);
					if(collided == null) {
						Logger.Error(this, "Collided but no key?!");
						// Could be a race condition.
						try {
							node.Store(block, false, canWriteClientCache, false, false);
						} catch (KeyCollisionException e2) {
							Logger.Error(this, "Collided but no key and still collided!");
							throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, "Collided, can't find block, but still collides!", e);
						}
					}

					failed.SetCollidedBlock(collided);
					throw failed;
				}


			if(status == SSKInsertSender.SUCCESS) {
				Logger.Normal(this, "Succeeded inserting " + block);
				return;
			} else {
				string msg = "Failed inserting " + block + " : " + @is.GetStatusString();
				if(status == CHKInsertSender.ROUTE_NOT_FOUND)
					msg += " - this is normal on small networks; the data will still be propagated, but it can't find the 20+ nodes needed for full success";
				if(@is.GetStatus() != SSKInsertSender.ROUTE_NOT_FOUND)
					Logger.Error(this, msg);
				else
					Logger.Normal(this, msg);
				switch(@is.GetStatus()) {
					case SSKInsertSender.NOT_FINISHED:
						Logger.Error(this, "IS still running in putCHK!: " + @is);
						throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
					case SSKInsertSender.GENERATED_REJECTED_OVERLOAD:
					case SSKInsertSender.TIMED_OUT:
						throw new LowLevelPutException(LowLevelPutException.REJECTED_OVERLOAD);
					case SSKInsertSender.ROUTE_NOT_FOUND:
						throw new LowLevelPutException(LowLevelPutException.ROUTE_NOT_FOUND);
					case SSKInsertSender.ROUTE_REALLY_NOT_FOUND:
						throw new LowLevelPutException(LowLevelPutException.ROUTE_REALLY_NOT_FOUND);
					case SSKInsertSender.INTERNAL_ERROR:
						throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
					default:
						Logger.Error(this, "Unknown CHKInsertSender code in putSSK: " + @is.GetStatus() + " on " + @is);
						throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR);
				}
			}
		} finally {
			tag.UnlockHandler();
		}
	}

	/** @deprecated Only provided for compatibility with old plugins! Plugins must specify! */
	public virtual IHighLevelSimpleClient MakeClient(short prioClass) {
		return MakeClient(prioClass, false, false);
	}

	/** @deprecated Only provided for compatibility with old plugins! Plugins must specify! */
	public virtual IHighLevelSimpleClient MakeClient(short prioClass, bool forceDontIgnoreTooManyPathComponents) {
		return MakeClient(prioClass, forceDontIgnoreTooManyPathComponents, false);
	}

	/**
	 * @param prioClass The priority to run requests at.
	 * @param realTimeFlag If true, requests are latency-optimised. If false, they are
	 * throughput-optimised. Fewer latency-optimised ("real time") requests are accepted
	 * but their transfers are faster. Latency-optimised requests are expected to be bursty,
	 * whereas throughput-optimised (bulk) requests can be constant.
	 */
	public virtual IHighLevelSimpleClient MakeClient(short prioClass, bool forceDontIgnoreTooManyPathComponents, bool realTimeFlag) {
		return new HighLevelSimpleClientImpl(this, tempBucketFactory, random, prioClass, forceDontIgnoreTooManyPathComponents, realTimeFlag);
	}

	public virtual FCPServer GetFCPServer() {
		return fcpServer;
	}

	public virtual FProxyToadlet GetFProxy() {
		return fproxyServlet;
	}

	public virtual SimpleToadletServer GetToadletContainer() {
		return toadletContainer;
	}

	/**
	 * Returns the link filter exception provider of the node. At the moment
	 * this is the {@link #getToadletContainer() toadlet container}.
	 *
	 * @return The link filter exception provider
	 */
	public virtual ILinkFilterExceptionProvider GetLinkFilterExceptionProvider() {
		return toadletContainer;
	}

	public virtual TextModeClientInterfaceServer GetTextModeClientInterface() {
		return tmci;
	}

	public virtual void SetFProxy(FProxyToadlet fproxy) {
		this.fproxyServlet = fproxy;
	}

	public virtual TextModeClientInterface GetDirectTMCI() {
		return directTMCI;
	}

	public virtual void SetDirectTMCI(TextModeClientInterface i) {
		this.directTMCI = i;
	}

	public virtual FileInfo GetDownloadsDir() {
		return downloadsDir.Dir();
	}

	public virtual ProgramDirectory DownloadsDir() {
		return downloadsDir;
	}

	public virtual IHealingQueue GetHealingQueue() {
		return healingQueue;
	}

	public virtual void QueueRandomReinsert(IKeyBlock block) {
		SimpleSendableInsert ssi = new SimpleSendableInsert(this, block, RequestStarter.MAXIMUM_PRIORITY_CLASS);
		if(logMINOR)
			Logger.Minor(this, "Queueing random reinsert for " + block + " : " + ssi);
		ssi.Schedule();
	}

	public virtual void StoreConfig() {
		Logger.Normal(this, "Trying to write config to disk", new Exception("debug"));
		node.GetConfig().Store();
	}

	public virtual bool IsTestnetEnabled() {
		return Node.IsTestnetEnabled();
	}

	public virtual bool IsAdvancedModeEnabled() {
		return (GetToadletContainer() != null) &&
			GetToadletContainer().IsAdvancedModeEnabled();
	}

	public virtual bool IsFProxyJavascriptEnabled() {
		return (GetToadletContainer() != null) &&
			GetToadletContainer().IsFProxyJavascriptEnabled();
	}

	public virtual string GetMyName() {
		return node.GetMyName();
	}

	public virtual IFilterCallback CreateFilterCallback(JavaURI uri, IFoundURICallback cb) {
		if(logMINOR)
			Logger.Minor(this, "Creating filter callback: " + uri + ", " + cb);
		return new GenericReadFilterCallback(uri, cb, null, toadletContainer);
	}

	public virtual int MaxBackgroundUSKFetchers() {
		return maxBackgroundUSKFetchers;
	}

	public virtual bool AllowDownloadTo(FileInfo filename) {
		PHYSICAL_THREAT_LEVEL physicalThreatLevel = node.GetSecurityLevels().GetPhysicalThreatLevel();
		if(physicalThreatLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM) return false;
		lock (this) {
			if(downloadAllowedEverywhere) return true;
			if(includeDownloadDir && FileUtil.IsParent(GetDownloadsDir(), filename)) return true;
			foreach (FileInfo dir in downloadAllowedDirs) {
				if(dir == null) {
					// Debug mysterious NPE...
					Logger.Error(this, "Null in upload allowed dirs???");
					continue;
				}
				if(FileUtil.IsParent(dir, filename)) return true;
			}
			return false;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool AllowUploadFrom(FileInfo filename) {
		if(uploadAllowedEverywhere) return true;
		foreach (FileInfo dir in uploadAllowedDirs) {
			if(dir == null) {
				// Debug mysterious NPE...
				Logger.Error(this, "Null in upload allowed dirs???");
				continue;
			}
			if(FileUtil.IsParent(dir, filename)) return true;
		}
		return false;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FileInfo[] GetAllowedDownloadDirs() {
		return downloadAllowedDirs;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FileInfo[] GetAllowedUploadDirs() {
		return uploadAllowedDirs;
	}

	public virtual SimpleFieldSet PersistThrottlesToFieldSet() {
		return requestStarters.PersistToFieldSet();
	}

	public virtual ITicker GetTicker() {
		return node.GetTicker();
	}

	public virtual IExecutor GetExecutor() {
		return node.GetExecutor();
	}

	public virtual FileInfo GetPersistentTempDir() {
		return persistentTempDir.Dir();
	}

	public virtual FileInfo GetTempDir() {
		return tempDir.Dir();
	}

	/** Queue the offered key. */
	public virtual void QueueOfferedKey(Key key, bool realTime) {
		ClientRequestScheduler sched = requestStarters.GetScheduler(key is NodeSSK, false, realTime);
		sched.QueueOfferedKey(key, realTime);
	}

	public virtual void DequeueOfferedKey(Key key) {
		ClientRequestScheduler sched = requestStarters.GetScheduler(key is NodeSSK, false, false);
		sched.DequeueOfferedKey(key);
		sched = requestStarters.GetScheduler(key is NodeSSK, false, true);
		sched.DequeueOfferedKey(key);
	}

	public virtual BookmarkManager GetBookmarkManager() {
		return toadletContainer.GetBookmarks();
	}

	public virtual FreenetURI[] GetBookmarkURIs() {
		return toadletContainer.GetBookmarkURIs();
	}

	public virtual long CountQueuedRequests() {
		return requestStarters.CountQueuedRequests();
	}

	public static int GetMaxBackgroundUSKFetchers() {
		return maxBackgroundUSKFetchers;
	}

	/* FIXME SECURITY When/if introduce tunneling or similar mechanism for starting requests
	 * at a distance this will need to be reconsidered. See the comments on the caller in
	 * RequestHandler (onAbort() handler). */
	public virtual bool WantKey(Key key) {
		bool isSSK = key is NodeSSK;
		if(this.clientContext.GetFetchScheduler(isSSK, true).WantKey(key)) return true;
		if(this.clientContext.GetFetchScheduler(isSSK, false).WantKey(key)) return true;
		return false;
	}

	public virtual long CheckRecentlyFailed(Key key, bool realTime) {
		if(loopback != null) return 0; // loopback
		RecentlyFailedReturn r = new RecentlyFailedReturn();
		// We always decrement when we start a request. This feeds into the
		// routing decision. Depending on our decrementAtMax flag, it may or
		// may not actually go down one hop. But if we don't use it here then
		// this won't be comparable to the decisions taken by the RequestSender,
		// so we will keep on selecting and RF'ing locally, and wasting send
		// slots and CPU. FIXME SECURITY/NETWORK: Reconsider if we ever decide
		// not to decrement on the originator.
		short origHTL = node.DecrementHTL(null, node.MaxHTL());
		node.GetPeers().CloserPeer(null, new HashSet<PeerNode>(), key.ToNormalizedDouble(), true, false, -1, null, 2.0, key, origHTL, 0, true, realTime, r, false, Java.CurrentTimeMillis(), node.EnableNewLoadManagement(realTime));
		return r.RecentlyFailed();
	}

    public virtual PluginStores GetPluginStores() {
        return pluginStores;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetMinDiskFreeLongTerm() {
        return minDiskFreeLongTerm;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetMinDiskFreeShortTerm() {
        return minDiskFreeShortTerm;
    }

    public virtual bool KilledDatabase() {
        return this.clientLayerPersister.IsKilledOrNotLoaded();
    }

    public virtual ClientRequest[] GetPersistentRequests() {
        return fcpPersistentRoot.GetPersistentRequests();
    }

    public virtual void SetupMasterSecret(MasterSecret persistentSecret) {
        if(clientContext.GetPersistentMasterSecret() == null)
            clientContext.SetPersistentMasterSecret(persistentSecret);
        persistentTempBucketFactory.SetMasterSecret(persistentSecret);
        persistentRAFFactory.SetMasterSecret(persistentSecret);
    }

    public virtual bool LoadedDatabase() {
        return clientLayerPersister.HasLoaded();
    }

    public virtual PersistentStatsPutter GetBandwidthStatsPutter() {
        return bandwidthStatsPutter;
    }

    public virtual USKManager GetUskManager() {
        return uskManager;
    }

    public virtual RequestStarterGroup GetRequestStarters() {
        return requestStarters;
    }

    public virtual string GetFormPassword() {
        return formPassword;
    }

    public virtual FilenameGenerator GetTempFilenameGenerator() {
        return tempFilenameGenerator;
    }

    public virtual FilenameGenerator GetPersistentFilenameGenerator() {
        return persistentFilenameGenerator;
    }

    public virtual TempBucketFactory GetTempBucketFactory() {
        return tempBucketFactory;
    }

    public virtual PersistentTempBucketFactory GetPersistentTempBucketFactory() {
        return persistentTempBucketFactory;
    }

    public virtual ClientLayerPersister GetClientLayerPersister() {
        return clientLayerPersister;
    }

    public virtual Freenet.Node.Node GetNode() {
        return node;
    }

    public virtual NodeStats GetNodeStats() {
        return nodeStats;
    }

    public virtual RandomSource GetRandom() {
        return random;
    }

    public virtual UserAlertManager GetAlerts() {
        return alerts;
    }

    public virtual DatastoreChecker GetStoreChecker() {
        return storeChecker;
    }

    public virtual ClientContext GetClientContext() {
        return clientContext;
    }


	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal NodeClientCore outer;

		internal BooleanCallback_Anon1(NodeClientCore outer) : base() { this.outer = outer; }


					    public override bool Get() {
						    lock (outer) {
							    return outer.lazyStartDatastoreChecker;
						    }
					    }

					    public override void Set(bool val)
							    {
						    lock (outer) {
							    if (val != outer.lazyStartDatastoreChecker) {
								    outer.lazyStartDatastoreChecker = val;
								    throw new NodeNeedRestartException(
										    L10n("lazyStartDatastoreCheckerMustRestartNode"));
							    }
						    }
					    }

				    
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon2 : BooleanCallback {
	internal NodeClientCore outer;

		internal BooleanCallback_Anon2(NodeClientCore outer) : base() { this.outer = outer; }


					    public override bool Get() {
						    return (outer.persistentTempBucketFactory == null
							    ? true : outer.persistentTempBucketFactory
									    .IsEncrypting());
					    }

					    public override void Set(bool val)
							    {
						    if (Get().JEquals(val) || (
								    outer.persistentTempBucketFactory
								    == null))
							    return;
						    outer.persistentTempBucketFactory.SetEncryption(val);
						    outer.persistentRAFFactory.SetEncryption(val);
					    }
				    
		public bool JGet() => Get();
}

	public partial class LongCallback_Anon1 : LongCallback {
	internal NodeClientCore outer;

		internal LongCallback_Anon1(NodeClientCore outer) : base() { this.outer = outer; }


					public override long Get() {
						return (outer.tempBucketFactory == null ? 0
										  : outer.tempBucketFactory
									.GetMaxRAMBucketSize());
					}

					public override void Set(long val)
							{
						if (Get().JEquals(val) || (outer.tempBucketFactory
									  == null))
							return;
						outer.tempBucketFactory.SetMaxRAMBucketSize(val);
					}
				
		public long JGet() => Get();
}

	public partial class LongCallback_Anon2 : LongCallback {
	internal NodeClientCore outer;

		internal LongCallback_Anon2(NodeClientCore outer) : base() { this.outer = outer; }


					public override long Get() {
						return (outer.tempBucketFactory == null ? 0
										  : outer.tempBucketFactory
									.GetMaxRamUsed());
					}

					public override void Set(long val)
							{
						if (Get().JEquals(val) || (outer.tempBucketFactory
									  == null))
							return;
						outer.tempBucketFactory.SetMaxRamUsed(val);
						outer.UpdatePersistentRAFSpaceLimit();
					}
				
		public long JGet() => Get();
}

	public partial class BooleanCallback_Anon3 : BooleanCallback {
	internal NodeClientCore outer;

		internal BooleanCallback_Anon3(NodeClientCore outer) : base() { this.outer = outer; }


					public override bool Get() {
						return (outer.tempBucketFactory == null ? true
										  : outer.tempBucketFactory
									.IsEncrypting());
					}

					public override void Set(bool val)
							{
						if (Get().JEquals(val) || (outer.tempBucketFactory
									  == null))
							return;
						outer.tempBucketFactory.SetEncryption(val);
					}
				
		public bool JGet() => Get();
}

	public partial class NativeThread_Anon1 : NativeThread {
	internal NodeClientCore outer;

		internal NativeThread_Anon1(NodeClientCore outer) : base("Shutdown RealCompressor",
							  NativeThread.HIGH_PRIORITY, true) { this.outer = outer; }

			public override void RealRun() {
				outer.compressor.Shutdown();
			}
		
	}

	public partial class NativeThread_Anon2 : NativeThread {
	internal NodeClientCore outer;

		internal NativeThread_Anon2(NodeClientCore outer) : base("Shutdown database", NativeThread.HIGH_PRIORITY,
						 true) { this.outer = outer; }


					public override void RealRun() {
						Console.Error.WriteLine("Stopping database jobs...");
						outer.clientLayerPersister.Shutdown();
					}

				
	}

	public partial class NativeThread_Anon3 : NativeThread {
	internal NodeClientCore outer;

		internal NativeThread_Anon3(NodeClientCore outer) : base("Close database", NativeThread.HIGH_PRIORITY,
						 true) { this.outer = outer; }


					public override void RealRun() {
						if (outer.node.HasPanicked())
							return;
						Console.WriteLine("Waiting for jobs to finish");
						outer.clientLayerPersister.WaitForIdleAndCheckpoint();
						Console.WriteLine(
								"Saved persistent requests to disk");
					}

				
	}

	public partial class IntCallback_Anon1 : IntCallback {
	internal NodeClientCore outer;

		internal IntCallback_Anon1(NodeClientCore outer) : base() { this.outer = outer; }


					    public override int Get() {
						    return outer.memoryLimitedJobRunner.GetMaxThreads();
					    }

					    public override void Set(int val)
							    {
						    if (val < 1)
							    throw new InvalidConfigValueException(
									    L10n("memoryLimitedJobThreadLimitMustBe1Plus"));
						    outer.memoryLimitedJobRunner.SetMaxThreads(val);
					    }

				    
		public int JGet() => Get();
}

	public partial class LongCallback_Anon3 : LongCallback {
	internal NodeClientCore outer;

		internal LongCallback_Anon3(NodeClientCore outer) : base() { this.outer = outer; }


					    public override long Get() {
						    return outer.memoryLimitedJobRunner.GetCapacity();
					    }

					    public override void Set(long val)
							    {
						    if (val < FECCodec.MIN_MEMORY_ALLOCATION)
							    throw new InvalidConfigValueException(
									    L10n("memoryLimitedJobMemoryLimitMustBeAtLeast",
										 "min",
										 SizeUtil.FormatSize(
												 FECCodec.MIN_MEMORY_ALLOCATION)));
						    outer.memoryLimitedJobRunner.SetCapacity(val);
					    }

				    
		public long JGet() => Get();
}

	public partial class NativeThread_Anon4 : NativeThread {
	internal NodeClientCore outer;

		internal NativeThread_Anon4(NodeClientCore outer) : base("Shutdown FEC", NativeThread.HIGH_PRIORITY, true) { this.outer = outer; }


					public override void RealRun() {
						Console.WriteLine(
								"Stopping FEC decode threads...");
						outer.memoryLimitedJobRunner.Shutdown();
					}

				
	}

	public partial class NativeThread_Anon5 : NativeThread {
	internal NodeClientCore outer;

		internal NativeThread_Anon5(NodeClientCore outer) : base("Shutdown FEC", NativeThread.HIGH_PRIORITY, true) { this.outer = outer; }


					public override void RealRun() {
						outer.memoryLimitedJobRunner.WaitForShutdown();
						Console.WriteLine(
								"FEC decoding threads finished.");
					}

				
	}

	public partial class SecurityLevelListener_Anon1 : ISecurityLevelListener<PHYSICAL_THREAT_LEVEL> {
	internal NodeClientCore outer;

		internal SecurityLevelListener_Anon1(NodeClientCore outer) { this.outer = outer; }


					public virtual void OnChange(PHYSICAL_THREAT_LEVEL oldLevel,
							     PHYSICAL_THREAT_LEVEL newLevel) {
						if (newLevel == PHYSICAL_THREAT_LEVEL.LOW) {
							if (outer.tempBucketFactory.IsEncrypting()) {
								outer.tempBucketFactory
										.SetEncryption(false);
							}
							if (outer.persistentTempBucketFactory != null) {
								if (outer.persistentTempBucketFactory
										.IsEncrypting()) {
									outer.persistentTempBucketFactory
											.SetEncryption(false);
								}
							}
							outer.persistentRAFFactory.SetEncryption(false);
						} else { // newLevel >= PHYSICAL_THREAT_LEVEL.NORMAL
							if (!outer.tempBucketFactory.IsEncrypting()) {
								outer.tempBucketFactory
										.SetEncryption(true);
							}
							if (outer.persistentTempBucketFactory != null) {
								if (!outer.persistentTempBucketFactory
										.IsEncrypting()) {
									outer.persistentTempBucketFactory
											.SetEncryption(true);
								}
							}
							outer.persistentRAFFactory.SetEncryption(true);
						}
						if (outer.clientLayerPersister.HasLoaded()) {
							// May need to change filenames for client.dat* or even create them.
							try {
								outer.InitStorage(outer.node
											    .GetDatabaseKey());
							} catch (MasterKeysWrongPasswordException e) {
								outer.node
										.SetDatabaseAwaitingPassword();
							}
						}
					}

				
	}

	public partial class StringArrCallback_Anon1 : StringArrCallback {
	internal NodeClientCore outer;

		internal StringArrCallback_Anon1(NodeClientCore outer) : base() { this.outer = outer; }


					    public override string[] Get() {
						    lock (outer) {
							    if (outer.downloadAllowedEverywhere)
								    return new string[]{"all"};
							    string[]
									    dirs =
									    new string[outer.downloadAllowedDirs.Length
										       + (outer.includeDownloadDir
											  ? 1 : 0)];
							    for (int i = 0;
								 i < outer.downloadAllowedDirs.Length;
								 i++)
								    dirs[i] =
										    outer.downloadAllowedDirs[i]
												    .GetPath();
							    if (outer.includeDownloadDir)
								    dirs[outer.downloadAllowedDirs.Length] =
										    "downloads";
							    return dirs;
						    }
					    }

					    public override void Set(string[] val)
							    {
						    outer.SetDownloadAllowedDirs(val);
					    }
				    
		public string[] JGet() => Get();
}

	public partial class StringArrCallback_Anon2 : StringArrCallback {
	internal NodeClientCore outer;

		internal StringArrCallback_Anon2(NodeClientCore outer) : base() { this.outer = outer; }


					    public override string[] Get() {
						    lock (outer) {
							    if (outer.uploadAllowedEverywhere)
								    return new string[]{"all"};
							    string[]
									    dirs =
									    new string[outer.uploadAllowedDirs.Length];
							    for (int i = 0;
								 i < outer.uploadAllowedDirs.Length; i++)
								    dirs[i] =
										    outer.uploadAllowedDirs[i]
												    .GetPath();
							    return dirs;
						    }
					    }

					    public override void Set(string[] val)
							    {
						    outer.SetUploadAllowedDirs(val);
					    }
				    
		public string[] JGet() => Get();
}

	public partial class IntCallback_Anon2 : IntCallback {
	internal NodeClientCore outer;

		internal IntCallback_Anon2(NodeClientCore outer) : base() { this.outer = outer; }


					public override int Get() {
						return maxBackgroundUSKFetchers;
					}

					public override void Set(int uskFetch)
							{
						if (uskFetch <= 0)
							throw new InvalidConfigValueException(
									L10n("maxUSKFetchersMustBeGreaterThanZero"));
						maxBackgroundUSKFetchers = uskFetch;
					}
				
		public int JGet() => Get();
}

	public partial class SimpleUserAlert_Anon1 : SimpleUserAlert {
	internal NodeClientCore outer;

		internal Freenet.Node.Node node;
		internal SimpleUserAlert_Anon1(NodeClientCore outer, Freenet.Node.Node node) : base(true, NodeL10n.GetBase()
				.GetString("QueueToadlet.persistenceBrokenTitle"),
							 NodeL10n.GetBase()
									 .GetString("QueueToadlet.persistenceBroken",
										    new string[]{"TEMPDIR",
												 "DBFILE"},
										    new string[]{JavaIO.NewFile(
												    FileUtil.GetCanonicalFile(
														    outer.GetPersistentTempDir()),
												    JavaFile.separator).ToString(),
												 JavaIO.NewFile(FileUtil.GetCanonicalFile(
														 node.GetUserDir()),
													  "client.dat").ToString()}
									 ), NodeL10n.GetBase()
									 .GetString("QueueToadlet.persistenceBrokenShortAlert"),
							 IUserAlert.CRITICAL_ERROR) { this.outer = outer; this.node = node; }

			public override bool IsValid() {
				lock (outer) {
					if (!outer.KilledDatabase())
						return false;
				}
				if (outer.node.AwaitingPassword())
					return false;
				if (outer.node.IsStopping())
					return false;
				return true;
			}

			public override bool UserCanDismiss() {
				return false;
			}

		
	}

	public partial class BooleanCallback_Anon4 : BooleanCallback {
	internal NodeClientCore outer;

		internal BooleanCallback_Anon4(NodeClientCore outer) : base() { this.outer = outer; }


					    public override bool Get() {
						    return outer.alwaysCommit;
					    }

					    public override void Set(bool val)
							    {
						    outer.alwaysCommit = val;
					    }

				    
		public bool JGet() => Get();
}

	public partial class LongCallback_Anon4 : LongCallback {
	internal NodeClientCore outer;

		internal LongCallback_Anon4(NodeClientCore outer) : base() { this.outer = outer; }


            public override long Get() {
                lock (outer) {
                    return outer.minDiskFreeLongTerm;
                }
            }

            public override void Set(long val) {
                lock (outer) {
                    if(val < 0) throw new InvalidConfigValueException(L10n("minDiskFreeMustBePositive"));
                    outer.minDiskFreeLongTerm = val;
                }
                outer.UpdatePersistentRAFSpaceLimit();
            }

        
		public long JGet() => Get();
}

	public partial class LongCallback_Anon5 : LongCallback {
	internal NodeClientCore outer;

		internal LongCallback_Anon5(NodeClientCore outer) : base() { this.outer = outer; }


            public override long Get() {
                lock (outer) {
                    return outer.minDiskFreeShortTerm;
                }
            }

            public override void Set(long val) {
                lock (outer) {
                    if(val < 0) throw new InvalidConfigValueException(L10n("minDiskFreeMustBePositive"));
                    outer.minDiskFreeShortTerm = val;
                }
                outer.tempBucketFactory.SetMinDiskSpace(val);
            }

        
		public long JGet() => Get();
}

	public partial class PrioRunnable_Anon1 : IPrioRunnable {
	internal NodeClientCore outer;

		internal PrioRunnable_Anon1(NodeClientCore outer) { this.outer = outer; }


			public virtual void Run() {
				Logger.Normal(this, "Resuming persistent requests");
				if(outer.node.GetDatabaseKey() != null) {
				    try {
				        outer.FinishInitStorage();
				    } catch (Exception t) {
				        Logger.Error(this, "Failed to migrate and/or cleanup persistent temp buckets: "+t, t);
				        Console.Error.WriteLine("Failed to migrate and/or cleanup persistent temp buckets: "+t);
				        t.PrintStackTrace();
				        // Start the rest of the node anyway ...
				    }
				}
				Logger.Normal(this, "Completed startup: All persistent requests resumed or restarted");
				outer.alerts.Unregister(outer.startingUpAlert);
			}

			public virtual int GetPriority() {
				return NativeThread.LOW_PRIORITY;
			}
		
	}

	public partial class RequestSenderListener_Anon1 : IRequestSenderListener {
	internal NodeClientCore outer;

		internal bool isSSK;
		internal Key key;
		internal IRequestCompletionListener listener;
		internal bool realTimeFlag;
		internal long startTime;
		internal RequestTag tag;
		internal RequestSenderListener_Anon1(NodeClientCore outer, bool isSSK, Key key, IRequestCompletionListener listener, bool realTimeFlag, long startTime, RequestTag tag) { this.outer = outer; this.isSSK = isSSK; this.key = key; this.listener = listener; this.realTimeFlag = realTimeFlag; this.startTime = startTime; this.tag = tag; }


			internal bool rejectedOverload;

			public virtual void OnCHKTransferBegins() {
				// Ignore
			}

			public virtual void OnReceivedRejectOverload() {
				lock (this) {
					if(rejectedOverload) return;
					rejectedOverload = true;
				}
				outer.requestStarters.RejectedOverload(isSSK, false, realTimeFlag);
			}

			public virtual void OnDataFoundLocally() {
				tag.UnlockHandler();
				listener.OnSucceeded();
			}

			/** The RequestSender finished.
			 * @param status The completion status.
			 * @param fromOfferedKey
			 */
			public virtual void OnRequestSenderFinished(int status, bool fromOfferedKey, RequestSender rs) {
				tag.UnlockHandler();

				if(status == RequestSender.NOT_FINISHED) {
					Logger.Error(this, "Bogus status in onRequestSenderFinished for "+rs, new Exception("error"));
					listener.OnFailed(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR));
					return;
				}

				bool rejectedOverload;
				lock (this) {
					rejectedOverload = this.rejectedOverload;
				}

				if(status != RequestSender.TIMED_OUT && status != RequestSender.GENERATED_REJECTED_OVERLOAD && status != RequestSender.INTERNAL_ERROR) {
					if(logMINOR)
						Logger.Minor(this, (isSSK ? "SSK" : "CHK") + " fetch cost " + rs.GetTotalSentBytes() + '/' + rs.GetTotalReceivedBytes() + " bytes (" + status + ')');
					(isSSK ? outer.nodeStats.localSskFetchBytesSentAverage : outer.nodeStats.localChkFetchBytesSentAverage).Report(rs.GetTotalSentBytes());
					(isSSK ? outer.nodeStats.localSskFetchBytesReceivedAverage : outer.nodeStats.localChkFetchBytesReceivedAverage).Report(rs.GetTotalReceivedBytes());
					if(status == RequestSender.SUCCESS)
						// See comments above declaration of successful* : We don't report sent bytes here.
						//nodeStats.successfulChkFetchBytesSentAverage.report(rs.getTotalSentBytes());
						(isSSK ? outer.nodeStats.successfulSskFetchBytesReceivedAverage : outer.nodeStats.successfulChkFetchBytesReceivedAverage).Report(rs.GetTotalReceivedBytes());
				}

				if((status == RequestSender.TIMED_OUT) ||
					(status == RequestSender.GENERATED_REJECTED_OVERLOAD)) {
					if(!rejectedOverload) {
						// If onRejectedOverload() is going to happen,
						// it should have happened before this callback is called, so
						// we don't need to check again here.
						outer.requestStarters.RejectedOverload(isSSK, false, realTimeFlag);
						rejectedOverload = true;
						long rtt = Java.CurrentTimeMillis() - startTime;
						double targetLocation=key.ToNormalizedDouble();
						if(isSSK) {
							outer.node.GetNodeStats().ReportSSKOutcome(rtt, false, realTimeFlag);
						} else {
							outer.node.GetNodeStats().ReportCHKOutcome(rtt, false, targetLocation, realTimeFlag);
						}
					}
				} else
					if(rs.HasForwarded() &&
						((status == RequestSender.DATA_NOT_FOUND) ||
						(status == RequestSender.RECENTLY_FAILED) ||
						(status == RequestSender.SUCCESS) ||
						(status == RequestSender.ROUTE_NOT_FOUND) ||
						(status == RequestSender.VERIFY_FAILURE) ||
						(status == RequestSender.GET_OFFER_VERIFY_FAILURE))) {
						long rtt = Java.CurrentTimeMillis() - startTime;
						double targetLocation=key.ToNormalizedDouble();
						if(!rejectedOverload)
							outer.requestStarters.RequestCompleted(isSSK, false, key, realTimeFlag);
						// Count towards RTT even if got a RejectedOverload - but not if timed out.
						outer.requestStarters.GetThrottle(isSSK, false, realTimeFlag).SuccessfulCompletion(rtt);
						if(isSSK) {
							outer.node.GetNodeStats().ReportSSKOutcome(rtt, status == RequestSender.SUCCESS, realTimeFlag);
						} else {
							outer.node.GetNodeStats().ReportCHKOutcome(rtt, status == RequestSender.SUCCESS, targetLocation, realTimeFlag);
						}
						if(status == RequestSender.SUCCESS) {
							Logger.Minor(this, "Successful " + (isSSK ? "SSK" : "CHK") + " fetch took "+rtt);
						}
					}

				if(status == RequestSender.SUCCESS)
					// FIXME how to identify failed to decode and report it back to the client layer??? do we even need to???
					listener.OnSucceeded();
				else {
					switch(status) {
						case RequestSender.NOT_FINISHED:
							Logger.Error(this, "RS still running in get" + (isSSK ? "SSK" : "CHK") + "!: " + rs);
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR));
							return;
						case RequestSender.DATA_NOT_FOUND:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND));
							return;
						case RequestSender.RECENTLY_FAILED:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.RECENTLY_FAILED));
							return;
						case RequestSender.ROUTE_NOT_FOUND:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.ROUTE_NOT_FOUND));
							return;
						case RequestSender.TRANSFER_FAILED:
						case RequestSender.GET_OFFER_TRANSFER_FAILED:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.TRANSFER_FAILED));
							return;
						case RequestSender.VERIFY_FAILURE:
						case RequestSender.GET_OFFER_VERIFY_FAILURE:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.VERIFY_FAILED));
							return;
						case RequestSender.GENERATED_REJECTED_OVERLOAD:
						case RequestSender.TIMED_OUT:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.REJECTED_OVERLOAD));
							return;
						case RequestSender.INTERNAL_ERROR:
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR));
							return;
						default:
							Logger.Error(this, "Unknown RequestSender code in get"+ (isSSK ? "SSK" : "CHK") +": " + status + " on " + rs);
							listener.OnFailed(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR));
							return;
					}
				}
			}

			public virtual void OnNotStarted(bool internalError) {
				if(internalError)
					listener.OnFailed(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR));
				else
					listener.OnFailed(new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND_IN_STORE));
			}
		
	}
}
