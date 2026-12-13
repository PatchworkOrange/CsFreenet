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
using Country = Freenet.Clients.Http.Geoip.IPConverter.Country;
using FRIEND_VISIBILITY = Freenet.Node.DarknetPeerNode.FRIEND_VISIBILITY;
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
using IncomingLoadSummaryStats = Freenet.Node.PeerNode.IncomingLoadSummaryStats;
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/** Base class for DarknetConnectionsToadlet and OpennetConnectionsToadlet */
public abstract partial class ConnectionsToadlet : Toadlet {
	public partial class ComparatorByStatus : IComparer<PeerNodeStatus> {
	internal ConnectionsToadlet outer;
		
		protected internal readonly string sortBy;
		protected internal readonly bool reversed;
		
		internal ComparatorByStatus(ConnectionsToadlet outer, string sortBy, bool reversed) { this.outer = outer;
			this.sortBy = sortBy;
			this.reversed = reversed;
		}
		
		public virtual int Compare(PeerNodeStatus firstNode, PeerNodeStatus secondNode) {
			int result = 0;
			bool isSet = true;
			
			if(sortBy != null){
				result = CustomCompare(firstNode, secondNode, sortBy);
				isSet = (result != 0);
				
			}else
				isSet=false;
			
			if(!isSet){
				int statusDifference = firstNode.GetStatusValue() - secondNode.GetStatusValue();
				if (statusDifference != 0) 
					result = (statusDifference < 0 ? -1 : 1);
				else
					result = LastResortCompare(firstNode, secondNode);
			}

			if(result == 0){
				return 0;
			}else if(reversed){
				outer.isReversed = true;
				return result > 0 ? -1 : 1;
			}else{
				outer.isReversed = false;
				return result < 0 ? -1 : 1;
			}
		}
		
		// xor: check why we do not just return the result of (long1-long2)
		// j16sdiz: (Long.MAX_VALUE - (-1) ) would overflow and become negative
		internal virtual int CompareLongs(long long1, long long2) {
			int diff = JavaNum.Compare(long1, long2);
			if(diff == 0)
				return 0;
			else
				return (diff > 0 ? 1 : -1);
		}
		
		internal virtual int CompareInts(int int1, int int2) {
			int diff = JavaNum.Compare(int1, int2);
			if(diff == 0)
				return 0;
			else
				return (diff > 0 ? 1 : -1);
		}

		protected internal virtual int CustomCompare(PeerNodeStatus firstNode, PeerNodeStatus secondNode, string sortBy2) {
			switch (sortBy) {
				case "address":
					return firstNode.GetPeerAddress().CompareToIgnoreCase(secondNode.GetPeerAddress());
				case "location":
					return CompareLocations(firstNode, secondNode);
				case "version":
					return Version.GetArbitraryBuildNumber(firstNode.GetVersion(), -1) - Version.GetArbitraryBuildNumber(secondNode.GetVersion(), -1);
				case "backoffRT":
					return JavaNum.Compare(firstNode.GetBackedOffPercent(true), secondNode.GetBackedOffPercent(true));
				case "backoffBulk":
					return JavaNum.Compare(firstNode.GetBackedOffPercent(false), secondNode.GetBackedOffPercent(false));
				case "overload_p":
					return JavaNum.Compare(firstNode.GetPReject(), secondNode.GetPReject());
				case "idle":
					return CompareLongs(firstNode.GetTimeLastConnectionCompleted(), secondNode.GetTimeLastConnectionCompleted());
				case "time_routable":
					return JavaNum.Compare(firstNode.GetPercentTimeRoutableConnection(), secondNode.GetPercentTimeRoutableConnection());
				case "total_traffic": {
					long total1 = firstNode.GetTotalInputBytes() + firstNode.GetTotalOutputBytes();
					long total2 = secondNode.GetTotalInputBytes() + secondNode.GetTotalOutputBytes();
					return CompareLongs(total1, total2);
				}
				case "total_traffic_since_startup": {
					long total1 = firstNode.GetTotalInputSinceStartup() + firstNode.GetTotalOutputSinceStartup();
					long total2 = secondNode.GetTotalInputSinceStartup() + secondNode.GetTotalOutputSinceStartup();
					return CompareLongs(total1, total2);
				}
				case "selection_percentage":
					return JavaNum.Compare(firstNode.GetSelectionRate(), secondNode.GetSelectionRate());
				case "time_delta":
					return CompareLongs(firstNode.GetClockDelta(), secondNode.GetClockDelta());
				case "uptime":
					return CompareInts(firstNode.GetReportedUptimePercentage(), secondNode.GetReportedUptimePercentage());
				default:
					return 0;
			}
		}

		internal virtual int CompareLocations(PeerNodeStatus firstNode, PeerNodeStatus secondNode) {
			double diff = firstNode.GetLocation() - secondNode.GetLocation(); // Can occasionally be the same, and we must have a consistent sort order
			if(double.Epsilon*2 > Math.Abs(diff)) return 0;
			return diff > 0 ? 1 : -1;
		}

		/** Default comparison, after taking into account status */
		protected internal virtual int LastResortCompare(PeerNodeStatus firstNode, PeerNodeStatus secondNode) {
			return CompareLocations(firstNode, secondNode);
		}
	}

	protected internal readonly Freenet.Node.Node node;
	protected internal readonly NodeClientCore core;
	protected internal readonly NodeStats stats;
	protected internal readonly PeerManager peers;
	protected internal bool isReversed;
	protected internal bool showTrivialFoafConnections;

	public partial class PeerAdditionReturnCodes : JavaEnum<PeerAdditionReturnCodes> {
	public static readonly PeerAdditionReturnCodes OK = new PeerAdditionReturnCodes(0, "OK");
	public static readonly PeerAdditionReturnCodes WRONG_ENCODING = new PeerAdditionReturnCodes(1, "WRONG_ENCODING");
	public static readonly PeerAdditionReturnCodes CANT_PARSE = new PeerAdditionReturnCodes(2, "CANT_PARSE");
	public static readonly PeerAdditionReturnCodes INTERNAL_ERROR = new PeerAdditionReturnCodes(3, "INTERNAL_ERROR");
	public static readonly PeerAdditionReturnCodes INVALID_SIGNATURE = new PeerAdditionReturnCodes(4, "INVALID_SIGNATURE");
	public static readonly PeerAdditionReturnCodes TRY_TO_ADD_SELF = new PeerAdditionReturnCodes(5, "TRY_TO_ADD_SELF");
	public static readonly PeerAdditionReturnCodes ALREADY_IN_REFERENCE = new PeerAdditionReturnCodes(6, "ALREADY_IN_REFERENCE");

	internal PeerAdditionReturnCodes(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	protected internal ConnectionsToadlet(Freenet.Node.Node n, NodeClientCore core, IHighLevelSimpleClient client) : base(client) { this.isReversed = false; this.showTrivialFoafConnections = false;
		this.node = n;
		this.core = core;
		this.stats = n.GetNodeStats();
		this.peers = n.GetPeers();
	    REF_LINK = HTMLNode.Link(Path()+"myref.fref").SetReadOnly();
	    REFTEXT_LINK = HTMLNode.Link(Path()+"myref.txt").SetReadOnly();
	}

	internal abstract SimpleColumn[] EndColumnHeaders(bool advancedModeEnabled);
	
	public abstract partial class SimpleColumn {
	internal ConnectionsToadlet outer;
	internal SimpleColumn(ConnectionsToadlet outer) { this.outer = outer; }

		abstract protected internal void DrawColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus);
		abstract public string GetSortString();
		abstract public string GetTitleKey();
		abstract public string GetExplanationKey();
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

	    string path = uri.GetPath();
		if(path.JEndsWith("myref.fref")) {
			SimpleFieldSet fs = GetNoderef();
			string noderefString = fs.ToOrderedStringWithBase64();
			MultiValueTable<string, string> extraHeaders = MultiValueTable.From(
				// Force download to disk
				"Content-Disposition", "attachment; filename=myref.fref"
			);
			WriteReply(ctx, 200, "application/x-freenet-reference", "OK", extraHeaders, noderefString);
			return;
		}

		if(path.JEndsWith("myref.txt")) {
			SimpleFieldSet fs = GetNoderef();
            string noderefString = fs.ToOrderedStringWithBase64();
			WriteTextReply(ctx, 200, "OK", noderefString);
			return;
		}

		DecimalFormat fix1 = new DecimalFormat("##0.0%");

		bool fProxyJavascriptEnabled = node.IsFProxyJavascriptEnabled();
		bool drawMessageTypes = path.JEndsWith("displaymessagetypes.html");

		/* gather connection statistics */
		PeerNodeStatus[] peerNodeStatuses = GetPeerNodeStatuses(!drawMessageTypes);
		JavaArrays.Sort(peerNodeStatuses, Comparator(request.GetParam("sortBy", null), request.IsParameterSet("reversed")));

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
		int numberOfClockProblem = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_CLOCK_PROBLEM);
		int numberOfConnError = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_CONN_ERROR);
		int numberOfDisconnecting = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_DISCONNECTING);
		int numberOfRoutingDisabled = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_ROUTING_DISABLED);
		int numberOfNoLoadStats = PeerNodeStatus.GetPeerStatusCount(peerNodeStatuses, PeerManager.PEER_NODE_STATUS_NO_LOAD_STATS);

		int numberOfSimpleConnected = numberOfConnected + numberOfRoutingBackedOff;
		int numberOfNotConnected = numberOfTooNew + numberOfTooOld +  numberOfNoLoadStats + numberOfDisconnected + numberOfNeverConnected + numberOfDisabled + numberOfBursting + numberOfListening + numberOfListenOnly + numberOfClockProblem + numberOfConnError;
		string titleCountString = null;
		if(node.IsAdvancedModeEnabled()) {
			titleCountString = "(" + numberOfConnected + '/' + numberOfRoutingBackedOff + '/' + numberOfTooNew + '/' + numberOfTooOld + '/' + numberOfNoLoadStats + '/' + numberOfRoutingDisabled + '/' + numberOfNotConnected + ')';
		} else {
			titleCountString = (numberOfNotConnected + numberOfSimpleConnected)>0 ? JavaString.ValueOf(numberOfSimpleConnected) : "";
		}

		PageNode page = ctx.GetPageMaker().GetPageNode(GetPageTitle(titleCountString), ctx);
		bool advancedMode = ctx.IsAdvancedModeEnabled();
		HTMLNode contentNode = page.GetContentNode();

		// FIXME! We need some nice images
		long now = Java.CurrentTimeMillis();

		if(ctx.IsAllowedFullAccess())
			contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		if(peerNodeStatuses.Length>0){

			if(advancedMode) {

				/* node status values */
				long nodeUptimeSeconds = SECONDS.Convert(now - node.GetStartupTime(), MILLISECONDS);
				int bwlimitDelayTime = (int) stats.GetBwlimitDelayTime();
				int nodeAveragePingTime = (int) stats.GetNodeAveragePingTime();
				int networkSizeEstimateSession = stats.GetDarknetSizeEstimate(-1);
				int networkSizeEstimateRecent = 0;
				if(nodeUptimeSeconds > TimeUnit.HOURS.ToSeconds(48)) {
					networkSizeEstimateRecent = stats.GetDarknetSizeEstimate(now - ((long)(48) * 3600000));
				}
				DecimalFormat fix4 = new DecimalFormat("0.0000");
				double routingMissDistanceLocal =  stats.routingMissDistanceLocal.CurrentValue();
				double routingMissDistanceRemote =  stats.routingMissDistanceRemote.CurrentValue();
				double routingMissDistanceOverall =  stats.routingMissDistanceOverall.CurrentValue();
				double routingMissDistanceBulk =  stats.routingMissDistanceBulk.CurrentValue();
				double routingMissDistanceRT =  stats.routingMissDistanceRT.CurrentValue();
				double backedOffPercent =  stats.backedOffPercent.CurrentValue();
				string nodeUptimeString = TimeUtil.FormatTime(MILLISECONDS.Convert(nodeUptimeSeconds, SECONDS));

				// BEGIN OVERVIEW TABLE
				HTMLNode overviewTable = contentNode.AddChild("table", "class", "column");
				HTMLNode overviewTableRow = overviewTable.AddChild("tr");
				HTMLNode nextTableCell = overviewTableRow.AddChild("td", "class", "first");

				HTMLNode overviewInfobox = nextTableCell.AddChild("div", "class", "infobox");
				overviewInfobox.AddChild("div", "class", "infobox-header", "Node status overview");
				HTMLNode overviewInfoboxContent = overviewInfobox.AddChild("div", "class", "infobox-content");
				HTMLNode overviewList = overviewInfoboxContent.AddChild("ul");
				overviewList.AddChild("li", "bwlimitDelayTime:\u00a0" + bwlimitDelayTime + "ms");
				overviewList.AddChild("li", "nodeAveragePingTime:\u00a0" + nodeAveragePingTime + "ms");
				overviewList.AddChild("li", "darknetSizeEstimateSession:\u00a0" + networkSizeEstimateSession + "\u00a0nodes");
				if(nodeUptimeSeconds > TimeUnit.HOURS.ToSeconds(48)) {
					overviewList.AddChild("li", "darknetSizeEstimateRecent:\u00a0" + networkSizeEstimateRecent + "\u00a0nodes");
				}
				overviewList.AddChild("li", "nodeUptime:\u00a0" + nodeUptimeString);
				overviewList.AddChild("li", "routingMissDistanceLocal:\u00a0" + fix4.Format(routingMissDistanceLocal));
				overviewList.AddChild("li", "routingMissDistanceRemote:\u00a0" + fix4.Format(routingMissDistanceRemote));
				overviewList.AddChild("li", "routingMissDistanceOverall:\u00a0" + fix4.Format(routingMissDistanceOverall));
				overviewList.AddChild("li", "routingMissDistanceBulk:\u00a0" + fix4.Format(routingMissDistanceBulk));
				overviewList.AddChild("li", "routingMissDistanceRT:\u00a0" + fix4.Format(routingMissDistanceRT));
				overviewList.AddChild("li", "backedOffPercent:\u00a0" + fix1.Format(backedOffPercent));
				overviewList.AddChild("li", "pInstantReject:\u00a0" + fix1.Format(stats.PRejectIncomingInstantly()));
				nextTableCell = overviewTableRow.AddChild("td");

				// Activity box
				int numARKFetchers = node.GetNumARKFetchers();

				HTMLNode activityInfobox = nextTableCell.AddChild("div", "class", "infobox");
				activityInfobox.AddChild("div", "class", "infobox-header", L10n("activityTitle"));
				HTMLNode activityInfoboxContent = activityInfobox.AddChild("div", "class", "infobox-content");
				HTMLNode activityList = StatisticsToadlet.DrawActivity(activityInfoboxContent, node);
				if (activityList != null) {
					if (numARKFetchers > 0) {
						activityList.AddChild("li", "ARK\u00a0Fetch\u00a0Requests:\u00a0" + numARKFetchers);
					}
					StatisticsToadlet.DrawBandwidth(activityList, node, nodeUptimeSeconds, advancedMode);
				}

				nextTableCell = overviewTableRow.AddChild("td", "class", "last");

				// Peer statistics box
				HTMLNode peerStatsInfobox = nextTableCell.AddChild("div", "class", "infobox");
				StatisticsToadlet.DrawPeerStatsBox(peerStatsInfobox, advancedMode, numberOfConnected, numberOfRoutingBackedOff, numberOfTooNew, numberOfTooOld, numberOfDisconnected, numberOfNeverConnected, numberOfDisabled, numberOfBursting, numberOfListening, numberOfListenOnly, 0, 0, numberOfRoutingDisabled, numberOfClockProblem, numberOfConnError, numberOfDisconnecting, numberOfNoLoadStats, node);

				// Peer routing backoff reason box
				HTMLNode backoffReasonInfobox = nextTableCell.AddChild("div", "class", "infobox");
				HTMLNode title = backoffReasonInfobox.AddChild("div", "class", "infobox-header", "Peer backoff reasons (realtime)");
				HTMLNode backoffReasonContent = backoffReasonInfobox.AddChild("div", "class", "infobox-content");
				string [] routingBackoffReasons = peers.GetPeerNodeRoutingBackoffReasons(true);
				int total = 0;
				if(routingBackoffReasons.Length == 0) {
					backoffReasonContent.AddChild("#", NodeL10n.GetBase().GetString("StatisticsToadlet.notBackedOff"));
				} else {
					HTMLNode reasonList = backoffReasonContent.AddChild("ul");
					foreach (string routingBackoffReason in routingBackoffReasons) {
						int reasonCount = peers.GetPeerNodeRoutingBackoffReasonSize(routingBackoffReason, true);
						if(reasonCount > 0) {
							total += reasonCount;
							reasonList.AddChild("li", routingBackoffReason + '\u00a0' + reasonCount);
						}
					}
				}
				if(total > 0)
					title.AddChild("#", ": "+total);
				backoffReasonInfobox = nextTableCell.AddChild("div", "class", "infobox");
				title = backoffReasonInfobox.AddChild("div", "class", "infobox-header", "Peer backoff reasons (bulk)");
				backoffReasonContent = backoffReasonInfobox.AddChild("div", "class", "infobox-content");
				routingBackoffReasons = peers.GetPeerNodeRoutingBackoffReasons(false);
				total = 0;
				if(routingBackoffReasons.Length == 0) {
					backoffReasonContent.AddChild("#", NodeL10n.GetBase().GetString("StatisticsToadlet.notBackedOff"));
				} else {
					HTMLNode reasonList = backoffReasonContent.AddChild("ul");
					foreach (string routingBackoffReason in routingBackoffReasons) {
						int reasonCount = peers.GetPeerNodeRoutingBackoffReasonSize(routingBackoffReason, false);
						if(reasonCount > 0) {
							total += reasonCount;
							reasonList.AddChild("li", routingBackoffReason + '\u00a0' + reasonCount);
						}
					}
				}
				if(total > 0)
					title.AddChild("#", ": "+total);
				// END OVERVIEW TABLE
			}

			bool enablePeerActions = ShowPeerActionsBox();

			// BEGIN PEER TABLE
			if(fProxyJavascriptEnabled) {
				string js =
						"  function peerNoteChange() {\n" +
						"    document.getElementById(\"action\").value = \"update_notes\";" +
						"    document.getElementById(\"peersForm\").doAction.click();\n" +
						"  }\n";
				contentNode
						.AddChild("script", "type", "text/javascript")
						.AddChild("%", js);
				contentNode.AddChild("script",
								new string[] {"type", "src"},
								new string[] {"text/javascript",  "/static/js/checkall.js"});
			}
			HTMLNode peerTableInfobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
			HTMLNode peerTableInfoboxHeader = peerTableInfobox.AddChild("div", "class", "infobox-header");
			peerTableInfoboxHeader.AddChild("#", GetPeerListTitle());
			if (advancedMode) {
				if (!path.JEndsWith("displaymessagetypes.html")) {
					peerTableInfoboxHeader.AddChild("#", " ");
					peerTableInfoboxHeader.AddChild("a", "href", "displaymessagetypes.html", L10n("bracketedMoreDetailed"));
				}
			}
			HTMLNode peerTableInfoboxContent = peerTableInfobox.AddChild("div", "class", "infobox-content");

			if (!IsOpennet()) {
				HTMLNode myName = peerTableInfoboxContent.AddChild("p");
				myName.AddChild("span",
						NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.myName", "name", node.GetMyName()));
				myName.AddChild("span", " [");
				myName.AddChild("span").AddChild("a", "href", "/config/node#name",
						NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.changeMyName"));
				myName.AddChild("span", "]");
			}

			if (peerNodeStatuses.Length == 0) {
				NodeL10n.GetBase().AddL10nSubstitution(peerTableInfoboxContent, "DarknetConnectionsToadlet.noPeersWithHomepageLink",
						new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/") });
			} else {
				HTMLNode peerForm = null;
				HTMLNode peerTable;
				if(enablePeerActions) {
					peerForm = ctx.AddFormChild(peerTableInfoboxContent, ".", "peersForm");
					peerTable = peerForm.AddChild("table", "class", "darknet_connections");
				} else {
					peerTable = peerTableInfoboxContent.AddChild("table", "class", "darknet_connections");
				}
				HTMLNode peerTableHeaderRow = peerTable.AddChild("tr");
				if(enablePeerActions) {
					if(fProxyJavascriptEnabled) {
						peerTableHeaderRow.AddChild("th").AddChild("input", new string[] { "type", "onclick" }, new string[] { "checkbox", "checkAll(this, 'darknet_connections')" });
					} else {
						peerTableHeaderRow.AddChild("th");
					}
				}
				peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "status")).AddChild("#", L10n("statusTitle"));
				if(HasNameColumn())
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "name")).AddChild("span", new string[] { "title", "style" }, new string[] { L10n("nameClickToMessage"), "border-bottom: 1px dotted; cursor: help;" }, L10n("nameTitle"));
				if(HasTrustColumn())
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "trust")).AddChild("span", new string[] { "title", "style" }, new string[] { L10n("trustMessage"), "border-bottom: 1px dotted; cursor: help;" }, L10n("trustTitle"));
				if(HasVisibilityColumn())
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "trust")).AddChild("span", new string[] { "title", "style" }, new string[] { L10n("visibilityMessage"+(advancedMode?"Advanced":"Simple")), "border-bottom: 1px dotted; cursor: help;" }, L10n("visibilityTitle"));
				peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "address")).AddChild("span", new string[] { "title", "style" }, new string[] { L10n("ipAddress"), "border-bottom: 1px dotted; cursor: help;" }, L10n("ipAddressTitle"));
				peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "version")).AddChild("#", L10n("versionTitle"));
				if (advancedMode) {
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "location")).AddChild("#", L10n("locationTitle"));
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "backoffRT")).AddChild("span", new string[] { "title", "style" }, new string[] { "Other node busy (realtime)? Display: Percentage of time the node is overloaded, Current wait time remaining (0=not overloaded)/total/last overload reason", "border-bottom: 1px dotted; cursor: help;" }, "Backoff (realtime)");
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "backoffBulk")).AddChild("span", new string[] { "title", "style" }, new string[] { "Other node busy (bulk)? Display: Percentage of time the node is overloaded, Current wait time remaining (0=not overloaded)/total/last overload reason", "border-bottom: 1px dotted; cursor: help;" }, "Backoff (bulk)");

					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "overload_p")).AddChild("span", new string[] { "title", "style" }, new string[] { "Probability of the node rejecting a request due to overload or causing a timeout.", "border-bottom: 1px dotted; cursor: help;" }, "Overload Probability");
				}
				peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "idle")).AddChild("span", new string[] { "title", "style" }, new string[] { L10n("idleTime"), "border-bottom: 1px dotted; cursor: help;" }, L10n("idleTimeTitle"));
				if(HasPrivateNoteColumn())
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "privnote")).AddChild("span", new string[] { "title", "style" }, new string[] { L10n("privateNote"), "border-bottom: 1px dotted; cursor: help;" }, L10n("privateNoteTitle"));

				if(advancedMode) {
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "time_routable")).AddChild("#", "%\u00a0Time Routable");
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "selection_percentage")).AddChild("#", "%\u00a0Selection");
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "total_traffic")).AddChild("#", "Total\u00a0Traffic\u00a0(in/out/resent)");
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "total_traffic_since_startup")).AddChild("#", "Total\u00a0Traffic\u00a0(in/out) since startup");
					peerTableHeaderRow.AddChild("th", "Congestion\u00a0Control");
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "time_delta")).AddChild("#", "Time\u00a0Delta");
					peerTableHeaderRow.AddChild("th").AddChild("a", "href", SortString(isReversed, "uptime")).AddChild("#", "Reported\u00a0Uptime");
					peerTableHeaderRow.AddChild("th", "Transmit\u00a0Queue");
					peerTableHeaderRow.AddChild("th", "Peer\u00a0Capacity\u00a0Bulk");
					peerTableHeaderRow.AddChild("th", "Peer\u00a0Capacity\u00a0Realtime");
				}

				SimpleColumn[] endCols = EndColumnHeaders(advancedMode);
				if(endCols != null) {
					foreach (SimpleColumn col in endCols) {
						HTMLNode header = peerTableHeaderRow.AddChild("th");
						string sortString = col.GetSortString();
						if(sortString != null)
							header = header.AddChild("a", "href", SortString(isReversed, sortString));
						header.AddChild("span", new string[] { "title", "style" }, new string[] { NodeL10n.GetBase().GetString(col.GetExplanationKey()), "border-bottom: 1px dotted; cursor: help;" }, NodeL10n.GetBase().GetString(col.GetTitleKey()));
					}
				}

				double totalSelectionRate = 0.0;
				//calculate the total selection rate using all peers, not just the peers for the current mode,
				PeerNodeStatus[] allPeerNodeStatuses = node.GetPeers().GetPeerNodeStatuses(true);
				foreach (PeerNodeStatus status in allPeerNodeStatuses) {
					totalSelectionRate += status.GetSelectionRate();
				}
				foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
					DrawRow(peerTable, peerNodeStatus, advancedMode, fProxyJavascriptEnabled, now, path, enablePeerActions, endCols, drawMessageTypes, totalSelectionRate, fix1);
				}

				if(peerForm != null) {
					DrawPeerActionSelectBox(peerForm, advancedMode);
				}
			}
			// END PEER TABLE

			// FOAF locations table.
			if(advancedMode) {
				//requires a location-to-list/count in-memory transform
				IList<double> locations=new List<double>();
				IList<IList<PeerNodeStatus>> peerGroups=new List<IList<PeerNodeStatus>>();
				{
					foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
						double[] peersLoc = peerNodeStatus.GetPeersLocation();
						if (peersLoc!=null) {
							foreach (double location in peersLoc) {
								int i;
								int max=locations.Size();
								// FIXME Fix O(n^2): Use Arrays.binarySearch or use a TreeMap.
								for (i=0; i<max && locations.JGet(i)<location; i++);
								//i now points to the proper location (equal, insertion point, or end-of-list)
								//maybe better called "reverseGroup"?
								IList<PeerNodeStatus> peerGroup;
								if (i<max && locations.JGet(i) ==location) {
									peerGroup=peerGroups.JGet(i);
								} else {
									peerGroup=new List<PeerNodeStatus>();
									locations.JAdd(i, location);
									peerGroups.JAdd(i, peerGroup);
								}
								peerGroup.JAdd(peerNodeStatus);
							}
						}
					}
				}
				//transform complete.... now we have peers listed by foaf's ordered by ascending location
				int trivialCount=0;
				int nonTrivialCount=0;
				int transitiveCount=0;
				foreach (IList<PeerNodeStatus> list in peerGroups) {
					if (list.Size()==1)
						trivialCount++;
					else
						nonTrivialCount++;
				}
				peerTableInfoboxContent.AddChild("b", L10n("secondDegreeConnectionsCountTitle", "count", JavaString.ValueOf(locations.Size())));
				peerTableInfoboxContent.AddChild("br");
				if (!showTrivialFoafConnections) {
					peerTableInfoboxContent.AddChild("i", L10n("secondDegreeTrivialHiddenCount", "count", JavaString.ValueOf(trivialCount)));
					//@todo: add "show these" link
				} else {
					peerTableInfoboxContent.AddChild("i", L10n("secondDegreeNonTrivialCount", "count", JavaString.ValueOf(nonTrivialCount)));
					//@todo: add "hide these" link
				}
				HTMLNode foafTable = peerTableInfoboxContent.AddChild("table", "class", "darknet_connections"); //@todo: change css class?
				HTMLNode foafRow = foafTable.AddChild("tr");
				{
					foafRow.AddChild("th", L10n("locationTitle"));
					foafRow.AddChild("th", L10n("countTitle"));
					foafRow.AddChild("th", L10n("foafReachableThroughTitle"));
				}
				int max_1=locations.Size();
				for (int i=0; i<max_1; i++) {
					double location=locations.JGet(i);
					IList<PeerNodeStatus> peersWithFriend=peerGroups.JGet(i);
					bool isTransitivePeer=false;
					{
						foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
							if (location==peerNodeStatus.GetLocation()) {
								isTransitivePeer=true;
								transitiveCount++;
								break;
							}
						}
					}
					if (peersWithFriend.Size()==1 && !showTrivialFoafConnections && !isTransitivePeer)
						continue;
					foafRow=foafTable.AddChild("tr");
					{
						if (isTransitivePeer) {
							foafRow.AddChild("td").AddChild("b", JavaString.ValueOf(location));
						} else {
							foafRow.AddChild("td", JavaString.ValueOf(location));
						}
						foafRow.AddChild("td", JavaString.ValueOf(peersWithFriend.Size()));
						HTMLNode locationCell=foafRow.AddChild("td", "class", "peer-location");
						foreach (PeerNodeStatus peerNodeStatus in peersWithFriend) {
							string address=((peerNodeStatus.GetPeerAddress() != null) ? peerNodeStatus.GetPeerAddressAndPort() : (L10n("unknownAddress")));
							locationCell.AddChild("i", address);
							locationCell.AddChild("br");
						}
					}
				}
				if (transitiveCount>0) {
					peerTableInfoboxContent.AddChild("i", L10n("secondDegreeAlsoOurs", "count", JavaString.ValueOf(transitiveCount)));
				}
			}
			// END FOAF TABLE

		} else {
			if(!IsOpennet()) {
				try {
					throw new RedirectException("/addfriend/");
				} catch (URISyntaxException e) {
					Logger.Error(this, "Impossible: "+e+" for /addfriend/", e);
				}
			}
		}

		// our reference
		if(ShouldDrawNoderefBox(advancedMode)) {
			DrawAddPeerBox(contentNode, ctx);
			DrawNoderefBox(contentNode, GetNoderef());
		}

		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	protected internal abstract bool AcceptRefPosts();
	
	/** Where to redirect to if there is an error */
	protected internal abstract string DefaultRedirectLocation();

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
			{
		bool logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);

		if(!AcceptRefPosts()) {
		    SendUnauthorizedPage(ctx);
			return;
		}
		
        if(!ctx.CheckFullAccess(this))
            return;
        
		if (request.IsPartSet("add")) {
			// add a new node
			string urltext = request.GetPartAsStringFailsafe("url", 200).JTrim();
			string reftext = request.GetPartAsStringFailsafe("ref", int.MaxValue).JTrim();
			if (reftext.Length < 200) {
				reftext = request.GetPartAsStringFailsafe("reffile", int.MaxValue).JTrim();
			}
			string privateComment = null;
			if(!IsOpennet())
				privateComment = request.GetPartAsStringFailsafe("peerPrivateNote", 250).JTrim();

			if (JavaNum.ParseBoolean(request.GetPartAsStringFailsafe("peers-offers-files", 5))) {
				FileInfo[] files = core.GetNode().RunDir().File("peers-offers").ListFiles();
				if (files != null && files.Length > 0) {
					StringBuilder peersOffersFilesContent = new StringBuilder();
					foreach (FileInfo file in files) {
						if (file.IsFile()) {
							string filename = file.GetName();
							if (filename.JEndsWith(".fref"))
								peersOffersFilesContent.Append(FileUtil.ReadUTF(file));
						}
					}
					reftext = peersOffersFilesContent.ToString();
				}

				node.GetConfig().JGet("node").JSet("peersOffersDismissed", true);
			}
			
			string trustS = request.GetPartAsStringFailsafe("trust", 10);
			FRIEND_TRUST trust = null;
			if(trustS != null && !trustS.JIsEmpty())
				trust = FRIEND_TRUST.ValueOf(trustS);
			
			string visibilityS = request.GetPartAsStringFailsafe("visibility", 10);
			FRIEND_VISIBILITY visibility = null;
			if(visibilityS != null && !visibilityS.JIsEmpty())
				visibility = FRIEND_VISIBILITY.ValueOf(visibilityS);
			
			if(trust == null && !IsOpennet()) {
				// FIXME: Layering violation. Ideally DarknetPeerNode would do this check.
				this.SendErrorPage(ctx, 200, L10n("noTrustLevelAddingFriendTitle"), L10n("noTrustLevelAddingFriend"), !IsOpennet());
				return;
			}
			
			if(visibility == null && !IsOpennet()) {
				// FIXME: Layering violation. Ideally DarknetPeerNode would do this check.
				this.SendErrorPage(ctx, 200, L10n("noVisibilityLevelAddingFriendTitle"), L10n("noVisibilityLevelAddingFriend"), !IsOpennet());
				return;
			}
			
			StringBuilder @ref = null;
			if (!urltext.JIsEmpty()) {
				// fetch reference from a URL
				TextReader @in = null;
				try {
					try {
						FreenetURI refUri = new FreenetURI(urltext);
					  @ref = AddPeer.GetReferenceFromFreenetURI(refUri, client);
					} catch (Exception e) when (e is MalformedURLException || e is FetchException) {
						Logger.Warning(this, "Url cannot be used as Freenet URI, trying to fetch as URL: " + urltext);
						URL url = new URL(urltext);
					  @ref = AddPeer.GetReferenceFromURL(url);
					}
				} catch (IOException e) {
					this.SendErrorPage(ctx, 200, L10n("failedToAddNodeTitle"), NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.cantFetchNoderefURL", new string[] { "url" }, new string[] { urltext }), !IsOpennet());
					return;
				} finally {
					Closer.Close(@in);
				}
			} else if (!reftext.JIsEmpty()) {
				// read from post data or file upload
				// this slightly scary looking regexp chops any extra characters off the beginning or ends of lines and removes extra line breaks
				@ref = new StringBuilder(reftext.JReplaceAll(".*?((?:[\\w,\\.]+\\=[^\r\n]+?)|(?:End))[ \\t]*(?:\\r?\\n)+", "$1\n"));
			} else {
				this.SendErrorPage(ctx, 200, L10n("failedToAddNodeTitle"), L10n("noRefOrURL"), !IsOpennet());
				request.FreeParts();
				return;
			}
			@ref = new StringBuilder(@ref.ToString().JTrim());

			request.FreeParts();

			//Split the references string, because the peers are added individually
			// FIXME split by lines at this point rather than in addNewNode would be more efficient
			int idx;
			while((idx = @ref.JIndexOf("\r\n")) > -1) {
				@ref.JDeleteCharAt(idx);
			}
			while((idx = @ref.JIndexOf("\r")) > -1) {
				// Mac's just use \r
				@ref.SetCharAt(idx, '\n');
			}
			string[] nodesToAdd=@ref.ToString().JSplit("\nEnd\n");
			for(int i=0;i<nodesToAdd.Length;i++) {
				string[] split = nodesToAdd[i].JSplit("\n");
				StringBuilder sb = new StringBuilder(nodesToAdd[i].Length);
				bool first = true;
				foreach (string s in split) {
					if(s.JEquals("End")) break;
					if(s.JIndexOf('=') > -1) {
						if(!first)
							sb.Append('\n');
					} else {
						// Try appending it - don't add a newline.
						// This will make broken refs work sometimes.
					}
					sb.Append(s);
					first = false;
				}
				nodesToAdd[i] = sb.ToString();
				// Don't need to add a newline at the end, we will do that later.
			}
			//The peer's additions results
			IDictionary<PeerAdditionReturnCodes,int> results=new JavaHashMap<PeerAdditionReturnCodes, int>();
			for(int i=0;i<nodesToAdd.Length;i++){
				//We need to trim then concat 'End' to the node's reference, this way we have a normal reference(the split() removes the 'End'-s!)
				PeerAdditionReturnCodes result=AddNewNode(nodesToAdd[i].JTrim().JConcat("\nEnd"), privateComment, trust, visibility);
				//Store the result
				int prev = results.JGet(result);
				if(prev == null) prev = 0;
				results.JPut(result, prev+1);
			}
			
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("reportOfNodeAddition"), ctx);
			HTMLNode contentNode = page.GetContentNode();
			
			//We create a table to show the results
			HTMLNode detailedStatusBox=new HTMLNode("table");
			//Header of the table
			detailedStatusBox.AddChild(new HTMLNode("tr")).AddChildren(new HTMLNode[]{new HTMLNode("th",L10n("resultName")),new HTMLNode("th",L10n("numOfResults"))});
			HTMLNode statusBoxTable=detailedStatusBox.AddChild(new HTMLNode("tbody"));
			//Iterate through the return codes
			foreach (PeerAdditionReturnCodes returnCode in PeerAdditionReturnCodes.Values()){
				if(results.ContainsKey(returnCode)){
					//Add a <tr> and 2 <td> with the name of the code and the number of occasions it happened. If the code is OK, we use green, red elsewhere.
					statusBoxTable.AddChild(new HTMLNode("tr","style","color:"+(returnCode==PeerAdditionReturnCodes.OK?"green":"red"))).AddChildren(new HTMLNode[]{new HTMLNode("td",L10n("peerAdditionCode."+returnCode.ToString())),new HTMLNode("td",results.JGet(returnCode).ToString())});
				}
			}

			HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("infobox",L10n("reportOfNodeAddition"), contentNode, "node-added", true);
			infoboxContent.AddChild(detailedStatusBox);
			if(!IsOpennet())
				infoboxContent.AddChild("p").AddChild("a", "href", "/addfriend/", L10n("addAnotherFriend"));
			infoboxContent.AddChild("p").AddChild("a", "href", Path(), L10n("goFriendConnectionStatus"));
			AddHomepageLink(infoboxContent.AddChild("p"));
			
			WriteHTMLReply(ctx, 500, L10n("reportOfNodeAddition"), page.Generate());
		} else HandleAltPost(uri, request, ctx, logMINOR);
		
		
	}
	
	/** Adds a new node. If any error arises, it returns the appropriate return code.
	 * @param nodeReference - The reference to the new node
	 * @param privateComment - The private comment when adding a Darknet node
	 * @param trust - trust level (LOW, NORMAL, HIGH)
	 * @param visibility - node visibility (NO, NAME_ONLY, YES)
	 * @return The result of the addition*/
	private PeerAdditionReturnCodes AddNewNode(string nodeReference,string privateComment, FRIEND_TRUST trust, FRIEND_VISIBILITY visibility){
		SimpleFieldSet fs;
		
		try {
			fs = ParseNoderefLiberally(nodeReference);
			if(!fs.GetEndMarker().JEndsWith("End")) {
				Logger.Error(this, "Trying to add noderef with end marker \""+fs.GetEndMarker()+"\"");
				return PeerAdditionReturnCodes.WRONG_ENCODING;
			}
			fs.SetEndMarker("End"); // It's always End ; the regex above doesn't always grok this
		} catch (IOException e) {
            Logger.Error(this, "IOException adding reference :" + e.Message, e);
			return PeerAdditionReturnCodes.CANT_PARSE;
		} catch (Exception t) {
		    Logger.Error(this, "Internal error adding reference :" + t.Message, t);
			return PeerAdditionReturnCodes.INTERNAL_ERROR;
		}
		PeerNode pn;
		try {
			if(IsOpennet()) {
				pn = node.CreateNewOpennetNode(fs);
			} else {
				pn = node.CreateNewDarknetNode(fs, trust, visibility);
				((DarknetPeerNode)pn).SetPrivateDarknetCommentNote(privateComment);
			}
		} catch (Exception e1) when (e1 is FSParseException || e1 is PeerParseException) {
			return PeerAdditionReturnCodes.CANT_PARSE;
		} catch (ReferenceSignatureVerificationException e1){
			return PeerAdditionReturnCodes.INVALID_SIGNATURE;
		} catch (Exception t) {
            Logger.Error(this, "Internal error adding reference :" + t.Message, t);
			return PeerAdditionReturnCodes.INTERNAL_ERROR;
		}
		if(JavaArrays.Equals(pn.peerECDSAPubKeyHash, node.GetDarknetPubKeyHash())) {
			return PeerAdditionReturnCodes.TRY_TO_ADD_SELF;
		}
		if(!this.node.AddPeerConnection(pn)) {
			return PeerAdditionReturnCodes.ALREADY_IN_REFERENCE;
		}
		return PeerAdditionReturnCodes.OK;
	}

	private static SimpleFieldSet ParseNoderefLiberally(string nodeReference) {
		nodeReference = Fields.TrimLines(nodeReference);
		SimpleFieldSet fs = new SimpleFieldSet(nodeReference, false, true, true);
		if (fs.DirectKeys().Contains("lastGoodVersion")) {
			return fs;
		} else {
			Logger.Warning(null, "Cannot parse noderef: does not contain lastGoodVersion, trying to replace all spaces with newlines and parsing again.");
			return new SimpleFieldSet(nodeReference.JReplace(" ", "\n"), false, true, true);
		}
	}

	/** Adding a darknet node or an opennet node? */
	protected internal abstract bool IsOpennet();

	/**
	 * Rest of handlePost() method - supplied by subclass.
	 * @throws IOException 
	 * @throws ToadletContextClosedException 
	 * @throws RedirectException 
	 */
	protected internal virtual void HandleAltPost(JavaURI uri, IHTTPRequest request, IToadletContext ctx, bool logMINOR) {
		// Do nothing - we only support adding nodes
		HandleMethodGET(uri, new HTTPRequestImpl(uri, "GET"), ctx);
	}

	/**
	 * What should the heading (before "(more detailed)") be on the peers table?
	 */
	protected internal abstract string GetPeerListTitle();

	/** Should there be a checkbox for each peer, and drawPeerActionSelectBox() be called directly
	 * after drawing the peers list? */
	protected internal abstract bool ShowPeerActionsBox();

	/** If showPeerActionsBox() is true, this will be called directly after drawing the peers table.
	 * A form has been added, and checkboxes added for each peer. This function should draw the rest
	 * of the form - any additional controls and one or more submit buttons.
	 */
	protected internal abstract void DrawPeerActionSelectBox(HTMLNode peerForm, bool advancedModeEnabled);
	
	protected internal abstract bool ShouldDrawNoderefBox(bool advancedModeEnabled);

	internal HTMLNode REF_LINK;
	internal HTMLNode REFTEXT_LINK;

	/**
	 * @param contentNode Node to add noderef box to.
	 * @param fs Noderef to render as text if requested.
	 */
	internal virtual void DrawNoderefBox(HTMLNode contentNode, SimpleFieldSet fs) {
		HTMLNode referenceInfobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		HTMLNode headerReferenceInfobox = referenceInfobox.AddChild("div", "class", "infobox-header");
		// FIXME better way to deal with this sort of thing???
		NodeL10n.GetBase().AddL10nSubstitution(headerReferenceInfobox, "DarknetConnectionsToadlet.myReferenceHeader",
				new string[] { "linkref", "linktext" },
				new HTMLNode[] { REF_LINK, REFTEXT_LINK });
		HTMLNode referenceInfoboxContent = referenceInfobox.AddChild("div", "class", "infobox-content");
		
		if(!IsOpennet()) {
			HTMLNode myName = referenceInfoboxContent.AddChild("p");
			myName.AddChild("span",
					NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.myName", "name", fs.JGet("myName")));
			myName.AddChild("span", " [");
			myName.AddChild("span").AddChild("a", "href", "/config/node#name",
					NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.changeMyName"));
			myName.AddChild("span", "]");
		}

		HTMLNode warningSentence = referenceInfoboxContent.AddChild("p");
		NodeL10n.GetBase().AddL10nSubstitution(warningSentence, "DarknetConnectionsToadlet.referenceCopyWarning",
				new string[] { "bold" },
				new HTMLNode[] { HTMLNode.STRONG });
		referenceInfoboxContent.AddChild("pre", "id", "reference", fs.ToOrderedStringWithBase64() + '\n');

		if(!IsOpennet()) {
			HTMLNode myIps = referenceInfoboxContent.AddChild("p");
			myIps.AddChild("span", NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.myIps", "ips", fs.JGet("physical.udp")));
		}

	}

	protected internal abstract string GetPageTitle(string titleCountString);

	/** Draw the add a peer box. This comes immediately after the main peers table and before the noderef box.
	 * Implementors may skip it by not doing anything in this method. */
	protected internal virtual void DrawAddPeerBox(HTMLNode contentNode, IToadletContext ctx) {
		DrawAddPeerBox(contentNode, ctx, IsOpennet(), Path());
	}
	
	protected internal static void DrawAddPeerBox(HTMLNode contentNode, IToadletContext ctx, bool isOpennet, string formTarget) {
		// BEGIN PEER ADDITION BOX
		HTMLNode peerAdditionInfobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		peerAdditionInfobox.AddChild("div", "class", "infobox-header", L10n(isOpennet ? "addOpennetPeerTitle" : "addPeerTitle"));
		HTMLNode peerAdditionContent = peerAdditionInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode peerAdditionForm = ctx.AddFormChild(peerAdditionContent, formTarget, "addPeerForm");
		peerAdditionForm.AddChild("#", L10n("pasteReference"));
		peerAdditionForm.AddChild("br");
		peerAdditionForm.AddChild("textarea", new string[] { "id", "name", "rows", "cols" }, new string[] { "reftext", "ref", "8", "74" });
		peerAdditionForm.AddChild("br");
		peerAdditionForm.AddChild("#", (L10n("urlReference") + ' '));
		peerAdditionForm.AddChild("input", new string[] { "id", "type", "name" }, new string[] { "refurl", "text", "url" });
		peerAdditionForm.AddChild("br");
		peerAdditionForm.AddChild("#", (L10n("fileReference") + ' '));
		peerAdditionForm.AddChild("input", new string[] { "id", "type", "name" }, new string[] { "reffile", "file", "reffile" });
		peerAdditionForm.AddChild("br");
		if(!isOpennet) {
			peerAdditionForm.AddChild(new PeerTrustInputForAddPeerBoxNode());
			peerAdditionForm.AddChild(new PeerVisibilityInputForAddPeerBoxNode());
		}
		
		if(!isOpennet) {
			peerAdditionForm.AddChild("#", (L10n("enterDescription") + ' '));
			peerAdditionForm.AddChild("input", new string[] { "id", "type", "name", "size", "maxlength", "value" }, new string[] { "peerPrivateNote", "text", "peerPrivateNote", "16", "250", "" });
			peerAdditionForm.AddChild("br");
		}
		peerAdditionForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "add", L10n("add") });
	}

	protected internal virtual IComparer<PeerNodeStatus> Comparator(string sortBy, bool reversed) {
		return new ComparatorByStatus(this, sortBy, reversed);
	}

	abstract protected internal PeerNodeStatus[] GetPeerNodeStatuses(bool noHeavy);

	abstract protected internal SimpleFieldSet GetNoderef();

	private void DrawRow(HTMLNode peerTable, PeerNodeStatus peerNodeStatus, bool advancedModeEnabled, bool fProxyJavascriptEnabled, long now, string path, bool enablePeerActions, SimpleColumn[] endCols, bool drawMessageTypes, double totalSelectionRate, DecimalFormat fix1) {
		double selectionRate = peerNodeStatus.GetSelectionRate();
		int peerSelectionPercentage = 0;
		if(totalSelectionRate > 0)
			peerSelectionPercentage = (int) (selectionRate * 100 / totalSelectionRate);
		HTMLNode peerRow = peerTable.AddChild("tr", "class", "darknet_connections_"+(peerSelectionPercentage > PeerNode.SELECTION_PERCENTAGE_WARNING ? "warning" : "normal"));
		
		if(enablePeerActions) {
			// check box column
			peerRow.AddChild("td", "class", "peer-marker").AddChild("input", new string[] { "type", "name" }, new string[] { "checkbox", "node_" + peerNodeStatus.GetHashCode() });
		}

		// status column
		string statusString = peerNodeStatus.GetStatusName();
		if (!advancedModeEnabled && (peerNodeStatus.GetStatusValue() == PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF)) {
			statusString = "BUSY";
		}
		/*
		 * Some status names have spaces, but a space separates key and value if not immediately followed by '='.
		 * Changing the names is not an option because they are exposed over FCP and TMCI.
		 */
		string key = "ConnectionsToadlet.nodeStatus." + statusString.JReplace(' ', '_');
		peerRow.AddChild("td", "class", "peer-status").AddChild("span", "class", peerNodeStatus.GetStatusCSSName(), NodeL10n.GetBase().GetString(key) + (peerNodeStatus.IsFetchingARK() ? "*" : ""));

		DrawNameColumn(peerRow, peerNodeStatus, advancedModeEnabled);
		
		DrawTrustColumn(peerRow, peerNodeStatus);
		
		DrawVisibilityColumn(peerRow, peerNodeStatus, advancedModeEnabled);
		
		// address column
		string pingTime = "";
		if (peerNodeStatus.IsConnected()) {
			pingTime = " (" + (int) peerNodeStatus.GetAveragePingTime() + "ms / " +
			(int) peerNodeStatus.GetAveragePingTimeCorrected()+"ms)";
		}
		HTMLNode addressRow = peerRow.AddChild("td", "class", "peer-address");
		// Ip to country + Flags
		IPConverter ipc = IPConverter.GetInstance(NodeFile.IPv4ToCountry.GetFile(node));
		byte[] addr = peerNodeStatus.GetPeerAddressBytes();

		Country country = ipc.LocateIP(addr);
		if(country != null) {
			country.RenderFlagIcon(addressRow);
		}

		addressRow.AddChild("#", ((peerNodeStatus.GetPeerAddress() != null) ? peerNodeStatus.GetPeerAddressAndPort() : (L10n("unknownAddress"))) + pingTime);

		// version column
		if (peerNodeStatus.GetStatusValue() != PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED && (peerNodeStatus.IsPublicInvalidVersion() || peerNodeStatus.IsPublicReverseInvalidVersion())) {  // Don't draw attention to a version problem if NEVER CONNECTED
			peerRow.AddChild("td", "class", "peer-version").AddChild("span", "class", "peer_version_problem", JavaString.ValueOf(peerNodeStatus.GetSimpleVersion()));
		} else {
			peerRow.AddChild("td", "class", "peer-version").AddChild("#", JavaString.ValueOf(peerNodeStatus.GetSimpleVersion()));
		}

		// location column
		if (advancedModeEnabled) {
			HTMLNode locationNode = peerRow.AddChild("td", "class", "peer-location");
			locationNode.AddChild("b", JavaString.ValueOf(peerNodeStatus.GetLocation()));
			locationNode.AddChild("br");
			double[] peersLoc = peerNodeStatus.GetPeersLocation();
			if(peersLoc != null) {
				locationNode.AddChild("i", "+"+(peersLoc.Length)+" friends");
			}
		}

		if (advancedModeEnabled) {
			// backoff column
			HTMLNode backoffCell = peerRow.AddChild("td", "class", "peer-backoff");
			backoffCell.AddChild("#", fix1.Format(peerNodeStatus.GetBackedOffPercent(true)));
			int backoff = (int) (Math.Max(peerNodeStatus.GetRoutingBackedOffUntil(true) - now, 0));
			// Don't list the backoff as zero before it's actually zero
			if ((backoff > 0) && (backoff < 1000)) {
				backoff = 1000;
			}
			backoffCell.AddChild("#", ' ' + JavaString.ValueOf(backoff / 1000) + '/' + JavaString.ValueOf(peerNodeStatus.GetRoutingBackoffLength(true) / 1000));
			backoffCell.AddChild("#", (peerNodeStatus.GetLastBackoffReason(true) == null) ? "" : ('/' + (peerNodeStatus.GetLastBackoffReason(true))));

			// backoff column
			backoffCell = peerRow.AddChild("td", "class", "peer-backoff");
			backoffCell.AddChild("#", fix1.Format(peerNodeStatus.GetBackedOffPercent(false)));
			backoff = (int) (Math.Max(peerNodeStatus.GetRoutingBackedOffUntil(false) - now, 0));
			// Don't list the backoff as zero before it's actually zero
			if ((backoff > 0) && (backoff < 1000)) {
				backoff = 1000;
			}
			backoffCell.AddChild("#", ' ' + JavaString.ValueOf(backoff / 1000) + '/' + JavaString.ValueOf(peerNodeStatus.GetRoutingBackoffLength(false) / 1000));
			backoffCell.AddChild("#", (peerNodeStatus.GetLastBackoffReason(false) == null) ? "" : ('/' + (peerNodeStatus.GetLastBackoffReason(false))));

			// overload probability column
			HTMLNode pRejectCell = peerRow.AddChild("td", "class", "peer-backoff"); // FIXME
			pRejectCell.AddChild("#", fix1.Format(peerNodeStatus.GetPReject()));
		}

		// idle column
		long idle = peerNodeStatus.GetTimeLastRoutable();
		if (peerNodeStatus.IsRoutable()) {
			idle = peerNodeStatus.GetTimeLastConnectionCompleted();
		} else if (peerNodeStatus.GetStatusValue() == PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED) {
			idle = peerNodeStatus.GetPeerAddedTime();
		}
		if(!peerNodeStatus.IsConnected() && (now - idle) > (2 * 7 * 24 * 60 * 60 * (long) 1000)) { // 2 weeks
			peerRow.AddChild("td", "class", "peer-idle").AddChild("span", "class", "peer_idle_old", IdleToString(now, idle));
		} else {
			peerRow.AddChild("td", "class", "peer-idle", IdleToString(now, idle));
		}

		if(HasPrivateNoteColumn())
			DrawPrivateNoteColumn(peerRow, peerNodeStatus, fProxyJavascriptEnabled);

		if(advancedModeEnabled) {
			// percent of time connected column
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", fix1.Format(peerNodeStatus.GetPercentTimeRoutableConnection()));
			// selection stats
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", (totalSelectionRate > 0 ? (peerSelectionPercentage+"%") : "N/A"));
			// total traffic column
			long sent = peerNodeStatus.GetTotalOutputBytes();
			long resent = peerNodeStatus.GetResendBytesSent();
			long received = peerNodeStatus.GetTotalInputBytes();
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", SizeUtil.FormatSize(received)+" / "+SizeUtil.FormatSize(sent)+"/"+SizeUtil.FormatSize(resent)+" ("+fix1.Format(((double)resent) / ((double)sent))+")");
			// total traffic column startup
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", SizeUtil.FormatSize(peerNodeStatus.GetTotalInputSinceStartup())+" / "+SizeUtil.FormatSize(peerNodeStatus.GetTotalOutputSinceStartup()));
			// congestion control
			PacketThrottle t = peerNodeStatus.GetThrottle();
			string val;
			if(t == null)
				val = "none";
			else
				val = (int)t.GetBandwidth()+"B/sec delay "+
					t.GetDelay()+"ms (RTT "+t.GetRoundTripTime()+"ms window "+t.GetWindowSize()+')';
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", val);
			// time delta
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", TimeUtil.FormatTime(peerNodeStatus.GetClockDelta()));
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", peerNodeStatus.GetReportedUptimePercentage()+"%");
			peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", SizeUtil.FormatSize(peerNodeStatus.GetMessageQueueLengthBytes())+":"+TimeUtil.FormatTime(peerNodeStatus.GetMessageQueueLengthTime()));
			IncomingLoadSummaryStats loadStatsBulk = peerNodeStatus.incomingLoadStatsBulk;
			if(loadStatsBulk == null)
				peerRow.AddChild("td", "class", "peer-idle" /* FIXME */);
			else
				peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", loadStatsBulk.runningRequestsTotal+"reqs:out:"+SizeUtil.FormatSize(loadStatsBulk.usedCapacityOutputBytes)+"/"+SizeUtil.FormatSize(loadStatsBulk.othersUsedCapacityOutputBytes)+"/"+SizeUtil.FormatSize(loadStatsBulk.peerCapacityOutputBytes)+"/"+SizeUtil.FormatSize(loadStatsBulk.totalCapacityOutputBytes)+":in:"+SizeUtil.FormatSize(loadStatsBulk.usedCapacityInputBytes)+"/"+SizeUtil.FormatSize(loadStatsBulk.othersUsedCapacityInputBytes)+"/"+SizeUtil.FormatSize(loadStatsBulk.peerCapacityInputBytes)+"/"+SizeUtil.FormatSize(loadStatsBulk.totalCapacityInputBytes));
			IncomingLoadSummaryStats loadStatsRT = peerNodeStatus.incomingLoadStatsRealTime;
			if(loadStatsRT == null)
				peerRow.AddChild("td", "class", "peer-idle" /* FIXME */);
			else
				peerRow.AddChild("td", "class", "peer-idle" /* FIXME */).AddChild("#", loadStatsRT.runningRequestsTotal+"reqs:out:"+SizeUtil.FormatSize(loadStatsRT.usedCapacityOutputBytes)+"/"+SizeUtil.FormatSize(loadStatsRT.othersUsedCapacityOutputBytes)+"/"+SizeUtil.FormatSize(loadStatsRT.peerCapacityOutputBytes)+"/"+SizeUtil.FormatSize(loadStatsRT.totalCapacityOutputBytes)+":in:"+SizeUtil.FormatSize(loadStatsRT.usedCapacityInputBytes)+"/"+SizeUtil.FormatSize(loadStatsRT.othersUsedCapacityInputBytes)+"/"+SizeUtil.FormatSize(loadStatsRT.peerCapacityInputBytes)+"/"+SizeUtil.FormatSize(loadStatsRT.totalCapacityInputBytes));
		}
		
		if(endCols != null) {
			foreach (SimpleColumn col in endCols) {
				col.DrawColumn(peerRow, peerNodeStatus);
			}
		}
		
		if (drawMessageTypes) {
			DrawMessageTypes(peerTable, peerNodeStatus);
		}
	}

	protected internal virtual bool HasTrustColumn() {
		return false;
	}

	protected internal virtual void DrawTrustColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus) {
		// Do nothing
	}

	protected internal virtual bool HasVisibilityColumn() {
		return false;
	}

	protected internal virtual void DrawVisibilityColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus, bool advancedModeEnabled) {
		// Do nothing
	}

	/** Is there a name column? */
	abstract protected internal bool HasNameColumn();
	
	/**
	 * Draw the name column, if there is one. This will be directly after the status column.
	 */
	abstract protected internal void DrawNameColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus, bool advanced);

	/**
	 * Is there a private note column?
	 */
	abstract protected internal bool HasPrivateNoteColumn();

	/**
	 * Draw the private note column.
	 */
	abstract protected internal void DrawPrivateNoteColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus, bool fProxyJavascriptEnabled);
	
	private void DrawMessageTypes(HTMLNode peerTable, PeerNodeStatus peerNodeStatus) {
		HTMLNode messageCountRow = peerTable.AddChild("tr", "class", "message-status");
		messageCountRow.AddChild("td", "colspan", "2");
		HTMLNode messageCountCell = messageCountRow.AddChild("td", "colspan", "9");  // = total table row width - 2 from above colspan
		HTMLNode messageCountTable = messageCountCell.AddChild("table", "class", "message-count");
		HTMLNode countHeaderRow = messageCountTable.AddChild("tr");
		countHeaderRow.AddChild("th", "Message");
		countHeaderRow.AddChild("th", "Incoming");
		countHeaderRow.AddChild("th", "Outgoing");
		IList<string> messageNames = new List<string>();
		IDictionary<string, long[]> messageCounts = new JavaHashMap<string, long[]>();
		foreach (KeyValuePair<string,long> entry in peerNodeStatus.GetLocalMessagesReceived() ) {
			string messageName = entry.GetKey();
			long messageCount = entry.GetValue();
			messageNames.JAdd(messageName);
			messageCounts.JPut(messageName, new long[] { messageCount, 0L});
		}
		foreach (KeyValuePair<string,long> entry in peerNodeStatus.GetLocalMessagesSent() ) {
			string messageName =  entry.GetKey();
			long messageCount = entry.GetValue();
			if (!messageNames.JContains(messageName)) {
				messageNames.JAdd(messageName);
			}
			long[] existingCounts = messageCounts.JGet(messageName);
			if (existingCounts == null) {
				messageCounts.JPut(messageName, new long[] {0L, messageCount });
			} else {
				existingCounts[1] = messageCount;
			}
		}
		JavaArrays.SortList(messageNames, new Comparator_Anon1(this));
		foreach (string messageName in messageNames) {
			long[] messageCount = messageCounts.JGet(messageName);
			HTMLNode messageRow = messageCountTable.AddChild("tr");
			messageRow.AddChild("td", messageName);
			messageRow.AddChild("td", "class", "right-align", JavaString.ValueOf(messageCount[0]));
			messageRow.AddChild("td", "class", "right-align", JavaString.ValueOf(messageCount[1]));
		}
	}

	private string IdleToString(long now, long idle) {
		if (idle <= 0) {
			return " ";
		}
		long idleMilliseconds = now - idle;
		return TimeUtil.FormatTime(idleMilliseconds);
	}
	
	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("DarknetConnectionsToadlet."+@string);
	}
	
    private static string L10n(string @string, string pattern, string value) {
        return NodeL10n.GetBase().GetString("DarknetConnectionsToadlet."+@string, pattern, value);
    }
    
	private string SortString(bool isReversed, string type) {
		return (isReversed ? ("?sortBy="+type) : ("?sortBy="+type+"&reversed"));
	}
	
	/**
	 * Send a simple error page.
	 */
	protected internal virtual void SendErrorPage(IToadletContext ctx, int code, string desc, string message, bool returnToAddFriends) {
		PageNode page = ctx.GetPageMaker().GetPageNode(desc, ctx);
		HTMLNode contentNode = page.GetContentNode();
		
		HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("infobox-error", desc, contentNode, null, true);
		infoboxContent.AddChild("#", message);
		if(returnToAddFriends) {
			infoboxContent.AddChild("br");
			infoboxContent.AddChild("a", "href", DarknetAddRefToadlet.PATH, L10n("returnToAddAFriendPage"));
			infoboxContent.AddChild("br");
		} else {
			infoboxContent.AddChild("br");
			infoboxContent.AddChild("a", "href", ".", L10n("returnToPrevPage"));
			infoboxContent.AddChild("br");
		}
		AddHomepageLink(infoboxContent);
		
		WriteHTMLReply(ctx, code, desc, page.Generate());
	}


	public partial class Comparator_Anon1 : IComparer<string> {
	internal ConnectionsToadlet outer;

		internal Comparator_Anon1(ConnectionsToadlet outer) : base() { this.outer = outer; }

			public virtual int Compare(string first, string second) {
				return first.CompareToIgnoreCase(second);
			}
		
	}
}
