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
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class StatisticsToadlet : Toadlet {

	internal static readonly NumberFormat thousandPoint = NumberFormat.GetInstance();

	public partial class STMessageCount {
		public string messageName;
		public int messageCount;

		internal STMessageCount( string messageName, int messageCount ) {
			this.messageName = messageName;
			this.messageCount = messageCount;
		}
	}

	private readonly Freenet.Node.Node node;
	private readonly NodeClientCore core;
	private readonly NodeStats stats;
	private readonly PeerManager peers;
	private readonly DecimalFormat fix1p1 = new DecimalFormat("0.0");
	private readonly DecimalFormat fix1p2 = new DecimalFormat("0.00");
	private readonly DecimalFormat fix1p4 = new DecimalFormat("0.0000");
	private readonly DecimalFormat fix1p6sci = new DecimalFormat("0.######E0");
	private readonly DecimalFormat fix3p1pct = new DecimalFormat("##0.0%");
	private readonly DecimalFormat fix3p1US = new DecimalFormat("##0.0", new DecimalFormatSymbols(Locale.US));
	private readonly DecimalFormat fix3pctUS = new DecimalFormat("##0%", new DecimalFormatSymbols(Locale.US));
	private readonly DecimalFormat fix6p6 = new DecimalFormat("#####0.0#####");

	protected internal StatisticsToadlet(Freenet.Node.Node n, NodeClientCore core, IHighLevelSimpleClient client) : base(client) {
		this.node = n;
		this.core = core;
		stats = node.GetNodeStats();
		peers = node.GetPeers();
	}

	/**
	 * Counts the peers in <code>peerNodes</code> that have the specified
	 * status.
	 * @param peerNodeStatuses The peer nodes' statuses
	 * @param status The status to count
	 * @return The number of peers that have the specified status.
	 */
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

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;
        
		SubConfig nodeConfig = node.GetConfig().JGet("node");
		
		string requestPath = request.GetPath().JSubstring(Path().Length);

		if (!requestPath.JIsEmpty()) {
			if(requestPath.JEquals("requesters.html") || requestPath.JEquals("/requesters.html")) {
				ShowRequesters(request, ctx);
				return;
			}
		}

		node.GetClientCore().GetBandwidthStatsPutter().UpdateData(node);

		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("fullTitle"), ctx);

		// Synchronize to avoid problems with DecimalFormat.
		lock (this) {
		
		/* gather connection statistics */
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

		bool advancedMode = ctx.IsAdvancedModeEnabled();
		HTMLNode contentNode = page.GetContentNode();

		// FIXME! We need some nice images
		long now = Java.CurrentTimeMillis();
		double myLocation = node.GetLocation();
		long nodeUptimeSeconds = (now - node.GetStartupTime()) / 1000;

		if(ctx.IsAllowedFullAccess())
			contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		double swaps = node.GetSwaps();
		double noSwaps = node.GetNoSwaps();

		HTMLNode overviewTable = contentNode.AddChild("table", "class", "column");

		HTMLNode overviewTableRow = overviewTable.AddChild("tr");
		HTMLNode nextTableCell = overviewTableRow.AddChild("td", "class", "first");

		// node version information box
		HTMLNode versionInfobox = nextTableCell.AddChild("div", "class", "infobox");
		
		DrawNodeVersionBox(versionInfobox);
		
		// jvm stats box
		HTMLNode jvmStatsInfobox = nextTableCell.AddChild("div", "class", "infobox");
		
		DrawJVMStatsBox(jvmStatsInfobox, advancedMode);
		
		// Statistic gathering box
		HTMLNode statGatheringContent = ctx.GetPageMaker().GetInfobox("#", L10n("statisticGatheringTitle"), nextTableCell, "statistics-generating", true);
		// Generate a Thread-Dump
		if(node.IsUsingWrapper()){
			HTMLNode threadDumpForm = ctx.AddFormChild(statGatheringContent, "/", "threadDumpForm");
			threadDumpForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "getThreadDump", L10n("threadDumpButton")});
		}
		// Get logs
		HTMLNode logsList = statGatheringContent.AddChild("ul");
		if(nodeConfig.config.JGet("logger").GetBoolean("enabled"))
			logsList.AddChild("li").AddChild("a", new string[]{ "href", "target"}, new string[]{ "/?latestlog", "_blank"}, L10n("getLogs"));
		logsList.AddChild("li").AddChild("a", "href", TranslationToadlet.TOADLET_URL+"?getOverrideTranlationFile").AddChild("#", NodeL10n.GetBase().GetString("TranslationToadlet.downloadTranslationsFile"));
		logsList.AddChild("li").AddChild("a", "href", DiagnosticToadlet.TOADLET_URL).AddChild("#", NodeL10n.GetBase().GetString("FProxyToadlet.diagnostic"));
		
		if(advancedMode) {
			// store size box
			//HTMLNode storeSizeInfobox = nextTableCell.addChild("div", "class", "infobox");
             HTMLNode storeSizeInfobox = contentNode.AddChild("div","class", "infobox");
			
			DrawStoreSizeBox(storeSizeInfobox, myLocation, nodeUptimeSeconds);
           
			
			if(numberOfConnected + numberOfRoutingBackedOff > 0) {
				
				HTMLNode loadStatsInfobox = nextTableCell.AddChild("div", "class", "infobox");
				
				DrawLoadBalancingBox(loadStatsInfobox, false);
				
				loadStatsInfobox = nextTableCell.AddChild("div", "class", "infobox");
				
				DrawLoadBalancingBox(loadStatsInfobox, true);
				
				// New load management statistics
				if(stats.EnableNewLoadManagement(true) || stats.EnableNewLoadManagement(false)) {
					HTMLNode newLoadManagementBox = nextTableCell.AddChild("div", "class", "infobox");
					DrawNewLoadManagementBox(newLoadManagementBox);
				}
								
				// Psuccess box
				HTMLNode successRateBox = nextTableCell.AddChild("div", "class", "infobox");
				successRateBox.AddChild("div", "class", "infobox-header", L10n("successRate"));
				HTMLNode successRateContent = successRateBox.AddChild("div", "class", "infobox-content");
				stats.FillSuccessRateBox(successRateContent);
				
				HTMLNode timeDetailBox = nextTableCell.AddChild("div", "class", "infobox");
				timeDetailBox.AddChild("div", "class", "infobox-header", L10n("chkDetailTiming"));
				HTMLNode timingsContent = timeDetailBox.AddChild("div", "class", "infobox-content");
				stats.FillDetailedTimingsBox(timingsContent);
				
				HTMLNode byHTLBox = nextTableCell.AddChild("div", "class", "infobox");
				byHTLBox.AddChild("div", "class", "infobox-header", L10n("successByHTLBulk"));
				HTMLNode byHTLContent = byHTLBox.AddChild("div", "class", "infobox-content");
				stats.FillRemoteRequestHTLsBox(byHTLContent, false);
				
				byHTLBox = nextTableCell.AddChild("div", "class", "infobox");
				byHTLBox.AddChild("div", "class", "infobox-header", L10n("successByHTLRT"));
				byHTLContent = byHTLBox.AddChild("div", "class", "infobox-content");
				stats.FillRemoteRequestHTLsBox(byHTLContent, true);
			}
		}

		if(advancedMode || numberOfConnected + numberOfRoutingBackedOff > 0) {

			// Activity box
			nextTableCell = overviewTableRow.AddChild("td", "class", "last");
			HTMLNode activityInfobox = nextTableCell.AddChild("div", "class", "infobox");
			
			DrawActivityBox(activityInfobox, advancedMode);

			/* node status overview box */
			if(advancedMode) {
				HTMLNode overviewInfobox = nextTableCell.AddChild("div", "class", "infobox");
				DrawOverviewBox(overviewInfobox, nodeUptimeSeconds, node.GetClientCore().GetBandwidthStatsPutter().GetLatestUptimeData().totalUptime, now, swaps, noSwaps);
			}

			// Peer statistics box
			HTMLNode peerStatsInfobox = nextTableCell.AddChild("div", "class", "infobox");
			
			DrawPeerStatsBox(peerStatsInfobox, advancedMode, numberOfConnected, numberOfRoutingBackedOff,
					numberOfTooNew, numberOfTooOld, numberOfDisconnected, numberOfNeverConnected, numberOfDisabled, 
					numberOfBursting, numberOfListening, numberOfListenOnly, numberOfSeedServers, numberOfSeedClients,
					numberOfRoutingDisabled, numberOfClockProblem, numberOfConnError, numberOfDisconnecting, numberOfNoLoadStats, node);

			// Bandwidth box
			HTMLNode bandwidthInfobox = nextTableCell.AddChild("div", "class", "infobox");
			
			DrawBandwidthBox(bandwidthInfobox, nodeUptimeSeconds, advancedMode);
		}

		if(advancedMode) {

			// Peer routing backoff reason box
			HTMLNode backoffReasonInfobox = nextTableCell.AddChild("div", "class", "infobox");
			backoffReasonInfobox.AddChild("div", "class", "infobox-header", "Peer Backoff");
			HTMLNode backoffReasonContent = backoffReasonInfobox.AddChild("div", "class", "infobox-content");

			HTMLNode curBackoffReasonInfobox = backoffReasonContent.AddChild("div", "class", "infobox");
			curBackoffReasonInfobox.AddChild("div", "class", "infobox-header", "Current backoff reasons (bulk)");
			HTMLNode curBackoffReasonContent = curBackoffReasonInfobox.AddChild("div", "class", "infobox-content");

			string [] routingBackoffReasons = peers.GetPeerNodeRoutingBackoffReasons(false);
			if(routingBackoffReasons.Length == 0) {
				curBackoffReasonContent.AddChild("#", L10n("notBackedOff"));
			} else {
				HTMLNode reasonList = curBackoffReasonContent.AddChild("ul");
				foreach (string routingBackoffReason in routingBackoffReasons) {
					int reasonCount = peers.GetPeerNodeRoutingBackoffReasonSize(routingBackoffReason, false);
					if(reasonCount > 0) {
						reasonList.AddChild("li", routingBackoffReason + '\u00a0' + reasonCount);
					}
				}
			}

			curBackoffReasonInfobox = backoffReasonContent.AddChild("div", "class", "infobox");
			curBackoffReasonInfobox.AddChild("div", "class", "infobox-header", "Current backoff reasons (realtime)");
			curBackoffReasonContent = curBackoffReasonInfobox.AddChild("div", "class", "infobox-content");

			routingBackoffReasons = peers.GetPeerNodeRoutingBackoffReasons(true);
			if(routingBackoffReasons.Length == 0) {
				curBackoffReasonContent.AddChild("#", L10n("notBackedOff"));
			} else {
				HTMLNode reasonList = curBackoffReasonContent.AddChild("ul");
				foreach (string routingBackoffReason in routingBackoffReasons) {
					int reasonCount = peers.GetPeerNodeRoutingBackoffReasonSize(routingBackoffReason, true);
					if(reasonCount > 0) {
						reasonList.AddChild("li", routingBackoffReason + '\u00a0' + reasonCount);
					}
				}
			}

			// Per backoff-type count and avg backoff lengths

			// Mandatory backoff - bulk
			HTMLNode mandatoryBackoffStatisticsTableBulk = backoffReasonInfobox.AddChild("table", "border", "0");
			HTMLNode row = mandatoryBackoffStatisticsTableBulk.AddChild("tr");
			row.AddChild("th", L10n("mandatoryBackoffReason") + " (bulk)");
			row.AddChild("th", L10n("count"));
			row.AddChild("th", L10n("avgTime"));
			row.AddChild("th", L10n("totalTime"));

			foreach (NodeStats.TimedStats entry in stats.GetMandatoryBackoffStatistics(false)) {
				row = mandatoryBackoffStatisticsTableBulk.AddChild("tr");
				row.AddChild("td", entry.keyStr);
				row.AddChild("td", JavaString.ValueOf(entry.count));
				row.AddChild("td", TimeUtil.FormatTime(entry.avgTime, 2, true));
				row.AddChild("td", TimeUtil.FormatTime(entry.totalTime, 2, true));
			}

			// Mandatory backoff - realtime
			HTMLNode mandatoryBackoffStatisticsTableRT = backoffReasonInfobox.AddChild("table", "border", "0");
			row = mandatoryBackoffStatisticsTableRT.AddChild("tr");
			row.AddChild("th", L10n("mandatoryBackoffReason") + " (realtime)");
			row.AddChild("th", L10n("count"));
			row.AddChild("th", L10n("avgTime"));
			row.AddChild("th", L10n("totalTime"));

			foreach (NodeStats.TimedStats entry in stats.GetMandatoryBackoffStatistics(true)) {
				row = mandatoryBackoffStatisticsTableRT.AddChild("tr");
				row.AddChild("td", entry.keyStr);
				row.AddChild("td", JavaString.ValueOf(entry.count));
				row.AddChild("td", TimeUtil.FormatTime(entry.avgTime, 2, true));
				row.AddChild("td", TimeUtil.FormatTime(entry.totalTime, 2, true));
			}

			// Routing Backoff bulk
			HTMLNode routingBackoffStatisticsTableBulk = backoffReasonInfobox.AddChild("table", "border", "0");
			row = routingBackoffStatisticsTableBulk.AddChild("tr");
			row.AddChild("th", L10n("routingBackoffReason") + " (bulk)");
			row.AddChild("th", L10n("count"));
			row.AddChild("th", L10n("avgTime"));
			row.AddChild("th", L10n("totalTime"));

			foreach (NodeStats.TimedStats entry in stats.GetRoutingBackoffStatistics(false)) {
				row = routingBackoffStatisticsTableBulk.AddChild("tr");
				row.AddChild("td", entry.keyStr);
				row.AddChild("td", JavaString.ValueOf(entry.count));
				row.AddChild("td", TimeUtil.FormatTime(entry.avgTime, 2, true));
				row.AddChild("td", TimeUtil.FormatTime(entry.totalTime, 2, true));
			}

			// Routing Backoff realtime
			HTMLNode routingBackoffStatisticsTableRT = backoffReasonInfobox.AddChild("table", "border", "0");
			row = routingBackoffStatisticsTableRT.AddChild("tr");
			row.AddChild("th", L10n("routingBackoffReason") + " (realtime)");
			row.AddChild("th", L10n("count"));
			row.AddChild("th", L10n("avgTime"));
			row.AddChild("th", L10n("totalTime"));

			foreach (NodeStats.TimedStats entry in stats.GetRoutingBackoffStatistics(true)) {
				row = routingBackoffStatisticsTableRT.AddChild("tr");
				row.AddChild("td", entry.keyStr);
				row.AddChild("td", JavaString.ValueOf(entry.count));
				row.AddChild("td", TimeUtil.FormatTime(entry.avgTime, 2, true));
				row.AddChild("td", TimeUtil.FormatTime(entry.totalTime, 2, true));
			}

			// Transfer Backoff bulk
			HTMLNode transferBackoffStatisticsTableBulk = backoffReasonInfobox.AddChild("table", "border", "0");
			row = transferBackoffStatisticsTableBulk.AddChild("tr");
			row.AddChild("th", L10n("transferBackoffReason") + " (bulk)");
			row.AddChild("th", L10n("count"));
			row.AddChild("th", L10n("avgTime"));
			row.AddChild("th", L10n("totalTime"));

			foreach (NodeStats.TimedStats entry in stats.GetTransferBackoffStatistics(false)) {
				row = transferBackoffStatisticsTableBulk.AddChild("tr");
				row.AddChild("td", entry.keyStr);
				row.AddChild("td", JavaString.ValueOf(entry.count));
				row.AddChild("td", TimeUtil.FormatTime(entry.avgTime, 2, true));
				row.AddChild("td", TimeUtil.FormatTime(entry.totalTime, 2, true));
			}
			// Transfer Backoff realtime
			HTMLNode transferBackoffStatisticsTableRT = backoffReasonInfobox.AddChild("table", "border", "0");
			row = transferBackoffStatisticsTableRT.AddChild("tr");
			row.AddChild("th", L10n("transferBackoffReason") + " (realtime)");
			row.AddChild("th", L10n("count"));
			row.AddChild("th", L10n("avgTime"));
			row.AddChild("th", L10n("totalTime"));

			foreach (NodeStats.TimedStats entry in stats.GetTransferBackoffStatistics(true)) {
				row = transferBackoffStatisticsTableRT.AddChild("tr");
				row.AddChild("td", entry.keyStr);
				row.AddChild("td", JavaString.ValueOf(entry.count));
				row.AddChild("td", TimeUtil.FormatTime(entry.avgTime, 2, true));
				row.AddChild("td", TimeUtil.FormatTime(entry.totalTime, 2, true));
			}

			//Swap statistics box
			HTMLNode locationSwapInfobox = nextTableCell.AddChild("div", "class", "infobox");
			DrawSwapStatsBox(locationSwapInfobox, myLocation, nodeUptimeSeconds, swaps, noSwaps);

			// unclaimedFIFOMessageCounts box
			HTMLNode unclaimedFIFOMessageCountsInfobox = nextTableCell.AddChild("div", "class", "infobox");
			DrawUnclaimedFIFOMessageCountsBox(unclaimedFIFOMessageCountsInfobox);

						
			HTMLNode threadsPriorityInfobox = nextTableCell.AddChild("div", "class", "infobox");
			DrawThreadPriorityStatsBox(threadsPriorityInfobox);
			
			nextTableCell = overviewTableRow.AddChild("td");

			// thread usage box
			HTMLNode threadUsageInfobox = nextTableCell.AddChild("div", "class", "infobox");
			threadUsageInfobox.AddChild("div", "class", "infobox-header", "Thread usage");
			HTMLNode threadUsageContent = threadUsageInfobox.AddChild("div", "class", "infobox-content");
			HTMLNode threadUsageList = threadUsageContent.AddChild("ul");
			GetThreadNames(threadUsageList);
			
			// rejection reasons box
			DrawRejectReasonsBox(nextTableCell, false);
			DrawRejectReasonsBox(nextTableCell, true);
			
			OpennetManager om = node.GetOpennet();
			if(om != null) {
				// opennet stats box
				DrawOpennetStatsBox(nextTableCell.AddChild("div", "class", "infobox"), om);
				
				if(node.IsSeednode())
					DrawSeedStatsBox(nextTableCell.AddChild("div", "class", "infobox"), om);
			}

			// peer distribution box
			overviewTableRow = overviewTable.AddChild("tr");
			nextTableCell = overviewTableRow.AddChild("td", "class", "first");
			HTMLNode peerCircleInfobox = nextTableCell.AddChild("div", "class", "infobox");
			peerCircleInfobox.AddChild("div", "class", "infobox-header", "Peer\u00a0Location\u00a0Distribution (w/pReject)");
			HTMLNode peerCircleTable = peerCircleInfobox.AddChild("div", "class", "infobox-content").AddChild("table");
			AddPeerCircle(peerCircleTable, peerNodeStatuses, myLocation);
			nextTableCell = overviewTableRow.AddChild("td");

			// node distribution box
			HTMLNode nodeCircleInfobox = nextTableCell.AddChild("div", "class", "infobox");
			nodeCircleInfobox.AddChild("div", "class", "infobox-header", "Node\u00a0Location\u00a0Distribution (w/Swap\u00a0Age)");
			HTMLNode nodeCircleTable = nodeCircleInfobox.AddChild("div", "class", "infobox-content").AddChild("table");
			AddNodeCircle(nodeCircleTable, myLocation);
			
			
			overviewTableRow = overviewTable.AddChild("tr");
			nextTableCell = overviewTableRow.AddChild("td", "class", "first");
			// specialisation box
			int[] incomingRequestLocation = stats.GetIncomingRequestLocation();
			int incomingRequestsCount = JavaArrays.Stream(incomingRequestLocation).Sum();
			
			if(incomingRequestsCount > 0) {
				HTMLNode nodeSpecialisationInfobox = nextTableCell.AddChild("div", "class", "infobox");
				nodeSpecialisationInfobox.AddChild("div", "class", "infobox-header", "Incoming\u00a0Request\u00a0Distribution");
				HTMLNode nodeSpecialisationTable = nodeSpecialisationInfobox.AddChild("div", "class", "infobox-content").AddChild("table");
				AddSpecialisation(nodeSpecialisationTable, myLocation, incomingRequestLocation);
			}
			
			nextTableCell = overviewTableRow.AddChild("td");
			int[] outgoingLocalRequestLocation = stats.GetOutgoingLocalRequestLocation();
			int outgoingLocalRequestsCount = JavaArrays.Stream(outgoingLocalRequestLocation).Sum();
			int[] outgoingRequestLocation = stats.GetOutgoingRequestLocation();
			int outgoingRequestsCount = JavaArrays.Stream(outgoingRequestLocation).Sum();
			
			if(outgoingLocalRequestsCount > 0 && outgoingRequestsCount > 0) {
				HTMLNode nodeSpecialisationInfobox = nextTableCell.AddChild("div", "class", "infobox");
				nodeSpecialisationInfobox.AddChild("div", "class", "infobox-header", "Outgoing\u00a0Request\u00a0Distribution");
				HTMLNode nodeSpecialisationTable = nodeSpecialisationInfobox.AddChild("div", "class", "infobox-content").AddChild("table");
				AddCombinedSpecialisation(nodeSpecialisationTable, myLocation, outgoingLocalRequestLocation, outgoingRequestLocation);
			}

			overviewTableRow = overviewTable.AddChild("tr");
			nextTableCell = overviewTableRow.AddChild("td", "class", "first");

			// success rate per location
			int[] locationSuccessRatesArray = stats.chkSuccessRatesByLocation.GetPercentageArray(1000);
			HTMLNode nodeSpecialisationInfobox_1 = nextTableCell.AddChild("div", "class", "infobox");
			nodeSpecialisationInfobox_1.AddChild("div", "class", "infobox-header", "Local\u00a0CHK\u00a0Success\u00a0Rates\u00a0By\u00a0Location");
			HTMLNode nodeSpecialisationTable_1 = nodeSpecialisationInfobox_1.AddChild("div", "class", "infobox-content").AddChild("table");
			AddSpecialisation(nodeSpecialisationTable_1, myLocation, locationSuccessRatesArray);
			nextTableCell = overviewTableRow.AddChild("td");
			
			// FOAF link-length distribution box
			HTMLNode foafLinkInfobox = nextTableCell.AddChild("div", "class", "infobox");
			foafLinkInfobox.AddChild("div", "class", "infobox-header", "FOAF\u00a0Link-Length\u00a0Distribution");
			HTMLNode foafLinkTable = foafLinkInfobox.AddChild("div", "class", "infobox-content").AddChild("table");
			AddFOAFLinkLengthHistogram(foafLinkTable, peerNodeStatuses);
		}
		
		}

		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private void ShowRequesters(IHTTPRequest request, IToadletContext ctx) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("fullTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		DrawClientRequestersBox(contentNode);
		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private void DrawLoadBalancingBox(HTMLNode loadStatsInfobox, bool realTime) {
		// Load balancing box
		// Include overall window, and RTTs for each
		
		loadStatsInfobox.AddChild("div", "class", "infobox-header", "Load limiting "+(realTime ? "RealTime" : "Bulk"));
		HTMLNode loadStatsContent = loadStatsInfobox.AddChild("div", "class", "infobox-content");
		RequestStarterGroup starters = core.GetRequestStarters();
		double window = starters.GetWindow(realTime);
		double realWindow = starters.GetRealWindow(realTime);
		HTMLNode loadStatsList = loadStatsContent.AddChild("ul");
		loadStatsList.AddChild("li", L10n("globalWindow")+": "+window);
		loadStatsList.AddChild("li", L10n("realGlobalWindow")+": "+realWindow);
		loadStatsList.AddChild("li", starters.StatsPageLine(false, false, realTime));
		loadStatsList.AddChild("li", starters.StatsPageLine(true, false, realTime));
		loadStatsList.AddChild("li", starters.StatsPageLine(false, true, realTime));
		loadStatsList.AddChild("li", starters.StatsPageLine(true, true, realTime));
		loadStatsList.AddChild("li", starters.DiagnosticThrottlesLine(false));
		loadStatsList.AddChild("li", starters.DiagnosticThrottlesLine(true));
	}
	
	private void DrawNewLoadManagementBox(HTMLNode infobox) {
		infobox.AddChild("div", "class", "infobox-header", L10n("newLoadManagementTitle"));
		HTMLNode content = infobox.AddChild("div", "class", "infobox-content");
		node.GetNodeStats().DrawNewLoadManagementDelayTimes(content);
	}

	private void DrawRejectReasonsBox(HTMLNode nextTableCell, bool local) {
		HTMLNode rejectReasonsTable = new HTMLNode("table");
		NodeStats stats = node.GetNodeStats();
		bool success = local ? stats.GetLocalRejectReasonsTable(rejectReasonsTable) :
			stats.GetRejectReasonsTable(rejectReasonsTable);
		if(!success)
			return;
		HTMLNode rejectReasonsInfobox = nextTableCell.AddChild("div", "class", "infobox");
		rejectReasonsInfobox.AddChild("div", "class", "infobox-header", (local ? "Local " : "")+"Preemptive Rejection Reasons");
		rejectReasonsInfobox.AddChild("div", "class", "infobox-content").AddChild(rejectReasonsTable);
	}

	private void DrawNodeVersionBox(HTMLNode versionInfobox) {
		
		versionInfobox.AddChild("div", "class", "infobox-header", L10n("versionTitle"));
		HTMLNode versionInfoboxContent = versionInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode versionInfoboxList = versionInfoboxContent.AddChild("ul");
		versionInfoboxList.AddChild("li", NodeL10n.GetBase().GetString("WelcomeToadlet.version", new string[] { "fullVersion", "build", "rev" },
				new string[] { Version.PublicVersion(), JavaString.ValueOf(Version.BuildNumber()), Version.CvsRevision() }));
		versionInfoboxList.AddChild("li", NodeL10n.GetBase().GetString("WelcomeToadlet.extVersion", new string[] { "build", "rev" },
				new string[] { JavaString.ValueOf(NodeStarter.extBuildNumber), NodeStarter.extRevisionNumber }));

		node.GetNodeUpdater().AddChangelogLinks(Version.BuildNumber(), versionInfobox);
	}

	private void DrawJVMStatsBox(HTMLNode jvmStatsInfobox, bool advancedModeEnabled) {
		
		jvmStatsInfobox.AddChild("div", "class", "infobox-header", L10n("jvmInfoTitle"));
		HTMLNode jvmStatsInfoboxContent = jvmStatsInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode jvmStatsList = jvmStatsInfoboxContent.AddChild("ul");

		JavaRuntime rt = JavaRuntime.GetRuntime();
		long freeMemory = rt.FreeMemory();
		long totalMemory = rt.TotalMemory();
		long maxMemory = rt.MaxMemory();

		long usedJavaMem = totalMemory - freeMemory;
		long allocatedJavaMem = totalMemory;
		long maxJavaMem = maxMemory;
		int availableCpus = rt.AvailableProcessors();

		int threadCount = stats.GetActiveThreadCount();

		jvmStatsList.AddChild("li", L10n("usedMemory", "memory", SizeUtil.FormatSize(usedJavaMem, true)));
		jvmStatsList.AddChild("li", L10n("allocMemory", "memory", SizeUtil.FormatSize(allocatedJavaMem, true)));
		jvmStatsList.AddChild("li", L10n("maxMemory", "memory", SizeUtil.FormatSize(maxJavaMem, true)));
		jvmStatsList.AddChild("li", L10n("threads", new string[] { "running", "max" },
				new string[] { thousandPoint.Format(threadCount), JavaString.ValueOf(stats.GetThreadLimit()) }));
		jvmStatsList.AddChild("li", L10n("cpus", "count", JavaString.ValueOf(availableCpus)));
		jvmStatsList.AddChild("li", L10n("javaVersion", "version", JavaSystem.GetProperty("java.version")));
		jvmStatsList.AddChild("li", L10n("jvmVendor", "vendor", JavaSystem.GetProperty("java.vendor")));
		jvmStatsList.AddChild("li", L10n("jvmName", "name", JavaSystem.GetProperty("java.vm.name")));
		jvmStatsList.AddChild("li", L10n("jvmVersion", "version", JavaSystem.GetProperty("java.vm.version")));
		jvmStatsList.AddChild("li", L10n("osName", "name", JavaSystem.GetProperty("os.name")));
		jvmStatsList.AddChild("li", L10n("osVersion", "version", JavaSystem.GetProperty("os.version")));
		jvmStatsList.AddChild("li", L10n("osArch", "arch", JavaSystem.GetProperty("os.arch")));
		if(advancedModeEnabled) {
			if(Rijndael.AesCtrProvider == null)
				jvmStatsList.AddChild("li", L10n("cryptoUsingBuiltin"));
			else
				jvmStatsList.AddChild("li", L10n("cryptoUsingJCA", "provider", Rijndael.GetProviderName()));
		}
	}
	
	private void DrawThreadPriorityStatsBox(HTMLNode node) {
		
		node.AddChild("div", "class", "infobox-header", L10n("threadsByPriority"));
		HTMLNode threadsInfoboxContent = node.AddChild("div", "class", "infobox-content");
		int[] activeThreadsByPriority = stats.GetActiveThreadsByPriority();
		int[] waitingThreadsByPriority = stats.GetWaitingThreadsByPriority();
		
		HTMLNode threadsByPriorityTable = threadsInfoboxContent.AddChild("table", "border", "0");
		HTMLNode row = threadsByPriorityTable.AddChild("tr");

		row.AddChild("th", L10n("priority"));
		row.AddChild("th", L10n("running"));
		row.AddChild("th", L10n("waiting"));
		
		for(int i=0; i<activeThreadsByPriority.Length; i++) {
			row = threadsByPriorityTable.AddChild("tr");
			row.AddChild("td", JavaString.ValueOf(i+1));
			row.AddChild("td", JavaString.ValueOf(activeThreadsByPriority[i]));
			row.AddChild("td", JavaString.ValueOf(waitingThreadsByPriority[i]));
		}
	}

	private void DrawOpennetStatsBox(HTMLNode box, OpennetManager om) {
		box.AddChild("div", "class", "infobox-header", L10n("opennetStats"));
		HTMLNode opennetStatsContent = box.AddChild("div", "class", "infobox-content");
		om.DrawOpennetStatsBox(opennetStatsContent);
	}
	
	private void DrawSeedStatsBox(HTMLNode box, OpennetManager om) {
		box.AddChild("div", "class", "infobox-header", L10n("seedStats"));
		HTMLNode opennetStatsContent = box.AddChild("div", "class", "infobox-content");
		om.DrawSeedStatsBox(opennetStatsContent);
	}

	private void DrawClientRequestersBox(HTMLNode box) {
		box.AddChild("div", "class", "infobox-header", L10n("clientRequesterObjects"));
		HTMLNode masterContent = box.AddChild("div", "class", "infobox-content");
		HTMLNode table = masterContent.AddChild("table");
		HTMLNode row = table.AddChild("tr");
		row.AddChild("th", "RequestClient");
		row.AddChild("th", L10n("clientRequesters.class"));
		row.AddChild("th", L10n("clientRequesters.age"));
		row.AddChild("th", L10n("clientRequesters.priorityClass"));
		row.AddChild("th", L10n("clientRequesters.realtimeFlag"));
		row.AddChild("th", L10n("clientRequesters.uri"));
		NumberFormat nf = NumberFormat.GetInstance();
		nf.SetMaximumFractionDigits(0);
		nf.SetMinimumIntegerDigits(2);
		ClientRequester[] requests = ClientRequester.GetAll();
		JavaArrays.Sort(requests, new Comparator_Anon2(this));
		long now = Java.CurrentTimeMillis();
		foreach (ClientRequester request in requests) {
			if(request.IsFinished() || request.IsCancelled())
				continue;
			row = table.AddChild("tr");
			IRequestClient client = request.GetClient();
			row.AddChild("td", client.ToString());
			try {
				string s = request.ToString();
				if(s.JIndexOf(':') > s.JIndexOf('@')) {
					s = s.JSubstring(0, s.JIndexOf(':'));
				}
				row.AddChild("td", s);
			} catch (Exception t) {
				// FIXME shouldn't happen...
				row.AddChild("td", "ERROR: "+request.GetType().ToString());
			}
			long diff = now - request.creationTime;
			StringBuilder sb = new StringBuilder();
			sb.Append(TimeUtil.FormatTime(diff, 2));
			row.AddChild("td", sb.ToString());
			row.AddChild("td", JavaString.ValueOf(request.GetPriorityClass()));
			row.AddChild("td", client==null ? "?" : JavaString.ValueOf(client.RealTimeFlag()));
			FreenetURI uri = request.GetURI(); // getURI() sometimes returns null, eg for ClientPutters
			row.AddChild("td", uri == null ? "null" : uri.ToString());
		}
	}

	private void DrawStoreSizeBox(HTMLNode storeSizeInfobox, double loc, long nodeUptimeSeconds) {
		storeSizeInfobox.AddChild("div", "class", "infobox-header", L10n("datastore"));
		HTMLNode storeSizeInfoboxContent = storeSizeInfobox.AddChild("div", "class", "infobox-content");

		HTMLNode scrollDiv = storeSizeInfoboxContent.AddChild("div", "style", "overflow:scr");

		HTMLNode storeSizeTable = scrollDiv.AddChild("table", "border", "0");
		HTMLNode row = storeSizeTable.AddChild("tr");

		//FIXME - Non-breaking space? "Stat-name"?
		row.AddChild("th", "");

		row.AddChild("th", L10n("keys"));
		row.AddChild("th", L10n("capacity"));
		row.AddChild("th", L10n("datasize"));
		row.AddChild("th", L10n("utilization"));
		row.AddChild("th", L10n("readRequests"));
		row.AddChild("th", L10n("successfulReads"));
		row.AddChild("th", L10n("successRate"));
		row.AddChild("th", L10n("writes"));
		row.AddChild("th", L10n("accessRate"));
		row.AddChild("th", L10n("writeRate"));
		row.AddChild("th", L10n("falsePos"));
		row.AddChild("th", L10n("avgLocation"));
		row.AddChild("th", L10n("avgSuccessLoc"));
		row.AddChild("th", L10n("furthestSuccess"));
		row.AddChild("th", L10n("avgDist"));
		row.AddChild("th", L10n("distanceStats"));


		IDictionary<DataStoreInstanceType, IDataStoreStats> storeStats = node.GetDataStoreStats();
		foreach (KeyValuePair<DataStoreInstanceType, IDataStoreStats> entry in storeStats) {
			DataStoreInstanceType instance = entry.GetKey();
			IDataStoreStats stats = entry.GetValue();
			
			StoreAccessStats sessionAccess = stats.GetSessionAccessStats();
			StoreAccessStats totalAccess;
			long totalUptimeSeconds = 0;
			try {
				totalAccess = stats.GetTotalAccessStats();
				// FIXME this is not necessarily the same as the datastore's uptime if we've switched.
				// Ideally we'd track uptime there too.
				totalUptimeSeconds = 
					node.GetClientCore().GetBandwidthStatsPutter().GetLatestUptimeData().totalUptime;
			} catch (StatsNotAvailableException e) {
				totalAccess = null;
			}
			
			row = storeSizeTable.AddChild("tr");
			row.AddChild("th", L10n(instance.store.Name()) + "\n" + " (" + L10n(instance.key.Name()) + ")");

			row.AddChild("td", thousandPoint.Format(stats.Keys()));
			row.AddChild("td", thousandPoint.Format(stats.Capacity()));
			row.AddChild("td", SizeUtil.FormatSize(stats.DataSize()));
			row.AddChild("td", fix3p1pct.Format(stats.Utilization()));
			row.AddChild("td", thousandPoint.Format(sessionAccess.ReadRequests()) +
					(totalAccess == null ? "" : (" ("+thousandPoint.Format(totalAccess.ReadRequests())+")")));
			row.AddChild("td", thousandPoint.Format(sessionAccess.SuccessfulReads()) +
					(totalAccess == null ? "" : (" ("+thousandPoint.Format(totalAccess.SuccessfulReads())+")")));
			try {
				string rate = fix1p4.Format(sessionAccess.SuccessRate()) + "%";
				if(totalAccess != null) {
					try {
						rate += " (" + fix1p4.Format(totalAccess.SuccessRate()) + "%)";
					} catch (StatsNotAvailableException e) {
						// Ignore
					}
				}
				row.AddChild("td", rate);
			} catch (StatsNotAvailableException e) {
				row.AddChild("td", "N/A");
			}
			row.AddChild("td", thousandPoint.Format(sessionAccess.Writes()) +
					(totalAccess == null ? "" : (" ("+thousandPoint.Format(totalAccess.Writes())+")")));
			string access = fix1p2.Format(sessionAccess.AccessRate(nodeUptimeSeconds)) + " /s";
			if(totalAccess != null)
				access += " (" + fix1p2.Format(totalAccess.AccessRate(totalUptimeSeconds)) + " /s)";
			row.AddChild("td", access);
			access = fix1p2.Format(sessionAccess.WriteRate(nodeUptimeSeconds)) + " /s";
			if(totalAccess != null)
				access += " (" + fix1p2.Format(totalAccess.WriteRate(totalUptimeSeconds)) + " /s)";
			row.AddChild("td", access);
			row.AddChild("td", thousandPoint.Format(sessionAccess.FalsePos()) +
					(totalAccess == null ? "" : (" ("+thousandPoint.Format(totalAccess.FalsePos())+")")));
			try {
				row.AddChild("td", fix1p4.Format(stats.AvgLocation()));
			} catch (StatsNotAvailableException e) {
				row.AddChild("td", "N/A");
			}

			try {
				row.AddChild("td", fix1p4.Format(stats.AvgSuccess()));
			} catch (StatsNotAvailableException e) {
				row.AddChild("td", "N/A");
			}

			try {
				row.AddChild("td", fix1p4.Format(stats.FurthestSuccess()));
			} catch (StatsNotAvailableException e) {
				row.AddChild("td", "N/A");
			}

			try {
				row.AddChild("td", fix1p4.Format(stats.AvgDist()));
			} catch (StatsNotAvailableException e) {
				row.AddChild("td", "N/A");
			}

			try {
				row.AddChild("td", fix3p1pct.Format(stats.DistanceStats()));
			} catch (StatsNotAvailableException e) {
				row.AddChild("td", "N/A");
			}
		}

	}

	private void DrawUnclaimedFIFOMessageCountsBox(HTMLNode unclaimedFIFOMessageCountsInfobox) {
		
		unclaimedFIFOMessageCountsInfobox.AddChild("div", "class", "infobox-header", "unclaimedFIFO Message Counts");
		HTMLNode unclaimedFIFOMessageCountsInfoboxContent = unclaimedFIFOMessageCountsInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode unclaimedFIFOMessageCountsList = unclaimedFIFOMessageCountsInfoboxContent.AddChild("ul");
		IDictionary<string, int> unclaimedFIFOMessageCountsMap = node.GetUSM().GetUnclaimedFIFOMessageCounts();
		STMessageCount[] unclaimedFIFOMessageCountsArray = new STMessageCount[unclaimedFIFOMessageCountsMap.Size()];
		int i = 0;
		int totalCount = 0;
		foreach (KeyValuePair<string, int> e in unclaimedFIFOMessageCountsMap) {
			string messageName = e.GetKey();
			int messageCount = e.GetValue();
			totalCount = totalCount + messageCount;
			unclaimedFIFOMessageCountsArray[i++] = new STMessageCount( messageName, messageCount );
		}
		JavaArrays.Sort(unclaimedFIFOMessageCountsArray, new Comparator_Anon3(this));
		foreach (STMessageCount messageCountItem in unclaimedFIFOMessageCountsArray) {
			int thisMessageCount = messageCountItem.messageCount;
			double thisMessagePercentOfTotal = ((double) thisMessageCount) / ((double) totalCount);
			unclaimedFIFOMessageCountsList.AddChild("li", "" + messageCountItem.messageName + ":\u00a0" + thisMessageCount + "\u00a0(" + fix3p1pct.Format(thisMessagePercentOfTotal) + ')');
		}
		unclaimedFIFOMessageCountsList.AddChild("li", "Unclaimed Messages Considered:\u00a0" + totalCount);
		
	}

	private void DrawSwapStatsBox(HTMLNode locationSwapInfobox, double location, long nodeUptimeSeconds, double swaps, double noSwaps) {
		
		locationSwapInfobox.AddChild("div", "class", "infobox-header", "Location swaps");
		int startedSwaps = node.GetStartedSwaps();
		int swapsRejectedAlreadyLocked = node.GetSwapsRejectedAlreadyLocked();
		int swapsRejectedNowhereToGo = node.GetSwapsRejectedNowhereToGo();
		int swapsRejectedRateLimit = node.GetSwapsRejectedRateLimit();
		int swapsRejectedRecognizedID = node.GetSwapsRejectedRecognizedID();
		double locChangeSession = node.GetLocationChangeSession();
		int averageSwapTime = node.GetAverageOutgoingSwapTime();
		long sendSwapInterval = node.GetSendSwapInterval();

		HTMLNode locationSwapInfoboxContent = locationSwapInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode locationSwapList = locationSwapInfoboxContent.AddChild("ul");
		locationSwapList.AddChild("li", "location:\u00a0" + location);
		if (swaps > 0.0) {
			locationSwapList.AddChild("li", "locChangeSession:\u00a0" + fix1p6sci.Format(locChangeSession));
			locationSwapList.AddChild("li", "locChangePerSwap:\u00a0" + fix1p6sci.Format(locChangeSession/swaps));
		}
		if ((swaps > 0.0) && (nodeUptimeSeconds >= 60)) {
			locationSwapList.AddChild("li", "locChangePerMinute:\u00a0" + fix1p6sci.Format(locChangeSession/(nodeUptimeSeconds/60.0)));
		}
		if ((swaps > 0.0) && (nodeUptimeSeconds >= 60)) {
			locationSwapList.AddChild("li", "swapsPerMinute:\u00a0" + fix1p6sci.Format(swaps/(nodeUptimeSeconds/60.0)));
		}
		if ((noSwaps > 0.0) && (nodeUptimeSeconds >= 60)) {
			locationSwapList.AddChild("li", "noSwapsPerMinute:\u00a0" + fix1p6sci.Format(noSwaps/(nodeUptimeSeconds/60.0)));
		}
		if ((swaps > 0.0) && (noSwaps > 0.0)) {
			locationSwapList.AddChild("li", "swapsPerNoSwaps:\u00a0" + fix1p6sci.Format(swaps/noSwaps));
		}
		if (swaps > 0.0) {
			locationSwapList.AddChild("li", "swaps:\u00a0" + (int)swaps);
		}
		if (noSwaps > 0.0) {
			locationSwapList.AddChild("li", "noSwaps:\u00a0" + (int)noSwaps);
		}
		if (startedSwaps > 0) {
			locationSwapList.AddChild("li", "startedSwaps:\u00a0" + startedSwaps);
		}
		if (swapsRejectedAlreadyLocked > 0) {
			locationSwapList.AddChild("li", "swapsRejectedAlreadyLocked:\u00a0" + swapsRejectedAlreadyLocked);
		}
		if (swapsRejectedNowhereToGo > 0) {
			locationSwapList.AddChild("li", "swapsRejectedNowhereToGo:\u00a0" + swapsRejectedNowhereToGo);
		}
		if (swapsRejectedRateLimit > 0) {
			locationSwapList.AddChild("li", "swapsRejectedRateLimit:\u00a0" + swapsRejectedRateLimit);
		}
		if (swapsRejectedRecognizedID > 0) {
			locationSwapList.AddChild("li", "swapsRejectedRecognizedID:\u00a0" + swapsRejectedRecognizedID);
		}
		locationSwapList.AddChild("li", "averageSwapTime:\u00a0" + TimeUtil.FormatTime(averageSwapTime, 2, true));
		locationSwapList.AddChild("li", "sendSwapInterval:\u00a0" + TimeUtil.FormatTime(sendSwapInterval, 2, true));
	}

	protected internal static void DrawPeerStatsBox(HTMLNode peerStatsInfobox, bool advancedModeEnabled, int numberOfConnected, 
			int numberOfRoutingBackedOff, int numberOfTooNew, int numberOfTooOld, int numberOfDisconnected, 
			int numberOfNeverConnected, int numberOfDisabled, int numberOfBursting, int numberOfListening, 
			int numberOfListenOnly, int numberOfSeedServers, int numberOfSeedClients, int numberOfRoutingDisabled, 
			int numberOfClockProblem, int numberOfConnError, int numberOfDisconnecting, int numberOfNoLoadStats, Freenet.Node.Node node) {
		
		peerStatsInfobox.AddChild("div", "class", "infobox-header", L10n("peerStatsTitle"));
		HTMLNode peerStatsContent = peerStatsInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode peerStatsList = peerStatsContent.AddChild("ul");
		if (numberOfConnected > 0) {
			HTMLNode peerStatsConnectedListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsConnectedListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_connected", L10nDark("connected"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("connectedShort"));
			peerStatsConnectedListItem.AddChild("span", ":\u00a0" + numberOfConnected);
		}
		if (numberOfRoutingBackedOff > 0) {
			HTMLNode peerStatsRoutingBackedOffListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsRoutingBackedOffListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_backed_off", L10nDark(advancedModeEnabled ? "backedOff" : "busy"), 
					"border-bottom: 1px dotted; cursor: help;" }, L10nDark((advancedModeEnabled ? "backedOff" : "busy")+"Short"));
			peerStatsRoutingBackedOffListItem.AddChild("span", ":\u00a0" + numberOfRoutingBackedOff);
		}
		if (numberOfTooNew > 0) {
			HTMLNode peerStatsTooNewListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsTooNewListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_too_new", L10nDark("tooNew"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("tooNewShort"));
			peerStatsTooNewListItem.AddChild("span", ":\u00a0" + numberOfTooNew);
		}
		if (numberOfTooOld > 0) {
			HTMLNode peerStatsTooOldListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsTooOldListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_too_old", L10nDark("tooOld"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("tooOldShort"));
			peerStatsTooOldListItem.AddChild("span", ":\u00a0" + numberOfTooOld);
		}
		if (numberOfDisconnected > 0) {
			HTMLNode peerStatsDisconnectedListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsDisconnectedListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_disconnected", L10nDark("notConnected"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("notConnectedShort"));
			peerStatsDisconnectedListItem.AddChild("span", ":\u00a0" + numberOfDisconnected);
		}
		if (numberOfNeverConnected > 0) {
			HTMLNode peerStatsNeverConnectedListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsNeverConnectedListItem.AddChild("span", new string[] { "class", "title", "style" },
					new string[] { "peer_never_connected", L10nDark("neverConnected"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("neverConnectedShort"));
			peerStatsNeverConnectedListItem.AddChild("span", ":\u00a0" + numberOfNeverConnected);
		}
		if (numberOfDisabled > 0) {
			HTMLNode peerStatsDisabledListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsDisabledListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_disabled", L10nDark("disabled"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("disabledShort"));
			peerStatsDisabledListItem.AddChild("span", ":\u00a0" + numberOfDisabled);
		}
		if (numberOfBursting > 0) {
			HTMLNode peerStatsBurstingListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsBurstingListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_bursting", L10nDark("bursting"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("burstingShort"));
			peerStatsBurstingListItem.AddChild("span", ":\u00a0" + numberOfBursting);
		}
		if (numberOfListening > 0) {
			HTMLNode peerStatsListeningListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsListeningListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_listening", L10nDark("listening"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("listeningShort"));
			peerStatsListeningListItem.AddChild("span", ":\u00a0" + numberOfListening);
		}
		if (numberOfListenOnly > 0) {
			HTMLNode peerStatsListenOnlyListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsListenOnlyListItem.AddChild("span", new string[] { "class", "title", "style" }, 
					new string[] { "peer_listen_only", L10nDark("listenOnly"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("listenOnlyShort"));
			peerStatsListenOnlyListItem.AddChild("span", ":\u00a0" + numberOfListenOnly);
		}
		if (numberOfClockProblem > 0) {
			HTMLNode peerStatsRoutingDisabledListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsRoutingDisabledListItem.AddChild("span", new string[] { "class", "title", "style" }, new string[] { "peer_clock_problem", L10nDark("clockProblem"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("clockProblemShort"));
			peerStatsRoutingDisabledListItem.AddChild("span", ":\u00a0" + numberOfClockProblem);
		}
		if (numberOfConnError > 0) {
			HTMLNode peerStatsRoutingDisabledListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsRoutingDisabledListItem.AddChild("span", new string[] { "class", "title", "style" }, new string[] { "peer_routing_disabled", L10nDark("connError"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("connErrorShort"));
			peerStatsRoutingDisabledListItem.AddChild("span", ":\u00a0" + numberOfClockProblem);
		}
		if (numberOfDisconnecting > 0) {
			HTMLNode peerStatsListenOnlyListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsListenOnlyListItem.AddChild("span", new string[] { "class", "title", "style" }, new string[] { "peer_disconnecting", L10nDark("disconnecting"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("disconnectingShort"));
			peerStatsListenOnlyListItem.AddChild("span", ":\u00a0" + numberOfDisconnecting);
		}
		if (numberOfSeedServers > 0) {
			HTMLNode peerStatsSeedServersListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsSeedServersListItem.AddChild("span", new string[] { "class", "title", "style" },
					new string[] { "peer_listening" /* FIXME */, L10nDark("seedServers"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("seedServersShort"));
			peerStatsSeedServersListItem.AddChild("span", ":\u00a0" + numberOfSeedServers);
		}
		if (numberOfSeedClients > 0) {
			HTMLNode peerStatsSeedClientsListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsSeedClientsListItem.AddChild("span", new string[] { "class", "title", "style" },
					new string[] { "peer_listening" /* FIXME */, L10nDark("seedClients"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("seedClientsShort"));
			peerStatsSeedClientsListItem.AddChild("span", ":\u00a0" + numberOfSeedClients);
		}
		if (numberOfRoutingDisabled > 0) {
			HTMLNode peerStatsRoutingDisabledListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsRoutingDisabledListItem.AddChild("span", new string[] { "class", "title", "style" }, new string[] { "peer_routing_disabled", L10nDark("routingDisabled"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("routingDisabledShort"));
			peerStatsRoutingDisabledListItem.AddChild("span", ":\u00a0" + numberOfRoutingDisabled);
		}
		if (numberOfNoLoadStats > 0) {
			HTMLNode peerStatsNoLoadStatsListItem = peerStatsList.AddChild("li").AddChild("span");
			peerStatsNoLoadStatsListItem.AddChild("span", new string[] { "class", "title", "style" }, new string[] { "peer_no_load_stats", L10nDark("noLoadStats"), "border-bottom: 1px dotted; cursor: help;" }, L10nDark("noLoadStatsShort"));
			peerStatsNoLoadStatsListItem.AddChild("span", ":\u00a0" + numberOfNoLoadStats);
		}
		OpennetManager om = node.GetOpennet();
		if(om != null) {
			peerStatsList.AddChild("li", L10n("maxTotalPeers")+": "+om.GetNumberOfConnectedPeersToAimIncludingDarknet());
			peerStatsList.AddChild("li", L10n("maxOpennetPeers")+": "+om.GetNumberOfConnectedPeersToAim());
		}
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("StatisticsToadlet."+key);
	}
	
	private static string L10nDark(string key) {
		return NodeL10n.GetBase().GetString("DarknetConnectionsToadlet."+key);
	}

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("StatisticsToadlet."+key, new string[] { pattern }, new string[] { value });
	}
	
	private static string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("StatisticsToadlet."+key, patterns, values);
	}
	
	private void DrawActivityBox(HTMLNode activityInfobox, bool advancedModeEnabled) {
		
		activityInfobox.AddChild("div", "class", "infobox-header", L10nDark("activityTitle"));
		HTMLNode activityInfoboxContent = activityInfobox.AddChild("div", "class", "infobox-content");
		
		HTMLNode activityList = DrawActivity(activityInfoboxContent, node);
		
		int numARKFetchers = node.GetNumARKFetchers();

		if (advancedModeEnabled && activityList != null) {
			if (numARKFetchers > 0)
				activityList.AddChild("li", "ARK\u00a0Fetch\u00a0Requests:\u00a0" + numARKFetchers);
			activityList.AddChild("li", "BackgroundFetcherByUSKSize:\u00a0" + node.GetClientCore().GetUskManager().GetBackgroundFetcherByUSKSize());
			activityList.AddChild("li", "temporaryBackgroundFetchersLRUSize:\u00a0" + node.GetClientCore().GetUskManager().GetTemporaryBackgroundFetchersLRU());
			activityList.AddChild("li", "outputBandwidthLiabilityUsage:\u00a0" + this.fix3p1pct.Format(node.GetNodeStats().GetBandwidthLiabilityUsage()));
		}
		
	}
	
	internal static void DrawBandwidth(HTMLNode activityList, Freenet.Node.Node node, long nodeUptimeSeconds, bool isAdvancedModeEnabled) {
		long[] total = node.GetCollector().GetTotalIO();
		if(total[0] == 0 || total[1] == 0)
			return;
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
			SubConfig nodeConfig = node.GetConfig().JGet("node");
			int outputBandwidthLimit = nodeConfig.GetInt("outputBandwidthLimit");
			int inputBandwidthLimit = nodeConfig.GetInt("inputBandwidthLimit");
			if(inputBandwidthLimit == -1) {
				inputBandwidthLimit = outputBandwidthLimit * 4;
			}
			activityList.AddChild("li", L10n("inputRate", new string[] { "rate", "max" }, new string[] { SizeUtil.FormatSize(input_rate, true), SizeUtil.FormatSize(inputBandwidthLimit, true) }));
			activityList.AddChild("li", L10n("outputRate", new string[] { "rate", "max" }, new string[] { SizeUtil.FormatSize(output_rate, true), SizeUtil.FormatSize(outputBandwidthLimit, true) }));
		}
		activityList.AddChild("li", L10n("totalInputSession", new string[] { "total", "rate" }, new string[] { SizeUtil.FormatSize(total[1], true), SizeUtil.FormatSize(total_input_rate, true) }));
		activityList.AddChild("li", L10n("totalOutputSession", new string[] { "total", "rate" }, new string[] { SizeUtil.FormatSize(total[0], true), SizeUtil.FormatSize(total_output_rate, true) } ));
		activityList.AddChild("li", L10n("payloadOutput", new string[] { "total", "rate", "percent" }, new string[] { SizeUtil.FormatSize(totalPayload, true), SizeUtil.FormatSize(total_payload_rate, true), JavaString.ValueOf(percent) } ));
		activityList.AddChild("li", L10n("totalInput", new string[] { "total" }, new string[] { SizeUtil.FormatSize(overall_total_in, true) }));
		activityList.AddChild("li", L10n("totalOutput", new string[] { "total" }, new string[] { SizeUtil.FormatSize(overall_total_out, true) } ));
		if(isAdvancedModeEnabled) {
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
			activityList.AddChild("li", L10n("requestOutput", new string[] { "chk", "ssk" }, new string[] { SizeUtil.FormatSize(totalBytesSentCHKRequests, true), SizeUtil.FormatSize(totalBytesSentSSKRequests, true) }));
			activityList.AddChild("li", L10n("insertOutput", new string[] { "chk", "ssk" }, new string[] { SizeUtil.FormatSize(totalBytesSentCHKInserts, true), SizeUtil.FormatSize(totalBytesSentSSKInserts, true) }));
			activityList.AddChild("li", L10n("offeredKeyOutput", new string[] { "total", "offered" }, new string[] { SizeUtil.FormatSize(totalBytesSentOfferedKeys, true), SizeUtil.FormatSize(totalBytesSendOffers, true) }));
			activityList.AddChild("li", L10n("swapOutput", "total", SizeUtil.FormatSize(totalBytesSentSwapOutput, true)));
			activityList.AddChild("li", L10n("authBytes", "total", SizeUtil.FormatSize(totalBytesSentAuth, true)));
			activityList.AddChild("li", L10n("ackOnlyBytes", "total", SizeUtil.FormatSize(totalBytesSentAckOnly, true)));
			activityList.AddChild("li", L10n("resendBytes", new string[] { "total", "percent" }, new string[] { SizeUtil.FormatSize(totalBytesSentResends, true), JavaString.ValueOf((100 * totalBytesSentResends) / Math.Max((int)1, total[0])) } ));
			activityList.AddChild("li", L10n("uomBytes", "total",  SizeUtil.FormatSize(totalBytesSentUOM, true)));
			activityList.AddChild("li", L10n("announceBytes", new string[] { "total", "payload" }, new string[] { SizeUtil.FormatSize(totalBytesSentAnnounce, true), SizeUtil.FormatSize(totalBytesSentAnnouncePayload, true) }));
			activityList.AddChild("li", L10n("adminBytes", new string[] { "routingStatus", "disconn", "initial", "changedIP" }, new string[] { SizeUtil.FormatSize(totalBytesSentRoutingStatus, true), SizeUtil.FormatSize(totalBytesSentDisconn, true), SizeUtil.FormatSize(totalBytesSentInitial, true), SizeUtil.FormatSize(totalBytesSentChangedIP, true) }));
			activityList.AddChild("li", L10n("debuggingBytes", new string[] { "netColoring", "ping", "probe", "routed" }, new string[] { SizeUtil.FormatSize(totalBytesSentNetworkColoring, true), SizeUtil.FormatSize(totalBytesSentPing, true), SizeUtil.FormatSize(totalBytesSentProbeRequest, true), SizeUtil.FormatSize(totalBytesSentRouted, true) } ));
			activityList.AddChild("li", L10n("nodeToNodeBytes", "total", SizeUtil.FormatSize(totalBytesSentNodeToNode, true)));
			activityList.AddChild("li", L10n("loadAllocationNoticesBytes", "total", SizeUtil.FormatSize(totalBytesSentAllocationNotices, true)));
			activityList.AddChild("li", L10n("foafBytes", "total", SizeUtil.FormatSize(totalBytesSentFOAF, true)));
			activityList.AddChild("li", L10n("unaccountedBytes", new string[] { "total", "percent" },
					new string[] { SizeUtil.FormatSize(totalBytesSentRemaining, true), JavaString.ValueOf((int)(totalBytesSentRemaining*100 / total[0])) }));
			double sentOverheadPerSecond = node.GetNodeStats().GetSentOverheadPerSecond();
			activityList.AddChild("li", L10n("totalOverhead", new string[] { "rate", "percent" }, 
					new string[] { SizeUtil.FormatSize((long)sentOverheadPerSecond), JavaString.ValueOf((int)((100 * sentOverheadPerSecond) / total_output_rate)) }));
		}
	}

	internal static HTMLNode DrawActivity(HTMLNode activityInfoboxContent, Freenet.Node.Node node) {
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
			activityInfoboxContent.AddChild("#", L10n("noRequests"));
			
			return null;
		} else {
			HTMLNode activityList = activityInfoboxContent.AddChild("ul");
			if (numCHKInserts > 0 || numSSKInserts > 0) {
				activityList.AddChild("li", NodeL10n.GetBase().GetString("StatisticsToadlet.activityInserts", 
						new string[] { "CHKhandlers", "SSKhandlers", "local" } , 
						new string[] { JavaString.ValueOf(numCHKInserts), JavaString.ValueOf(numSSKInserts), JavaString.ValueOf(numLocalCHKInserts)+"/" + JavaString.ValueOf(numLocalSSKInserts)}));
			}
			if (numCHKRequests > 0 || numSSKRequests > 0) {
				activityList.AddChild("li", NodeL10n.GetBase().GetString("StatisticsToadlet.activityRequests", 
						new string[] { "CHKhandlers", "SSKhandlers", "local" } , 
						new string[] { JavaString.ValueOf(numCHKRequests), JavaString.ValueOf(numSSKRequests), JavaString.ValueOf(numLocalCHKRequests)+"/" + JavaString.ValueOf(numLocalSSKRequests)}));
			}
			if (numTransferringRequests > 0 || numTransferringRequestHandlers > 0) {
				activityList.AddChild("li", NodeL10n.GetBase().GetString("StatisticsToadlet.transferringRequests", 
						new string[] { "senders", "receivers", "turtles" }, new string[] { JavaString.ValueOf(numTransferringRequests), JavaString.ValueOf(numTransferringRequestHandlers), "0"}));
			}
			if (numCHKOfferReplys > 0 || numSSKOfferReplys > 0) {
				activityList.AddChild("li", NodeL10n.GetBase().GetString("StatisticsToadlet.offerReplys", 
						new string[] { "chk", "ssk" }, new string[] { JavaString.ValueOf(numCHKOfferReplys), JavaString.ValueOf(numSSKOfferReplys) }));
			}
			activityList.AddChild("li", NodeL10n.GetBase().GetString("StatisticsToadlet.runningBlockTransfers", 
					new string[] { "sends", "receives" }, new string[] { JavaString.ValueOf(BlockTransmitter.GetRunningSends()), JavaString.ValueOf(BlockReceiver.GetRunningReceives()) }));
			return activityList;
		}
	}

	private void DrawOverviewBox(HTMLNode overviewInfobox, long nodeUptimeSeconds, long nodeUptimeTotal, long now, double swaps, double noSwaps) {
		
		overviewInfobox.AddChild("div", "class", "infobox-header", "Node status overview");
		HTMLNode overviewInfoboxContent = overviewInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode overviewList = overviewInfoboxContent.AddChild("ul");
		/* node status values */
		int bwlimitDelayTime = (int) stats.GetBwlimitDelayTime();
		int bwlimitDelayTimeBulk = (int) stats.GetBwlimitDelayTimeBulk();
		int bwlimitDelayTimeRT = (int) stats.GetBwlimitDelayTimeRT();
		int nodeAveragePingTime = (int) stats.GetNodeAveragePingTime();
		double numberOfRemotePeerLocationsSeenInSwaps = node.GetNumberOfRemotePeerLocationsSeenInSwaps();

		// Darknet
		int darknetSizeEstimateSession = stats.GetDarknetSizeEstimate(-1);
		int darknetSizeEstimate24h = 0;
		int darknetSizeEstimate48h = 0;
		if(nodeUptimeSeconds > TimeUnit.HOURS.ToSeconds(24)) {
			darknetSizeEstimate24h = stats.GetDarknetSizeEstimate(now - ((long)(24) * 3600000));
		}
		if(nodeUptimeSeconds > TimeUnit.HOURS.ToSeconds(48)) {
			darknetSizeEstimate48h = stats.GetDarknetSizeEstimate(now - ((long)(48) * 3600000));
		}
		// Opennet
		int opennetSizeEstimateSession = stats.GetOpennetSizeEstimate(-1);
		int opennetSizeEstimate24h = 0;
		int opennetSizeEstimate48h = 0;
		if (nodeUptimeSeconds > TimeUnit.HOURS.ToSeconds(24)) {
			opennetSizeEstimate24h = stats.GetOpennetSizeEstimate(now - ((long)(24) * 3600000));
		}
		if (nodeUptimeSeconds > TimeUnit.HOURS.ToSeconds(48)) {
			opennetSizeEstimate48h = stats.GetOpennetSizeEstimate(now - ((long)(48) * 3600000));
		}
		
		double routingMissDistanceLocal =  stats.routingMissDistanceLocal.CurrentValue();
		double routingMissDistanceRemote =  stats.routingMissDistanceRemote.CurrentValue();
		double routingMissDistanceOverall =  stats.routingMissDistanceOverall.CurrentValue();
		double routingMissDistanceBulk =  stats.routingMissDistanceBulk.CurrentValue();
		double routingMissDistanceRT =  stats.routingMissDistanceRT.CurrentValue();
		double backedOffPercent =  stats.backedOffPercent.CurrentValue();
		overviewList.AddChild("li", "bwlimitDelayTime:\u00a0" + bwlimitDelayTime + "ms");
		overviewList.AddChild("li", "bwlimitDelayTimeBulk:\u00a0" + bwlimitDelayTimeBulk + "ms");
		overviewList.AddChild("li", "bwlimitDelayTimeRT:\u00a0" + bwlimitDelayTimeRT + "ms");
		overviewList.AddChild("li", "nodeAveragePingTime:\u00a0" + nodeAveragePingTime + "ms");
		overviewList.AddChild("li", "darknetSizeEstimateSession:\u00a0" + darknetSizeEstimateSession + "\u00a0nodes");
		if(nodeUptimeSeconds > TimeUnit.DAYS.ToSeconds(1)) {
			overviewList.AddChild("li", "darknetSizeEstimate24h:\u00a0" + darknetSizeEstimate24h + "\u00a0nodes");
		}
		if(nodeUptimeSeconds > TimeUnit.DAYS.ToSeconds(2)) {
			overviewList.AddChild("li", "darknetSizeEstimate48h:\u00a0" + darknetSizeEstimate48h + "\u00a0nodes");
		}
		overviewList.AddChild("li", "opennetSizeEstimateSession:\u00a0" + opennetSizeEstimateSession + "\u00a0nodes");
		if (nodeUptimeSeconds > TimeUnit.DAYS.ToSeconds(1)) {
			overviewList.AddChild("li", "opennetSizeEstimate24h:\u00a0" + opennetSizeEstimate24h + "\u00a0nodes");
		}
		if (nodeUptimeSeconds > TimeUnit.DAYS.ToSeconds(2)) {
			overviewList.AddChild("li", "opennetSizeEstimate48h:\u00a0" + opennetSizeEstimate48h + "\u00a0nodes");
		}
		if ((numberOfRemotePeerLocationsSeenInSwaps > 0.0) && ((swaps > 0.0) || (noSwaps > 0.0))) {
			overviewList.AddChild("li", "avrConnPeersPerNode:\u00a0" + fix6p6.Format(numberOfRemotePeerLocationsSeenInSwaps/(swaps+noSwaps)) + "\u00a0peers");
		}
		overviewList.AddChild("li", "nodeUptimeSession:\u00a0" + TimeUtil.FormatTime(MILLISECONDS.Convert(nodeUptimeSeconds, SECONDS)));
		overviewList.AddChild("li", "nodeUptimeTotal:\u00a0" + TimeUtil.FormatTime(nodeUptimeTotal));
		overviewList.AddChild("li", "routingMissDistanceLocal:\u00a0" + fix1p4.Format(routingMissDistanceLocal));
		overviewList.AddChild("li", "routingMissDistanceRemote:\u00a0" + fix1p4.Format(routingMissDistanceRemote));
		overviewList.AddChild("li", "routingMissDistanceOverall:\u00a0" + fix1p4.Format(routingMissDistanceOverall));
		overviewList.AddChild("li", "routingMissDistanceBulk:\u00a0" + fix1p4.Format(routingMissDistanceBulk));
		overviewList.AddChild("li", "routingMissDistanceRT:\u00a0" + fix1p4.Format(routingMissDistanceRT));
		overviewList.AddChild("li", "backedOffPercent:\u00a0" + fix3p1pct.Format(backedOffPercent));
		overviewList.AddChild("li", "pInstantReject:\u00a0" + fix3p1pct.Format(stats.PRejectIncomingInstantly()));
		overviewList.AddChild("li", "pInstantRejectRequestBulk:\u00a0" + fix3p1pct.Format(stats.PRejectIncomingInstantlyCHKRequestBulk())+" (CHK) "+fix3p1pct.Format(stats.PRejectIncomingInstantlySSKRequestBulk())+" (SSK)");
		overviewList.AddChild("li", "pInstantRejectInsertBulk:\u00a0" + fix3p1pct.Format(stats.PRejectIncomingInstantlyCHKInsertBulk())+" (CHK) "+fix3p1pct.Format(stats.PRejectIncomingInstantlySSKInsertBulk())+" (SSK)");
		overviewList.AddChild("li", "pInstantRejectRequestRT:\u00a0" + fix3p1pct.Format(stats.PRejectIncomingInstantlyCHKRequestRT())+" (CHK) "+fix3p1pct.Format(stats.PRejectIncomingInstantlySSKRequestRT())+" (SSK)");
		overviewList.AddChild("li", "pInstantRejectInsertRT:\u00a0" + fix3p1pct.Format(stats.PRejectIncomingInstantlyCHKInsertRT())+" (CHK) "+fix3p1pct.Format(stats.PRejectIncomingInstantlySSKInsertRT())+" (SSK)");
		overviewList.AddChild("li", "unclaimedFIFOSize:\u00a0" + node.GetUnclaimedFIFOSize());
		overviewList.AddChild("li", "RAMBucketPoolSize:\u00a0" + SizeUtil.FormatSize(core.GetTempBucketFactory().GetRamUsed())+ " / "+ SizeUtil.FormatSize(core.GetTempBucketFactory().GetMaxRamUsed()));
		overviewList.AddChild("li", "uptimeAverage:\u00a0" + fix3p1pct.Format(node.GetUptimeEstimator().GetUptime()));
		
		long[] decoded = IncomingPacketFilterImpl.GetDecodedPackets();
		if(decoded != null) {
			overviewList.AddChild("li", "packetsDecoded:\u00a0"+fix3p1pct.Format(((double)decoded[0])/((double)decoded[1]))+"\u00a0("+decoded[1]+")");
		}
		
	}

	private void DrawBandwidthBox(HTMLNode bandwidthInfobox, long nodeUptimeSeconds, bool isAdvancedModeEnabled) {
		
		bandwidthInfobox.AddChild("div", "class", "infobox-header", L10n("bandwidthTitle"));
		HTMLNode bandwidthInfoboxContent = bandwidthInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode bandwidthList = bandwidthInfoboxContent.AddChild("ul");
		DrawBandwidth(bandwidthList, node, nodeUptimeSeconds, isAdvancedModeEnabled);
		
	}

	// FIXME this should probably be moved to nodestats so it can be used by FCP??? would have to make ThreadBunch public :<
	private void GetThreadNames(HTMLNode threadUsageList) {
		IThreadView[] threads = stats.GetThreads();

		OrderedDictionary<string, ThreadBunch> map = new OrderedDictionary<string, ThreadBunch>();
		int totalCount = 0;
		foreach (IThreadView thread in threads) {
			if(thread == null) break;
			string name = NativeThread.NormalizeName(thread.GetName());
			ThreadBunch bunch = map.JGet(name);
			if(bunch != null) {
				bunch.count++;
			} else {
				map.JPut(name, new ThreadBunch(name, 1));
			}
			totalCount++;
		}
		ThreadBunch[] bunches = map.Values.JToArray<ThreadBunch>();
		JavaArrays.Sort(bunches, new Comparator_Anon4(this));
		double thisThreadPercentOfTotal;
		foreach (ThreadBunch bunch in bunches) {
			thisThreadPercentOfTotal = ((double) bunch.count) / ((double) totalCount);
			threadUsageList.AddChild("li", "" + bunch.name + ":\u00a0" + JavaString.ValueOf(bunch.count) + "\u00a0(" + fix3p1pct.Format(thisThreadPercentOfTotal) + ')');
		}
	}

	public partial class ThreadBunch {
		public ThreadBunch(string name2, int i) {
			this.name = name2;
			this.count = i;
		}
		internal string name;
		internal int count;
	}

	private const int PEER_CIRCLE_RADIUS = 100;
	private const int PEER_CIRCLE_INNER_RADIUS = 60;
	private const int PEER_CIRCLE_ADDITIONAL_FREE_SPACE = 10;
	private static readonly long MAX_CIRCLE_AGE_THRESHOLD = ((long)(24) * 3600000);
	private const int HISTOGRAM_LENGTH = 10;
	
	private int SimpleHistogramDivisor(int[] a) {
		int max = 1;
		for (int i = 0; i < a.Length; i++) {
			if (a[i] > max) max = a[i];
		}
		return max;
	}
	
	private int CombinedHistogramDivisor(int[] a, int[] b) {
		int max = 1;
		for (int i = 0; i < a.Length; i++) {
			if (a[i] + b[i] > max) max = a[i] + b[i];
		}
		return max;
	}

	private void AddNodeCircle (HTMLNode circleTable, double myLocation) {
		int[] histogram = new int[HISTOGRAM_LENGTH];
		for (int i = 0; i < HISTOGRAM_LENGTH; i++) {
			histogram[i] = 0;
		}
		HTMLNode nodeCircleTableRow = circleTable.AddChild("tr");
		HTMLNode nodeHistogramLegendTableRow = circleTable.AddChild("tr");
		HTMLNode nodeHistogramGraphTableRow = circleTable.AddChild("tr");
		HTMLNode nodeCircleTableCell = nodeCircleTableRow.AddChild("td", new string[] { "class", "colspan" }, new string[] {"first", "10"});
		HTMLNode nodeHistogramLegendCell;
		HTMLNode nodeHistogramGraphCell;
		HTMLNode nodeCircleInfoboxContent = nodeCircleTableCell.AddChild("div", new string[] { "style", "class" }, new string[] {"position: relative; height: " + ((PEER_CIRCLE_RADIUS + PEER_CIRCLE_ADDITIONAL_FREE_SPACE) * 2) + "px; width: " + ((PEER_CIRCLE_RADIUS + PEER_CIRCLE_ADDITIONAL_FREE_SPACE) * 2) + "px", "peercircle" });
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0, false, 1.0),	 "mark" }, "|");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.125, false, 1.0), "mark" }, "+");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.25, false, 1.0),  "mark" }, "--");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.375, false, 1.0), "mark" }, "+");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.5, false, 1.0),   "mark" }, "|");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.625, false, 1.0), "mark" }, "+");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.75, false, 1.0),  "mark" }, "--");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.875, false, 1.0), "mark" }, "+");
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { "position: absolute; top: " + PEER_CIRCLE_RADIUS + "px; left: " + (PEER_CIRCLE_RADIUS + PEER_CIRCLE_ADDITIONAL_FREE_SPACE) + "px", "mark" }, "+");
		object[] knownLocsCopy = stats.GetKnownLocations(-1);
		Double[] locations = (Double[])knownLocsCopy[0];
		long[] timestamps = (long[])knownLocsCopy[1];
		Double location;
		long locationTime;
		double strength = 1.0;
		long now = Java.CurrentTimeMillis();
		long age = 1;
		int histogramIndex;
		for(int i=0; i<locations.Length; i++){
			location = locations[i];
			locationTime = timestamps[i];
			age = now - locationTime;
			if( age > MAX_CIRCLE_AGE_THRESHOLD ) {
				age = MAX_CIRCLE_AGE_THRESHOLD;
			}
			strength = 1 - ((double) age / MAX_CIRCLE_AGE_THRESHOLD );
			histogramIndex = (int) (Math.Floor(location * HISTOGRAM_LENGTH));
			histogram[histogramIndex]++;
			
			nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(location, false, strength), "connected" }, "x");
		}
		nodeCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(myLocation, true, 1.0), "me" }, "x");
		//
		int histogramDiv = SimpleHistogramDivisor(histogram); // Prevent division by 0 on empty histograms.
		double histogramPercent;
		for (int i = 0; i < HISTOGRAM_LENGTH; i++) {
			nodeHistogramLegendCell = nodeHistogramLegendTableRow.AddChild("td");
			nodeHistogramGraphCell = nodeHistogramGraphTableRow.AddChild("td", "style", "height: 100px;");
			nodeHistogramLegendCell.AddChild("div", "class", "histogramLabel").AddChild("#", fix1p1.Format(((double) i) / HISTOGRAM_LENGTH ));
			histogramPercent = (double)histogram[i] / histogramDiv;
			
			// Don't use HTMLNode here to speed things up
			nodeHistogramGraphCell.AddChild("%", "<div class=\"histogramConnected\" style=\"height: " + fix3pctUS.Format(histogramPercent) + "; width: 100%;\">\u00a0</div>");
		}
	}
	
	private void AddSpecialisation(HTMLNode table, double peerLocation, int[] incomingRequestLocation) {
		HTMLNode nodeHistogramLegendTableRow = table.AddChild("tr");
		HTMLNode nodeHistogramGraphTableRow = table.AddChild("tr");
		int myIndex = (int)(peerLocation * incomingRequestLocation.Length);
		int histogramDiv = SimpleHistogramDivisor(incomingRequestLocation);
		for (int i = 0; i<incomingRequestLocation.Length; i++) {
			HTMLNode nodeHistogramLegendCell = nodeHistogramLegendTableRow.AddChild("td");
			HTMLNode nodeHistogramGraphCell = nodeHistogramGraphTableRow.AddChild("td", "style", "height: 100px;");
			HTMLNode nodeHistogramGraphCell2 = nodeHistogramLegendCell.AddChild("div", "class", "histogramLabel");
			if(i == myIndex)
				 nodeHistogramGraphCell2 = nodeHistogramGraphCell2.AddChild("span", "class", "me");
			nodeHistogramGraphCell2.AddChild("#", fix1p1.Format(((double) i) / incomingRequestLocation.Length ));
			nodeHistogramGraphCell.AddChild("div", new string[] { "class", "style" }, new string[] { "histogramConnected", "height: " + fix3pctUS.Format(((double)incomingRequestLocation[i]) / histogramDiv) + "; width: 100%;" }, "\u00a0");
		}
	}
	
	private void AddCombinedSpecialisation(HTMLNode table, double peerLocation, int[] locallyOriginatingRequests, int[] remotelyOriginatingRequests) {
		; // Assert(locallyOriginatingRequests.Length == remotelyOriginatingRequests.Length)
		HTMLNode nodeHistogramLegendTableRow = table.AddChild("tr");
		HTMLNode nodeHistogramGraphTableRow = table.AddChild("tr");
		int myIndex = (int)(peerLocation * locallyOriginatingRequests.Length);
		int histogramDiv = CombinedHistogramDivisor(locallyOriginatingRequests, remotelyOriginatingRequests);
		for (int i = 0; i<locallyOriginatingRequests.Length; i++) {
			HTMLNode nodeHistogramLegendCell = nodeHistogramLegendTableRow.AddChild("td");
			HTMLNode nodeHistogramGraphCell = nodeHistogramGraphTableRow.AddChild("td", "style", "height: 100px;");
			HTMLNode nodeHistogramGraphCell2 = nodeHistogramLegendCell.AddChild("div", "class", "histogramLabel");
			if(i == myIndex)
				 nodeHistogramGraphCell2 = nodeHistogramGraphCell2.AddChild("span", "class", "me");
			nodeHistogramGraphCell2.AddChild("#", fix1p1.Format(((double) i) / locallyOriginatingRequests.Length ));
			nodeHistogramGraphCell.AddChild("div",
				new string[] { "class", "style" },
				new string[] { "histogramConnected", "height: " +
					fix3pctUS.Format(((double)locallyOriginatingRequests[i]) / histogramDiv) +
					"; width: 100%;" },
				"\u00a0");
			nodeHistogramGraphCell.AddChild("div",
				new string[] { "class", "style" },
				new string[] { "histogramDisconnected", "height: " +
					fix3pctUS.Format(((double)remotelyOriginatingRequests[i]) / histogramDiv) +
					"; width: 100%;" },
				"\u00a0");
		}
	}

	private void AddFOAFLinkLengthHistogram(HTMLNode circleTable, PeerNodeStatus[] peerNodeStatuses) {
		int[] peersLinkHistogram = new int[HISTOGRAM_LENGTH];
		
		HTMLNode peerHistogramLegendTableRow = circleTable.AddChild("tr");
		HTMLNode peerHistogramGraphTableRow = circleTable.AddChild("tr");
		HTMLNode peerHistogramLegendCell;
		HTMLNode peerHistogramGraphCell;

		int peersLinkCount = 0;
		foreach (PeerNodeStatus pns in peerNodeStatuses) {
			if (!pns.IsSearchable()) continue;
			if (!pns.IsRoutable()) continue;

			double peerLoc = pns.GetLocation();
			if (!Location.IsValid(peerLoc)) continue;

			double[] foafLocs = pns.GetPeersLocation();
			if (foafLocs == null) continue;
			
			foreach (double foafLoc in foafLocs) {
				if (!Location.IsValid(foafLoc)) continue;
				
				int idx = (int)Math.Floor(Location.Distance(peerLoc, foafLoc) * HISTOGRAM_LENGTH / 0.5);
				peersLinkHistogram[idx]++;
				peersLinkCount++;
			}
		}
		
		double cumulativeFraction = 0;
		for (int i = 0; i < HISTOGRAM_LENGTH; i++) {
			peerHistogramLegendCell = peerHistogramLegendTableRow.AddChild("td");
			peerHistogramGraphCell = peerHistogramGraphTableRow.AddChild("td", "style", "height: 100px;");
			peerHistogramLegendCell.AddChild("div", "class", "histogramLabel").AddChild("#", fix1p2.Format(((double)i) / HISTOGRAM_LENGTH * 0.5));
			if (peersLinkCount == 0) continue;

			double histogramFraction = ((double)peersLinkHistogram[i]) / peersLinkCount;
			peerHistogramGraphCell.AddChild("div", new string[] { "class", "style" }, new string[] { "histogramConnected", "height: " + fix3pctUS.Format(histogramFraction) + "; width: 100%;" }, "\u00a0");
			peerHistogramGraphCell.AddChild("div", new string[] { "class", "style" }, new string[] { "histogramDisconnected", "height: " + fix3pctUS.Format(cumulativeFraction) + "; width: 100%;" }, "\u00a0");
			cumulativeFraction += histogramFraction;
		}
	}

	private void AddPeerCircle (HTMLNode circleTable, PeerNodeStatus[] peerNodeStatuses, double myLocation) {
		int[] histogramConnected = new int[HISTOGRAM_LENGTH];
		int[] histogramDisconnected = new int[HISTOGRAM_LENGTH];
		for (int i = 0; i < HISTOGRAM_LENGTH; i++) {
			histogramConnected[i] = 0;
			histogramDisconnected[i] = 0;
		}
		HTMLNode peerCircleTableRow = circleTable.AddChild("tr");
		HTMLNode peerHistogramLegendTableRow = circleTable.AddChild("tr");
		HTMLNode peerHistogramGraphTableRow = circleTable.AddChild("tr");
		HTMLNode peerCircleTableCell = peerCircleTableRow.AddChild("td", new string[] { "class", "colspan" }, new string[] {"first", "10"});
		HTMLNode peerHistogramLegendCell;
		HTMLNode peerHistogramGraphCell;
		HTMLNode peerCircleInfoboxContent = peerCircleTableCell.AddChild("div", new string[] { "style", "class" }, new string[] {"position: relative; height: " + ((PEER_CIRCLE_RADIUS + PEER_CIRCLE_ADDITIONAL_FREE_SPACE) * 2) + "px; width: " + ((PEER_CIRCLE_RADIUS + PEER_CIRCLE_ADDITIONAL_FREE_SPACE) * 2) + "px", "peercircle" });
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0, false, 1.0),	 "mark" }, "|");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.125, false, 1.0), "mark" }, "+");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.25, false, 1.0),  "mark" }, "--");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.375, false, 1.0), "mark" }, "+");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.5, false, 1.0),   "mark" }, "|");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.625, false, 1.0), "mark" }, "+");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.75, false, 1.0),  "mark" }, "--");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(0.875, false, 1.0), "mark" }, "+");
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { "position: absolute; top: " + PEER_CIRCLE_RADIUS + "px; left: " + (PEER_CIRCLE_RADIUS + PEER_CIRCLE_ADDITIONAL_FREE_SPACE) + "px", "mark" }, "+");

		PeerNodeStatus peerNodeStatus;
		double peerLocation;
		int histogramIndex;
		int peerCount = peerNodeStatuses.Length;
		for (int peerIndex = 0; peerIndex < peerCount; peerIndex++) {
			peerNodeStatus = peerNodeStatuses[peerIndex];
			peerLocation = peerNodeStatus.GetLocation();
			if(!peerNodeStatus.IsSearchable()) continue;
			if (!Location.IsValid(peerLocation)) continue;
			double[] foafLocations=peerNodeStatus.GetPeersLocation();
			if (foafLocations!=null && peerNodeStatus.IsRoutable()) {
				foreach (double foafLocation in foafLocations) {
					//one grey dot for each "Friend-of-a-friend"
					peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(foafLocation, false, 0.9), "disconnected" }, ".");
				}
			}
			histogramIndex = (int)(peerLocation * HISTOGRAM_LENGTH);
			histogramIndex %= HISTOGRAM_LENGTH; // Map (unlikely) location 1.0 to 0.0
			if (peerNodeStatus.IsConnected()) {
				histogramConnected[histogramIndex]++;
			} else {
				histogramDisconnected[histogramIndex]++;
			}
			peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(peerLocation, false, (1.0 - peerNodeStatus.GetPReject())), ((peerNodeStatus.IsConnected())?"connected":"disconnected") }, ((peerNodeStatus.IsOpennet())?"o":"x"));
		}
		peerCircleInfoboxContent.AddChild("span", new string[] { "style", "class" }, new string[] { GeneratePeerCircleStyleString(myLocation, true, 1.0), "me" }, "x");
		//
		int histogramDiv = CombinedHistogramDivisor(histogramConnected, histogramDisconnected);
		double histogramPercent;
		for (int i = 0; i < HISTOGRAM_LENGTH; i++) {
			peerHistogramLegendCell = peerHistogramLegendTableRow.AddChild("td");
			peerHistogramGraphCell = peerHistogramGraphTableRow.AddChild("td", "style", "height: 100px;");
			peerHistogramLegendCell.AddChild("div", "class", "histogramLabel").AddChild("#", fix1p1.Format(((double) i) / HISTOGRAM_LENGTH));
			//
			histogramPercent = ((double) histogramConnected[ i ] ) / histogramDiv;
			peerHistogramGraphCell.AddChild("div", new string[] { "class", "style" }, new string[] { "histogramConnected", "height: " + fix3pctUS.Format(histogramPercent) + "; width: 100%;" }, "\u00a0");
			//
			histogramPercent = ((double) histogramDisconnected[ i ] ) / histogramDiv;
			peerHistogramGraphCell.AddChild("div", new string[] { "class", "style" }, new string[] { "histogramDisconnected", "height: " + fix3pctUS.Format(histogramPercent) + "; width: 100%;" }, "\u00a0");
		}
	}

	private string GeneratePeerCircleStyleString (double peerLocation, bool offsetMe, double strength) {
		peerLocation *= Math.PI * 2;
		//
		int offset = 0;
		if( offsetMe ) {
			// Make our own peer stand out from the crowd better so we can see it easier
			offset = -10;
		} else {
			offset = (int) (PEER_CIRCLE_INNER_RADIUS * (1.0 - strength));
		}
		double x = PEER_CIRCLE_ADDITIONAL_FREE_SPACE + PEER_CIRCLE_RADIUS + Math.Sin(peerLocation) * (PEER_CIRCLE_RADIUS - offset);
		double y = PEER_CIRCLE_RADIUS - Math.Cos(peerLocation) * (PEER_CIRCLE_RADIUS - offset);  // no PEER_CIRCLE_ADDITIONAL_FREE_SPACE for y-disposition
		//
		return "position: absolute; top: " + fix3p1US.Format(y) + "px; left: " + fix3p1US.Format(x) + "px";
	}

	public override string Path() {
		return "/stats/";
	}

	public partial class Comparator_Anon1 : IComparer<PeerNodeStatus> {
	internal StatisticsToadlet outer;

		internal Comparator_Anon1(StatisticsToadlet outer) : base() { this.outer = outer; }

			public virtual int Compare(PeerNodeStatus firstNode, PeerNodeStatus secondNode) {
				int statusDifference = firstNode.GetStatusValue() - secondNode.GetStatusValue();
				if (statusDifference != 0) {
					return statusDifference;
				}
				return 0;
			}
		
	}

	public partial class Comparator_Anon2 : IComparer<ClientRequester> {
	internal StatisticsToadlet outer;

		internal Comparator_Anon2(StatisticsToadlet outer) : base() { this.outer = outer; }

				public virtual int Compare(ClientRequester a, ClientRequester b) {
					return -JavaNum.Signum(a.creationTime - b.creationTime);
				}
			
	}

	public partial class Comparator_Anon3 : IComparer<STMessageCount> {
	internal StatisticsToadlet outer;

		internal Comparator_Anon3(StatisticsToadlet outer) : base() { this.outer = outer; }

			public virtual int Compare(STMessageCount firstCount, STMessageCount secondCount) {
				return secondCount.messageCount - firstCount.messageCount;  // sort in descending order
			}
		
	}

	public partial class Comparator_Anon4 : IComparer<ThreadBunch> {
	internal StatisticsToadlet outer;

		internal Comparator_Anon4(StatisticsToadlet outer) : base() { this.outer = outer; }

			public virtual int Compare(ThreadBunch b0, ThreadBunch b1) {
				if(b0.count > b1.count) return -1;
				if(b0.count < b1.count) return 1;
				return b0.name.JCompareTo(b1.name);
			}

		
	}
}
