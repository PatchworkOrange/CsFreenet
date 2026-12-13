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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using DocumentType = Freenet.Client.Metadata.DocumentType;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class HighLevelSimpleClientImpl : IHighLevelSimpleClient, IRequestClient {

	private readonly short priorityClass;
	private readonly IBucketFactory bucketFactory;
	private readonly IBucketFactory persistentBucketFactory;
	private readonly IPersistentFileTracker persistentFileTracker;
	private readonly NodeClientCore core;
	/** One CEP for all requests and inserts */
	private readonly IClientEventProducer eventProducer;
	private long curMaxLength;
	private long curMaxTempLength;
	private int curMaxMetadataLength;
	private readonly RandomSource random;
	private readonly bool realTimeFlag;
	internal const int MAX_RECURSION = 10;
	internal const int MAX_ARCHIVE_RESTARTS = 2;
	internal const int MAX_ARCHIVE_LEVELS = 10;
	internal const bool DONT_ENTER_IMPLICIT_ARCHIVES = true;
	// COOLDOWN_RETRIES-1 so we don't have to wait on the cooldown queue; HLSC is designed
	// for interactive requests mostly.
	/** Number of retries allowed per block in a splitfile. */
	internal static readonly int SPLITFILE_BLOCK_RETRIES = Math.Min((int)3, IRequestScheduler.COOLDOWN_RETRIES-1);
	/** Number of retries allowed on non-splitfile fetches. */
	internal static readonly int NON_SPLITFILE_RETRIES = Math.Min((int)3, IRequestScheduler.COOLDOWN_RETRIES-1);
	internal static readonly int USK_RETRIES = IRequestScheduler.COOLDOWN_RETRIES - 1;
	/** Whether to fetch splitfiles. Don't turn this off! */
	internal const bool FETCH_SPLITFILES = true;
	/** Whether to follow redirects etc. If false, we only fetch a plain block of data.
	 * Don't turn this off either! */
	internal const bool FOLLOW_REDIRECTS = true;
	/** If set, only check the local datastore, don't send an actual request out.
	 * Don't turn this off either. */
	internal const bool LOCAL_REQUESTS_ONLY = false;
	/** By default, write to the client cache. Turn this off if you are fetching big stuff. */
	internal const bool CAN_WRITE_CLIENT_CACHE = true;
	/** By default, don't write local inserts to the client cache. */
	internal const bool CAN_WRITE_CLIENT_CACHE_INSERTS = false;
	/** Number of retries on inserts */
	internal const int INSERT_RETRIES = 10;
	/** Number of RNFs on insert that make a success, or -1 on large networks */
	internal const int CONSECUTIVE_RNFS_ASSUME_SUCCESS = 2;
	// going by memory usage only; 4kB per stripe
	internal const int MAX_SPLITFILE_BLOCKS_PER_SEGMENT = 256;
	internal const int MAX_SPLITFILE_CHECK_BLOCKS_PER_SEGMENT = 256;
	// For scaling purposes, 128 data 128 check blocks i.e. one check block per data block.
	public const int SPLITFILE_SCALING_BLOCKS_PER_SEGMENT = 128;
	/* The number of data blocks in a segment depends on how many segments there are.
	 * FECCodec.standardOnionCheckBlocks will automatically reduce check blocks to compensate for more than half data blocks. */
	public const int SPLITFILE_BLOCKS_PER_SEGMENT = 136;
	public const int SPLITFILE_CHECK_BLOCKS_PER_SEGMENT = 128;
	public const int EXTRA_INSERTS_SINGLE_BLOCK = 2;
	public const int EXTRA_INSERTS_SPLITFILE_HEADER = 2;
	/*Whether or not to filter fetched content*/
	internal const bool FILTER_DATA = false;

	public HighLevelSimpleClientImpl(NodeClientCore node, IBucketFactory bf, RandomSource r, short priorityClass, bool forceDontIgnoreTooManyPathComponents, bool realTimeFlag) { this.nullCallback = new NullClientCallback(this);
		this.core = node;
		this.priorityClass = priorityClass;
		bucketFactory = bf;
		this.persistentFileTracker = node.GetPersistentTempBucketFactory();
		random = r;
		this.eventProducer = new SimpleEventProducer();
		eventProducer.AddEventListener(new EventLogger(LogLevel.MINOR, false));
		curMaxLength = long.MaxValue;
		curMaxTempLength = long.MaxValue;
		curMaxMetadataLength = 1024 * 1024;
		this.persistentBucketFactory = node.GetPersistentTempBucketFactory();
		this.realTimeFlag = realTimeFlag;
	}

	public HighLevelSimpleClientImpl(HighLevelSimpleClientImpl hlsc) { this.nullCallback = new NullClientCallback(this);
		this.eventProducer = new SimpleEventProducer();
		this.priorityClass = hlsc.priorityClass;
		this.bucketFactory = hlsc.bucketFactory;
		this.persistentBucketFactory = hlsc.persistentBucketFactory;
		this.persistentFileTracker = hlsc.persistentFileTracker;
		this.core = hlsc.core;
		this.curMaxLength = hlsc.curMaxLength;
		this.curMaxMetadataLength = hlsc.curMaxMetadataLength;
		this.curMaxTempLength = hlsc.curMaxTempLength;
		this.random = hlsc.random;
		this.realTimeFlag = hlsc.realTimeFlag;
	}

	IHighLevelSimpleClient IHighLevelSimpleClient.Clone() => Clone();

	public virtual HighLevelSimpleClientImpl Clone() {
		// Cloneable shuts up findbugs, but we need a new SimpleEventProducer().
		return new HighLevelSimpleClientImpl(this);
	}

	public virtual void SetMaxLength(long maxLength) {
		curMaxLength = maxLength;
	}

	public virtual void SetMaxIntermediateLength(long maxIntermediateLength) {
		curMaxTempLength = maxIntermediateLength;
	}

	/**
	 * Fetch a key. Either returns the data, or throws an exception.
	 */
	public virtual FetchResult Fetch(FreenetURI uri) {
		if(uri == null) throw new NullReferenceException();
		FetchContext context = GetFetchContext();
		FetchWaiter fw = new FetchWaiter(this);
		ClientGetter get = new ClientGetter(fw, uri, context, priorityClass, null, null, null);
		try {
			core.GetClientContext().Start(get);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return fw.WaitForCompletion();
	}

	/**
	 * Fetch a key. Either returns the data, or throws an exception.
	 */
	public virtual FetchResult FetchFromMetadata(IBucket initialMetadata) {
		if(initialMetadata == null) throw new NullReferenceException();
		FetchContext context = GetFetchContext();
		FetchWaiter fw = new FetchWaiter(this);
		ClientGetter get = new ClientGetter(fw, FreenetURI.EMPTY_CHK_URI, context, priorityClass, null, null, initialMetadata);
		try {
			core.GetClientContext().Start(get);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return fw.WaitForCompletion();
	}

	public virtual FetchResult Fetch(FreenetURI uri, long overrideMaxSize) {
		return Fetch(uri, overrideMaxSize, this);
	}

	public virtual FetchResult Fetch(FreenetURI uri, long overrideMaxSize, IRequestClient clientContext) {
		if(uri == null) throw new NullReferenceException();
		FetchWaiter fw = new FetchWaiter(clientContext);
		FetchContext context = GetFetchContext(overrideMaxSize);
		ClientGetter get = new ClientGetter(fw, uri, context, priorityClass, null, null, null);
		try {
			core.GetClientContext().Start(get);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return fw.WaitForCompletion();
	}

	public virtual ClientGetter Fetch(FreenetURI uri, long maxSize, IClientGetCallback callback, FetchContext fctx) {
		return Fetch(uri, maxSize, callback, fctx, priorityClass);
	}

	public virtual ClientGetter Fetch(FreenetURI uri, long maxSize, IClientGetCallback callback, FetchContext fctx, short prio) {
		if (maxSize > 0) {
			fctx.maxOutputLength = maxSize;
			fctx.maxTempLength = maxSize;
		}
		
		return Fetch(uri, callback, fctx, prio);
	}

	public virtual ClientGetter Fetch(FreenetURI uri, IClientGetCallback callback, FetchContext fctx, short prio) {
		if(uri == null) throw new NullReferenceException();
		ClientGetter get = new ClientGetter(callback, uri, fctx, prio, null, null, null);
		try {
			core.GetClientContext().Start(get);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return get;
	}

	public virtual ClientGetter FetchFromMetadata(IBucket initialMetadata, IClientGetCallback callback, FetchContext fctx, short prio) {
		if(initialMetadata == null) throw new NullReferenceException();
		ClientGetter get = new ClientGetter(callback, FreenetURI.EMPTY_CHK_URI, fctx, prio, null, null, initialMetadata);
		try {
			core.GetClientContext().Start(get);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return get;
	}

	public virtual FreenetURI Insert(InsertBlock insert, bool getCHKOnly, string filenameHint) {
		return Insert(insert, getCHKOnly, filenameHint, priorityClass);
	}

	public virtual FreenetURI Insert(InsertBlock insert, bool getCHKOnly, string filenameHint, short priority) {
		return Insert(insert, getCHKOnly, filenameHint, false, priority);
	}

	public virtual FreenetURI Insert(InsertBlock insert, bool getCHKOnly, string filenameHint, bool isMetadata, short priority) {
		InsertContext context = GetInsertContext(true);
		context.getCHKOnly = getCHKOnly;
		return Insert(insert, filenameHint, isMetadata, priority, context);
	}

	public virtual FreenetURI Insert(InsertBlock insert, string filenameHint, short priority, InsertContext ctx) {
		return Insert(insert, filenameHint, false, priority, ctx);
	}

	public virtual FreenetURI Insert(InsertBlock insert, string filenameHint, bool isMetadata, short priority, InsertContext ctx) {
		return Insert(insert, filenameHint, isMetadata, priority, ctx, null);
	}

	public virtual FreenetURI Insert(InsertBlock insert, string filenameHint, bool isMetadata, short priority, InsertContext ctx, byte[] forceCryptoKey) {
		PutWaiter pw = new PutWaiter(this);
		ClientPutter put = new ClientPutter(pw, insert.GetData(), insert.desiredURI, insert.clientMetadata,
				ctx, priority,
				isMetadata, filenameHint, false, core.GetClientContext(), forceCryptoKey, -1);
		try {
			core.GetClientContext().Start(put);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return pw.WaitForCompletion();
	}

	public virtual ClientPutter Insert(InsertBlock insert, string filenameHint, bool isMetadata, InsertContext ctx, IClientPutCallback cb) {
		return Insert(insert, filenameHint, isMetadata, ctx, cb, priorityClass);
	}

	public virtual ClientPutter Insert(InsertBlock insert, string filenameHint, bool isMetadata, InsertContext ctx, IClientPutCallback cb, short priority) {
		ClientPutter put = new ClientPutter(cb, insert.GetData(), insert.desiredURI, insert.clientMetadata,
				ctx, priority,
				isMetadata, filenameHint, false, core.GetClientContext(), null, -1);
		try {
			core.GetClientContext().Start(put);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return put;
	}

	public virtual FreenetURI InsertRedirect(FreenetURI insertURI, FreenetURI targetURI) {
		Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, targetURI, new ClientMetadata());
		IRandomAccessBucket b;
		try {
			b = m.ToBucket(bucketFactory);
		} catch (IOException e) {
			Logger.Error(this, "Bucket error: "+e, e);
			throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null);
		} catch (MetadataUnresolvedException e) {
			Logger.Error(this, "Impossible error: "+e, e);
			throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null);
		}

		InsertBlock block = new InsertBlock(b, null, insertURI);
		FreenetURI uri = Insert(block, false, null, true, priorityClass);
		block.Free();
		return uri;
	}

	public virtual FreenetURI InsertManifest(FreenetURI insertURI, IDictionary<string, object> bucketsByName, string defaultName) {
		return InsertManifest(insertURI, bucketsByName, defaultName, priorityClass);
	}

	public virtual FreenetURI InsertManifest(FreenetURI insertURI, IDictionary<string, object> bucketsByName, string defaultName, short priorityClass) {
		return InsertManifest(insertURI, bucketsByName, defaultName, priorityClass, null);
	}

	public virtual FreenetURI InsertManifest(FreenetURI insertURI, IDictionary<string, object> bucketsByName, string defaultName, short priorityClass, byte[] forceCryptoKey) {
		PutWaiter pw = new PutWaiter(this);
		DefaultManifestPutter putter;
        try {
            putter = new DefaultManifestPutter(pw, BaseManifestPutter.BucketsByNameToManifestEntries(bucketsByName), priorityClass, insertURI, defaultName, GetInsertContext(true), false, forceCryptoKey, core.GetClientContext());
        } catch (TooManyFilesInsertException e1) {
            throw new InsertException(InsertExceptionMode.TOO_MANY_FILES);
        }
		try {
			core.GetClientContext().Start(putter);
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
		return pw.WaitForCompletion();
	}

	public virtual void AddEventHook(IClientEventListener listener) {
		eventProducer.AddEventListener(listener);
	}

	public virtual FetchContext GetFetchContext() {
		return GetFetchContext(-1);
	}

	public virtual FetchContext GetFetchContext(long overrideMaxSize) {
		return GetFetchContext(-1, null);
	}

	public virtual FetchContext GetFetchContext(long overrideMaxSize, string schemeHostAndPort) {
		long maxLength = curMaxLength;
		long maxTempLength = curMaxTempLength;
		if(overrideMaxSize >= 0) {
			maxLength = overrideMaxSize;
			maxTempLength = overrideMaxSize;
		}
		return
			new FetchContext(maxLength, maxTempLength, curMaxMetadataLength,
				MAX_RECURSION, MAX_ARCHIVE_RESTARTS, MAX_ARCHIVE_LEVELS, DONT_ENTER_IMPLICIT_ARCHIVES,
				SPLITFILE_BLOCK_RETRIES, NON_SPLITFILE_RETRIES, USK_RETRIES,
				FETCH_SPLITFILES, FOLLOW_REDIRECTS, LOCAL_REQUESTS_ONLY,
				FILTER_DATA, MAX_SPLITFILE_BLOCKS_PER_SEGMENT, MAX_SPLITFILE_CHECK_BLOCKS_PER_SEGMENT,
				bucketFactory, eventProducer,
				false, CAN_WRITE_CLIENT_CACHE, null, null, schemeHostAndPort);
	}

	public static FetchContext MakeDefaultFetchContext(long maxLength, long maxTempLength,
	        IBucketFactory bucketFactory, SimpleEventProducer eventProducer) {
        return
        new FetchContext(maxLength, maxTempLength, 1024*1024,
            MAX_RECURSION, MAX_ARCHIVE_RESTARTS, MAX_ARCHIVE_LEVELS, DONT_ENTER_IMPLICIT_ARCHIVES,
            SPLITFILE_BLOCK_RETRIES, NON_SPLITFILE_RETRIES, USK_RETRIES,
            FETCH_SPLITFILES, FOLLOW_REDIRECTS, LOCAL_REQUESTS_ONLY,
            FILTER_DATA, MAX_SPLITFILE_BLOCKS_PER_SEGMENT, MAX_SPLITFILE_CHECK_BLOCKS_PER_SEGMENT,
            bucketFactory, eventProducer,
            false, CAN_WRITE_CLIENT_CACHE, null, null, null);
	}

	public virtual InsertContext GetInsertContext(bool forceNonPersistent) {
		return new InsertContext(
				INSERT_RETRIES, CONSECUTIVE_RNFS_ASSUME_SUCCESS,
				SPLITFILE_BLOCKS_PER_SEGMENT, SPLITFILE_CHECK_BLOCKS_PER_SEGMENT,
				eventProducer, CAN_WRITE_CLIENT_CACHE_INSERTS, Freenet.Node.Node.FORK_ON_CACHEABLE_DEFAULT, false,
				ICompressor.DEFAULT_COMPRESSORDESCRIPTOR, EXTRA_INSERTS_SINGLE_BLOCK,
				EXTRA_INSERTS_SPLITFILE_HEADER, InsertContext.CompatibilityMode.COMPAT_DEFAULT);
	}

    public static InsertContext MakeDefaultInsertContext(IBucketFactory bucketFactory,
            SimpleEventProducer eventProducer) {
        return new InsertContext(
                INSERT_RETRIES, CONSECUTIVE_RNFS_ASSUME_SUCCESS,
                SPLITFILE_BLOCKS_PER_SEGMENT, SPLITFILE_CHECK_BLOCKS_PER_SEGMENT,
                eventProducer, CAN_WRITE_CLIENT_CACHE_INSERTS, Freenet.Node.Node.FORK_ON_CACHEABLE_DEFAULT, false,
                ICompressor.DEFAULT_COMPRESSORDESCRIPTOR, EXTRA_INSERTS_SINGLE_BLOCK,
                EXTRA_INSERTS_SPLITFILE_HEADER, InsertContext.CompatibilityMode.COMPAT_DEFAULT);
    }

	public virtual FreenetURI[] GenerateKeyPair(string docName) {
		InsertableClientSSK key = InsertableClientSSK.CreateRandom(random, docName);
		return new FreenetURI[] { key.GetInsertURI(), key.GetURI() };
	}

	private readonly IClientGetCallback nullCallback;

	public virtual void Prefetch(FreenetURI uri, long timeout, long maxSize, ISet<string> allowedTypes) {
		Prefetch(uri, timeout, maxSize, allowedTypes, RequestStarter.PREFETCH_PRIORITY_CLASS);
	}

	public virtual void Prefetch(FreenetURI uri, long timeout, long maxSize, ISet<string> allowedTypes, short prio) {
		FetchContext ctx = GetFetchContext(maxSize);
		ctx.allowedMIMETypes = allowedTypes;
		ClientGetter get = new ClientGetter(nullCallback, uri, ctx, prio, new NullBucket(), null, null);
		core.GetTicker().QueueTimedJob(new Runnable(() => {
				get.Cancel(core.GetClientContext());
			}), timeout);
		try {
			core.GetClientContext().Start(get);
		} catch (FetchException e) {
			// Ignore
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
	}

	public virtual bool Persistent() {
		return false;
	}

	public virtual bool RealTimeFlag() {
		return realTimeFlag;
	}

}
