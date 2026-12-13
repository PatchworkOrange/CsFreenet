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
using IBlockTimeCallback = Freenet.IO.Xfer.BlockTransmitter.IBlockTimeCallback;
using CountedRequests = Freenet.Node.RequestTracker.CountedRequests;
using WaitingForSlots = Freenet.Node.RequestTracker.WaitingForSlots;
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/** Node (as opposed to NodeClientCore) level statistics. Includes shouldRejectRequest(), but not limited
 * to stuff required to implement that. */
public partial class NodeStats : IPersistable, IBlockTimeCallback {

	public partial class RequestType : JavaEnum<RequestType> {
	public static readonly RequestType CHK_REQUEST = new RequestType(0, "CHK_REQUEST");
	public static readonly RequestType SSK_REQUEST = new RequestType(1, "SSK_REQUEST");
	public static readonly RequestType CHK_INSERT = new RequestType(2, "CHK_INSERT");
	public static readonly RequestType SSK_INSERT = new RequestType(3, "SSK_INSERT");
	public static readonly RequestType CHK_OFFER_FETCH = new RequestType(4, "CHK_OFFER_FETCH");
	public static readonly RequestType SSK_OFFER_FETCH = new RequestType(5, "SSK_OFFER_FETCH");

	internal RequestType(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	/** Histogram for request locations. */
	public partial class RequestsByLocation {
		internal readonly AtomicIntegerArray bins;

		/** Constructs a request location histogram with the given number of bins. */
		internal RequestsByLocation(int numBins) {
			bins = new AtomicIntegerArray(numBins);
		}

		/** Update the request counts with a request for the given location. */
		internal virtual void Report(double loc) {
			; // assert loc >= 0 && loc < 1.0
			int bin = (int) Math.Floor(loc * bins.Length);
			bins.IncrementAndGet(bin);
		}

		/** Get the request count bins. */
		internal virtual int[] GetCounts() {
			int[] counts = new int[bins.Length];
			for (int i = 0; i < counts.Length; i++) {
				counts[i] = bins.JGet(i);
			}
			return counts;
		}
	}

	/** Sub-max ping time. If ping is greater than this, we reject some requests. */
	public static readonly long DEFAULT_SUB_MAX_PING_TIME = ((long)(700) * 1);
	/** Maximum overall average ping time. If ping is greater than this,
	 * we reject all requests. */
	public static readonly long DEFAULT_MAX_PING_TIME = ((long)(1500) * 1);
	/** Maximum throttled packet delay. If the throttled packet delay is greater
	 * than this, reject all packets. */
	public static readonly long MAX_THROTTLE_DELAY_RT = ((long)(2) * 1000);
	public static readonly long MAX_THROTTLE_DELAY_BULK = ((long)(10) * 1000);
	/** If the throttled packet delay is less than this, reject no packets; if it's
	 * between the two, reject some packets. */
	public static readonly long SUB_MAX_THROTTLE_DELAY_RT = ((long)(1) * 1000);
	public static readonly long SUB_MAX_THROTTLE_DELAY_BULK = ((long)(5) * 1000);
	/** How high can bwlimitDelayTime be before we alert (in milliseconds)*/
	public static readonly long MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD = MAX_THROTTLE_DELAY_BULK;
	/** How high can nodeAveragePingTime be before we alert (in milliseconds)*/
	public static readonly long MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD = DEFAULT_MAX_PING_TIME;
	/** How long we're over the bwlimitDelayTime threshold before we alert (in milliseconds)*/
	public static readonly long MAX_BWLIMIT_DELAY_TIME_ALERT_DELAY = ((long)(10) * 60000);
	/** How long we're over the nodeAveragePingTime threshold before we alert (in milliseconds)*/
	public static readonly long MAX_NODE_AVERAGE_PING_TIME_ALERT_DELAY = ((long)(10) * 60000);
	/** Accept one request every 10 seconds regardless, to ensure we update the
	 * block send time.
	 */
	public static readonly long MAX_INTERREQUEST_TIME = ((long)(10) * 1000);

	/** Locations of incoming requests */
	private readonly RequestsByLocation incomingRequests = new RequestsByLocation(10);
	/** Locations of outgoing requests */
	private readonly RequestsByLocation outgoingLocalRequests = new RequestsByLocation(10);
	private readonly RequestsByLocation outgoingRequests = new RequestsByLocation(10);

	private long subMaxPingTime;
	private long maxPingTime;

	internal Freenet.Node.Node node;
	public readonly PeerManager peers;

	internal RandomSource hardRandom;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeStats));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NodeStats));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/** first time bwlimitDelay was over PeerManagerUserAlert threshold */
	private long firstBwlimitDelayTimeThresholdBreak ;
	/** first time nodeAveragePing was over PeerManagerUserAlert threshold */
	private long firstNodeAveragePingTimeThresholdBreak;
	/** bwlimitDelay PeerManagerUserAlert should happen if true */
	public bool bwlimitDelayAlertRelevant;
	/** nodeAveragePing PeerManagerUserAlert should happen if true */
	public bool nodeAveragePingAlertRelevant;
	/** Average proportion of requests rejected immediately due to overload */
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingOverall;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingCHKRequestRT;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingSSKRequestRT;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingCHKInsertRT;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingSSKInsertRT;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingCHKRequestBulk;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingSSKRequestBulk;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingCHKInsertBulk;
	public readonly BootstrappingDecayingRunningAverage pInstantRejectIncomingSSKInsertBulk;
	private bool ignoreLocalVsRemoteBandwidthLiability;

	/** Average delay caused by throttling for sending a packet */
	private readonly IRunningAverage throttledPacketSendAverage;
	private readonly IRunningAverage throttledPacketSendAverageRT;
	private readonly IRunningAverage throttledPacketSendAverageBulk;

	// Bytes used by each different type of local/remote chk/ssk request/insert
	internal TimeDecayingRunningAverage remoteChkFetchBytesSentAverage;
	internal TimeDecayingRunningAverage remoteSskFetchBytesSentAverage;
	internal TimeDecayingRunningAverage remoteChkInsertBytesSentAverage;
	internal TimeDecayingRunningAverage remoteSskInsertBytesSentAverage;
	internal TimeDecayingRunningAverage remoteChkFetchBytesReceivedAverage;
	internal TimeDecayingRunningAverage remoteSskFetchBytesReceivedAverage;
	internal TimeDecayingRunningAverage remoteChkInsertBytesReceivedAverage;
	internal TimeDecayingRunningAverage remoteSskInsertBytesReceivedAverage;
	internal TimeDecayingRunningAverage localChkFetchBytesSentAverage;
	internal TimeDecayingRunningAverage localSskFetchBytesSentAverage;
	internal TimeDecayingRunningAverage localChkInsertBytesSentAverage;
	internal TimeDecayingRunningAverage localSskInsertBytesSentAverage;
	internal TimeDecayingRunningAverage localChkFetchBytesReceivedAverage;
	internal TimeDecayingRunningAverage localSskFetchBytesReceivedAverage;
	internal TimeDecayingRunningAverage localChkInsertBytesReceivedAverage;
	internal TimeDecayingRunningAverage localSskInsertBytesReceivedAverage;

	// Bytes used by successful chk/ssk request/insert.
	// Note: These are used to determine whether to accept a request,
	// hence they should be roughly representative of incoming - NOT LOCAL -
	// requests. Therefore, while we DO report local successful requests,
	// we only report the portion which will be consistent with a remote
	// request. If there is both a Handler and a Sender, it's a remote
	// request, report both. If there is only a Sender, report only the
	// received bytes (for a request). Etc.

	// Note that these are always reported in the Handler or the NodeClientCore
	// call taking its place.
	internal TimeDecayingRunningAverage successfulChkFetchBytesSentAverage;
	internal TimeDecayingRunningAverage successfulSskFetchBytesSentAverage;
	internal TimeDecayingRunningAverage successfulChkInsertBytesSentAverage;
	internal TimeDecayingRunningAverage successfulSskInsertBytesSentAverage;
	internal TimeDecayingRunningAverage successfulChkOfferReplyBytesSentAverage;
	internal TimeDecayingRunningAverage successfulSskOfferReplyBytesSentAverage;
	internal TimeDecayingRunningAverage successfulChkFetchBytesReceivedAverage;
	internal TimeDecayingRunningAverage successfulSskFetchBytesReceivedAverage;
	internal TimeDecayingRunningAverage successfulChkInsertBytesReceivedAverage;
	internal TimeDecayingRunningAverage successfulSskInsertBytesReceivedAverage;
	internal TimeDecayingRunningAverage successfulChkOfferReplyBytesReceivedAverage;
	internal TimeDecayingRunningAverage successfulSskOfferReplyBytesReceivedAverage;

	internal TrivialRunningAverage globalFetchPSuccess;
	internal TrivialRunningAverage chkLocalFetchPSuccess;
	internal TrivialRunningAverage chkRemoteFetchPSuccess;
	internal TrivialRunningAverage sskLocalFetchPSuccess;
	internal TrivialRunningAverage sskRemoteFetchPSuccess;
	internal TrivialRunningAverage blockTransferPSuccessRT;
	internal TrivialRunningAverage blockTransferPSuccessBulk;
	internal TrivialRunningAverage blockTransferPSuccessLocal;
	internal TrivialRunningAverage blockTransferFailTimeout;

	internal TrivialRunningAverage successfulLocalCHKFetchTimeAverageRT;
	internal TrivialRunningAverage unsuccessfulLocalCHKFetchTimeAverageRT;
	internal TrivialRunningAverage localCHKFetchTimeAverageRT;
	internal TrivialRunningAverage successfulLocalCHKFetchTimeAverageBulk;
	internal TrivialRunningAverage unsuccessfulLocalCHKFetchTimeAverageBulk;
	internal TrivialRunningAverage localCHKFetchTimeAverageBulk;

	internal TrivialRunningAverage successfulLocalSSKFetchTimeAverageRT;
	internal TrivialRunningAverage unsuccessfulLocalSSKFetchTimeAverageRT;
	internal TrivialRunningAverage localSSKFetchTimeAverageRT;
	internal TrivialRunningAverage successfulLocalSSKFetchTimeAverageBulk;
	internal TrivialRunningAverage unsuccessfulLocalSSKFetchTimeAverageBulk;
	internal TrivialRunningAverage localSSKFetchTimeAverageBulk;

	public Histogram2 chkSuccessRatesByLocation;

	private long previous_input_stat;
	private long previous_output_stat;
	private long previous_io_stat_time;
	private long last_input_stat;
	private long last_output_stat;
	private long last_io_stat_time;
	private readonly object ioStatSync = new object();
	/** Next time to update the node I/O stats */
	private long nextNodeIOStatsUpdateTime = -1;
	/** Node I/O stats update interval (milliseconds) */
	private const long nodeIOStatsUpdateInterval = 2000;

	// various metrics
	public readonly IRunningAverage routingMissDistanceLocal;
	public readonly IRunningAverage routingMissDistanceRemote;
	public readonly IRunningAverage routingMissDistanceOverall;
	public readonly IRunningAverage routingMissDistanceBulk;
	public readonly IRunningAverage routingMissDistanceRT;
	public readonly IRunningAverage backedOffPercent;
	public readonly DecayingKeyspaceAverage avgCacheCHKLocation;
	public readonly DecayingKeyspaceAverage avgSlashdotCacheCHKLocation;
	//public final DecayingKeyspaceAverage avgSlashdotCacheLocation;
	public readonly DecayingKeyspaceAverage avgStoreCHKLocation;
	//public final DecayingKeyspaceAverage avgStoreLocation;
	public readonly DecayingKeyspaceAverage avgStoreCHKSuccess;

	// FIXME: does furthest{Store,Cache}Success need to be synchronized?
	public double furthestCacheCHKSuccess=0.0;
	public double furthestClientCacheCHKSuccess=0.0;
	public double furthestSlashdotCacheCHKSuccess=0.0;
	public double furthestStoreCHKSuccess=0.0;
	public double furthestStoreSSKSuccess=0.0;
	public double furthestCacheSSKSuccess=0.0;
	public double furthestClientCacheSSKSuccess=0.0;
	public double furthestSlashdotCacheSSKSuccess=0.0;
	protected internal readonly Persister persister;

	protected internal readonly DecayingKeyspaceAverage avgRequestLocation;

	// ThreadCounting stuffs
	public readonly JavaThreadGroup rootThreadGroup;
	private int threadLimit;

	internal NodePinger nodePinger;

	internal StringCounter preemptiveRejectReasons;
	internal StringCounter localPreemptiveRejectReasons;

	// Peers stats
	/** Next time to update PeerManagerUserAlert stats */
	private long nextPeerManagerUserAlertStatsUpdateTime = -1;
	/** PeerManagerUserAlert stats update interval (milliseconds) */
	private const long peerManagerUserAlertStatsUpdateInterval = 1000;  // 1 second

	// Backoff stats
	private readonly BackoffStats mandatoryBackoffStats = new BackoffStats();
	private readonly BackoffStats routingBackoffStats = new BackoffStats();
	private readonly BackoffStats transferBackoffStats = new BackoffStats();

	// Database stats
	private readonly IDictionary<string, TrivialRunningAverage> avgDatabaseJobExecutionTimes = new System.Collections.Concurrent.ConcurrentDictionary<string, TrivialRunningAverage>();
	public readonly DecayingKeyspaceAverage avgClientCacheCHKLocation;
	public readonly DecayingKeyspaceAverage avgCacheCHKSuccess;
	public readonly DecayingKeyspaceAverage avgSlashdotCacheCHKSucess;
	public readonly DecayingKeyspaceAverage avgClientCacheCHKSuccess;

	public readonly DecayingKeyspaceAverage avgStoreSSKLocation;
	public readonly DecayingKeyspaceAverage avgCacheSSKLocation;
	public readonly DecayingKeyspaceAverage avgSlashdotCacheSSKLocation;
	public readonly DecayingKeyspaceAverage avgClientCacheSSKLocation;

	public readonly DecayingKeyspaceAverage avgCacheSSKSuccess;
	public readonly DecayingKeyspaceAverage avgSlashdotCacheSSKSuccess;
	public readonly DecayingKeyspaceAverage avgClientCacheSSKSuccess;
	public readonly DecayingKeyspaceAverage avgStoreSSKSuccess;
	
	private readonly bool enableNewLoadManagementRT = false;
	private readonly bool enableNewLoadManagementBulk = false;

	internal NodeStats(Freenet.Node.Node node, int sortOrder, SubConfig statsConfig, int obwLimit, int ibwLimit, int lastVersion) { this.sendOffersCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				offerKeysRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				offerKeysSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.resendByteCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			// Ignore
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				resendBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			Logger.Error(__a, "Payload sent in resendByteCounter????", new Exception("error"));
		}; }); this.announceByteCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			// Ignore
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				announceBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			lock (this) {
				announceBytesPayload += x;
			}
		}; }); this.setRoutingStatusCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			// Impossible?
			Logger.Error(__a, "Routing status sender received bytes: "+x+" - isn't that impossible?");
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				routingStatusBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.sskRequestCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				sskRequestRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				sskRequestSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.chkRequestCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				chkRequestRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				chkRequestSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.sskInsertCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				sskInsertRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				sskInsertSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.chkInsertCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				chkInsertRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				chkInsertSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.probeRequestCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				probeRequestRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				probeRequestSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.routedMessageCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				routedMessageBytesRcvd += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				routedMessageBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.initialMessagesCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				initialMessagesBytesReceived += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				initialMessagesBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.changedIPCtr = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				changedIPBytesReceived += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				changedIPBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.nodeToNodeCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				nodeToNodeRcvdBytes += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				nodeToNodeSentBytes += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.allocationNoticesCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				allocationNoticesCounterBytesReceived += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				allocationNoticesCounterBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.foafCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			lock (this) {
				foafCounterBytesReceived += x;
			}
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				foafCounterBytesSent += x;
			}
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.noisyRejectStatsUpdater = new Runnable_Anon1(this);
		this.node = node;
		this.peers = node.GetPeers();
		this.hardRandom = node.GetRandom();
		this.routingMissDistanceLocal = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.routingMissDistanceRemote = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.routingMissDistanceOverall = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.routingMissDistanceBulk = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.routingMissDistanceRT = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.backedOffPercent = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		preemptiveRejectReasons = new StringCounter();
		localPreemptiveRejectReasons = new StringCounter();
		pInstantRejectIncomingOverall = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingCHKRequestRT = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingSSKRequestRT = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingCHKInsertRT = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingSSKInsertRT = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingCHKRequestBulk = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingSSKRequestBulk = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingCHKInsertBulk = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		pInstantRejectIncomingSSKInsertBulk = new BootstrappingDecayingRunningAverage(0.0, 0.0, 1.0, 1000, null);
		REJECT_STATS_AVERAGERS = new IRunningAverage[] {
					pInstantRejectIncomingCHKRequestBulk,
					pInstantRejectIncomingSSKRequestBulk,
					pInstantRejectIncomingCHKInsertBulk,
					pInstantRejectIncomingSSKInsertBulk
		};
		noisyRejectStats = new byte[4];
		this.rootThreadGroup = JavaThreadGroup.Root;
		throttledPacketSendAverage =
			new BootstrappingDecayingRunningAverage(0, 0, long.MaxValue, 100, null);
		throttledPacketSendAverageRT =
			new BootstrappingDecayingRunningAverage(0, 0, long.MaxValue, 100, null);
		throttledPacketSendAverageBulk =
			new BootstrappingDecayingRunningAverage(0, 0, long.MaxValue, 100, null);
		nodePinger = new NodePinger(node);

		previous_input_stat = 0;
		previous_output_stat = 0;
		previous_io_stat_time = 1;
		last_input_stat = 0;
		last_output_stat = 0;
		last_io_stat_time = 3;

		int defaultThreadLimit;
		long memoryLimit = NodeStarter.GetMemoryLimitMB();
		
		Logger.Minor(this, "Memory is "+memoryLimit+"MB");
		if(memoryLimit > 0 && memoryLimit < 100) {
			defaultThreadLimit = 200;
			Logger.Minor(this, "Severe memory pressure, setting 200 thread limit. Freenet may not work well!");
		} else if(memoryLimit > 0 && memoryLimit < 128) {
			defaultThreadLimit = 300;
			Logger.Minor(this, "Moderate memory pressure, setting 300 thread limit. Increase your memory limit in wrapper.conf if possible.");
		} else if(memoryLimit > 0 && memoryLimit < 192) {
			defaultThreadLimit = 400;
			Logger.Minor(this, "Setting 400 thread limit due to <=192MB memory limit. This should be enough but more memory is better.");
		} else if(memoryLimit > 0 && memoryLimit < 512) {
			defaultThreadLimit = 500;
			Logger.Minor(this, "Setting 500 thread limit due to <=512MB memory limit. This should be enough but more memory is better.");
		} else {
			defaultThreadLimit = 1000;
			Logger.Minor(this, "Setting standard 1000 thread limit. This should be enough for most nodes.");
		}
		statsConfig.Register("threadLimit", defaultThreadLimit, sortOrder++, true, true, "NodeStat.threadLimit", "NodeStat.threadLimitLong",
				new IntCallback_Anon1(this),false);
		
		threadLimit = statsConfig.GetInt("threadLimit");

		// Yes it could be in seconds insteed of multiples of 0.12, but we don't want people to play with it :)
		statsConfig.RegisterIgnoredOption("aggressiveGC");

		statsConfig.RegisterIgnoredOption("memoryChecker");

		statsConfig.Register("ignoreLocalVsRemoteBandwidthLiability", false, sortOrder++, true, false, "NodeStat.ignoreLocalVsRemoteBandwidthLiability", "NodeStat.ignoreLocalVsRemoteBandwidthLiabilityLong", new BooleanCallback_Anon1(this));
		ignoreLocalVsRemoteBandwidthLiability = statsConfig.GetBoolean("ignoreLocalVsRemoteBandwidthLiability");

		statsConfig.Register("maxPingTime", DEFAULT_MAX_PING_TIME, sortOrder++, true, true, "NodeStat.maxPingTime", "NodeStat.maxPingTimeLong", new LongCallback_Anon1(this), false);
		maxPingTime = statsConfig.GetLong("maxPingTime");

		statsConfig.Register("subMaxPingTime", DEFAULT_SUB_MAX_PING_TIME, sortOrder++, true, true, "NodeStat.subMaxPingTime", "NodeStat.subMaxPingTimeLong", new LongCallback_Anon2(this), false);
		subMaxPingTime = statsConfig.GetLong("subMaxPingTime");

		// This is a *network* level setting, because it affects the rate at which we initiate local
		// requests, which could be seen by distant nodes.

		node.GetSecurityLevels().AddNetworkThreatLevelListener(new SecurityLevelListener_Anon1(this));
		
		statsConfig.RegisterIgnoredOption("enableNewLoadManagementRT");
		statsConfig.RegisterIgnoredOption("enableNewLoadManagementBulk");

		persister = new ConfigurablePersister(this, statsConfig, "nodeThrottleFile", "node-throttle.dat", sortOrder++, true, false,
				"NodeStat.statsPersister", "NodeStat.statsPersisterLong", node.GetTicker(), node.GetRunDir());

		SimpleFieldSet throttleFS = persister.JRead();
		if(logMINOR) Logger.Minor(this, "Read throttleFS:\n"+throttleFS);

		// Guesstimates. Hopefully well over the reality.
		localChkFetchBytesSentAverage = new TimeDecayingRunningAverage(500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalChkFetchBytesSentAverage"), node);
		localSskFetchBytesSentAverage = new TimeDecayingRunningAverage(500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalSskFetchBytesSentAverage"), node);
		localChkInsertBytesSentAverage = new TimeDecayingRunningAverage(32768, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalChkInsertBytesSentAverage"), node);
		localSskInsertBytesSentAverage = new TimeDecayingRunningAverage(2048, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalSskInsertBytesSentAverage"), node);
		localChkFetchBytesReceivedAverage = new TimeDecayingRunningAverage(32768+2048/*path folding*/, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalChkFetchBytesReceivedAverage"), node);
		localSskFetchBytesReceivedAverage = new TimeDecayingRunningAverage(2048, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalSskFetchBytesReceivedAverage"), node);
		localChkInsertBytesReceivedAverage = new TimeDecayingRunningAverage(1024, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalChkInsertBytesReceivedAverage"), node);
		localSskInsertBytesReceivedAverage = new TimeDecayingRunningAverage(500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("LocalChkInsertBytesReceivedAverage"), node);

		remoteChkFetchBytesSentAverage = new TimeDecayingRunningAverage(32768+1024+500+2048/*path folding*/, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteChkFetchBytesSentAverage"), node);
		remoteSskFetchBytesSentAverage = new TimeDecayingRunningAverage(1024+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteSskFetchBytesSentAverage"), node);
		remoteChkInsertBytesSentAverage = new TimeDecayingRunningAverage(32768+32768+1024, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteChkInsertBytesSentAverage"), node);
		remoteSskInsertBytesSentAverage = new TimeDecayingRunningAverage(1024+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteSskInsertBytesSentAverage"), node);
		remoteChkFetchBytesReceivedAverage = new TimeDecayingRunningAverage(32768+1024+500+2048/*path folding*/, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteChkFetchBytesReceivedAverage"), node);
		remoteSskFetchBytesReceivedAverage = new TimeDecayingRunningAverage(2048+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteSskFetchBytesReceivedAverage"), node);
		remoteChkInsertBytesReceivedAverage = new TimeDecayingRunningAverage(32768+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteChkInsertBytesReceivedAverage"), node);
		remoteSskInsertBytesReceivedAverage = new TimeDecayingRunningAverage(1024+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("RemoteSskInsertBytesReceivedAverage"), node);

		successfulChkFetchBytesSentAverage = new TimeDecayingRunningAverage(32768+1024+500+2048/*path folding*/, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulChkFetchBytesSentAverage"), node);
		successfulSskFetchBytesSentAverage = new TimeDecayingRunningAverage(1024+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulSskFetchBytesSentAverage"), node);
		successfulChkInsertBytesSentAverage = new TimeDecayingRunningAverage(32768+32768+1024, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulChkInsertBytesSentAverage"), node);
		successfulSskInsertBytesSentAverage = new TimeDecayingRunningAverage(1024+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulSskInsertBytesSentAverage"), node);
		successfulChkOfferReplyBytesSentAverage = new TimeDecayingRunningAverage(32768+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("successfulChkOfferReplyBytesSentAverage"), node);
		successfulSskOfferReplyBytesSentAverage = new TimeDecayingRunningAverage(3072, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("successfulSskOfferReplyBytesSentAverage"), node);
		successfulChkFetchBytesReceivedAverage = new TimeDecayingRunningAverage(32768+1024+500+2048/*path folding*/, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulChkFetchBytesReceivedAverage"), node);
		successfulSskFetchBytesReceivedAverage = new TimeDecayingRunningAverage(2048+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulSskFetchBytesReceivedAverage"), node);
		successfulChkInsertBytesReceivedAverage = new TimeDecayingRunningAverage(32768+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulChkInsertBytesReceivedAverage"), node);
		successfulSskInsertBytesReceivedAverage = new TimeDecayingRunningAverage(1024+1024+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("SuccessfulSskInsertBytesReceivedAverage"), node);
		successfulChkOfferReplyBytesReceivedAverage = new TimeDecayingRunningAverage(32768+500, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("successfulChkOfferReplyBytesReceivedAverage"), node);
		successfulSskOfferReplyBytesReceivedAverage = new TimeDecayingRunningAverage(3072, 180000, 0.0, 200*1024, throttleFS == null ? null : throttleFS.Subset("successfulSskOfferReplyBytesReceivedAverage"), node);

		globalFetchPSuccess = new TrivialRunningAverage();
		chkLocalFetchPSuccess = new TrivialRunningAverage();
		chkRemoteFetchPSuccess = new TrivialRunningAverage();
		sskLocalFetchPSuccess = new TrivialRunningAverage();
		sskRemoteFetchPSuccess = new TrivialRunningAverage();
		blockTransferPSuccessRT = new TrivialRunningAverage();
		blockTransferPSuccessBulk = new TrivialRunningAverage();
		blockTransferPSuccessLocal = new TrivialRunningAverage();
		blockTransferFailTimeout = new TrivialRunningAverage();

		successfulLocalCHKFetchTimeAverageRT = new TrivialRunningAverage();
		unsuccessfulLocalCHKFetchTimeAverageRT = new TrivialRunningAverage();
		localCHKFetchTimeAverageRT = new TrivialRunningAverage();
		successfulLocalCHKFetchTimeAverageBulk = new TrivialRunningAverage();
		unsuccessfulLocalCHKFetchTimeAverageBulk = new TrivialRunningAverage();
		localCHKFetchTimeAverageBulk = new TrivialRunningAverage();

		successfulLocalSSKFetchTimeAverageRT = new TrivialRunningAverage();
		unsuccessfulLocalSSKFetchTimeAverageRT = new TrivialRunningAverage();
		localSSKFetchTimeAverageRT = new TrivialRunningAverage();
		successfulLocalSSKFetchTimeAverageBulk = new TrivialRunningAverage();
		unsuccessfulLocalSSKFetchTimeAverageBulk = new TrivialRunningAverage();
		localSSKFetchTimeAverageBulk = new TrivialRunningAverage();

		chkSuccessRatesByLocation = new Histogram2(10, 1.0);

		double nodeLoc=node.GetLocationManager().GetLocation();
		this.avgCacheCHKLocation   = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageCacheCHKLocation"));
		this.avgStoreCHKLocation   = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageStoreCHKLocation"));
		this.avgSlashdotCacheCHKLocation = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageSlashdotCacheCHKLocation"));
		this.avgClientCacheCHKLocation = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageClientCacheCHKLocation"));

		this.avgCacheCHKSuccess    = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageCacheCHKSuccessLocation"));
		this.avgSlashdotCacheCHKSucess =  new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageSlashdotCacheCHKSuccessLocation"));
		this.avgClientCacheCHKSuccess    = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageClientCacheCHKSuccessLocation"));
		this.avgStoreCHKSuccess    = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageStoreCHKSuccessLocation"));
		this.avgRequestLocation = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageRequestLocation"));

		this.avgCacheSSKLocation   = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageCacheSSKLocation"));
		this.avgStoreSSKLocation   = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageStoreSSKLocation"));
		this.avgSlashdotCacheSSKLocation = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageSlashdotCacheSSKLocation"));
		this.avgClientCacheSSKLocation = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageClientCacheSSKLocation"));

		this.avgCacheSSKSuccess    = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageCacheSSKSuccessLocation"));
		this.avgSlashdotCacheSSKSuccess =  new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageSlashdotCacheSSKSuccessLocation"));
		this.avgClientCacheSSKSuccess    = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageClientCacheSSKSuccessLocation"));
		this.avgStoreSSKSuccess    = new DecayingKeyspaceAverage(nodeLoc, 10000, throttleFS == null ? null : throttleFS.Subset("AverageStoreSSKSuccessLocation"));

		hourlyStatsRT = new HourlyStats(node);
		hourlyStatsBulk = new HourlyStats(node);

		if (NodeStarter.IsTestingVM()) {
			// Stuff we only do in testing VMs
			minReportsNoisyRejectStats = 1;
			rejectStatsUpdateInterval = ((long)(10) * 1000);
			rejectStatsFuzz = -1.0;
		} else {
			// Normal mode
			minReportsNoisyRejectStats = 200;
			rejectStatsUpdateInterval = ((long)(10) * 60000);
			rejectStatsFuzz = 10.0;
		}
		statsConfig.FinishedInitialization();
	}

	protected internal virtual string L10n(string key) {
		return NodeL10n.GetBase().GetString("NodeStats."+key);
	}

	protected internal virtual string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("NodeStats."+key, patterns, values);
	}

	public virtual void Start() {
		node.GetExecutor().Execute(new Runnable(() => {
				nodePinger.Start();
			}), "Starting NodePinger");
		persister.Start();
		noisyRejectStatsUpdater.Run();
	}

	/** Absolute limit of 4MB queued to any given peer. FIXME make this configurable.
	 * Note that for many MessageItem's, the actual memory usage will be significantly more than this figure. */
	private static readonly long MAX_PEER_QUEUE_BYTES = 4 * 1024 * 1024;
	/** Don't accept requests if it'll take more than 1 minutes to send the current message queue.
	 * On the assumption that most of the message queue is block transfer data.
	 * Note that this only applies to data on the queue before calling shouldRejectRequest(): we
	 * do *not* attempt to include any estimate of how much the request will add to it. This is
	 * important because if we did, the AIMD may not have reached sufficient speed to transfer it
	 * in 60 seconds yet, because it hasn't had enough data in transit to need to increase its speed.
	 * 
	 * Interaction with output bandwidth liability: This must be slightly larger than the
	 * output bandwidth liability time limit (combined for both types).
	 * 
	 * A fast peer can have slightly more than half our output limit queued in requests to run. 
	 * If they all complete, they will take half the time limit. If they are all served from the 
	 * store, this will be shown on the queue time. But the queue time is estimated based on 
	 * using at most half the limit, so the time will be slightly over the overall limit. */
	
	// FIXME increase to 4 minutes when bulk/realtime flag merged!

	private static readonly long MAX_PEER_QUEUE_TIME = ((long)(2) * 60000);

	private long lastAcceptedRequest = -1;

	internal static readonly double DEFAULT_OVERHEAD = 0.7;
	internal static readonly long DEFAULT_ONLY_PERIOD = ((long)(1) * 60000);
	internal static readonly long DEFAULT_TRANSITION_PERIOD = ((long)(4) * 60000);
	/** Relatively high minimum overhead. A low overhead estimate becomes a self-fulfilling
	 * prophecy, and it takes a long time to shake it off as the averages gradually increase.
	 * If we accept no requests then everything is overhead! Whereas with a high minimum
	 * overhead the worst case is that more stuff succeeds than expected and we have a few
	 * timeouts (because output bandwidth liability was assuming a lower overhead than
	 * actually happens) - but this should be very rare. */
	internal static readonly double MIN_NON_OVERHEAD = 0.5;
	
	/** All requests must be able to complete in this many seconds given the bandwidth
	 * available, even if they all succeed. Bulk requests. */
	internal const int BANDWIDTH_LIABILITY_LIMIT_SECONDS_BULK = 120;
	/** All requests must be able to complete in this many seconds given the bandwidth
	 * available, even if they all succeed. Realtime requests - separate from bulk 
	 * requests, given higher priority but expected to be bursty and lower capacity. */
	internal const int BANDWIDTH_LIABILITY_LIMIT_SECONDS_REALTIME = 60;
	
	/** Stats to send to a single peer so it can determine whether we are likely to reject 
	 * a request. Includes the various limits, but also, the expected transfers
	 * from requests already accepted from other peers (but NOT from this peer).
	 * Note that requests which are sourceRestarted() or reassignToSelf() are
	 * included in "from other peers", as are local requests. */
	public partial class PeerLoadStats {
	internal NodeStats outer;

		
		public readonly PeerNode peer;
		/** These do not include those from the peer */
		public readonly int expectedTransfersOutCHK;
		public readonly int expectedTransfersInCHK;
		public readonly int expectedTransfersOutSSK;
		public readonly int expectedTransfersInSSK;
		public readonly double outputBandwidthLowerLimit;
		public readonly double outputBandwidthUpperLimit;
		public readonly double outputBandwidthPeerLimit;
		public readonly double inputBandwidthLowerLimit;
		public readonly double inputBandwidthUpperLimit;
		public readonly double inputBandwidthPeerLimit;
		public readonly int totalRequests;
		public readonly int averageTransfersOutPerInsert;
		public readonly bool realTime;
		/** Maximum transfers out - hard limit based on congestion control. */
		public readonly int maxTransfersOut;
		/** Maximum transfers out - per-peer limit. If total is over the lower limit, we will be accepted
		 * as long as we are below this limit. */
		public readonly int maxTransfersOutPeerLimit;
		/** Maximum transfers out - lower overall limit. If total is over this limit, we will be accepted
		 * as long as the per-peer usage is above the peer limit. */
		public readonly int maxTransfersOutLowerLimit;
		/** Maximum transfers out - upper overall limit. Nothing is accepted above this limit. */
		public readonly int maxTransfersOutUpperLimit;
		
		public bool Equals(object o) {
			if(!(o is PeerLoadStats)) return false;
			PeerLoadStats s = (PeerLoadStats)o;
			if(s.peer != peer) return false;
			if(s.expectedTransfersOutCHK != expectedTransfersOutCHK) return false;
			if(s.expectedTransfersInCHK != expectedTransfersInCHK) return false;
			if(s.expectedTransfersOutSSK != expectedTransfersOutSSK) return false;
			if(s.expectedTransfersInSSK != expectedTransfersInSSK) return false;
			if(s.totalRequests != totalRequests) return false;
			if(s.averageTransfersOutPerInsert != averageTransfersOutPerInsert) return false;
			if(s.outputBandwidthLowerLimit != outputBandwidthLowerLimit) return false;
			if(s.outputBandwidthUpperLimit != outputBandwidthUpperLimit) return false;
			if(s.outputBandwidthPeerLimit != outputBandwidthPeerLimit) return false;
			if(s.inputBandwidthLowerLimit != inputBandwidthLowerLimit) return false;
			if(s.inputBandwidthUpperLimit != inputBandwidthUpperLimit) return false;
			if(s.inputBandwidthPeerLimit != inputBandwidthPeerLimit) return false;
			if(s.maxTransfersOut != maxTransfersOut) return false;
			if(s.maxTransfersOutPeerLimit != maxTransfersOutPeerLimit) return false;
			if(s.maxTransfersOutLowerLimit != maxTransfersOutLowerLimit) return false;
			if(s.maxTransfersOutUpperLimit != maxTransfersOutUpperLimit) return false;
			return true;
		}
		
		public int GetHashCode() {
			return peer.GetHashCode();
		}
		
		public override string ToString() {
			return peer.ToString()+":output:{lower="+outputBandwidthLowerLimit+",upper="+outputBandwidthUpperLimit+",this="+outputBandwidthPeerLimit+"},input:lower="+inputBandwidthLowerLimit+",upper="+inputBandwidthUpperLimit+",peer="+inputBandwidthPeerLimit+"},requests:"+
				"in:"+expectedTransfersInCHK+"chk/"+expectedTransfersInSSK+"ssk:out:"+
				expectedTransfersOutCHK+"chk/"+expectedTransfersOutSSK+"ssk transfers="+maxTransfersOut+"/"+maxTransfersOutPeerLimit+"/"+maxTransfersOutLowerLimit+"/"+maxTransfersOutUpperLimit;
		}

		public PeerLoadStats(NodeStats outer, PeerNode source, Message m) { this.outer = outer;
			peer = source;
			if(m.GetSpec() == DMT.FNPPeerLoadStatusInt) {
				expectedTransfersInCHK = m.GetInt(DMT.OTHER_TRANSFERS_IN_CHK);
				expectedTransfersInSSK = m.GetInt(DMT.OTHER_TRANSFERS_IN_SSK);
				expectedTransfersOutCHK = m.GetInt(DMT.OTHER_TRANSFERS_OUT_CHK);
				expectedTransfersOutSSK = m.GetInt(DMT.OTHER_TRANSFERS_OUT_SSK);
				averageTransfersOutPerInsert = m.GetInt(DMT.AVERAGE_TRANSFERS_OUT_PER_INSERT);
				maxTransfersOut = m.GetInt(DMT.MAX_TRANSFERS_OUT);
				maxTransfersOutUpperLimit = m.GetInt(DMT.MAX_TRANSFERS_OUT_UPPER_LIMIT);
				maxTransfersOutLowerLimit = m.GetInt(DMT.MAX_TRANSFERS_OUT_LOWER_LIMIT);
				maxTransfersOutPeerLimit = m.GetInt(DMT.MAX_TRANSFERS_OUT_PEER_LIMIT);
			} else if(m.GetSpec() == DMT.FNPPeerLoadStatusShort) {
				expectedTransfersInCHK = m.GetShort(DMT.OTHER_TRANSFERS_IN_CHK) & 0xFFFF;
				expectedTransfersInSSK = m.GetShort(DMT.OTHER_TRANSFERS_IN_SSK) & 0xFFFF;
				expectedTransfersOutCHK = m.GetShort(DMT.OTHER_TRANSFERS_OUT_CHK) & 0xFFFF;
				expectedTransfersOutSSK = m.GetShort(DMT.OTHER_TRANSFERS_OUT_SSK) & 0xFFFF;
				averageTransfersOutPerInsert = m.GetShort(DMT.AVERAGE_TRANSFERS_OUT_PER_INSERT) & 0xFFFF;
				maxTransfersOut = m.GetShort(DMT.MAX_TRANSFERS_OUT) & 0xFFFF;
				maxTransfersOutUpperLimit = m.GetShort(DMT.MAX_TRANSFERS_OUT_UPPER_LIMIT) & 0xFFFF;
				maxTransfersOutLowerLimit = m.GetShort(DMT.MAX_TRANSFERS_OUT_LOWER_LIMIT) & 0xFFFF;
				maxTransfersOutPeerLimit = m.GetShort(DMT.MAX_TRANSFERS_OUT_PEER_LIMIT) & 0xFFFF;
			} else if(m.GetSpec() == DMT.FNPPeerLoadStatusByte) {
				expectedTransfersInCHK = m.GetByte(DMT.OTHER_TRANSFERS_IN_CHK) & 0xFF;
				expectedTransfersInSSK = m.GetByte(DMT.OTHER_TRANSFERS_IN_SSK) & 0xFF;
				expectedTransfersOutCHK = m.GetByte(DMT.OTHER_TRANSFERS_OUT_CHK) & 0xFF;
				expectedTransfersOutSSK = m.GetByte(DMT.OTHER_TRANSFERS_OUT_SSK) & 0xFF;
				averageTransfersOutPerInsert = m.GetByte(DMT.AVERAGE_TRANSFERS_OUT_PER_INSERT) & 0xFF;
				maxTransfersOut = m.GetByte(DMT.MAX_TRANSFERS_OUT) & 0xFF;
				maxTransfersOutUpperLimit = m.GetByte(DMT.MAX_TRANSFERS_OUT_UPPER_LIMIT) & 0xFF;
				maxTransfersOutLowerLimit = m.GetByte(DMT.MAX_TRANSFERS_OUT_LOWER_LIMIT) & 0xFF;
				maxTransfersOutPeerLimit = m.GetByte(DMT.MAX_TRANSFERS_OUT_PEER_LIMIT) & 0xFF;
			} else throw new ArgumentException();
			outputBandwidthLowerLimit = m.GetInt(DMT.OUTPUT_BANDWIDTH_LOWER_LIMIT);
			outputBandwidthUpperLimit = m.GetInt(DMT.OUTPUT_BANDWIDTH_UPPER_LIMIT);
			outputBandwidthPeerLimit = m.GetInt(DMT.OUTPUT_BANDWIDTH_PEER_LIMIT);
			inputBandwidthLowerLimit = m.GetInt(DMT.INPUT_BANDWIDTH_LOWER_LIMIT);
			inputBandwidthUpperLimit = m.GetInt(DMT.INPUT_BANDWIDTH_UPPER_LIMIT);
			inputBandwidthPeerLimit = m.GetInt(DMT.INPUT_BANDWIDTH_PEER_LIMIT);
			totalRequests = -1;
			realTime = m.GetBoolean(DMT.REAL_TIME_FLAG);
		}

		internal virtual RunningRequestsSnapshot GetOtherRunningRequests() {
			return new RunningRequestsSnapshot(outer, this);
		}
		
		public virtual double PeerLimit(bool input) {
			if(input)
				return inputBandwidthPeerLimit;
			else
				return outputBandwidthPeerLimit;
		}

		public virtual double LowerLimit(bool input) {
			if(input)
				return inputBandwidthLowerLimit;
			else
				return outputBandwidthLowerLimit;
		}
		
	}
	
	public partial class RunningRequestsSnapshot {
	internal NodeStats outer;

		
		internal int expectedTransfersOutCHK;
		internal int expectedTransfersInCHK;
		internal int expectedTransfersOutSSK;
		internal int expectedTransfersInSSK;
		internal int totalRequests;
		internal int expectedTransfersOutCHKSR;
		internal int expectedTransfersInCHKSR;
		internal int expectedTransfersOutSSKSR;
		internal int expectedTransfersInSSKSR;
		internal int totalRequestsSR;
		internal int averageTransfersPerInsert;
		internal bool realTimeFlag;
		
		/** Create a snapshot of all requests running. Because this isn't for any particular peer, 
		 * it includes all requests, even those which are SourceRestarted.
		 * @param tracker The RequestTracker for the Node.
		 * @param ignoreLocalVsRemote If true, pretend that the request is remote even if it's local 
		 * (that is, count imaginary onward transfers etc depending on the request type). 
		 * @param transfersPerInsert Assume that any insert will cause this many outgoing transfers. 
		 * This is not predictable, so we use an average.
		 * @param realTimeFlag If true, count real-time requests, if false, count bulk requests. */
		internal RunningRequestsSnapshot(NodeStats outer, RequestTracker tracker, bool ignoreLocalVsRemote, int transfersPerInsert, bool realTimeFlag) { this.outer = outer;
			this.averageTransfersPerInsert = transfersPerInsert;
			this.realTimeFlag = realTimeFlag;
			CountedRequests countCHK = new CountedRequests();
			CountedRequests countSSK = new CountedRequests();
			CountedRequests countCHKSR = new CountedRequests();
			CountedRequests countSSKSR = new CountedRequests();
			tracker.CountRequests(true, false, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(true, true, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(true, false, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(true, true, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(false, false, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(false, true, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(false, false, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(false, true, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(false, false, false, true, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(false, true, false, true, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			this.expectedTransfersInCHK = countCHK.ExpectedTransfersIn();
			this.expectedTransfersInSSK = countSSK.ExpectedTransfersIn();
			this.expectedTransfersOutCHK = countCHK.ExpectedTransfersOut();
			this.expectedTransfersOutSSK = countSSK.ExpectedTransfersOut();
			this.totalRequests = countCHK.Total() + countSSK.Total();
			this.expectedTransfersInCHKSR = countCHKSR.ExpectedTransfersIn();
			this.expectedTransfersInSSKSR = countSSKSR.ExpectedTransfersIn();
			this.expectedTransfersOutCHKSR = countCHKSR.ExpectedTransfersOut();
			this.expectedTransfersOutSSKSR = countSSKSR.ExpectedTransfersOut();
			this.totalRequestsSR = countCHKSR.Total() + countSSKSR.Total();
		}
		
		/**
		 * Create a snapshot of either the requests from a node, or the requests 
		 * routed to a node. If we are counting requests from a node, we also fill
		 * in the *SR counters with the counts for requests which have sourceRestarted()
		 * i.e. the requests where the peer has reconnected after a timeout but the 
		 * requests are still running. These are only counted in the *SR totals,
		 * they are not in the basic totals. The caller will reduce the limits
		 * according to the *SR totals, and only consider the non-SR requests when
		 * deciding whether the peer is over the limit. The updated limits are 
		 * sent to the downstream node so that it can send the right number of requests.
		 * @param node We need this to count the requests.
		 * @param source The peer we are interested in.
		 * @param requestsToNode If true, count requests sent to the node and currently
		 * running. If false, count requests originated by the node.
		 */
		internal RunningRequestsSnapshot(NodeStats outer, RequestTracker tracker, PeerNode source, bool requestsToNode, bool ignoreLocalVsRemote, int transfersPerInsert, bool realTimeFlag) { this.outer = outer;
			this.averageTransfersPerInsert = transfersPerInsert;
			this.realTimeFlag = realTimeFlag;
			// We are calculating what part of their resources we use. Therefore, we have
			// to see it from their point of view - meaning all the requests are remote.
			if(requestsToNode) ignoreLocalVsRemote = true;
			CountedRequests countCHK = new CountedRequests();
			CountedRequests countSSK = new CountedRequests();
			CountedRequests countCHKSR = null;
			CountedRequests countSSKSR = null;
			if(!requestsToNode) {
				// No point counting if it's requests to the node.
				// Restarted only matters for requests from a node.
				countCHKSR = new CountedRequests();
				countSSKSR = new CountedRequests();
			}
			tracker.CountRequests(source, requestsToNode, true, false, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(source, requestsToNode, true, true, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(source, requestsToNode, true, false, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(source, requestsToNode, true, true, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(source, requestsToNode, false, false, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(source, requestsToNode, false, true, false, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(source, requestsToNode, false, false, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(source, requestsToNode, false, true, true, false, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			tracker.CountRequests(source, requestsToNode, false, false, false, true, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countCHK, countCHKSR);
			tracker.CountRequests(source, requestsToNode, false, true, false, true, realTimeFlag, transfersPerInsert, ignoreLocalVsRemote, countSSK, countSSKSR);
			if(!requestsToNode) {
				this.expectedTransfersInCHKSR = countCHKSR.ExpectedTransfersIn();
				this.expectedTransfersInSSKSR = countSSKSR.ExpectedTransfersIn();
				this.expectedTransfersOutCHKSR = countCHKSR.ExpectedTransfersOut();
				this.expectedTransfersOutSSKSR = countSSKSR.ExpectedTransfersOut();
				this.totalRequestsSR = countCHKSR.Total() + countSSKSR.Total();
				this.expectedTransfersInCHK = countCHK.ExpectedTransfersIn() - expectedTransfersInCHKSR;
				this.expectedTransfersInSSK = countSSK.ExpectedTransfersIn() - expectedTransfersInSSKSR;
				this.expectedTransfersOutCHK = countCHK.ExpectedTransfersOut() - expectedTransfersOutCHKSR;
				this.expectedTransfersOutSSK = countSSK.ExpectedTransfersOut() - expectedTransfersOutSSKSR;
				this.totalRequests = (countCHK.Total() + countSSK.Total()) - totalRequestsSR;
			} else {
				this.expectedTransfersInCHK = countCHK.ExpectedTransfersIn();
				this.expectedTransfersInSSK = countSSK.ExpectedTransfersIn();
				this.expectedTransfersOutCHK = countCHK.ExpectedTransfersOut();
				this.expectedTransfersOutSSK = countSSK.ExpectedTransfersOut();
				this.totalRequests = countCHK.Total() + countSSK.Total();
				this.expectedTransfersInCHKSR = 0;
				this.expectedTransfersInSSKSR = 0;
				this.expectedTransfersOutCHKSR = 0;
				this.expectedTransfersOutSSKSR = 0;
				this.totalRequestsSR = 0;
			}
		}

		public RunningRequestsSnapshot(NodeStats outer, PeerLoadStats stats) { this.outer = outer;
			this.realTimeFlag = stats.realTime;
			// Assume they are all remote.
			this.expectedTransfersInCHK = stats.expectedTransfersInCHK;
			this.expectedTransfersInSSK = stats.expectedTransfersInSSK;
			this.expectedTransfersOutCHK = stats.expectedTransfersOutCHK;
			this.expectedTransfersOutSSK = stats.expectedTransfersOutSSK;
			this.totalRequests = stats.totalRequests;
			this.averageTransfersPerInsert = stats.averageTransfersOutPerInsert;
			this.expectedTransfersInCHKSR = 0;
			this.expectedTransfersInSSKSR = 0;
			this.expectedTransfersOutCHKSR = 0;
			this.expectedTransfersOutSSKSR = 0;
			this.totalRequestsSR = 0;
		}

		public virtual void Log() {
			Log(null);
		}
		
		public virtual void Log(PeerNode source) {
			string message = 
				"Running (adjusted): CHK in: "+expectedTransfersInCHK+" out: "+expectedTransfersOutCHK+
					" SSK in: "+expectedTransfersInSSK+" out: "+expectedTransfersOutSSK
					+" total="+totalRequests+(source == null ? "" : (" for "+source)) + (realTimeFlag ? " (realtime)" : " (bulk)");
			if(expectedTransfersInCHK < 0 || expectedTransfersOutCHK < 0 ||
					expectedTransfersInSSK < 0 || expectedTransfersOutSSK < 0)
				Logger.Error(this, message);
			else
				if(logMINOR) Logger.Minor(this, message);
		}

		public virtual double Calculate(bool ignoreLocalVsRemoteBandwidthLiability, bool input) {
			
			if(input)
				return this.expectedTransfersInCHK * (32768+256) +
					this.expectedTransfersInSSK * (2048+256) +
					this.expectedTransfersOutCHK * TRANSFER_OUT_IN_OVERHEAD +
					this.expectedTransfersOutSSK * TRANSFER_OUT_IN_OVERHEAD;
			else
				return this.expectedTransfersOutCHK * (32768+256) +
					this.expectedTransfersOutSSK * (2048+256) +
					expectedTransfersInCHK * TRANSFER_IN_OUT_OVERHEAD +
					expectedTransfersInSSK * TRANSFER_IN_OUT_OVERHEAD;
		}

		public virtual double CalculateSR(bool ignoreLocalVsRemoteBandwidthLiability, bool input) {
			
			if(input)
				return this.expectedTransfersInCHKSR * (32768+256) +
					this.expectedTransfersInSSKSR * (2048+256) +
					this.expectedTransfersOutCHKSR * TRANSFER_OUT_IN_OVERHEAD +
					this.expectedTransfersOutSSKSR * TRANSFER_OUT_IN_OVERHEAD;
			else
				return this.expectedTransfersOutCHKSR * (32768+256) +
					this.expectedTransfersOutSSKSR * (2048+256) +
					expectedTransfersInCHKSR * TRANSFER_IN_OUT_OVERHEAD +
					expectedTransfersInSSKSR * TRANSFER_IN_OUT_OVERHEAD;
		}

		/**
		 * @return The number of requests running or -1 if not known (remote doesn't tell us).
		 */
		public virtual int TotalRequests() {
			return totalRequests;
		}

		public virtual int TotalOutTransfers() {
			return expectedTransfersOutCHK + expectedTransfersOutSSK;
		}

	}
	
	// Look plausible from my node-throttle.dat stats as of 01/11/2010.
	/** Output bytes required for an inbound transfer. Includes e.g. sending the request
	 * in the first place. */
	internal const int TRANSFER_IN_OUT_OVERHEAD = 256;
	/** Input bytes required for an outbound transfer. Includes e.g. sending the insert
	 * etc. */
	internal const int TRANSFER_OUT_IN_OVERHEAD = 256;
	
	public partial class RejectReason {
		public readonly string name;
		/** If true, rejected because of preemptive bandwidth limiting, i.e. "soft", at least somewhat predictable, can be retried.
		 * If false, hard rejection, should backoff and not retry. */
		public readonly bool soft;
		internal RejectReason(string n, bool s) {
			name = n;
			soft = s;
		}
		public override string ToString() {
			return (soft ? "SOFT" : "HARD") + ":" + name;
		}
	}
	
	private readonly object serializeShouldRejectRequest = new object();
	
	/** Should a request be accepted by this node, based on its local capacity?
	 * This includes thread limits and ping times, but more importantly, 
	 * mechanisms based on predicting worst case bandwidth usage for all running
	 * requests, and fairly sharing that capacity between peers. Currently there
	 * is no mechanism for fairness between request types, this should be
	 * implemented on the sender side, and is with new load management. New load
	 * management has caused various changes here but that's probably sorted out
	 * now, i.e. changes involved in new load management will probably be mainly
	 * in PeerNode and RequestSender now.
	 * @param canAcceptAnyway Periodically we ignore the ping time and accept a
	 * request anyway. This is because the ping time partly depends on whether
	 * we have accepted any requests... FIXME this should be reconsidered.
	 * @param isInsert Whether this is an insert.
	 * @param isSSK Whether this is a request/insert for an SSK.
	 * @param isLocal Is this request originated locally? This can affect our
	 * estimate of likely bandwidth usage. Whether it should be used is unclear,
	 * since an attacker can observe bandwidth usage. It is configurable.
	 * @param isOfferReply Is this request actually a GetOfferedKey? This is a
	 * non-relayed fetch of a block which we recently offered via ULPRs.
	 * @param source The node that sent us this request. This should be null
	 * on local requests and non-null on remote requests, but in some parts of
	 * the code that doesn't always hold. It *should* hold here, but that needs
	 * more checking before we can remove isLocal.
	 * @param hasInStore If this is a request, do we have the block in the 
	 * datastore already? This affects whether we accept it, which gives a 
	 * significant performance gain. Arguably there is a security issue, 
	 * although timing attacks are pretty easy anyway, and making requests go
	 * further may give attackers more samples...
	 * @param preferInsert If true, prefer inserts to requests (slightly). There
	 * is a flag for this on inserts. The idea is that when inserts are 
	 * misrouted this causes long-term problems because the data is stored in 
	 * the wrong place. New load management should avoid the need for this.
	 * @param realTimeFlag Is this a realtime request (low latency, low capacity)
	 * or a bulk request (high latency, high capacity)? They are accounted for 
	 * separately.
	 * @return The reason for rejecting it, or null to accept it.
	 */
	internal virtual RejectReason ShouldRejectRequest(bool canAcceptAnyway, bool isInsert, bool isSSK, bool isLocal, bool isOfferReply, PeerNode source, bool hasInStore, bool preferInsert, bool realTimeFlag, UIDTag tag) {
		// Serialise shouldRejectRequest.
		// It's not always called on the same thread, and things could be problematic if they interfere with each other.
		lock (serializeShouldRejectRequest) {
		if(logMINOR) DumpByteCostAverages();

		if(source != null) {
			if(source.IsDisconnecting())
				return new RejectReason("disconnecting", false);
		}
		
		int threadCount = GetActiveThreadCount();
		if(threadLimit < threadCount) {
			Rejected(">threadLimit", isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);
			return new RejectReason(">threadLimit ("+threadCount+'/'+threadLimit+')', false);
		}

		long now = Java.CurrentTimeMillis();
		
		double nonOverheadFraction = GetNonOverheadFraction(now);
		
		// If no recent reports, no packets have been sent; correct the average downwards.
		double pingTime;
		pingTime = nodePinger.AveragePingTime();
		lock (this) {
			// Round trip time
			if(pingTime > maxPingTime) {
				if((now - lastAcceptedRequest > MAX_INTERREQUEST_TIME) && canAcceptAnyway) {
					if(logMINOR) Logger.Minor(this, "Accepting request anyway (take one every 10 secs to keep bwlimitDelayTime updated)");
				} else {
					Rejected(">MAX_PING_TIME", isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);
					return new RejectReason(">MAX_PING_TIME ("+TimeUtil.FormatTime((long)pingTime, 2, true)+ ')', false);
				}
			} else if(pingTime > subMaxPingTime) {
				double x = ((pingTime - subMaxPingTime)) / (maxPingTime - subMaxPingTime);
				if(RandomLessThan(x, preferInsert)) {
					Rejected(">SUB_MAX_PING_TIME", isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);
					return new RejectReason(">SUB_MAX_PING_TIME ("+TimeUtil.FormatTime((long)pingTime, 2, true)+ ')', false);
				}
			}

		}

		// Pre-emptive rejection based on avoiding timeouts, with fair sharing
		// between peers. We calculate the node's capacity for requests and then
		// decide whether we will exceed it, or whether a particular peer will
		// exceed its slice of it. Peers are guaranteed a proportion of the
		// total ("peer limit"), but can opportunistically use a bit more, 
		// provided the total is less than the "lower limit". The overall usage
		// should not go over the "upper limit".
		
		// This should normally account for the bulk of request rejections.
		
		int transfersPerInsert = OutwardTransfersPerInsert();
		
		/** Requests running, globally */
		RunningRequestsSnapshot requestsSnapshot = new RunningRequestsSnapshot(this, node.GetTracker(), ignoreLocalVsRemoteBandwidthLiability, transfersPerInsert, realTimeFlag);
		
		// Don't need to decrement because it won't be counted until setAccepted() below.

		if(logMINOR)
			requestsSnapshot.Log();
		
		long limit = GetLimitSeconds(realTimeFlag);
		
		// Allow a bit more if the data is in the store and can therefore be served immediately.
		// This should improve performance.
		if(hasInStore) {
			limit += 10;
			if(logMINOR) Logger.Minor(this, "Maybe accepting extra request due to it being in datastore (limit now "+limit+"s)...");
		}
		
		int peers = node.GetPeers().CountConnectedPeers() + 2 * node.GetPeers().CountConnectedDarknetPeers();;

		// These limits are by transfers.
		// We limit the total number of transfers running in parallel to ensure
		// that they don't get starved: The number of seconds a transfer has to
		// wait (for all the others) before it can send needs to be reasonable.
		
		// Whereas the bandwidth-based limit is by bytes, on the principle that
		// it must be possible to complete all transfers within a reasonable time.
		
		/** Requests running for this specific peer (local counts as a peer).
		 * Note that this separately counts requests which have sourceRestarted,
		 * which are not included in the count, and are decremented from the peer limit
		 * before it is used and sent to the peer. This ensures that the peer
		 * doesn't use more than it should after a restart. */
		RunningRequestsSnapshot peerRequestsSnapshot = new RunningRequestsSnapshot(this, node.GetTracker(), source, false, ignoreLocalVsRemoteBandwidthLiability, transfersPerInsert, realTimeFlag);
		if(logMINOR)
			peerRequestsSnapshot.Log(source);
		
		int maxTransfersOutUpperLimit = GetMaxTransfersUpperLimit(realTimeFlag, nonOverheadFraction);
		int maxTransfersOutLowerLimit = (int)Math.Max(1,GetLowerLimit(maxTransfersOutUpperLimit, peers));
		int maxTransfersOutPeerLimit = (int)Math.Max(1,GetPeerLimit(source, maxTransfersOutUpperLimit - maxTransfersOutLowerLimit, peers, (peerRequestsSnapshot.expectedTransfersOutCHKSR + peerRequestsSnapshot.expectedTransfersOutSSKSR)));
		/** Per-peer limit based on current state of the connection. */
		int maxOutputTransfers = this.CalculateMaxTransfersOut(source, realTimeFlag, nonOverheadFraction, maxTransfersOutUpperLimit);
		
		// Check bandwidth-based limits, with fair sharing.
		
		string ret = CheckBandwidthLiability(GetOutputBandwidthUpperLimit(limit, nonOverheadFraction), requestsSnapshot, peerRequestsSnapshot, false,
				source, isLocal, isSSK, isInsert, isOfferReply, realTimeFlag);
		if(ret != null) {
			return new RejectReason(ret, true);
		}
		
		ret = CheckBandwidthLiability(GetInputBandwidthUpperLimit(limit), requestsSnapshot, peerRequestsSnapshot, true,
				source, isLocal, isSSK, isInsert, isOfferReply, realTimeFlag);
		if(ret != null) {
			return new RejectReason(ret, true);
		}
		
		// Check transfer-based limits, with fair sharing.
		
		ret = CheckMaxOutputTransfers(maxOutputTransfers, maxTransfersOutUpperLimit, maxTransfersOutLowerLimit, maxTransfersOutPeerLimit,
				requestsSnapshot, peerRequestsSnapshot, isLocal, realTimeFlag, isInsert, isSSK, isOfferReply);
		if(ret != null) {
			return new RejectReason(ret, true);
		}
		
		// Message queues - when the link level has far more queued than it
		// can transmit in a reasonable time, don't accept requests.
		if(source != null) {
			if(source.GetMessageQueueLengthBytes() > MAX_PEER_QUEUE_BYTES) {
				Rejected(">MAX_PEER_QUEUE_BYTES", isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);
				return new RejectReason("Too many message bytes queued for peer", false);
			}
			if(source.GetProbableSendQueueTime() > MAX_PEER_QUEUE_TIME) {
				Rejected(">MAX_PEER_QUEUE_TIME", isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);
				return new RejectReason("Peer's queue will take too long to transfer", false);
			}
		}
		
		lock (this) {
			if(logMINOR) Logger.Minor(this, "Accepting request? (isSSK="+isSSK+")");
			lastAcceptedRequest = now;
		}
		
		Accepted(isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);

		if(tag != null) tag.SetAccepted();
		
		// Accept
		return null;
		}
	}

	private int GetLimitSeconds(bool realTimeFlag) {
		return realTimeFlag ? BANDWIDTH_LIABILITY_LIMIT_SECONDS_REALTIME : BANDWIDTH_LIABILITY_LIMIT_SECONDS_BULK;
	}

	public virtual int CalculateMaxTransfersOut(PeerNode peer, bool realTime,
			double nonOverheadFraction, int maxTransfersOutUpperLimit) {
		if(peer == null) return int.MaxValue;
		else return Math.Min(maxTransfersOutUpperLimit, peer.CalculateMaxTransfersOut(GetAcceptableBlockTime(realTime), nonOverheadFraction));
	}

	private int GetAcceptableBlockTime(bool realTime) {
		return realTime ? 2 : 15;
	}
	
	public virtual double GetLowerLimit(double upperLimit, int peerCount) {
		// Bandwidth scheduling is now unfair, based on deadlines.
		// Therefore we can allocate a large chunk of our capacity to a single peer.
		return upperLimit / 2;
	}

	public virtual int OutwardTransfersPerInsert() {
		// FIXME compute an average
		return 1;
	}

	private double GetInputBandwidthUpperLimit(long limit) {
		return node.GetInputBandwidthLimit() * limit;
	}

	private double GetNonOverheadFraction(long now) {
		
		long[] total = node.GetCollector().GetTotalIO();
		long totalSent = total[0];
		long totalOverhead = GetSentOverhead();
		long uptime = node.GetUptime();
		
		/** The fraction of output bytes which are used for requests */
		// FIXME consider using a shorter average
		// FIXME what happens when the bwlimit changes?
		
		double totalCouldSend = Math.Max(totalSent,
				(((node.GetOutputBandwidthLimit() * uptime))/1000.0));
		double nonOverheadFraction = (totalCouldSend - totalOverhead) / totalCouldSend;
		long timeFirstAnyConnections = peers.timeFirstAnyConnections;
		if(timeFirstAnyConnections > 0) {
			long time = now - timeFirstAnyConnections;
			if(time < DEFAULT_ONLY_PERIOD) {
				nonOverheadFraction = DEFAULT_OVERHEAD;
				if(logMINOR) Logger.Minor(this, "Adjusted non-overhead fraction: "+nonOverheadFraction);
			} else if(time < DEFAULT_ONLY_PERIOD + DEFAULT_TRANSITION_PERIOD) {
				time -= DEFAULT_ONLY_PERIOD;
				nonOverheadFraction = (time * nonOverheadFraction + 
					(DEFAULT_TRANSITION_PERIOD - time) * DEFAULT_OVERHEAD) / DEFAULT_TRANSITION_PERIOD;
				if(logMINOR) Logger.Minor(this, "Adjusted non-overhead fraction: "+nonOverheadFraction);
			}
		}
		if(nonOverheadFraction < MIN_NON_OVERHEAD) {
			// If there's been an auto-update, we may have used a vast amount of bandwidth for it.
			// Also, if things have broken, our overhead might be above our bandwidth limit,
			// especially on a slow node.
			
			// So impose a minimum of 20% of the bandwidth limit.
			// This will ensure we don't get stuck in any situation where all our bandwidth is overhead,
			// and we don't accept any requests because of that, so it remains that way...
			Logger.Warning(this, "Non-overhead fraction is "+nonOverheadFraction+" - assuming this is self-inflicted and using default");
			nonOverheadFraction = MIN_NON_OVERHEAD;
		}
		if(nonOverheadFraction > 1.0) {
			Logger.Error(this, "Non-overhead fraction is >1.0!!!");
			return 1.0;
		}
		return nonOverheadFraction;
	}

	private double GetOutputBandwidthUpperLimit(long limit, double nonOverheadFraction) {
		double outputAvailablePerSecond = node.GetOutputBandwidthLimit() * nonOverheadFraction;
		return outputAvailablePerSecond * limit;
	}
	
	private int GetMaxTransfersUpperLimit(bool realTime, double nonOverheadFraction) {
		// FIXME refactor with getOutputBandwidthUpperLimit so we can avoid calling it twice.
		double outputAvailablePerSecond = node.GetOutputBandwidthLimit() * nonOverheadFraction;
		
		return (int)Math.Max((int)1, (GetAcceptableBlockTime(realTime) * outputAvailablePerSecond) / 1024.0);
	}

	/** Should the request be rejected due to bandwidth liability? Enforces fair
	 * sharing between peers, while allowing peers to opportunistically use a bit
	 * more than their fair share as long as the total is below the lower limit.
	 * Used for both bandwidth-based limiting and transfer-count-based limiting.
	 * 
	 * @param bandwidthAvailableOutputUpperLimit The overall upper limit, already calculated.
	 * @param requestsSnapshot The requests running.
	 * @param peerRequestsSnapshot The requests running to this one peer.
	 * @param input True if this is input bandwidth, false if it is output bandwidth.
	 * @param source The source of the request.
	 * @param isLocal True if the request is local.
	 * @param isSSK True if it is an SSK request.
	 * @param isInsert True if it is an insert.
	 * @param isOfferReply True if it is a GetOfferedKey.
	 * @param realTimeFlag True if this is a real-time request, false if it is a bulk
	 * request.
	 * @return A string explaining why, or null if we can accept the request.
	 */
	private string CheckBandwidthLiability(double bandwidthAvailableOutputUpperLimit,
										   RunningRequestsSnapshot requestsSnapshot, RunningRequestsSnapshot peerRequestsSnapshot, bool input,
										   PeerNode source, bool isLocal, bool isSSK, bool isInsert, bool isOfferReply, bool realTimeFlag) {
		string name = input ? "Input" : "Output";
		int peers = node.GetPeers().CountConnectedPeers() + 2 * node.GetPeers().CountConnectedDarknetPeers();
		
		double bandwidthAvailableOutputLowerLimit = GetLowerLimit(bandwidthAvailableOutputUpperLimit, peers);
		
		double bandwidthLiabilityOutput = requestsSnapshot.Calculate(ignoreLocalVsRemoteBandwidthLiability, input);
		
		// Calculate the peer limit so the peer gets notified, even if we are going to ignore it.
		
		double thisAllocation = GetPeerLimit(source, bandwidthAvailableOutputUpperLimit - bandwidthAvailableOutputLowerLimit, peers, peerRequestsSnapshot.CalculateSR(ignoreLocalVsRemoteBandwidthLiability, input));
		
		// Ignore the upper limit.
		// Because we reassignToSelf() in various tricky timeout conditions, it is possible to exceed it.
		// Even if we do we still need to allow the guaranteed allocation for each peer.
		// Except when we do that, we have to offer it via ULPRs afterwards ...
		// Yes but the GetOfferedKey's are subject to load management, so no problem.
		if(bandwidthLiabilityOutput > bandwidthAvailableOutputUpperLimit) {
			Logger.Warning(this, "Above upper limit. Not rejecting as this can occasionally happen due to reassigns: upper limit "+bandwidthAvailableOutputUpperLimit+" usage is "+bandwidthLiabilityOutput);
		}
		
		if(bandwidthLiabilityOutput > bandwidthAvailableOutputLowerLimit) {
			
			// Bandwidth is scarce (we are over the lower limit i.e. more than half our capacity is used).
			// Share available bandwidth fairly between peers.
			
			if(logMINOR)
				Logger.Minor(this, "Allocation ("+name+") for "+source+" is "+thisAllocation+" total usage is "+bandwidthLiabilityOutput+" of lower limit"+bandwidthAvailableOutputLowerLimit+" upper limit is "+bandwidthAvailableOutputUpperLimit+" for "+name);
			
			double peerUsedBytes = GetPeerBandwidthLiability(peerRequestsSnapshot, isSSK, input);
			if(peerUsedBytes > thisAllocation) {
				Rejected(name+" bandwidth liability: fairness between peers", isLocal, isInsert, isSSK, isOfferReply, realTimeFlag);
				return name+" bandwidth liability: fairness between peers (peer "+source+" used "+peerUsedBytes+" allowed "+thisAllocation+")";
			}
			
		} else {
			
			// Plenty of bandwidth available, allow one peer to use up to the lower limit (about half the total).
			
			if(logMINOR)
				Logger.Minor(this, "Total usage is "+bandwidthLiabilityOutput+" below lower limit "+bandwidthAvailableOutputLowerLimit+" for "+name);
		}
		return null;
	}
	
	private string CheckMaxOutputTransfers(int maxOutputTransfers,
			int maxTransfersOutUpperLimit, int maxTransfersOutLowerLimit,
			int maxTransfersOutPeerLimit,
			RunningRequestsSnapshot requestsSnapshot,
			RunningRequestsSnapshot peerRequestsSnapshot, bool isLocal, bool realTime,
			bool isInsert, bool isSSK, bool isOfferReply) {
		if(logMINOR) Logger.Minor(this, "Max transfers: congestion control limit "+maxOutputTransfers+
				" upper "+maxTransfersOutUpperLimit+" lower "+maxTransfersOutLowerLimit+" peer "+maxTransfersOutPeerLimit+" "+(realTime ? "(rt)" : "(bulk)"));
		int peerOutTransfers = peerRequestsSnapshot.TotalOutTransfers();
		int totalOutTransfers = requestsSnapshot.TotalOutTransfers();
		if(peerOutTransfers > maxOutputTransfers && !isLocal) {
			// Can't handle that many transfers with current bandwidth.
			Rejected("TooManyTransfers: Congestion control", isLocal, isInsert, isSSK, isOfferReply, realTime);
			return "TooManyTransfers: Congestion control";
		}
		if(totalOutTransfers <= maxTransfersOutLowerLimit) {
			// If the total is below the lower limit, then fine, go for it.
			// We have plenty of spare bandwidth.
			return null;
		}
		if(peerOutTransfers <= maxTransfersOutPeerLimit) {
			// The total is above the lower limit, but the per-peer is below the peer limit.
			// It is within its guaranteed space, so we accept it.
			return null;
		}
		Rejected("TooManyTransfers: Fair sharing between peers", isLocal, isInsert, isSSK, isOfferReply, realTime);
		return "TooManyTransfers: Fair sharing between peers";
	}

	/**
	 * @param source The peer.
	 * @param totalGuaranteedBandwidth The difference between the upper and lower overall
	 * bandwidth limits. If the total usage is less than the lower limit, we do not 
	 * enforce fairness. Any node may therefore optimistically try to use up to the lower
	 * limit. However, the node is only guaranteed its fair share, which is defined as its
	 * fraction of the part of the total that is above the lower limit.
	 * @param peers
	 * @param sourceRestarted 
	 * @return
	 */
	private double GetPeerLimit(PeerNode source, double totalGuaranteedBandwidth, int peers, double sourceRestarted) {
		
		double thisAllocation;
		double totalAllocation = totalGuaranteedBandwidth;
		// FIXME: MAKE CONFIGURABLE AND SECLEVEL DEPENDANT!
		double localAllocation = totalAllocation * 0.5;
		if (source == null)
		    thisAllocation = localAllocation;
		else {
		    totalAllocation -= localAllocation;
		    thisAllocation = totalAllocation / peers;
                    if(source is DarknetPeerNode) {
                        thisAllocation *= 3;
                    }
		}
		
		if(logMINOR && sourceRestarted != 0)
			Logger.Minor(this, "Allocation is "+thisAllocation+" source restarted is "+sourceRestarted);
		return thisAllocation - sourceRestarted;
		
	}

	/** Calculate the worst-case bytes used by a specific peer. This will be
	 * compared to its peer limit, and if it is higher, the request may be 
	 * rejected.
	 * @param requestsSnapshot Snapshot of requests running from the peer.
	 * @param ignoreLocalVsRemote If true, pretend local requests are remote 
	 * requests.
	 * @param input If true, calculate input bytes, if false, calculate output bytes.
	 * @return
	 */
	private double GetPeerBandwidthLiability(RunningRequestsSnapshot requestsSnapshot, bool ignoreLocalVsRemote, bool input) {
		
		return requestsSnapshot.Calculate(ignoreLocalVsRemoteBandwidthLiability, input);
	}

	/** @return True if we should reject the request.
	 * @param x The threshold. We should reject the request unless a random number is greater than this threshold.
	 * @param preferInsert If true, we allow 3 chances to pass the threshold.
	 */
	private bool RandomLessThan(double x, bool preferInsert) {
		if(preferInsert) {
			// Three chances.
			for(int i=0;i<3;i++)
				if(hardRandom.NextDouble() >= x) return false;
			return true;
		} else {
			// One chance
		}
		return hardRandom.NextDouble() < x;
	}

	private void Rejected(string reason, bool isLocal, bool isInsert, bool isSSK, bool isOfferReply, bool isRealTime) {
		reason += " "+(isRealTime?" (rt)":" (bulk)");
		if(logMINOR) Logger.Minor(this, "Rejecting (local="+isLocal+") isSSK="+isSSK+" isInsert="+isInsert+" : "+reason);
		if(!isLocal) preemptiveRejectReasons.Inc(reason);
		else this.localPreemptiveRejectReasons.Inc(reason);
		if(!isLocal && !isOfferReply) {
			this.pInstantRejectIncomingOverall.Report(1.0);
			GetRejectedTracker(isRealTime, isSSK, isInsert).Report(1.0);
		}
	}
	
	private void Accepted(bool isLocal, bool isInsert, bool isSSK,
			bool isOfferReply, bool realTimeFlag) {
		if(!isLocal && !isOfferReply) {
			pInstantRejectIncomingOverall.Report(0.0);
			GetRejectedTracker(realTimeFlag, isSSK, isInsert).Report(0.0);
		}
	}

	private BootstrappingDecayingRunningAverage GetRejectedTracker(
			bool isRealTime, bool isSSK, bool isInsert) {
		if(isRealTime) {
			if(isSSK) {
				return isInsert ? pInstantRejectIncomingSSKInsertRT : pInstantRejectIncomingSSKRequestRT;
			} else {
				return isInsert ? pInstantRejectIncomingCHKInsertRT : pInstantRejectIncomingCHKRequestRT;
			}
		} else {
			if(isSSK) {
				return isInsert ? pInstantRejectIncomingSSKInsertBulk : pInstantRejectIncomingSSKRequestBulk;
			} else {
				return isInsert ? pInstantRejectIncomingCHKInsertBulk : pInstantRejectIncomingCHKRequestBulk;
			}
		}
	}

	private void DumpByteCostAverages() {
		Logger.Minor(this, "Byte cost averages: REMOTE:"+
				" CHK insert "+remoteChkInsertBytesSentAverage.CurrentValue()+ '/' +remoteChkInsertBytesReceivedAverage.CurrentValue()+
				" SSK insert "+remoteSskInsertBytesSentAverage.CurrentValue()+ '/' +remoteSskInsertBytesReceivedAverage.CurrentValue()+
				" CHK fetch "+remoteChkFetchBytesSentAverage.CurrentValue()+ '/' +remoteChkFetchBytesReceivedAverage.CurrentValue()+
				" SSK fetch "+remoteSskFetchBytesSentAverage.CurrentValue()+ '/' +remoteSskFetchBytesReceivedAverage.CurrentValue());
		Logger.Minor(this, "Byte cost averages: LOCAL:"+
				" CHK insert "+localChkInsertBytesSentAverage.CurrentValue()+ '/' +localChkInsertBytesReceivedAverage.CurrentValue()+
				" SSK insert "+localSskInsertBytesSentAverage.CurrentValue()+ '/' +localSskInsertBytesReceivedAverage.CurrentValue()+
				" CHK fetch "+localChkFetchBytesSentAverage.CurrentValue()+ '/' +localChkFetchBytesReceivedAverage.CurrentValue()+
				" SSK fetch "+localSskFetchBytesSentAverage.CurrentValue()+ '/' +localSskFetchBytesReceivedAverage.CurrentValue());
		Logger.Minor(this, "Byte cost averages: SUCCESSFUL:"+
				" CHK insert "+successfulChkInsertBytesSentAverage.CurrentValue()+ '/' +successfulChkInsertBytesReceivedAverage.CurrentValue()+
				" SSK insert "+successfulSskInsertBytesSentAverage.CurrentValue()+ '/' +successfulSskInsertBytesReceivedAverage.CurrentValue()+
				" CHK fetch "+successfulChkFetchBytesSentAverage.CurrentValue()+ '/' +successfulChkFetchBytesReceivedAverage.CurrentValue()+
				" SSK fetch "+successfulSskFetchBytesSentAverage.CurrentValue()+ '/' +successfulSskFetchBytesReceivedAverage.CurrentValue()+
				" CHK offer reply "+successfulChkOfferReplyBytesSentAverage.CurrentValue()+ '/' +successfulChkOfferReplyBytesReceivedAverage.CurrentValue()+
				" SSK offer reply "+successfulSskOfferReplyBytesSentAverage.CurrentValue()+ '/' +successfulSskOfferReplyBytesReceivedAverage.CurrentValue());

	}

	public virtual double GetBwlimitDelayTimeRT() {
		return throttledPacketSendAverageRT.CurrentValue();
	}

	public virtual double GetBwlimitDelayTimeBulk() {
		return throttledPacketSendAverageBulk.CurrentValue();
	}

	public virtual double GetBwlimitDelayTime() {
		return throttledPacketSendAverage.CurrentValue();
	}

	public virtual double GetNodeAveragePingTime() {
		return nodePinger.AveragePingTime();
	}

	public virtual int GetOpennetSizeEstimate(long timestamp) {
		if (node.GetOpennet() == null)
			return 0;
		return node.GetOpennet().GetNetworkSizeEstimate(timestamp);
	}
	public virtual int GetDarknetSizeEstimate(long timestamp) {
		return node.GetLocationManager().GetNetworkSizeEstimate( timestamp );
	}

	public virtual object[] GetKnownLocations(long timestamp) {
		return node.GetLocationManager().GetKnownLocations( timestamp );
	}

	public virtual double PRejectIncomingInstantly() {
		return pInstantRejectIncomingOverall.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlyCHKRequestRT() {
		return pInstantRejectIncomingCHKRequestRT.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlyCHKInsertRT() {
		return pInstantRejectIncomingCHKInsertRT.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlySSKRequestRT() {
		return pInstantRejectIncomingSSKRequestRT.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlySSKInsertRT() {
		return pInstantRejectIncomingSSKInsertRT.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlyCHKRequestBulk() {
		return pInstantRejectIncomingCHKRequestBulk.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlyCHKInsertBulk() {
		return pInstantRejectIncomingCHKInsertBulk.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlySSKRequestBulk() {
		return pInstantRejectIncomingSSKRequestBulk.CurrentValue();
	}

	public virtual double PRejectIncomingInstantlySSKInsertBulk() {
		return pInstantRejectIncomingSSKInsertBulk.CurrentValue();
	}

	/**
	 * Update peerManagerUserAlertStats if the timer has expired.
	 * Only called from PacketSender so doesn't need sync.
	 */
	public virtual void MaybeUpdatePeerManagerUserAlertStats(long now) {
		if(now > nextPeerManagerUserAlertStatsUpdateTime) {
			if(GetBwlimitDelayTime() > MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD) {
				if(firstBwlimitDelayTimeThresholdBreak == 0) {
					firstBwlimitDelayTimeThresholdBreak = now;
				}
			} else {
				firstBwlimitDelayTimeThresholdBreak = 0;
			}
			if((firstBwlimitDelayTimeThresholdBreak != 0) && ((now - firstBwlimitDelayTimeThresholdBreak) >= MAX_BWLIMIT_DELAY_TIME_ALERT_DELAY)) {
				bwlimitDelayAlertRelevant = true;
			} else {
				bwlimitDelayAlertRelevant = false;
			}
			if(GetNodeAveragePingTime() > 2*maxPingTime) {
				if(firstNodeAveragePingTimeThresholdBreak == 0) {
					firstNodeAveragePingTimeThresholdBreak = now;
				}
			} else {
				firstNodeAveragePingTimeThresholdBreak = 0;
			}
			if((firstNodeAveragePingTimeThresholdBreak != 0) && ((now - firstNodeAveragePingTimeThresholdBreak) >= MAX_NODE_AVERAGE_PING_TIME_ALERT_DELAY)) {
				nodeAveragePingAlertRelevant = true;
			} else {
				nodeAveragePingAlertRelevant = false;
			}
			if(logDEBUG) Logger.Debug(this, "mUPMUAS: "+now+": "+GetBwlimitDelayTime()+" >? "+MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD+" since "+firstBwlimitDelayTimeThresholdBreak+" ("+bwlimitDelayAlertRelevant+") "+GetNodeAveragePingTime()+" >? "+MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD+" since "+firstNodeAveragePingTimeThresholdBreak+" ("+nodeAveragePingAlertRelevant+ ')');
			nextPeerManagerUserAlertStatsUpdateTime = now + peerManagerUserAlertStatsUpdateInterval;
		}
	}

	public virtual SimpleFieldSet PersistThrottlesToFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("RemoteChkFetchBytesSentAverage", remoteChkFetchBytesSentAverage.ExportFieldSet(true));
		fs.JPut("RemoteSskFetchBytesSentAverage", remoteSskFetchBytesSentAverage.ExportFieldSet(true));
		fs.JPut("RemoteChkInsertBytesSentAverage", remoteChkInsertBytesSentAverage.ExportFieldSet(true));
		fs.JPut("RemoteSskInsertBytesSentAverage", remoteSskInsertBytesSentAverage.ExportFieldSet(true));
		fs.JPut("RemoteChkFetchBytesReceivedAverage", remoteChkFetchBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("RemoteSskFetchBytesReceivedAverage", remoteSskFetchBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("RemoteChkInsertBytesReceivedAverage", remoteChkInsertBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("RemoteSskInsertBytesReceivedAverage", remoteSskInsertBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("LocalChkFetchBytesSentAverage", localChkFetchBytesSentAverage.ExportFieldSet(true));
		fs.JPut("LocalSskFetchBytesSentAverage", localSskFetchBytesSentAverage.ExportFieldSet(true));
		fs.JPut("LocalChkInsertBytesSentAverage", localChkInsertBytesSentAverage.ExportFieldSet(true));
		fs.JPut("LocalSskInsertBytesSentAverage", localSskInsertBytesSentAverage.ExportFieldSet(true));
		fs.JPut("LocalChkFetchBytesReceivedAverage", localChkFetchBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("LocalSskFetchBytesReceivedAverage", localSskFetchBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("LocalChkInsertBytesReceivedAverage", localChkInsertBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("LocalSskInsertBytesReceivedAverage", localSskInsertBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulChkFetchBytesSentAverage", successfulChkFetchBytesSentAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulSskFetchBytesSentAverage", successfulSskFetchBytesSentAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulChkInsertBytesSentAverage", successfulChkInsertBytesSentAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulSskInsertBytesSentAverage", successfulSskInsertBytesSentAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulChkOfferReplyBytesSentAverage", successfulChkOfferReplyBytesSentAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulSskOfferReplyBytesSentAverage", successfulSskOfferReplyBytesSentAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulChkFetchBytesReceivedAverage", successfulChkFetchBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulSskFetchBytesReceivedAverage", successfulSskFetchBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulChkInsertBytesReceivedAverage", successfulChkInsertBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulSskInsertBytesReceivedAverage", successfulSskInsertBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulChkOfferReplyBytesReceivedAverage", successfulChkOfferReplyBytesReceivedAverage.ExportFieldSet(true));
		fs.JPut("SuccessfulSskOfferReplyBytesReceivedAverage", successfulSskOfferReplyBytesReceivedAverage.ExportFieldSet(true));

		//These are not really part of the 'throttling' data, but are also running averages which should be persisted
		fs.JPut("AverageCacheCHKLocation", avgCacheCHKLocation.ExportFieldSet(true));
		fs.JPut("AverageStoreCHKLocation", avgStoreCHKLocation.ExportFieldSet(true));
		fs.JPut("AverageSlashdotCacheCHKLocation",avgSlashdotCacheCHKLocation.ExportFieldSet(true));
		fs.JPut("AverageClientCacheCHKLocation",avgClientCacheCHKLocation.ExportFieldSet(true));

		fs.JPut("AverageCacheCHKSuccessLocation", avgCacheCHKSuccess.ExportFieldSet(true));
		fs.JPut("AverageSlashdotCacheCHKSuccessLocation", avgSlashdotCacheCHKSucess.ExportFieldSet(true));
		fs.JPut("AverageClientCacheCHKSuccessLocation", avgClientCacheCHKSuccess.ExportFieldSet(true));
		fs.JPut("AverageStoreCHKSuccessLocation", avgStoreCHKSuccess.ExportFieldSet(true));

		fs.JPut("AverageCacheSSKLocation", avgCacheSSKLocation.ExportFieldSet(true));
		fs.JPut("AverageStoreSSKLocation", avgStoreSSKLocation.ExportFieldSet(true));
		fs.JPut("AverageSlashdotCacheSSKLocation",avgSlashdotCacheSSKLocation.ExportFieldSet(true));
		fs.JPut("AverageClientCacheSSKLocation",avgClientCacheSSKLocation.ExportFieldSet(true));

		fs.JPut("AverageCacheSSKSuccessLocation", avgCacheSSKSuccess.ExportFieldSet(true));
		fs.JPut("AverageSlashdotCacheSSKSuccessLocation", avgSlashdotCacheSSKSuccess.ExportFieldSet(true));
		fs.JPut("AverageClientCacheSSKSuccessLocation", avgClientCacheSSKSuccess.ExportFieldSet(true));
		fs.JPut("AverageStoreSSKSuccessLocation", avgStoreSSKSuccess.ExportFieldSet(true));

		fs.JPut("AverageRequestLocation", avgRequestLocation.ExportFieldSet(true));

		return fs;
	}

	/**
	 * Update the node-wide bandwidth I/O stats if the timer has expired
	 */
	public virtual void MaybeUpdateNodeIOStats(long now) {
		if(now > nextNodeIOStatsUpdateTime) {
			long[] io_stats = node.GetCollector().GetTotalIO();
			long outdiff;
			long indiff;
			lock (ioStatSync) {
				previous_output_stat = last_output_stat;
				previous_input_stat = last_input_stat;
				previous_io_stat_time = last_io_stat_time;
				last_output_stat = io_stats[ 0 ];
				last_input_stat = io_stats[ 1 ];
				last_io_stat_time = now;
				outdiff = last_output_stat - previous_output_stat;
				indiff = last_input_stat - previous_input_stat;
			}
			if(logMINOR)
				Logger.Minor(this, "Last 2 seconds: input: "+indiff+" output: "+outdiff);
			nextNodeIOStatsUpdateTime = now + nodeIOStatsUpdateInterval;
		}
	}

	public virtual long[] GetNodeIOStats() {
		long[] result = new long[6];
		lock (ioStatSync) {
			result[ 0 ] = previous_output_stat;
			result[ 1 ] = previous_input_stat;
			result[ 2 ] = previous_io_stat_time;
			result[ 3 ] = last_output_stat;
			result[ 4 ] = last_input_stat;
			result[ 5 ] = last_io_stat_time;
		}
		return result;
	}

	public virtual void WaitUntilNotOverloaded(bool isInsert) {
		while(threadLimit < GetActiveThreadCount()){
			try{
				JavaThread.Sleep(5000);
			} catch (ThreadInterruptedException e) {}
		}
	}

	public virtual int GetActiveThreadCount() {
		return rootThreadGroup.ActiveCount() - node.GetExecutor().GetWaitingThreadsCount();
	}

	public virtual int[] GetActiveThreadsByPriority() {
		return node.GetExecutor().RunningThreads();
	}

	public virtual int[] GetWaitingThreadsByPriority() {
		return node.GetExecutor().WaitingThreads();
	}

	public virtual int GetThreadLimit() {
		return threadLimit;
	}

	/**
	 * Gets a copy of the thread list. The result might contain null values:
	 * The end of the list is marked by a null entry in the array.
	 */
	public virtual IThreadView?[] GetThreads() {
		int count = 0;
		IThreadView?[] threads;
		while(true) {
			count = Math.Max(rootThreadGroup.ActiveCount(), count);
			threads = new IThreadView?[count*2+50];
			rootThreadGroup.Enumerate(threads);
			if(threads[threads.Length-1] == null) break;
		}

		return threads;
	}

	public virtual SimpleFieldSet ExportVolatileFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		long now = Java.CurrentTimeMillis();
		fs.JPut("isUsingWrapper", node.IsUsingWrapper());
		long nodeUptimeSeconds = 0;
		lock (this) {
			fs.JPut("startupTime", node.GetStartupTime());
			nodeUptimeSeconds = (now - node.GetStartupTime()) / 1000;
			if (nodeUptimeSeconds == 0) nodeUptimeSeconds = 1;	// prevent division by zero
			fs.JPut("uptimeSeconds", nodeUptimeSeconds);
		}
		fs.JPut("averagePingTime", GetNodeAveragePingTime());
		fs.JPut("bwlimitDelayTime", GetBwlimitDelayTime());
		fs.JPut("bwlimitDelayTimeRT", GetBwlimitDelayTimeRT());
		fs.JPut("bwlimitDelayTimeBulk", GetBwlimitDelayTimeBulk());

		// Network Size
		fs.JPut("opennetSizeEstimateSession", GetOpennetSizeEstimate(-1));
		fs.JPut("networkSizeEstimateSession", GetDarknetSizeEstimate(-1));
		for (int t = 1 ; t < 7; t++) {
			int hour = t * 24;
			long limit = now - ((long)(t) * 86400000);

			fs.JPut("opennetSizeEstimate"+hour+"hourRecent", GetOpennetSizeEstimate(limit));
			fs.JPut("networkSizeEstimate"+hour+"hourRecent", GetDarknetSizeEstimate(limit));
		}
		fs.JPut("routingMissDistanceLocal", routingMissDistanceLocal.CurrentValue());
		fs.JPut("routingMissDistanceRemote", routingMissDistanceRemote.CurrentValue());
		fs.JPut("routingMissDistanceOverall", routingMissDistanceOverall.CurrentValue());
		fs.JPut("routingMissDistanceBulk", routingMissDistanceBulk.CurrentValue());
		fs.JPut("routingMissDistanceRT", routingMissDistanceRT.CurrentValue());
		
		fs.JPut("backedOffPercent", backedOffPercent.CurrentValue());
		fs.JPut("pInstantReject", PRejectIncomingInstantly());
		fs.JPut("unclaimedFIFOSize", node.GetUSM().GetUnclaimedFIFOSize());
		fs.JPut("RAMBucketPoolSize", node.GetClientCore().GetTempBucketFactory().GetRamUsed());

		/* gather connection statistics */
		PeerNodeStatus[] peerNodeStatuses = peers.GetPeerNodeStatuses(true);
		int numberOfSeedServers = 0;
		int numberOfSeedClients = 0;

		foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
			if (peerNodeStatus.IsSeedServer())
				numberOfSeedServers++;
			if (peerNodeStatus.IsSeedClient())
				numberOfSeedClients++;
		}

		int numberOfConnected = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_CONNECTED);
		int numberOfRoutingBackedOff = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF);
		int numberOfTooNew = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_TOO_NEW);
		int numberOfTooOld = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_TOO_OLD);
		int numberOfDisconnected = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_DISCONNECTED);
		int numberOfNeverConnected = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED);
		int numberOfDisabled = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_DISABLED);
		int numberOfBursting = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_BURSTING);
		int numberOfListening = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_LISTENING);
		int numberOfListenOnly = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_LISTEN_ONLY);

		int numberOfSimpleConnected = numberOfConnected + numberOfRoutingBackedOff;
		int numberOfNotConnected = numberOfTooNew + numberOfTooOld + numberOfDisconnected + numberOfNeverConnected + numberOfDisabled + numberOfBursting + numberOfListening + numberOfListenOnly;

		fs.JPut("numberOfSeedServers", numberOfSeedServers);
		fs.JPut("numberOfSeedClients", numberOfSeedClients);
		fs.JPut("numberOfConnected", numberOfConnected);
		fs.JPut("numberOfRoutingBackedOff", numberOfRoutingBackedOff);
		fs.JPut("numberOfTooNew", numberOfTooNew);
		fs.JPut("numberOfTooOld", numberOfTooOld);
		fs.JPut("numberOfDisconnected", numberOfDisconnected);
		fs.JPut("numberOfNeverConnected", numberOfNeverConnected);
		fs.JPut("numberOfDisabled", numberOfDisabled);
		fs.JPut("numberOfBursting", numberOfBursting);
		fs.JPut("numberOfListening", numberOfListening);
		fs.JPut("numberOfListenOnly", numberOfListenOnly);

		fs.JPut("numberOfSimpleConnected", numberOfSimpleConnected);
		fs.JPut("numberOfNotConnected", numberOfNotConnected);

		fs.JPut("numberOfTransferringRequestSenders", node.GetTracker().GetNumTransferringRequestSenders());
		fs.JPut("numberOfARKFetchers", node.GetNumARKFetchers());
		fs.JPut("bandwidthLiabilityUsageOutputBulk", node.GetNodeStats().GetBandwidthLiabilityUsage());
		
		RequestTracker tracker = node.GetTracker();

		fs.JPut("numberOfLocalCHKInserts", tracker.GetNumLocalCHKInserts());
		fs.JPut("numberOfRemoteCHKInserts", tracker.GetNumRemoteCHKInserts());
		fs.JPut("numberOfLocalSSKInserts", tracker.GetNumLocalSSKInserts());
		fs.JPut("numberOfRemoteSSKInserts", tracker.GetNumRemoteSSKInserts());
		fs.JPut("numberOfLocalCHKRequests", tracker.GetNumLocalCHKRequests());
		fs.JPut("numberOfRemoteCHKRequests", tracker.GetNumRemoteCHKRequests());
		fs.JPut("numberOfLocalSSKRequests", tracker.GetNumLocalSSKRequests());
		fs.JPut("numberOfRemoteSSKRequests", tracker.GetNumRemoteSSKRequests());
		fs.JPut("numberOfTransferringRequestHandlers", node.GetTracker().GetNumTransferringRequestHandlers());
		fs.JPut("numberOfCHKOfferReplys", tracker.GetNumCHKOfferReplies());
		fs.JPut("numberOfSSKOfferReplys", tracker.GetNumSSKOfferReplies());

		fs.JPut("delayTimeLocalRT", nlmDelayRTLocal.CurrentValue());
		fs.JPut("delayTimeRemoteRT", nlmDelayRTRemote.CurrentValue());
		fs.JPut("delayTimeLocalBulk", nlmDelayBulkLocal.CurrentValue());
		fs.JPut("delayTimeRemoteBulk", nlmDelayBulkRemote.CurrentValue());
		lock (slotTimeoutsSync) {
		    // timeoutFractions = fatalTimeouts/(fatalTimeouts+allocatedSlot)
		    fs.JPut("fatalTimeoutsLocal",fatalTimeoutsInWaitLocal);
		    fs.JPut("fatalTimeoutsRemote",fatalTimeoutsInWaitRemote);
		    fs.JPut("allocatedSlotLocal",allocatedSlotLocal);
		    fs.JPut("allocatedSlotRemote",allocatedSlotRemote);
		}

		WaitingForSlots waitingSlots = tracker.CountRequestsWaitingForSlots();
		fs.JPut("RequestsWaitingSlotsLocal", waitingSlots.local);
		fs.JPut("RequestsWaitingSlotsRemote", waitingSlots.remote);

		fs.JPut("successfulLocalCHKFetchTimeBulk", successfulLocalCHKFetchTimeAverageBulk.CurrentValue());
		fs.JPut("successfulLocalCHKFetchTimeRT", successfulLocalCHKFetchTimeAverageRT.CurrentValue());
		fs.JPut("unsuccessfulLocalCHKFetchTimeBulk", unsuccessfulLocalCHKFetchTimeAverageBulk.CurrentValue());
		fs.JPut("unsuccessfulLocalCHKFetchTimeRT", unsuccessfulLocalCHKFetchTimeAverageRT.CurrentValue());

		fs.JPut("successfulLocalSSKFetchTimeBulk", successfulLocalSSKFetchTimeAverageBulk.CurrentValue());
		fs.JPut("successfulLocalSSKFetchTimeRT", successfulLocalSSKFetchTimeAverageRT.CurrentValue());
		fs.JPut("unsuccessfulLocalSSKFetchTimeBulk", unsuccessfulLocalSSKFetchTimeAverageBulk.CurrentValue());
		fs.JPut("unsuccessfulLocalSSKFetchTimeRT", unsuccessfulLocalSSKFetchTimeAverageRT.CurrentValue());

		long[] total = node.GetCollector().GetTotalIO();
		long total_output_rate = (total[0]) / nodeUptimeSeconds;
		long total_input_rate = (total[1]) / nodeUptimeSeconds;
		long totalPayloadOutput = node.GetTotalPayloadSent();
		long total_payload_output_rate = totalPayloadOutput / nodeUptimeSeconds;
		int total_payload_output_percent = (total[0]==0)?-1:(int) (100 * totalPayloadOutput / total[0]);
		fs.JPut("totalOutputBytes", total[0]);
		fs.JPut("totalOutputRate", total_output_rate);
		fs.JPut("totalPayloadOutputBytes", totalPayloadOutput);
		fs.JPut("totalPayloadOutputRate", total_payload_output_rate);
		fs.JPut("totalPayloadOutputPercent", total_payload_output_percent);
		fs.JPut("totalInputBytes", total[1]);
		fs.JPut("totalInputRate", total_input_rate);

		long[] rate = GetNodeIOStats();
		long deltaMS = (rate[5] - rate[2]);
		double recent_output_rate = deltaMS==0?0:(1000.0 * (rate[3] - rate[0]) / deltaMS);
		double recent_input_rate = deltaMS==0?0:(1000.0 * (rate[4] - rate[1]) / deltaMS);
		fs.JPut("recentOutputRate", recent_output_rate);
		fs.JPut("recentInputRate", recent_input_rate);

		fs.JPut("ackOnlyBytes", GetNotificationOnlyPacketsSentBytes());
		fs.JPut("resentBytes", GetResendBytesSent());
		fs.JPut("updaterOutputBytes", GetUOMBytesSent());
		fs.JPut("announcePayloadBytes", GetAnnounceBytesPayloadSent());
		fs.JPut("announceSentBytes", GetAnnounceBytesSent());

		string [] routingBackoffReasons = peers.GetPeerNodeRoutingBackoffReasons(true);
		if(routingBackoffReasons.Length != 0) {
			foreach (string routingBackoffReason in routingBackoffReasons) {
				fs.JPut("numberWithRoutingBackoffReasonsRT." + routingBackoffReason, peers.GetPeerNodeRoutingBackoffReasonSize(routingBackoffReason, true));
			}
		}

		routingBackoffReasons = peers.GetPeerNodeRoutingBackoffReasons(false);
		if(routingBackoffReasons.Length != 0) {
			foreach (string routingBackoffReason in routingBackoffReasons) {
				fs.JPut("numberWithRoutingBackoffReasonsBulk." + routingBackoffReason, peers.GetPeerNodeRoutingBackoffReasonSize(routingBackoffReason, false));
			}
		}

		double swaps = node.GetSwaps();
		double noSwaps = node.GetNoSwaps();
		double numberOfRemotePeerLocationsSeenInSwaps = node.GetNumberOfRemotePeerLocationsSeenInSwaps();
		fs.JPut("numberOfRemotePeerLocationsSeenInSwaps", numberOfRemotePeerLocationsSeenInSwaps);
		double avgConnectedPeersPerNode = 0.0;
		if ((numberOfRemotePeerLocationsSeenInSwaps > 0.0) && ((swaps > 0.0) || (noSwaps > 0.0))) {
			avgConnectedPeersPerNode = numberOfRemotePeerLocationsSeenInSwaps/(swaps+noSwaps);
		}
		fs.JPut("avgConnectedPeersPerNode", avgConnectedPeersPerNode);

		int startedSwaps = node.GetStartedSwaps();
		int swapsRejectedAlreadyLocked = node.GetSwapsRejectedAlreadyLocked();
		int swapsRejectedNowhereToGo = node.GetSwapsRejectedNowhereToGo();
		int swapsRejectedRateLimit = node.GetSwapsRejectedRateLimit();
		int swapsRejectedRecognizedID = node.GetSwapsRejectedRecognizedID();
		double locationChangePerSession = node.GetLocationChangeSession();
		double locationChangePerSwap = 0.0;
		double locationChangePerMinute = 0.0;
		double swapsPerMinute = 0.0;
		double noSwapsPerMinute = 0.0;
		double swapsPerNoSwaps = 0.0;
		if (swaps > 0) {
			locationChangePerSwap = locationChangePerSession/swaps;
		}
		if ((swaps > 0.0) && (nodeUptimeSeconds >= 60)) {
			locationChangePerMinute = locationChangePerSession/(nodeUptimeSeconds/60.0);
		}
		if ((swaps > 0.0) && (nodeUptimeSeconds >= 60)) {
			swapsPerMinute = swaps/(nodeUptimeSeconds/60.0);
		}
		if ((noSwaps > 0.0) && (nodeUptimeSeconds >= 60)) {
			noSwapsPerMinute = noSwaps/(nodeUptimeSeconds/60.0);
		}
		if ((swaps > 0.0) && (noSwaps > 0.0)) {
			swapsPerNoSwaps = swaps/noSwaps;
		}
		fs.JPut("locationChangePerSession", locationChangePerSession);
		fs.JPut("locationChangePerSwap", locationChangePerSwap);
		fs.JPut("locationChangePerMinute", locationChangePerMinute);
		fs.JPut("swapsPerMinute", swapsPerMinute);
		fs.JPut("noSwapsPerMinute", noSwapsPerMinute);
		fs.JPut("swapsPerNoSwaps", swapsPerNoSwaps);
		fs.JPut("swaps", swaps);
		fs.JPut("noSwaps", noSwaps);
		fs.JPut("startedSwaps", startedSwaps);
		fs.JPut("swapsRejectedAlreadyLocked", swapsRejectedAlreadyLocked);
		fs.JPut("swapsRejectedNowhereToGo", swapsRejectedNowhereToGo);
		fs.JPut("swapsRejectedRateLimit", swapsRejectedRateLimit);
		fs.JPut("swapsRejectedRecognizedID", swapsRejectedRecognizedID);
		long fix32kb = 32 * 1024;
		long cachedKeys = node.GetChkDatacache().KeyCount();
		long cachedSize = cachedKeys * fix32kb;
		long storeKeys = node.GetChkDatastore().KeyCount();
		long storeSize = storeKeys * fix32kb;
		long overallKeys = cachedKeys + storeKeys;
		long overallSize = cachedSize + storeSize;

		long maxOverallKeys = node.GetMaxTotalKeys();
		long maxOverallSize = maxOverallKeys * fix32kb;

		double percentOverallKeysOfMax = (double)(overallKeys*100)/(double)maxOverallKeys;

		long cachedStoreHits = node.GetChkDatacache().Hits();
		long cachedStoreMisses = node.GetChkDatacache().Misses();
		long cachedStoreWrites = node.GetChkDatacache().Writes();
		long cacheAccesses = cachedStoreHits + cachedStoreMisses;
		long cachedStoreFalsePositives = node.GetChkDatacache().GetBloomFalsePositive();
		double percentCachedStoreHitsOfAccesses = (double)(cachedStoreHits*100) / (double)cacheAccesses;
		long storeHits = node.GetChkDatastore().Hits();
		long storeMisses = node.GetChkDatastore().Misses();
		long storeWrites = node.GetChkDatastore().Writes();
		long storeFalsePositives = node.GetChkDatastore().GetBloomFalsePositive();
		long storeAccesses = storeHits + storeMisses;
		double percentStoreHitsOfAccesses = (double)(storeHits*100) / (double)storeAccesses;
		long overallAccesses = storeAccesses + cacheAccesses;
		double avgStoreAccessRate = (double)overallAccesses/(double)nodeUptimeSeconds;

		fs.JPut("cachedKeys", cachedKeys);
		fs.JPut("cachedSize", cachedSize);
		fs.JPut("storeKeys", storeKeys);
		fs.JPut("storeSize", storeSize);
		fs.JPut("overallKeys", overallKeys);
		fs.JPut("overallSize", overallSize);
		fs.JPut("maxOverallKeys", maxOverallKeys);
		fs.JPut("maxOverallSize", maxOverallSize);
		fs.JPut("percentOverallKeysOfMax", percentOverallKeysOfMax);
		fs.JPut("cachedStoreHits", cachedStoreHits);
		fs.JPut("cachedStoreMisses", cachedStoreMisses);
		fs.JPut("cachedStoreWrites", cachedStoreWrites);
		fs.JPut("cacheAccesses", cacheAccesses);
		fs.JPut("cachedStoreFalsePositives", cachedStoreFalsePositives);
		fs.JPut("percentCachedStoreHitsOfAccesses", percentCachedStoreHitsOfAccesses);
		fs.JPut("storeHits", storeHits);
		fs.JPut("storeMisses", storeMisses);
		fs.JPut("storeAccesses", storeAccesses);
		fs.JPut("storeWrites", storeWrites);
		fs.JPut("storeFalsePositives", storeFalsePositives);
		fs.JPut("percentStoreHitsOfAccesses", percentStoreHitsOfAccesses);
		fs.JPut("overallAccesses", overallAccesses);
		fs.JPut("avgStoreAccessRate", avgStoreAccessRate);

		JavaRuntime rt = JavaRuntime.GetRuntime();
		float freeMemory = rt.FreeMemory();
		float totalMemory = rt.TotalMemory();
		float maxMemory = rt.MaxMemory();

		long usedJavaMem = (long)(totalMemory - freeMemory);
		long allocatedJavaMem = (long)totalMemory;
		long maxJavaMem = (long)maxMemory;
		int availableCpus = rt.AvailableProcessors();

		fs.JPut("freeJavaMemory", (long)freeMemory);
		fs.JPut("usedJavaMemory", usedJavaMem);
		fs.JPut("allocatedJavaMemory", allocatedJavaMem);
		fs.JPut("maximumJavaMemory", maxJavaMem);
		fs.JPut("availableCPUs", availableCpus);
		fs.JPut("runningThreadCount", GetActiveThreadCount());

		fs.JPut("globalFetchPSuccess", globalFetchPSuccess.CurrentValue());
		fs.JPut("globalFetchCount", globalFetchPSuccess.CountReports());
		fs.JPut("chkLocalFetchPSuccess", chkLocalFetchPSuccess.CurrentValue());
		fs.JPut("chkLocalFetchCount", chkLocalFetchPSuccess.CountReports());
		fs.JPut("chkRemoteFetchPSuccess", chkRemoteFetchPSuccess.CurrentValue());
		fs.JPut("chkRemoteFetchCount", chkRemoteFetchPSuccess.CountReports());
		fs.JPut("sskLocalFetchPSuccess", sskLocalFetchPSuccess.CurrentValue());
		fs.JPut("sskLocalFetchCount", sskLocalFetchPSuccess.CountReports());
		fs.JPut("sskRemoteFetchPSuccess", sskRemoteFetchPSuccess.CurrentValue());
		fs.JPut("sskRemoteFetchCount", sskRemoteFetchPSuccess.CountReports());
		fs.JPut("blockTransferPSuccessRT", blockTransferPSuccessRT.CurrentValue());
		fs.JPut("blockTransferCountRT", blockTransferPSuccessRT.CountReports());
		fs.JPut("blockTransferPSuccessBulk", blockTransferPSuccessBulk.CurrentValue());
		fs.JPut("blockTransferCountBulk", blockTransferPSuccessBulk.CountReports());
		fs.JPut("blockTransferFailTimeout", blockTransferFailTimeout.CurrentValue());

		return fs;
	}

	public virtual bool IsTestnetEnabled() {
		return Node.IsTestnetEnabled();
	}

	public virtual bool GetRejectReasonsTable(HTMLNode table) {
		return preemptiveRejectReasons.ToTableRows(table) > 0;
	}

	public virtual bool GetLocalRejectReasonsTable(HTMLNode table) {
		return localPreemptiveRejectReasons.ToTableRows(table) > 0;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RequestCompleted(bool succeeded, bool isRemote, bool isSSK) {
		globalFetchPSuccess.Report(succeeded ? 1.0 : 0.0);
		if(isSSK) {
			if (isRemote) {
				sskRemoteFetchPSuccess.Report(succeeded ? 1.0 : 0.0);
			} else {
				sskLocalFetchPSuccess.Report(succeeded ? 1.0 : 0.0);
			}
		} else {
			if (isRemote) {
				chkRemoteFetchPSuccess.Report(succeeded ? 1.0 : 0.0);
			} else {
				chkLocalFetchPSuccess.Report(succeeded ? 1.0 : 0.0);
			}
		}
	}

	private readonly DecimalFormat fix3p3pct = new DecimalFormat("##0.000%");
	private readonly NumberFormat thousandPoint = NumberFormat.GetInstance();

	public virtual void FillSuccessRateBox(HTMLNode parent) {
		HTMLNode list = parent.AddChild("table", "border", "0");
		IRunningAverage[] averages = new IRunningAverage[] {
				globalFetchPSuccess,
				chkLocalFetchPSuccess,
				chkRemoteFetchPSuccess,
				sskLocalFetchPSuccess,
				sskRemoteFetchPSuccess,
				blockTransferPSuccessBulk,
				blockTransferPSuccessRT,
				blockTransferPSuccessLocal,
				blockTransferFailTimeout
		};
		string[] names = new string[] {
				L10n("allRequests"),
				L10n("localCHKs"),
				L10n("remoteCHKs"),
				L10n("localSSKs"),
				L10n("remoteSSKs"),
				L10n("blockTransfersBulk"),
				L10n("blockTransfersRT"),
				L10n("blockTransfersLocal"),
				L10n("transfersTimedOut")
		};
		HTMLNode row = list.AddChild("tr");
		row.AddChild("th", L10n("group"));
		row.AddChild("th", L10n("pSuccess"));
		row.AddChild("th", L10n("count"));

		for(int i=0;i<averages.Length;i++) {
			row = list.AddChild("tr");
			row.AddChild("td", names[i]);
			if (averages[i].CountReports()==0) {
				row.AddChild("td", "-");
				row.AddChild("td", "0");
			} else {
				row.AddChild("td", fix3p3pct.Format(averages[i].CurrentValue()));
				row.AddChild("td", thousandPoint.Format(averages[i].CountReports()));
			}
		}

		row = list.AddChild("tr");
		long[] bulkSuccess = BulkTransmitter.TransferSuccess();
		row = list.AddChild("tr");
		row.AddChild("td", L10n("bulkSends"));
		row.AddChild("td", fix3p3pct.Format(((double)bulkSuccess[1])/((double)bulkSuccess[0])));
		row.AddChild("td", JavaString.ValueOf(bulkSuccess[0]));
	}

	/* Total bytes sent by requests and inserts, excluding payload */
	private long chkRequestSentBytes;
	private long chkRequestRcvdBytes;
	private long sskRequestSentBytes;
	private long sskRequestRcvdBytes;
	private long chkInsertSentBytes;
	private long chkInsertRcvdBytes;
	private long sskInsertSentBytes;
	private long sskInsertRcvdBytes;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RequestSentBytes(bool ssk, int x) {
		if(ssk)
			sskRequestSentBytes += x;
		else
			chkRequestSentBytes += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RequestReceivedBytes(bool ssk, int x) {
		if(ssk)
			sskRequestRcvdBytes += x;
		else
			chkRequestRcvdBytes += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void InsertSentBytes(bool ssk, int x) {
		if(logDEBUG)
			Logger.Debug(this, "insertSentBytes("+ssk+", "+x+")");
		if(ssk)
			sskInsertSentBytes += x;
		else
			chkInsertSentBytes += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void InsertReceivedBytes(bool ssk, int x) {
		if(ssk)
			sskInsertRcvdBytes += x;
		else
			chkInsertRcvdBytes += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetCHKRequestTotalBytesSent() {
		return chkRequestSentBytes;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetSSKRequestTotalBytesSent() {
		return sskRequestSentBytes;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetCHKInsertTotalBytesSent() {
		return chkInsertSentBytes;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetSSKInsertTotalBytesSent() {
		return sskInsertSentBytes;
	}

	private long offeredKeysSenderRcvdBytes;
	private long offeredKeysSenderSentBytes;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OfferedKeysSenderReceivedBytes(int x) {
		offeredKeysSenderRcvdBytes += x;
	}

	/**
	 * @return The number of bytes sent in replying to FNPGetOfferedKey's.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OfferedKeysSenderSentBytes(int x) {
		offeredKeysSenderSentBytes += x;
	}

	public virtual long GetOfferedKeysTotalBytesReceived() {
		return offeredKeysSenderRcvdBytes;
	}

	public virtual long GetOfferedKeysTotalBytesSent() {
		return offeredKeysSenderSentBytes;
	}

	private long offerKeysRcvdBytes;
	private long offerKeysSentBytes;

	internal IByteCounter sendOffersCtr;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetOffersSentBytesSent() {
		return offerKeysSentBytes;
	}

	private long swappingRcvdBytes;
	private long swappingSentBytes;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SwappingReceivedBytes(int x) {
		swappingRcvdBytes += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SwappingSentBytes(int x) {
		swappingSentBytes += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetSwappingTotalBytesReceived() {
		return swappingRcvdBytes;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetSwappingTotalBytesSent() {
		return swappingSentBytes;
	}

	private long totalAuthBytesSent;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ReportAuthBytes(int x) {
		totalAuthBytesSent += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetTotalAuthBytesSent() {
		return totalAuthBytesSent;
	}

	private long resendBytesSent;

	public readonly IByteCounter resendByteCounter;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetResendBytesSent() {
		return resendBytesSent;
	}

	private long uomBytesSent;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ReportUOMBytesSent(int x) {
		uomBytesSent += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetUOMBytesSent() {
		return uomBytesSent;
	}

	// Opennet-related bytes - *not* including bytes sent on requests, those are accounted towards
	// the requests' totals.

	private long announceBytesSent;
	private long announceBytesPayload;

	public readonly IByteCounter announceByteCounter;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetAnnounceBytesSent() {
		return announceBytesSent;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetAnnounceBytesPayloadSent() {
		return announceBytesPayload;
	}

	private long routingStatusBytesSent;

	internal IByteCounter setRoutingStatusCtr;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutingStatusBytes() {
		return routingStatusBytesSent;
	}

	private long networkColoringReceivedBytesCounter;
	private long networkColoringSentBytesCounter;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void NetworkColoringReceivedBytes(int x) {
		networkColoringReceivedBytesCounter += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void NetworkColoringSentBytes(int x) {
		networkColoringSentBytesCounter += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetNetworkColoringSentBytes() {
		return networkColoringSentBytesCounter;
	}

	private long pingBytesReceived;
	private long pingBytesSent;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void PingCounterReceived(int x) {
		pingBytesReceived += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void PingCounterSent(int x) {
		pingBytesSent += x;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetPingSentBytes() {
		return pingBytesSent;
	}

	public IByteCounter sskRequestCtr;

	public IByteCounter chkRequestCtr;

	public IByteCounter sskInsertCtr;

	public IByteCounter chkInsertCtr;

	private long probeRequestSentBytes;
	private long probeRequestRcvdBytes;

	public IByteCounter probeRequestCtr;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetProbeRequestSentBytes() {
		return probeRequestSentBytes;
	}

	private long routedMessageBytesRcvd;
	private long routedMessageBytesSent;

	public IByteCounter routedMessageCtr;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutedMessageSentBytes() {
		return routedMessageBytesSent;
	}

	private long disconnBytesReceived;
	private long disconnBytesSent;

	internal virtual void DisconnBytesReceived(int x) {
		this.disconnBytesReceived += x;
	}

	internal virtual void DisconnBytesSent(int x) {
		this.disconnBytesSent += x;
	}

	public virtual long GetDisconnBytesSent() {
		return disconnBytesSent;
	}

	private long initialMessagesBytesReceived;
	private long initialMessagesBytesSent;

	internal IByteCounter initialMessagesCtr;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetInitialMessagesBytesSent() {
		return initialMessagesBytesSent;
	}

	private long changedIPBytesReceived;
	private long changedIPBytesSent;

	internal IByteCounter changedIPCtr;

	public virtual long GetChangedIPBytesSent() {
		return changedIPBytesSent;
	}

	private long nodeToNodeRcvdBytes;
	private long nodeToNodeSentBytes;

	internal IByteCounter nodeToNodeCounter;

	public virtual long GetNodeToNodeBytesSent() {
		return nodeToNodeSentBytes;
	}
	
	private long allocationNoticesCounterBytesReceived;
	private long allocationNoticesCounterBytesSent;
	
	internal IByteCounter allocationNoticesCounter;
	
	public virtual long GetAllocationNoticesBytesSent() {
		return allocationNoticesCounterBytesSent;
	}

	private long foafCounterBytesReceived;
	private long foafCounterBytesSent;
	
	internal IByteCounter foafCounter;
	
	public virtual long GetFOAFBytesSent() {
		return foafCounterBytesSent;
	}

	
	

	private long notificationOnlySentBytes;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void ReportNotificationOnlyPacketSent(int packetSize) {
		notificationOnlySentBytes += packetSize;
	}

	public virtual long GetNotificationOnlyPacketsSentBytes() {
		return notificationOnlySentBytes;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetSentOverhead() {
		return offerKeysSentBytes // offers we have sent
		+ swappingSentBytes // swapping
		+ totalAuthBytesSent // connection setup
		+ resendBytesSent // resends - FIXME might be dependant on requests?
		+ uomBytesSent // update over mandatory
		+ announceBytesSent // announcements, including payload
		+ routingStatusBytesSent // routing status
		+ networkColoringSentBytesCounter // network coloring
		+ pingBytesSent // ping bytes
		+ probeRequestSentBytes // probe requests
		+ routedMessageBytesSent // routed test messages
		+ disconnBytesSent // disconnection related bytes
		+ initialMessagesBytesSent // initial messages
		+ changedIPBytesSent // changed IP
		+ nodeToNodeSentBytes // n2n messages
		+ notificationOnlySentBytes; // ack-only packets
	}

	/**
	 * The average number of bytes sent per second for things other than requests, inserts,
	 * and offer replies.
	 */
	public virtual double GetSentOverheadPerSecond() {
		long uptime = node.GetUptime();
		// actually we’d want to convert uptime to seconds here but this is results in better accuracy.
		return GetSentOverhead() * ((long)(1) * 1000) / uptime;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SuccessfulBlockReceive(bool realTimeFlag, bool isLocal) {
		IRunningAverage blockTransferPSuccess = realTimeFlag ? blockTransferPSuccessRT : blockTransferPSuccessBulk;
		blockTransferPSuccess.Report(1.0);
		if(isLocal)
			blockTransferPSuccessLocal.Report(1.0);
		if(logMINOR) Logger.Minor(this, "Successful receives: "+blockTransferPSuccess.CurrentValue()+" count="+blockTransferPSuccess.CountReports()+" realtime="+realTimeFlag);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void FailedBlockReceive(bool normalFetch, bool timeout, bool realTimeFlag, bool isLocal) {
		if(normalFetch) {
			blockTransferFailTimeout.Report(timeout ? 1.0 : 0.0);
		}
		IRunningAverage blockTransferPSuccess = realTimeFlag ? blockTransferPSuccessRT : blockTransferPSuccessBulk;
		blockTransferPSuccess.Report(0.0);
		if(isLocal)
			blockTransferPSuccessLocal.Report(0.0);
		if(logMINOR) Logger.Minor(this, "Successful receives: "+blockTransferPSuccess.CurrentValue()+" count="+blockTransferPSuccess.CountReports()+" realtime="+realTimeFlag);
	}

	public virtual void ReportIncomingRequestLocation(double loc) {
		incomingRequests.Report(loc);
	}

	public virtual int[] GetIncomingRequestLocation() {
		return incomingRequests.GetCounts();
	}

	public virtual void ReportOutgoingLocalRequestLocation(double loc) {
		outgoingLocalRequests.Report(loc);
	}

	public virtual int[] GetOutgoingLocalRequestLocation() {
		return outgoingLocalRequests.GetCounts();
	}

	public virtual void ReportOutgoingRequestLocation(double loc) {
		outgoingRequests.Report(loc);
	}

	public virtual int[] GetOutgoingRequestLocation() {
		return outgoingRequests.GetCounts();
	}

	public virtual void ReportCHKOutcome(long rtt, bool successful, double location, bool isRealtime) {
		if (successful) {
			(isRealtime ? successfulLocalCHKFetchTimeAverageRT : successfulLocalCHKFetchTimeAverageBulk).Report(rtt);
			chkSuccessRatesByLocation.Report(location, 1.0);
		} else {
			(isRealtime ? unsuccessfulLocalCHKFetchTimeAverageRT : unsuccessfulLocalCHKFetchTimeAverageBulk).Report(rtt);
			chkSuccessRatesByLocation.Report(location, 0.0);
		}
		(isRealtime ? localCHKFetchTimeAverageRT : localCHKFetchTimeAverageBulk).Report(rtt);
	}

	public virtual void ReportSSKOutcome(long rtt, bool successful, bool isRealtime) {
		if (successful) {
			(isRealtime ? successfulLocalSSKFetchTimeAverageRT : successfulLocalSSKFetchTimeAverageBulk).Report(rtt);
		} else {
			(isRealtime ? unsuccessfulLocalSSKFetchTimeAverageRT : unsuccessfulLocalSSKFetchTimeAverageBulk).Report(rtt);
		}
		(isRealtime ? localSSKFetchTimeAverageRT : localSSKFetchTimeAverageBulk).Report(rtt);
	}

	public virtual void FillDetailedTimingsBox(HTMLNode html) {
		HTMLNode table = html.AddChild("table");
		HTMLNode row = table.AddChild("tr");
		row.AddChild("td");
		row.AddChild("td", "colspan", "2", "CHK");
		row.AddChild("td", "colspan", "2", "SSK");
		row = table.AddChild("tr");
		row.AddChild("td", L10n("successfulHeader"));
		row.AddChild("td", TimeUtil.FormatTime((long)successfulLocalCHKFetchTimeAverageBulk.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)successfulLocalCHKFetchTimeAverageRT.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)successfulLocalSSKFetchTimeAverageBulk.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)successfulLocalSSKFetchTimeAverageRT.CurrentValue(), 2, true));
		row = table.AddChild("tr");
		row.AddChild("td", L10n("unsuccessfulHeader"));
		row.AddChild("td", TimeUtil.FormatTime((long)unsuccessfulLocalCHKFetchTimeAverageBulk.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)unsuccessfulLocalCHKFetchTimeAverageRT.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)unsuccessfulLocalSSKFetchTimeAverageBulk.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)unsuccessfulLocalSSKFetchTimeAverageRT.CurrentValue(), 2, true));
		row = table.AddChild("tr");
		row.AddChild("td", L10n("averageHeader"));
		row.AddChild("td", TimeUtil.FormatTime((long)localCHKFetchTimeAverageBulk.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)localCHKFetchTimeAverageRT.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)localSSKFetchTimeAverageBulk.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((long)localSSKFetchTimeAverageRT.CurrentValue(), 2, true));
	}

	private HourlyStats hourlyStatsRT;
	private HourlyStats hourlyStatsBulk;

	internal virtual void RemoteRequest(bool ssk, bool success, bool local, short htl, double location, bool realTime, bool fromOfferedKey) {
		if(logMINOR) Logger.Minor(this, "Remote request: sucess="+success+" htl="+htl+" locally answered="+local+" location of key="+location+" from offered key = "+fromOfferedKey);
		if(!fromOfferedKey) {
			if(realTime)
				hourlyStatsRT.RemoteRequest(ssk, success, local, htl, location);
			else
				hourlyStatsBulk.RemoteRequest(ssk, success, local, htl, location);
		}
	}

	public virtual void FillRemoteRequestHTLsBox(HTMLNode html, bool realTime) {
		if(realTime)
			hourlyStatsRT.FillRemoteRequestHTLsBox(html);
		else
			hourlyStatsBulk.FillRemoteRequestHTLsBox(html);
	}

	private string SanitizeDBJobType(string jobType) {
		int typeBeginIndex = jobType.JLastIndexOf('.'); // Only use the actual class name, exclude the packages
		int typeEndIndex = jobType.JIndexOf('@');

		if(typeBeginIndex < 0)
			typeBeginIndex = jobType.JLastIndexOf(':'); // Strip "DBJobWrapper:" prefix

		if(typeBeginIndex < 0)
			typeBeginIndex = 0;
		else
			++typeBeginIndex;

		if(typeEndIndex < 0)
			typeEndIndex = jobType.Length;

		return jobType.JSubstring(typeBeginIndex, typeEndIndex);
	}

	public virtual void ReportDatabaseJob(string jobType, long executionTimeMiliSeconds) {
		avgDatabaseJobExecutionTimes
				.ComputeIfAbsent(SanitizeDBJobType(jobType), k => new TrivialRunningAverage())
				.Report(executionTimeMiliSeconds);
	}

	public virtual void ReportMandatoryBackoff(string backoffType, long backoffTimeMilliSeconds, bool realtime) {
		mandatoryBackoffStats.Report(backoffType, backoffTimeMilliSeconds, realtime);
	}

	public virtual void ReportRoutingBackoff(string backoffType, long backoffTimeMilliSeconds, bool realtime) {
		routingBackoffStats.Report(backoffType, backoffTimeMilliSeconds, realtime);
	}

	public virtual void ReportTransferBackoff(string backoffType, long backoffTimeMilliSeconds, bool realtime) {
		transferBackoffStats.Report(backoffType, backoffTimeMilliSeconds, realtime);
	}

	/**
	 * View of stats for CHK Store
	 *
	 * @return stats for CHK Store
	 */
	public virtual IStoreLocationStats ChkStoreStats() {
		return new StoreLocationStats_Anon1(this);
	}

	/**
	 * View of stats for CHK Cache
	 *
	 * @return CHK cache stats
	 */
	public virtual IStoreLocationStats ChkCacheStats() {
		return new StoreLocationStats_Anon2(this);
	}

	/**
	 * View of stats for CHK SlashdotCache
	 *
	 * @return CHK Slashdotcache stats
	 */
	public virtual IStoreLocationStats ChkSlashDotCacheStats() {
		return new StoreLocationStats_Anon3(this);
	}

		/**
	 * View of stats for CHK ClientCache
	 *
	 * @return CHK ClientCache stats
	 */
	public virtual IStoreLocationStats ChkClientCacheStats() {
		return new StoreLocationStats_Anon4(this);
	}

	/**
	 * View of stats for SSK Store
	 *
	 * @return stats for SSK Store
	 */
	public virtual IStoreLocationStats SskStoreStats() {
		return new StoreLocationStats_Anon5(this);
	}

	/**
	 * View of stats for SSK Cache
	 *
	 * @return SSK cache stats
	 */
	public virtual IStoreLocationStats SskCacheStats() {
		return new StoreLocationStats_Anon6(this);
	}

	/**
	 * View of stats for SSK SlashdotCache
	 *
	 * @return SSK Slashdotcache stats
	 */
	public virtual IStoreLocationStats SskSlashDotCacheStats() {
		return new StoreLocationStats_Anon7(this);
	}

		/**
	 * View of stats for SSK ClientCache
	 *
	 * @return SSK ClientCache stats
	 */
	public virtual IStoreLocationStats SskClientCacheStats() {
		return new StoreLocationStats_Anon8(this);
	}


	private double CappedDistance(DecayingKeyspaceAverage avgLocation, IStoreCallback store) {
		double cachePercent = 1.0 * avgLocation.CountReports() / store.KeyCount();
		//Cap the reported value at 100%, as the decaying average does not account beyond that anyway.
		if (cachePercent > 1.0) {
			cachePercent = 1.0;
		}
		return cachePercent;
	}


	public partial class TimedStats : IComparable<TimedStats> {
		public readonly string keyStr;
		public readonly long count;
		public readonly long avgTime;
		public readonly long totalTime;

		public TimedStats(string myKeyStr, long myCount, long myAvgTime, long myTotalTime) {
			keyStr = myKeyStr;
			count = myCount;
			avgTime = myAvgTime;
			totalTime = myTotalTime;
		}

		public virtual int CompareTo(TimedStats o) {
			if(totalTime < o.totalTime)
				return 1;
			else if(totalTime == o.totalTime)
				return 0;
			else
				return -1;
		}
	}

	public virtual TimedStats[] GetMandatoryBackoffStatistics(bool realtime) {
		return mandatoryBackoffStats.GetStatistics(realtime);
	}

	public virtual TimedStats[] GetRoutingBackoffStatistics(bool realtime) {
		return routingBackoffStats.GetStatistics(realtime);
	}

	public virtual TimedStats[] GetTransferBackoffStatistics(bool realtime) {
		return transferBackoffStats.GetStatistics(realtime);
	}

	public virtual TimedStats[] GetDatabaseJobExecutionStatistics() {
		return GetStatistics(avgDatabaseJobExecutionTimes);
	}

	public virtual PeerLoadStats ParseLoadStats(PeerNode source, Message m) {
		return new PeerLoadStats(this, source, m);
	}

	public virtual RunningRequestsSnapshot GetRunningRequestsTo(PeerNode peerNode, int transfersPerInsert, bool realTimeFlag) {
		return new RunningRequestsSnapshot(this, node.GetTracker(), peerNode, true, false, OutwardTransfersPerInsert(), realTimeFlag);
	}
	
	public virtual bool IgnoreLocalVsRemoteBandwidthLiability() {
		return ignoreLocalVsRemoteBandwidthLiability;
	}
	
	private int totalAnnouncements;
	private int totalAnnounceForwards;
	
	public virtual void ReportAnnounceForwarded(int forwardedRefs, PeerNode source) {
		lock (this) {
			totalAnnouncements++;
			totalAnnounceForwards += forwardedRefs;
			if(logMINOR) Logger.Minor(this, "Announcements: "+totalAnnouncements+" average "+((totalAnnounceForwards*1.0)/totalAnnouncements));
			// FIXME add to stats page
		}
		OpennetManager om = node.GetOpennet();
		if(om != null && source is SeedClientPeerNode)
			om.GetSeedTracker().CompletedAnnounce((SeedClientPeerNode)source, forwardedRefs);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetTransfersPerAnnounce() {
		if(totalAnnouncements == 0) return 1;
		return (int)Math.Max((int)1, Math.Ceiling((totalAnnounceForwards*1.0)/totalAnnouncements));
	}

	private readonly HashSet<long> runningAnnouncements = new HashSet<long>();

	// FIXME make configurable, more sophisticated.
	
	/** To prevent thread overflow */
	private const int MAX_ANNOUNCEMENTS = 100;

	public partial class AnnouncementDecision : JavaEnum<AnnouncementDecision> {
	public static readonly AnnouncementDecision ACCEPT = new AnnouncementDecision(0, "ACCEPT");
	public static readonly AnnouncementDecision OVERLOAD = new AnnouncementDecision(1, "OVERLOAD");
	public static readonly AnnouncementDecision LOOP = new AnnouncementDecision(2, "LOOP");

	internal AnnouncementDecision(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	internal virtual AnnouncementDecision ShouldAcceptAnnouncement(long uid) {
		int outputPerSecond = node.GetOutputBandwidthLimit() / 2; // FIXME: Take overhead into account??? Be careful, it may include announcements and that would cause problems!
		int inputPerSecond = node.GetInputBandwidthLimit() / 2;
		int limit = Math.Min(inputPerSecond, outputPerSecond);
		lock (this) {
			int transfersPerAnnouncement = GetTransfersPerAnnounce();
			int running = runningAnnouncements.Size();
			if(running >= MAX_ANNOUNCEMENTS) {
				if(logMINOR) Logger.Minor(this, "Too many announcements running: "+running);
				return AnnouncementDecision.OVERLOAD;
			}
			// Liability-style limiting as well.
			int perTransfer = OpennetManager.PADDED_NODEREF_SIZE;
			// Must all complete in 30 seconds. That is the timeout for one block.
			int bandwidthIn30Secs = limit * 30;
			if(perTransfer * transfersPerAnnouncement * running > bandwidthIn30Secs) {
				if(logMINOR) Logger.Minor(this, "Can't complete "+running+" announcements in 30 secs");
				return AnnouncementDecision.OVERLOAD;
			}
			bool ret = runningAnnouncements.JAdd(uid);
			if(logMINOR) {
				if(ret) Logger.Minor(this, "Accepting announcement "+uid);
				else Logger.Minor(this, "Rejecting (loop) announcement "+uid);
			}
			return (ret ? AnnouncementDecision.ACCEPT : AnnouncementDecision.LOOP);
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void EndAnnouncement(long uid) {
		runningAnnouncements.JRemove(uid);
	}

	public virtual void BlockTime(long interval, bool realtime) {
		throttledPacketSendAverage.Report(interval);
		if(realtime)
			throttledPacketSendAverageRT.Report(interval);
		else
			throttledPacketSendAverageBulk.Report(interval);
	}
	
	/** If a peer is over this threshold it is considered to be backed off. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long MaxPeerPingTime() {
		return 2 * maxPingTime;
	}
	
	private IRunningAverage nlmDelayRTLocal = new TrivialRunningAverage();
	private IRunningAverage nlmDelayRTRemote = new TrivialRunningAverage();
	private IRunningAverage nlmDelayBulkLocal = new TrivialRunningAverage();
	private IRunningAverage nlmDelayBulkRemote = new TrivialRunningAverage();

	public virtual void ReportNLMDelay(long waitTime, bool realTime, bool local) {
		if(realTime) {
			if(local)
				nlmDelayRTLocal.Report(waitTime);
			else
				nlmDelayRTRemote.Report(waitTime);
		} else {
			if(local)
				nlmDelayBulkLocal.Report(waitTime);
			else
				nlmDelayBulkRemote.Report(waitTime);
		}
		if(logMINOR) Logger.Minor(this, "Delay times: realtime: local="+nlmDelayRTLocal.CurrentValue()+" remote = "+nlmDelayRTRemote.CurrentValue()+
				" bulk: local="+nlmDelayBulkLocal.CurrentValue()+" remote="+nlmDelayBulkRemote.CurrentValue());
	}

	public virtual void DrawNewLoadManagementDelayTimes(HTMLNode content) {
		WaitingForSlots waitingSlots = node.GetTracker().CountRequestsWaitingForSlots();
		content.AddChild("p").AddChild("#", L10n("slotsWaiting", new string[] { "local", "remote" }, new string[] { JavaString.ValueOf(waitingSlots.local), JavaString.ValueOf(waitingSlots.remote) }));
		HTMLNode table = content.AddChild("table", "border", "0");
		HTMLNode header = table.AddChild("tr");
		header.AddChild("th", L10n("delayTimes"));
		header.AddChild("th", L10n("localHeader"));
		header.AddChild("th", L10n("remoteHeader"));
		HTMLNode row = table.AddChild("tr");
		row.AddChild("th", L10n("realTimeHeader"));
		row.AddChild("td", TimeUtil.FormatTime((int)nlmDelayRTLocal.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((int)nlmDelayRTRemote.CurrentValue(), 2, true));
		row = table.AddChild("tr");
		row.AddChild("th", L10n("bulkHeader"));
		row.AddChild("td", TimeUtil.FormatTime((int)nlmDelayBulkLocal.CurrentValue(), 2, true));
		row.AddChild("td", TimeUtil.FormatTime((int)nlmDelayBulkRemote.CurrentValue(), 2, true));
		
		lock (slotTimeoutsSync) {
			if(fatalTimeoutsInWaitLocal + fatalTimeoutsInWaitRemote + 
					allocatedSlotLocal + allocatedSlotRemote > 0) {
				content.AddChild("b", L10n("timeoutFractions"));
				table = content.AddChild("table", "border", "0");
				header = table.AddChild("tr");
				header.AddChild("th", L10n("localHeader"));
				header.AddChild("th", L10n("remoteHeader"));
				row = table.AddChild("tr");
				row.AddChild("td", this.fix3p3pct.Format(((double)fatalTimeoutsInWaitLocal)/((double)(fatalTimeoutsInWaitLocal + allocatedSlotLocal))));
				row.AddChild("td", this.fix3p3pct.Format(((double)fatalTimeoutsInWaitRemote)/((double)(fatalTimeoutsInWaitRemote + allocatedSlotRemote))));
			}
		}
	}

	private object slotTimeoutsSync = new object();
	private long fatalTimeoutsInWaitLocal;
	private long fatalTimeoutsInWaitRemote;
	private long allocatedSlotLocal;
	private long allocatedSlotRemote;
	
	public virtual void ReportFatalTimeoutInWait(bool local) {
		lock (slotTimeoutsSync) {
			if(local)
				fatalTimeoutsInWaitLocal++;
			else
				fatalTimeoutsInWaitRemote++;
		}
	}

	public virtual void ReportAllocatedSlot(bool local) {
		lock (slotTimeoutsSync) {
			if(local)
				allocatedSlotLocal++;
			else
				allocatedSlotRemote++;
		}
	}
	
	
	public virtual bool EnableNewLoadManagement(bool realTimeFlag) {
		return realTimeFlag ? enableNewLoadManagementRT : enableNewLoadManagementBulk;
	}
	
	internal IRunningAverage[] REJECT_STATS_AVERAGERS;
	
	private readonly IRunnable noisyRejectStatsUpdater;
	
	/** How many reports to require before returning a value for reject stats */
	private readonly int minReportsNoisyRejectStats;
	/** How often to update the reject stats */
	private readonly long rejectStatsUpdateInterval;
	/** If positive, the level of fuzz (size of 1 standard deviation for gauss in percent) to use */
	private readonly double rejectStatsFuzz;
	
	private readonly byte[] noisyRejectStats;

	/**
	 * @return Array of 4 bytes, with the percentage rejections for (bulk only): CHK request, 
	 * SSK request, CHK insert, SSK insert. Negative value = insufficient data. Positive value = 
	 * percentage rejected. PRECAUTIONS: We update this statistic every 10 minutes. We don't 
	 * return a value unless we have at least 200 samples. We add Gaussian noise. 
	 * FIXME SECURITY We should remove this eventually. */
	public virtual byte[] GetNoisyRejectStats() {
		lock (noisyRejectStats) {
			return JavaArrays.CopyOf(noisyRejectStats, noisyRejectStats.Length);
		}
	}

	/**
	 * Applies multiplicative Gaussian noise of mean 1.0 and the specified sigma to the input value.
	 * @param input Value to apply noise to.
	 * @param sigma Proportion change at one standard deviation.
	 * @return Value +/- Gaussian percentage.
	 */
	public virtual double RandomNoise(double input, double sigma) {
		double multiplier = (node.GetRandom().NextGaussian() * sigma) + 1.0;

		/*
		 * Cap noise to [0.5, 1.5]. Such amounts are very rare (5 sigma at 10%) and serve only to throw off the
		 * statistics by including crazy things like negative values or impossibly huge limits.
		 */
		if (multiplier < 0.5) multiplier = 0.5;
		else if (multiplier > 1.5) multiplier = 1.5;

		return input * multiplier;
	}
	
	public virtual double GetBandwidthLiabilityUsage() {
		long now = Java.CurrentTimeMillis();
		long limit = GetLimitSeconds(false);
		int transfersPerInsert = OutwardTransfersPerInsert();
		RunningRequestsSnapshot requestsSnapshot = new RunningRequestsSnapshot(this, node.GetTracker(), ignoreLocalVsRemoteBandwidthLiability, transfersPerInsert, false);
		double usedBytes = requestsSnapshot.Calculate(ignoreLocalVsRemoteBandwidthLiability, false);
		double nonOverheadFraction = GetNonOverheadFraction(now);
		double upperLimit = GetOutputBandwidthUpperLimit(limit, nonOverheadFraction);
		return usedBytes / upperLimit;
	}

	public partial class BackoffStats {
		internal readonly IDictionary<string, TrivialRunningAverage> avgRealtimeBackoff = new System.Collections.Concurrent.ConcurrentDictionary<string, TrivialRunningAverage>();
		internal readonly IDictionary<string, TrivialRunningAverage> avgBulkBackoff = new System.Collections.Concurrent.ConcurrentDictionary<string, TrivialRunningAverage>();

		internal virtual void Report(string backoffType, long backoffTimeMilliSeconds, bool realtime) {
			GetMap(realtime)
					.ComputeIfAbsent(backoffType, k => new TrivialRunningAverage())
					.Report(backoffTimeMilliSeconds);
		}

		internal virtual TimedStats[] GetStatistics(bool realtime) {
			return NodeStats.GetStatistics(GetMap(realtime));
		}

		internal virtual IDictionary<string, TrivialRunningAverage> GetMap(bool realtime) {
			return realtime ? avgRealtimeBackoff : avgBulkBackoff;
		}
	}

	private static TimedStats[] GetStatistics(IDictionary<string, TrivialRunningAverage> averages) {
		IList<TimedStats> stats = new List<TimedStats>();
		averages.ForEach((key, avg) => stats.JAdd(
				new TimedStats(key, avg.CountReports(), (long) avg.CurrentValue(), (long) avg.TotalValue())
		));
		JavaArrays.SortList(stats);
		return stats.JToArray<TimedStats>();
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class IntCallback_Anon1 : IntCallback {
	internal NodeStats outer;

		internal IntCallback_Anon1(NodeStats outer) : base() { this.outer = outer; }

					public override int Get() {
						return outer.threadLimit;
					}
					public override void Set(int val) {
						if (Get().JEquals(val))
					        return;
						if(val < 100)
							throw new InvalidConfigValueException(outer.L10n("valueTooLow"));
						outer.threadLimit = val;
					}
		
		public int JGet() => Get();
}

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal NodeStats outer;

		internal BooleanCallback_Anon1(NodeStats outer) : base() { this.outer = outer; }


			public override bool Get() {
				lock (outer) {
					return outer.ignoreLocalVsRemoteBandwidthLiability;
				}
			}

			public override void Set(bool val) {
				lock (outer) {
					outer.ignoreLocalVsRemoteBandwidthLiability = val;
				}
			}
		
		public bool JGet() => Get();
}

	public partial class LongCallback_Anon1 : LongCallback {
	internal NodeStats outer;

		internal LongCallback_Anon1(NodeStats outer) : base() { this.outer = outer; }


			public override long Get() {
				return outer.maxPingTime;
			}

			public override void Set(long val) {
				outer.maxPingTime = val;
			}

		
		public long JGet() => Get();
}

	public partial class LongCallback_Anon2 : LongCallback {
	internal NodeStats outer;

		internal LongCallback_Anon2(NodeStats outer) : base() { this.outer = outer; }


			public override long Get() {
				return outer.subMaxPingTime;
			}

			public override void Set(long val) {
				outer.subMaxPingTime = val;
			}

		
		public long JGet() => Get();
}

	public partial class SecurityLevelListener_Anon1 : ISecurityLevelListener<NETWORK_THREAT_LEVEL> {
	internal NodeStats outer;

		internal SecurityLevelListener_Anon1(NodeStats outer) { this.outer = outer; }


			public virtual void OnChange(NETWORK_THREAT_LEVEL oldLevel, NETWORK_THREAT_LEVEL newLevel) {
				if(newLevel == NETWORK_THREAT_LEVEL.MAXIMUM)
					outer.ignoreLocalVsRemoteBandwidthLiability = true;
				if(oldLevel == NETWORK_THREAT_LEVEL.MAXIMUM)
					outer.ignoreLocalVsRemoteBandwidthLiability = false;
				// Otherwise leave it as it was. It defaults to false.
			}

		
	}

	public partial class StoreLocationStats_Anon1 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon1(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgStoreCHKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgStoreCHKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestStoreCHKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgStoreCHKLocation, outer.node.GetChkDatastore());
			}
		
	}

	public partial class StoreLocationStats_Anon2 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon2(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgCacheCHKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgCacheCHKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestCacheCHKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgCacheCHKLocation, outer.node.GetChkDatacache());
			}
		
	}

	public partial class StoreLocationStats_Anon3 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon3(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgSlashdotCacheCHKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgSlashdotCacheCHKSucess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestSlashdotCacheCHKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgSlashdotCacheCHKLocation, outer.node.GetChkSlashdotCache());
			}
		
	}

	public partial class StoreLocationStats_Anon4 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon4(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgClientCacheCHKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgClientCacheCHKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestClientCacheCHKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgClientCacheCHKLocation, outer.node.GetChkClientCache());
			}
		
	}

	public partial class StoreLocationStats_Anon5 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon5(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgStoreSSKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgStoreSSKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestStoreSSKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgStoreSSKLocation, outer.node.GetSskDatastore());
			}
		
	}

	public partial class StoreLocationStats_Anon6 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon6(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgCacheSSKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgCacheSSKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestCacheSSKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgCacheSSKLocation, outer.node.GetSskDatacache());
			}
		
	}

	public partial class StoreLocationStats_Anon7 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon7(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgSlashdotCacheSSKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgSlashdotCacheSSKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestSlashdotCacheSSKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgSlashdotCacheSSKLocation, outer.node.GetSskSlashdotCache());
			}
		
	}

	public partial class StoreLocationStats_Anon8 : IStoreLocationStats {
	internal NodeStats outer;

		internal StoreLocationStats_Anon8(NodeStats outer) { this.outer = outer; }

			public virtual double AvgLocation() {
				return outer.avgClientCacheSSKLocation.CurrentValue();
			}

			public virtual double AvgSuccess() {
				return outer.avgClientCacheSSKSuccess.CurrentValue();
			}

			public virtual double FurthestSuccess() {
				return outer.furthestClientCacheSSKSuccess;
			}

			public virtual double AvgDist() {
				return Location.Distance(outer.node.GetLocationManager().GetLocation(), AvgLocation());
			}

			public virtual double DistanceStats() {
				return outer.CappedDistance(outer.avgClientCacheSSKLocation, outer.node.GetSskClientCache());
			}
		
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal NodeStats outer;

		internal Runnable_Anon1(NodeStats outer) : base() { this.outer = outer; }


		public virtual void Run() {
			// SECURITY/TRIVIAL PERFORMANCE TRADEOFF: I don't think we want to run this lazily.
			// If we run it lazily, an attacker could trigger it, given that it's triggered rarely
			// in normal operation. FIXME long term we probably want to get rid of this from the
			// production network, and just surveil a few "special" nodes which volunteer to have
			// heavier stats inserted regularly.
			try {
				lock (outer.noisyRejectStats) { // Only used for accessing the bytes.
					for(int i=0;i<outer.REJECT_STATS_AVERAGERS.Length;i++) {
						byte result;
						IRunningAverage r = outer.REJECT_STATS_AVERAGERS[i];
						if(r.CountReports() < outer.minReportsNoisyRejectStats) {
							// Do not return data until there are at least 200 results.
							result = unchecked((byte)-1);
						} else {
							double noisy = r.CurrentValue() * 100.0;
							if(outer.rejectStatsFuzz > 0)
								noisy = outer.RandomNoise(noisy, outer.rejectStatsFuzz);
							if(noisy < 0) result = 0;
							if(noisy > 100) result = 100;
							else result = (byte)noisy;
						}
						outer.noisyRejectStats[i] = result;
					}
				}
			} finally {
				outer.node.GetTicker().QueueTimedJob(this, outer.rejectStatsUpdateInterval);
			}
		}
		
	
	}
}
