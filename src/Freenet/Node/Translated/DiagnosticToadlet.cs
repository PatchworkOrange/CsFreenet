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
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class DiagnosticToadlet : Toadlet {

	private readonly Freenet.Node.Node node;
	private readonly NodeClientCore core;
	private readonly NodeStats stats;
	private readonly PeerManager peers;
	private readonly NumberFormat thousandPoint = NumberFormat.GetInstance();
	private readonly FCPServer fcp;
	//private final DecimalFormat fix1p1 = new DecimalFormat("0.0");
	//private final DecimalFormat fix1p2 = new DecimalFormat("0.00");
	private readonly DecimalFormat fix1p4 = new DecimalFormat("0.0000");
	//private final DecimalFormat fix1p6sci = new DecimalFormat("0.######E0");
	private readonly DecimalFormat fix3p1pct = new DecimalFormat("##0.0%");
	//private final DecimalFormat fix3p1US = new DecimalFormat("##0.0", new DecimalFormatSymbols(Locale.US));
	//private final DecimalFormat fix3pctUS = new DecimalFormat("##0%", new DecimalFormatSymbols(Locale.US));
	//private final DecimalFormat fix6p6 = new DecimalFormat("#####0.0#####");
	public const string TOADLET_URL = "/diagnostic/";
	private readonly BaseL10n baseL10n;

	protected internal DiagnosticToadlet(Freenet.Node.Node n, NodeClientCore core, FCPServer fcp, IHighLevelSimpleClient client) : base(client) {
		this.node = n;
		this.core = core;
		this.fcp = fcp;
		stats = node.GetNodeStats();
		peers = node.GetPeers();
		/* copied from NodeL10n constructor. */
		baseL10n = new BaseL10n("freenet/l10n/", "freenet.l10n.${lang}.properties", new FileInfo(".").GetPath()+JavaFile.separator+"freenet.l10n.${lang}.override.properties", BaseL10n.LANGUAGE.ENGLISH);
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

		node.GetClientCore().GetBandwidthStatsPutter().UpdateData(node);

		SubConfig nodeConfig = node.GetConfig().JGet("node");

		StringBuilder textBuilder = new StringBuilder();

		// Synchronize to avoid problems with DecimalFormat.
		lock (this) {
		// drawNodeVersionBox
		textBuilder.Append("Freenet Version:\n");
		textBuilder.Append(baseL10n.GetString("WelcomeToadlet.version", new string[] { "fullVersion", "build", "rev" },
				new string[] { Version.PublicVersion(), JavaString.ValueOf(Version.BuildNumber()), Version.CvsRevision() })).Append("\n");
		textBuilder.Append(baseL10n.GetString("WelcomeToadlet.extVersion", new string[] { "build", "rev" },
				new string[] { JavaString.ValueOf(NodeStarter.extBuildNumber), NodeStarter.extRevisionNumber }));
		textBuilder.Append("\n");

		// drawNodeVersionBox
		textBuilder.Append("System Information:\n");
		JavaRuntime rt = JavaRuntime.GetRuntime();
		long freeMemory = rt.FreeMemory();
		long totalMemory = rt.TotalMemory();
		long maxMemory = rt.MaxMemory();
		long usedJavaMem = totalMemory - freeMemory;
		long allocatedJavaMem = totalMemory;
		long maxJavaMem = maxMemory;
		int availableCpus = rt.AvailableProcessors();
		int threadCount = stats.GetActiveThreadCount();
			textBuilder.Append(L10n("usedMemory", "memory", SizeUtil.FormatSize(usedJavaMem, true))).Append("\n");
			textBuilder.Append(L10n("allocMemory", "memory", SizeUtil.FormatSize(allocatedJavaMem, true))).Append("\n");
			textBuilder.Append(L10n("maxMemory", "memory", SizeUtil.FormatSize(maxJavaMem, true))).Append("\n");
			textBuilder.Append(L10n("threads", new string[] { "running", "max" },
				new string[] { thousandPoint.Format(threadCount), JavaString.ValueOf(stats.GetThreadLimit()) })).Append("\n");
			textBuilder.Append(L10n("cpus", "count", JavaString.ValueOf(availableCpus))).Append("\n");
			textBuilder.Append(L10n("javaVersion", "version", JavaSystem.GetProperty("java.version"))).Append("\n");
			textBuilder.Append(L10n("jvmVendor", "vendor", JavaSystem.GetProperty("java.vendor"))).Append("\n");
			textBuilder.Append(L10n("jvmName", "name", JavaSystem.GetProperty("java.vm.name"))).Append("\n");
			textBuilder.Append(L10n("jvmVersion", "version", JavaSystem.GetProperty("java.vm.version"))).Append("\n");
		textBuilder.Append(L10n("osName", "name", JavaSystem.GetProperty("os.name"))).Append("\n");
		textBuilder.Append(L10n("osVersion", "version", JavaSystem.GetProperty("os.version"))).Append("\n");
		textBuilder.Append(L10n("osArch", "arch", JavaSystem.GetProperty("os.arch"))).Append("\n");
		textBuilder.Append("\n");

		// drawStoreSizeBox
		textBuilder.Append("Store Size:\n");
		IDictionary<DataStoreInstanceType, IDataStoreStats> storeStats = node.GetDataStoreStats();
		foreach (KeyValuePair<DataStoreInstanceType, IDataStoreStats> entry in storeStats) {
			DataStoreInstanceType instance = entry.GetKey();
			IDataStoreStats stats = entry.GetValue();
			StoreAccessStats sessionAccess = stats.GetSessionAccessStats();
			StoreAccessStats totalAccess;
			try {
				totalAccess = stats.GetTotalAccessStats();
			} catch (StatsNotAvailableException e) {
				totalAccess = null;
			}
			textBuilder.Append(L10n(instance.store.Name())).Append(": (").Append(L10n(instance.key.Name())).Append(")\n");
			textBuilder.Append("  ").Append(L10n("keys")).Append(": ").Append(thousandPoint.Format(stats.Keys())).Append("\n");
			textBuilder.Append("  ").Append(L10n("capacity")).Append(": ").Append(thousandPoint.Format(stats.Capacity())).Append("\n");
			textBuilder.Append("  ").Append(L10n("datasize")).Append(": ").Append(SizeUtil.FormatSize(stats.DataSize())).Append("\n");
			textBuilder.Append("  ").Append(L10n("utilization")).Append(": ").Append(fix3p1pct.Format(stats.Utilization())).Append("\n");
			textBuilder.Append("  ").Append(L10n("readRequests")).Append(": ").Append(thousandPoint.Format(sessionAccess.ReadRequests()) +
					(totalAccess == null ? "" : (" ("+thousandPoint.Format(totalAccess.ReadRequests())+")"))).Append("\n");
			textBuilder.Append("  ").Append(L10n("successfulReads")).Append(": ").Append(thousandPoint.Format(sessionAccess.SuccessfulReads()) +
					(totalAccess == null ? "" : (" ("+thousandPoint.Format(totalAccess.SuccessfulReads())+")"))).Append("\n");
			try {
				textBuilder.Append(fix1p4.Format(sessionAccess.SuccessRate())).Append("%");
				if(totalAccess != null) {
					try {
						textBuilder.Append(" (").Append(fix1p4.Format(totalAccess.SuccessRate())).Append("%)");
					} catch (StatsNotAvailableException e) {
						// Ignore
					}
				}
				textBuilder.Append("\n");
			} catch (StatsNotAvailableException e) {
			}
		}
		textBuilder.Append("\n");

		// drawActivity
		textBuilder.Append("Activity:\n");
		RequestTracker tracker = node.GetTracker();
		int numLocalCHKInserts = tracker.GetNumLocalCHKInserts();
		int numRemoteCHKInserts = tracker.GetNumRemoteCHKInserts();
		int numLocalSSKInserts = tracker.GetNumLocalSSKInserts();
		int numRemoteSSKInserts = tracker.GetNumRemoteSSKInserts();
		int numLocalCHKRequests = tracker.GetNumLocalCHKRequests();
		int numRemoteCHKRequests = tracker.GetNumRemoteCHKRequests();
		int numLocalSSKRequests = tracker.GetNumLocalSSKRequests();
		int numRemoteSSKRequests = tracker.GetNumRemoteSSKRequests();
		int numTransferringRequests = tracker.GetNumTransferringRequestSenders();
		int numTransferringRequestHandlers = tracker.GetNumTransferringRequestHandlers();
		int numCHKOfferReplys = tracker.GetNumCHKOfferReplies();
		int numSSKOfferReplys = tracker.GetNumSSKOfferReplies();
		int numCHKRequests = numLocalCHKRequests + numRemoteCHKRequests;
		int numSSKRequests = numLocalSSKRequests + numRemoteSSKRequests;
		int numCHKInserts = numLocalCHKInserts + numRemoteCHKInserts;
		int numSSKInserts = numLocalSSKInserts + numRemoteSSKInserts;
		if ((numTransferringRequests == 0) &&
				(numCHKRequests == 0) && (numSSKRequests == 0) &&
				(numCHKInserts == 0) && (numSSKInserts == 0) &&
				(numTransferringRequestHandlers == 0) && 
				(numCHKOfferReplys == 0) && (numSSKOfferReplys == 0)) {
			textBuilder.Append(L10n("noRequests")).Append("\n");
		} else {
			if (numCHKInserts > 0 || numSSKInserts > 0) {
				textBuilder.Append(L10n("activityInserts",
						new string[] { "CHKhandlers", "SSKhandlers", "local" } ,
						new string[] { JavaString.ValueOf(numCHKInserts), JavaString.ValueOf(numSSKInserts), JavaString.ValueOf(numLocalCHKInserts)+"/" + JavaString.ValueOf(numLocalSSKInserts)})
						+ "\n");
			}
			if (numCHKRequests > 0 || numSSKRequests > 0) {
				textBuilder.Append(L10n("activityRequests",
						new string[] { "CHKhandlers", "SSKhandlers", "local" } ,
						new string[] { JavaString.ValueOf(numCHKRequests), JavaString.ValueOf(numSSKRequests), JavaString.ValueOf(numLocalCHKRequests)+"/" + JavaString.ValueOf(numLocalSSKRequests)})
						+ "\n");
			}
			if (numTransferringRequests > 0 || numTransferringRequestHandlers > 0) {
				textBuilder.Append(L10n("transferringRequests",
						new string[] { "senders", "receivers", "turtles" }, new string[] { JavaString.ValueOf(numTransferringRequests), JavaString.ValueOf(numTransferringRequestHandlers), "0"})
						+ "\n");
			}
			if (numCHKOfferReplys > 0 || numSSKOfferReplys > 0) {
				textBuilder.Append(L10n("offerReplys",
						new string[] { "chk", "ssk" }, new string[] { JavaString.ValueOf(numCHKOfferReplys), JavaString.ValueOf(numSSKOfferReplys) })
						+ "\n");
			}
			textBuilder.Append(L10n("runningBlockTransfers",
					new string[] { "sends", "receives" }, new string[] { JavaString.ValueOf(BlockTransmitter.GetRunningSends()), JavaString.ValueOf(BlockReceiver.GetRunningReceives()) })
					+ "\n");
		}
		textBuilder.Append("\n");

		// drawPeerStatsBox
		textBuilder.Append("Peer Statistics:\n");
		PeerNodeStatus[] peerNodeStatuses = peers.GetPeerNodeStatuses(true);
		JavaArrays.Sort(peerNodeStatuses, new Comparator_Anon1(this));
		int numberOfConnected = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_CONNECTED);
		int numberOfRoutingBackedOff = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF);
		int numberOfTooNew = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_TOO_NEW);
		int numberOfTooOld = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_TOO_OLD);
		int numberOfDisconnected = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_DISCONNECTED);
		int numberOfNeverConnected = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED);
		int numberOfDisabled = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_DISABLED);
		int numberOfBursting = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_BURSTING);
		int numberOfListening = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_LISTENING);
		int numberOfListenOnly = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_LISTEN_ONLY);
		int numberOfSeedServers = GetCountSeedServers(peerNodeStatuses);
		int numberOfSeedClients = GetCountSeedClients(peerNodeStatuses);
		int numberOfRoutingDisabled = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_ROUTING_DISABLED);
		int numberOfClockProblem = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_CLOCK_PROBLEM);
		int numberOfConnError = GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_CONN_ERROR);
		int numberOfDisconnecting = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_DISCONNECTING);
		int numberOfNoLoadStats = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_NO_LOAD_STATS);
		if (numberOfConnected > 0)
			textBuilder.Append(L10nDark("connectedShort")).Append(": ").Append(numberOfConnected).Append("\n");
		if (numberOfRoutingBackedOff > 0)
			textBuilder.Append(L10nDark("backedOffShort")).Append(": ").Append(numberOfRoutingBackedOff).Append("\n");
		if (numberOfTooNew > 0)
			textBuilder.Append(L10nDark("tooNewShort")).Append(": ").Append(numberOfTooNew).Append("\n");
		if (numberOfTooOld > 0)
			textBuilder.Append(L10nDark("tooOldShort")).Append(": ").Append(numberOfTooOld).Append("\n");
		if (numberOfDisconnected > 0)
			textBuilder.Append(L10nDark("notConnectedShort")).Append(": ").Append(numberOfDisconnected).Append("\n");
		if (numberOfNeverConnected > 0)
			textBuilder.Append(L10nDark("neverConnectedShort")).Append(": ").Append(numberOfNeverConnected).Append("\n");
		if (numberOfDisabled > 0)
			textBuilder.Append(L10nDark("disabledShort")).Append(": ").Append(numberOfDisabled).Append("\n");
		if (numberOfBursting > 0)
			textBuilder.Append(L10nDark("burstingShort")).Append(": ").Append(numberOfBursting).Append("\n");
		if (numberOfListening > 0)
			textBuilder.Append(L10nDark("listeningShort")).Append(": ").Append(numberOfListening).Append("\n");
		if (numberOfListenOnly > 0)
			textBuilder.Append(L10nDark("listenOnlyShort")).Append(": ").Append(numberOfListenOnly).Append("\n");
		if (numberOfClockProblem > 0)
			textBuilder.Append(L10nDark("clockProblemShort")).Append(": ").Append(numberOfClockProblem).Append("\n");
		if (numberOfConnError > 0)
			textBuilder.Append(L10nDark("connErrorShort")).Append(": ").Append(numberOfConnError).Append("\n");
		if (numberOfDisconnecting > 0)
			textBuilder.Append(L10nDark("disconnectingShort")).Append(": ").Append(numberOfDisconnecting).Append("\n");
		if (numberOfSeedServers > 0)
			textBuilder.Append(L10nDark("seedServersShort")).Append(": ").Append(numberOfSeedServers).Append("\n");
		if (numberOfSeedClients > 0)
			textBuilder.Append(L10nDark("seedClientsShort")).Append(": ").Append(numberOfSeedClients).Append("\n");
		if (numberOfRoutingDisabled > 0)
			textBuilder.Append(L10nDark("routingDisabledShort")).Append(": ").Append(numberOfRoutingDisabled).Append("\n");
		if (numberOfNoLoadStats > 0)
			textBuilder.Append(L10nDark("noLoadStatsShort")).Append(": ").Append(numberOfNoLoadStats).Append("\n");
		OpennetManager om = node.GetOpennet();
		if(om != null) {
			textBuilder.Append(L10n("maxTotalPeers")+": "+om.GetNumberOfConnectedPeersToAimIncludingDarknet()).Append("\n");
			textBuilder.Append(L10n("maxOpennetPeers")+": "+om.GetNumberOfConnectedPeersToAim()).Append("\n");
		}
		textBuilder.Append("\n");

		// drawBandwidth
		textBuilder.Append("Bandwidth:\n");
		long[] total = node.GetCollector().GetTotalIO();
		if(total[0] == 0 || total[1] == 0)
			textBuilder.Append("bandwidth error\n");
		else  {
			long now = Java.CurrentTimeMillis();
			long nodeUptimeSeconds = (now - node.GetStartupTime()) / 1000;
			long total_output_rate = (total[0]) / nodeUptimeSeconds;
			long total_input_rate = (total[1]) / nodeUptimeSeconds;
			long totalPayload = node.GetTotalPayloadSent();
			long total_payload_rate = totalPayload / nodeUptimeSeconds;
			if(node.GetClientCore() == null) throw new NullReferenceException();
			BandwidthStatsContainer stats = node.GetClientCore().GetBandwidthStatsPutter().GetLatestBWData();
			if(stats == null) throw new NullReferenceException();
			long overall_total_out = stats.totalBytesOut;
			long overall_total_in = stats.totalBytesIn;
			int percent = (int) (100 * totalPayload / total[0]);
			long[] rate = node.GetNodeStats().GetNodeIOStats();
			long delta = (rate[5] - rate[2]) / 1000;
			if(delta > 0) {
				long output_rate = (rate[3] - rate[0]) / delta;
				long input_rate = (rate[4] - rate[1]) / delta;
				int outputBandwidthLimit = nodeConfig.GetInt("outputBandwidthLimit");
				int inputBandwidthLimit = nodeConfig.GetInt("inputBandwidthLimit");
				if(inputBandwidthLimit == -1) {
					inputBandwidthLimit = outputBandwidthLimit * 4;
				}
				textBuilder.Append(L10n("inputRate", new string[] { "rate", "max" }, new string[] { SizeUtil.FormatSize(input_rate, true), SizeUtil.FormatSize(inputBandwidthLimit, true) })).Append("\n");
				textBuilder.Append(L10n("outputRate", new string[] { "rate", "max" }, new string[] { SizeUtil.FormatSize(output_rate, true), SizeUtil.FormatSize(outputBandwidthLimit, true) })).Append("\n");
			}
			textBuilder.Append(L10n("totalInputSession", new string[] { "total", "rate" }, new string[] { SizeUtil.FormatSize(total[1], true), SizeUtil.FormatSize(total_input_rate, true) })).Append("\n");
			textBuilder.Append(L10n("totalOutputSession", new string[] { "total", "rate" }, new string[] { SizeUtil.FormatSize(total[0], true), SizeUtil.FormatSize(total_output_rate, true) } )).Append("\n");
			textBuilder.Append(L10n("payloadOutput", new string[] { "total", "rate", "percent" }, new string[] { SizeUtil.FormatSize(totalPayload, true), SizeUtil.FormatSize(total_payload_rate, true), JavaString.ValueOf(percent) } )).Append("\n");
			textBuilder.Append(L10n("totalInput", new string[] { "total" }, new string[] { SizeUtil.FormatSize(overall_total_in, true) })).Append("\n");
			textBuilder.Append(L10n("totalOutput", new string[] { "total" }, new string[] { SizeUtil.FormatSize(overall_total_out, true) } )).Append("\n");
			long totalBytesSentCHKRequests = node.GetNodeStats().GetCHKRequestTotalBytesSent();
			long totalBytesSentSSKRequests = node.GetNodeStats().GetSSKRequestTotalBytesSent();
			long totalBytesSentCHKInserts = node.GetNodeStats().GetCHKInsertTotalBytesSent();
			long totalBytesSentSSKInserts = node.GetNodeStats().GetSSKInsertTotalBytesSent();
			long totalBytesSentOfferedKeys = node.GetNodeStats().GetOfferedKeysTotalBytesSent();
			long totalBytesSendOffers = node.GetNodeStats().GetOffersSentBytesSent();
			long totalBytesSentSwapOutput = node.GetNodeStats().GetSwappingTotalBytesSent();
			long totalBytesSentAuth = node.GetNodeStats().GetTotalAuthBytesSent();
			long totalBytesSentAckOnly = node.GetNodeStats().GetNotificationOnlyPacketsSentBytes();
			long totalBytesSentResends = node.GetNodeStats().GetResendBytesSent();
			long totalBytesSentUOM = node.GetNodeStats().GetUOMBytesSent();
			long totalBytesSentAnnounce = node.GetNodeStats().GetAnnounceBytesSent();
			long totalBytesSentAnnouncePayload = node.GetNodeStats().GetAnnounceBytesPayloadSent();
			long totalBytesSentRoutingStatus = node.GetNodeStats().GetRoutingStatusBytes();
			long totalBytesSentNetworkColoring = node.GetNodeStats().GetNetworkColoringSentBytes();
			long totalBytesSentPing = node.GetNodeStats().GetPingSentBytes();
			long totalBytesSentProbeRequest = node.GetNodeStats().GetProbeRequestSentBytes();
			long totalBytesSentRouted = node.GetNodeStats().GetRoutedMessageSentBytes();
			long totalBytesSentDisconn = node.GetNodeStats().GetDisconnBytesSent();
			long totalBytesSentInitial = node.GetNodeStats().GetInitialMessagesBytesSent();
			long totalBytesSentChangedIP = node.GetNodeStats().GetChangedIPBytesSent();
			long totalBytesSentNodeToNode = node.GetNodeStats().GetNodeToNodeBytesSent();
			long totalBytesSentAllocationNotices = node.GetNodeStats().GetAllocationNoticesBytesSent();
			long totalBytesSentFOAF = node.GetNodeStats().GetFOAFBytesSent();
			long totalBytesSentRemaining = total[0] - 
				(totalPayload + totalBytesSentCHKRequests + totalBytesSentSSKRequests +
				totalBytesSentCHKInserts + totalBytesSentSSKInserts +
				totalBytesSentOfferedKeys + totalBytesSendOffers + totalBytesSentSwapOutput + 
				totalBytesSentAuth + totalBytesSentAckOnly + totalBytesSentResends +
				totalBytesSentUOM + totalBytesSentAnnounce + 
				totalBytesSentRoutingStatus + totalBytesSentNetworkColoring + totalBytesSentPing +
				totalBytesSentProbeRequest + totalBytesSentRouted + totalBytesSentDisconn + 
				totalBytesSentInitial + totalBytesSentChangedIP + totalBytesSentNodeToNode + totalBytesSentAllocationNotices + totalBytesSentFOAF);
			textBuilder.Append(L10n("requestOutput", new string[] { "chk", "ssk" }, new string[] { SizeUtil.FormatSize(totalBytesSentCHKRequests, true), SizeUtil.FormatSize(totalBytesSentSSKRequests, true) })).Append("\n");
			textBuilder.Append(L10n("insertOutput", new string[] { "chk", "ssk" }, new string[] { SizeUtil.FormatSize(totalBytesSentCHKInserts, true), SizeUtil.FormatSize(totalBytesSentSSKInserts, true) })).Append("\n");
			textBuilder.Append(L10n("offeredKeyOutput", new string[] { "total", "offered" }, new string[] { SizeUtil.FormatSize(totalBytesSentOfferedKeys, true), SizeUtil.FormatSize(totalBytesSendOffers, true) })).Append("\n");
			textBuilder.Append(L10n("swapOutput", "total", SizeUtil.FormatSize(totalBytesSentSwapOutput, true))).Append("\n");
			textBuilder.Append(L10n("authBytes", "total", SizeUtil.FormatSize(totalBytesSentAuth, true))).Append("\n");
			textBuilder.Append(L10n("ackOnlyBytes", "total", SizeUtil.FormatSize(totalBytesSentAckOnly, true))).Append("\n");
			textBuilder.Append(L10n("resendBytes", new string[] { "total", "percent" }, new string[] { SizeUtil.FormatSize(totalBytesSentResends, true), JavaString.ValueOf((100 * totalBytesSentResends) / Math.Max((int)1, total[0])) } )).Append("\n");
			textBuilder.Append(L10n("uomBytes", "total",  SizeUtil.FormatSize(totalBytesSentUOM, true))).Append("\n");
			textBuilder.Append(L10n("announceBytes", new string[] { "total", "payload" }, new string[] { SizeUtil.FormatSize(totalBytesSentAnnounce, true), SizeUtil.FormatSize(totalBytesSentAnnouncePayload, true) })).Append("\n");
			textBuilder.Append(L10n("adminBytes", new string[] { "routingStatus", "disconn", "initial", "changedIP" }, new string[] { SizeUtil.FormatSize(totalBytesSentRoutingStatus, true), SizeUtil.FormatSize(totalBytesSentDisconn, true), SizeUtil.FormatSize(totalBytesSentInitial, true), SizeUtil.FormatSize(totalBytesSentChangedIP, true) })).Append("\n");
			textBuilder.Append(L10n("debuggingBytes", new string[] { "netColoring", "ping", "probe", "routed" }, new string[] { SizeUtil.FormatSize(totalBytesSentNetworkColoring, true), SizeUtil.FormatSize(totalBytesSentPing, true), SizeUtil.FormatSize(totalBytesSentProbeRequest, true), SizeUtil.FormatSize(totalBytesSentRouted, true) } )).Append("\n");
			textBuilder.Append(L10n("nodeToNodeBytes", "total", SizeUtil.FormatSize(totalBytesSentNodeToNode, true))).Append("\n");
			textBuilder.Append(L10n("loadAllocationNoticesBytes", "total", SizeUtil.FormatSize(totalBytesSentAllocationNotices, true))).Append("\n");
			textBuilder.Append(L10n("foafBytes", "total", SizeUtil.FormatSize(totalBytesSentFOAF, true))).Append("\n");
			textBuilder.Append(L10n("unaccountedBytes", new string[] { "total", "percent" },
					new string[] { SizeUtil.FormatSize(totalBytesSentRemaining, true), JavaString.ValueOf((int)(totalBytesSentRemaining*100 / total[0])) })).Append("\n");
			double sentOverheadPerSecond = node.GetNodeStats().GetSentOverheadPerSecond();
			textBuilder.Append(L10n("totalOverhead", new string[] { "rate", "percent" },
					new string[] { SizeUtil.FormatSize((long)sentOverheadPerSecond), JavaString.ValueOf((int)((100 * sentOverheadPerSecond) / total_output_rate)) })).Append("\n");
		}
		textBuilder.Append("\n");

		// showStartingPlugins
		textBuilder.Append("Plugins:\n");
		PluginManager pm = node.GetPluginManager();
		if (!pm.GetPlugins().JIsEmpty()) {
			textBuilder.Append(baseL10n.GetString("PluginToadlet.pluginListTitle")).Append("\n");
			foreach (PluginInfoWrapper pi in pm.GetPlugins()) {
				long ver = pi.GetPluginLongVersion();
				if (ver != -1)
					textBuilder.Append(pi.GetFilename()).Append(" (").Append(pi.GetPluginClassName()).Append(") - " ).Append(pi.GetPluginVersion()+ " ("+ver+")").Append(" ").Append(pi.GetThreadName()).Append("\n");
				else
					textBuilder.Append(pi.GetFilename()).Append(" (").Append(pi.GetPluginClassName()).Append(") - ").Append(pi.GetPluginVersion()).Append(" ").Append(pi.GetThreadName()).Append("\n");
			}
		}
		textBuilder.Append("\n");

		// handleGetInner
		textBuilder.Append("Queue:\n");
		try {
			RequestStatus[] reqs = fcp.GetGlobalRequests();
			if(reqs.Length < 1)
				textBuilder.Append(baseL10n.GetString("QueueToadlet.globalQueueIsEmpty")).Append("\n");
			else {
				long totalQueuedDownload = 0;
				long totalQueuedUpload = 0;
				foreach (RequestStatus req in reqs) {
					if(req is DownloadRequestStatus) {
						totalQueuedDownload++;
					} else if(req is UploadFileRequestStatus) {
						totalQueuedUpload++;
					} else if(req is UploadDirRequestStatus) {
						totalQueuedUpload++;
					}
				}
				textBuilder.Append("Downloads Queued: ").Append(totalQueuedDownload).Append(" (").Append(totalQueuedDownload).Append(")\n");
				textBuilder.Append("Uploads Queued: ").Append(totalQueuedUpload).Append(" (").Append(totalQueuedUpload).Append(")\n");
			}
		} catch (PersistenceDisabledException e) {
			textBuilder.Append("DatabaseDisabledException\n");
		}
		textBuilder.Append("\n");

		// drawThreadPriorityStatsBox
		if (node.IsNodeDiagnosticsEnabled()) {
			textBuilder.Append(ThreadsStats());
			textBuilder.Append("\n");
		}
		}

		this.WriteTextReply(ctx, 200, "OK", textBuilder.ToString());
	}

	/**
	 * Retrieves ThreadDiagnostics (through NodeDiagnostics) to display
	 * thread information (id, name, group, % cpu, etc).
	 * @return Thread information in tab separated format.
	 */
	private StringBuilder ThreadsStats() {
		StringBuilder sb = new StringBuilder();

		IThreadDiagnostics threadDiagnostics = node
			.GetNodeDiagnostics()
			.GetThreadDiagnostics();

		NodeThreadSnapshot threadSnapshot = threadDiagnostics.GetThreadSnapshot();

		double wallTime = TimeUnit.MILLISECONDS.ToNanos(
			threadSnapshot.GetInterval()
		);

		IList<NodeThreadInfo> threads = threadSnapshot.GetThreads();
		threads.JSort(Comparer<NodeThreadInfo>.Create((a, b) => b.GetCpuTime().CompareTo(a.GetCpuTime())));

		sb.Append(JavaString.Format("Threads (%d):%n", threads.Size()));

		// Thread ID, Job ID, Name, Priority, Group (system, main), Status, % CPU
		sb.Append(
			JavaString.Format(
				"%10s %15s %-90s %5s %10s %-20s %-5s%n",
				"Thread ID",
				"Job ID",
				"Name",
				"Prio.",
				"Group",
				"Status",
				"% CPU"
			)
		);

		foreach (NodeThreadInfo thread in threads) {
			string line = JavaString.Format(
				"%10s %15s %-90s %5s %10s %-20s %.2f%n",
				thread.GetId(),
				thread.GetJobId(),
				thread.GetName().JSubstring(0, Math.Min((int)90, thread.GetName().Length)),
				thread.GetPrio(),
				thread.GetGroupName().JSubstring(0, Math.Min((int)10, thread.GetGroupName().Length)),
				thread.GetState(),
				thread.GetCpuTime() / wallTime * 100
			);
			sb.Append(line);
		}

		return sb;
	}

	private int GetPeerStatusCount(PeerNodeStatus[] peerNodeStatuses, int status) {
		int count = 0;
		foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
			if(!peerNodeStatus.RecordStatus())
				continue;
			if (peerNodeStatus.GetStatusValue() == status) {
				count++;
			}
		}
		return count;
	}
	
	private int GetCountSeedServers(PeerNodeStatus[] peerNodeStatuses) {
		int count = 0;
		foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
			if(peerNodeStatus.IsSeedServer()) count++;
		}
		return count;
	}

	private int GetCountSeedClients(PeerNodeStatus[] peerNodeStatuses) {
		int count = 0;
		foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
			if(peerNodeStatus.IsSeedClient()) count++;
		}
		return count;
	}

	private string L10n(string key) {
		return baseL10n.GetString("StatisticsToadlet."+key);
	}

	private string L10nDark(string key) {
		return baseL10n.GetString("DarknetConnectionsToadlet."+key);
	}

	private string L10n(string key, string pattern, string value) {
		return baseL10n.GetString("StatisticsToadlet."+key, new string[] { pattern }, new string[] { value });
	}

	private string L10n(string key, string[] patterns, string[] values) {
		return baseL10n.GetString("StatisticsToadlet."+key, patterns, values);
	}

	public override string Path() {
		return TOADLET_URL;
	}

	public partial class Comparator_Anon1 : IComparer<PeerNodeStatus> {
	internal DiagnosticToadlet outer;

		internal Comparator_Anon1(DiagnosticToadlet outer) : base() { this.outer = outer; }

			public virtual int Compare(PeerNodeStatus firstNode, PeerNodeStatus secondNode) {
				int statusDifference = firstNode.GetStatusValue() - secondNode.GetStatusValue();
				if (statusDifference != 0) {
					return statusDifference;
				}
				return 0;
			}
		
	}
}
