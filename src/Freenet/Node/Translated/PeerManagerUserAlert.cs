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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class PeerManagerUserAlert : AbstractUserAlert {

	internal NodeStats n;
	internal NodeUpdateManager nodeUpdater;
	// FIXME see comments in update().
	public int conns = 0;
	public int peers = 0;
	public int neverConn = 0;
	public int clockProblem = 0;
	public int connError = 0;
	public int disconnDarknetPeers = 0;
	internal int bwlimitDelayTime = 1;
	internal int nodeAveragePingTime = 1;
	internal long oldestNeverConnectedPeerAge = 0;
	private bool bwlimitDelayAlertRelevant;
	private bool nodeAveragePingAlertRelevant;
	public int darknetConns = 0;
	public int darknetPeers = 0;
	public int tooNewPeersDarknet = 0;
	public int tooNewPeersTotal = 0;
	public bool isOpennetEnabled;
	public bool darknetDefinitelyPortForwarded;
	public bool opennetDefinitelyPortForwarded;
	public bool opennetAssumeNAT;
	public bool darknetAssumeNAT;
	private bool isOutdated;
	
	/** How many connected peers we need to not get alert about not enough */
	public const int MIN_CONN_ALERT_THRESHOLD = 3;
	
	/** How many connected darknet peers we can have without getting alerted about too many */
	public const int MAX_DARKNET_CONN_ALERT_THRESHOLD = 100;
	
	/** How many disconnected peers we can have without getting alerted about too many */
	public const int MAX_DISCONN_PEER_ALERT_THRESHOLD = 50;
	
	/** How many never-connected peers can we have without getting alerted about too many */
	public const int MAX_NEVER_CONNECTED_PEER_ALERT_THRESHOLD = 5;
	
	/** How many peers with clock problems can we have without getting alerted about too many */
	public const int MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD = 5;
	
	/** How many peers with unknown connection errors can we have without getting alerted */
	public const int MIN_CONN_ERROR_ALERT_THRESHOLD = 5;
	
	/** How high can oldestNeverConnectedPeerAge be before we alert (in milliseconds)*/
	public static readonly long MAX_OLDEST_NEVER_CONNECTED_PEER_AGE_ALERT_THRESHOLD = ((long)(14) * 86400000); // 2 weeks

	public PeerManagerUserAlert(NodeStats n, NodeUpdateManager nodeUpdater) : base(false, null, null, null, null, (short) 0, true, NodeL10n.GetBase().GetString("UserAlert.hide"), false, null) {
		this.n = n;
		this.nodeUpdater = nodeUpdater;
	}
	
	public override string GetTitle() {
		lock (this) {
			if(isOutdated)
				return L10n("outdatedUpdateTitle");
			if(!isOpennetEnabled) {
				if(peers == 0)
					return L10n("noPeersTitle");
				if(conns == 0)
					return L10n("noConnsTitle");
				if(conns < MIN_CONN_ALERT_THRESHOLD)
					return L10n("onlyFewConnsTitle", "count", JavaString.ValueOf(conns));
			}
			if(bwlimitDelayAlertRelevant && (bwlimitDelayTime > NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD))
				return L10n("tooHighBwlimitDelayTimeTitle");
			if(nodeAveragePingAlertRelevant && (nodeAveragePingTime > NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD))
				return L10n("tooHighPingTimeTitle");
			if(clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD)
				return L10n("clockProblemTitle");
			if(neverConn > MAX_NEVER_CONNECTED_PEER_ALERT_THRESHOLD)
				return L10n("tooManyNeverConnectedTitle");
			if(connError > MIN_CONN_ERROR_ALERT_THRESHOLD)
				return L10n("connErrorTitle");
			if(disconnDarknetPeers > MAX_DISCONN_PEER_ALERT_THRESHOLD && !darknetDefinitelyPortForwarded && !darknetAssumeNAT)
				return L10n("tooManyDisconnectedTitle");
			if(darknetConns > MAX_DARKNET_CONN_ALERT_THRESHOLD)
				return L10n("tooManyConnsTitle");
			if(oldestNeverConnectedPeerAge > MAX_OLDEST_NEVER_CONNECTED_PEER_AGE_ALERT_THRESHOLD)
				return L10n("tooOldNeverConnectedPeersTitle");
			else throw new ArgumentException("Not valid");
		}
	}
	
	public override string GetShortText() {
		return GetTitle();
	}
	
	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("PeerManagerUserAlert."+key, pattern, value);
	}

	private string L10n(string key, string[] pattern, string[] value) {
		return NodeL10n.GetBase().GetString("PeerManagerUserAlert."+key, pattern, value);
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("PeerManagerUserAlert."+key);
	}

	public override string GetText() {
		string s;
		lock (this) {
			if(isOutdated)
				return L10n("outdatedUpdate");
			if(peers == 0 && !isOpennetEnabled) {
				return L10n("noPeersDarknet"); 
			} else if(conns < 3 && clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD) {
				s = L10n("clockProblem", "count", JavaString.ValueOf(clockProblem));
			} else if(conns < 3 && connError > MIN_CONN_ERROR_ALERT_THRESHOLD && !isOpennetEnabled) {
				s = L10n("connError", "count", JavaString.ValueOf(connError));
			} else if(conns == 0 && !isOpennetEnabled) {
				return L10n("noConns");
			} else if(conns == 1 && !isOpennetEnabled) {
				return L10n("oneConn");
			} else if(conns == 2 && !isOpennetEnabled) {
				return L10n("twoConns");
			} else if(bwlimitDelayAlertRelevant && (bwlimitDelayTime > NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD)) {
				s = L10n("tooHighBwlimitDelayTime", new string[] { "delay", "max" },
						new string[] { JavaString.ValueOf(bwlimitDelayTime), JavaString.ValueOf(NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD)});
				// FIXME I'm not convinced about the next one!
			} else if(nodeAveragePingAlertRelevant && (nodeAveragePingTime > NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD)) {
				s = L10n("tooHighPingTime", new string[] { "ping", "max" },
						new string[] { JavaString.ValueOf(nodeAveragePingTime), JavaString.ValueOf(NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD) });
			} else if(clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD) {
				s = L10n("clockProblem", "count", JavaString.ValueOf(clockProblem));
			} else if(neverConn > MAX_NEVER_CONNECTED_PEER_ALERT_THRESHOLD) {
				s = L10n("tooManyNeverConnected", "count", JavaString.ValueOf(neverConn));
			} else if(connError > MIN_CONN_ERROR_ALERT_THRESHOLD) {
				s = L10n("connError", "count", JavaString.ValueOf(connError));
			} else if(disconnDarknetPeers > MAX_DISCONN_PEER_ALERT_THRESHOLD && !darknetDefinitelyPortForwarded && !darknetAssumeNAT){
				s = L10n("tooManyDisconnected", new string[] { "count", "max" }, 
						new string[] { JavaString.ValueOf(disconnDarknetPeers), JavaString.ValueOf(MAX_DISCONN_PEER_ALERT_THRESHOLD)});
			} else if(darknetConns > MAX_DARKNET_CONN_ALERT_THRESHOLD) {
				s = L10n("tooManyConns", new string[] { "count", "max" }, 
						new string[] { JavaString.ValueOf(conns), JavaString.ValueOf(MAX_DARKNET_CONN_ALERT_THRESHOLD)});
			} else if(oldestNeverConnectedPeerAge > MAX_OLDEST_NEVER_CONNECTED_PEER_AGE_ALERT_THRESHOLD) {
				return L10n("tooOldNeverConnectedPeers");
			} else throw new ArgumentException("Not valid");
			return s;
		}
	}

	static public string Replace(string text, string find, string replace) {
		return ReplaceCareful(text, find, replace);
	}
	
	static public string ReplaceAll(string text, string find, string replace) {
		int i;
		while((i = text.JIndexOf(find)) >= 0) {
			text = text.JSubstring(0, i) + replace + text.JSubstring(i + find.Length);
		}
		return text;
	}

	static public string ReplaceCareful(string text, string find, string replace) {
		string[] split = text.JSplit(find, -1);
		StringBuilder sb = new StringBuilder(text.Length + (split.Length-1)*(replace.Length - find.Length));
		for(int i=0;i<split.Length;i++) {
			sb.Append(split[i]);
			if(i < split.Length - 1)
				sb.Append(replace);
		}
		return sb.ToString();
	}
	
	public override HTMLNode GetHTMLText() {
		HTMLNode alertNode = new HTMLNode("div");
		
		lock (this) {
			if(isOutdated)
				// Arguably we should provide a button to turn on auto-update,
				// but very few users will turn off auto-update completely.
				// This is useful to not lose those who do however. 
				alertNode.AddChild("#", L10n("outdatedUpdate"));
			else if (peers == 0 && !isOpennetEnabled) {
				alertNode.AddChild("#", L10n("noPeersDarknet")); 
			} else if(conns < 3 && clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD) {
				alertNode.AddChild("#", L10n("clockProblem", "count", JavaString.ValueOf(clockProblem)));
			} else if(conns < 3 && connError > MIN_CONN_ERROR_ALERT_THRESHOLD) {
				alertNode.AddChild("#", L10n("connError", "count", JavaString.ValueOf(connError)));
			} else if (conns == 0 && !isOpennetEnabled) {
				alertNode.AddChild("#", L10n("noConns"));
			} else if (conns == 1 && !isOpennetEnabled) {
				alertNode.AddChild("#", L10n("oneConn"));
			} else if (conns == 2 && !isOpennetEnabled) {
				alertNode.AddChild("#", L10n("twoConns"));
			} else if (bwlimitDelayAlertRelevant && (bwlimitDelayTime > NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD)) {
				alertNode.AddChild("#", L10n("tooHighBwlimitDelayTime", new string[] { "delay", "max" },
						new string[] { JavaString.ValueOf(bwlimitDelayTime), JavaString.ValueOf(NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD)}));
			} else if (nodeAveragePingAlertRelevant && (nodeAveragePingTime > NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD)) {
				alertNode.AddChild("#", L10n("tooHighPingTime", new string[] { "ping", "max" },
						new string[] { JavaString.ValueOf(nodeAveragePingTime), JavaString.ValueOf(NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD) }));
			} else if (clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD) {
				alertNode.AddChild("#", L10n("clockProblem", "count", JavaString.ValueOf(clockProblem)));
			} else if (neverConn > MAX_NEVER_CONNECTED_PEER_ALERT_THRESHOLD) {
				NodeL10n.GetBase().AddL10nSubstitution(alertNode, "PeerManagerUserAlert.tooManyNeverConnectedWithLink",
						new string[] { "link", "count" },
						new HTMLNode[] { HTMLNode.Link("/friends/myref.fref"), HTMLNode.Text(neverConn) });
			} else if(connError > MIN_CONN_ERROR_ALERT_THRESHOLD) {
				alertNode.AddChild("#", L10n("connError", "count", JavaString.ValueOf(connError)));
			} else if (disconnDarknetPeers > MAX_DISCONN_PEER_ALERT_THRESHOLD && !darknetDefinitelyPortForwarded && !darknetAssumeNAT) {
				alertNode.AddChild("#", L10n("tooManyDisconnected", new string[] { "count", "max" }, new string[] { JavaString.ValueOf(disconnDarknetPeers), JavaString.ValueOf(MAX_DISCONN_PEER_ALERT_THRESHOLD)}));
			} else if (darknetConns > MAX_DARKNET_CONN_ALERT_THRESHOLD) {
				alertNode.AddChild("#", L10n("tooManyConns", new string[] { "count", "max" }, 
						new string[] { JavaString.ValueOf(conns), JavaString.ValueOf(MAX_DARKNET_CONN_ALERT_THRESHOLD)}));
			} else if (oldestNeverConnectedPeerAge > MAX_OLDEST_NEVER_CONNECTED_PEER_AGE_ALERT_THRESHOLD) {
				alertNode.AddChild("#", L10n("tooOldNeverConnectedPeers"));
			} else throw new ArgumentException("not valid");
		}
		return alertNode;
	}

	private bool CalculateIsOutdated() {
		// Do not show the message if updater is enabled.
		if(nodeUpdater.IsEnabled()) return false;
		if(nodeUpdater.IsBlown()) return false;
		lock (this) {
			if(tooNewPeersDarknet >= PeerManager.OUTDATED_MIN_TOO_NEW_DARKNET)
				return true;
			return conns < PeerManager.OUTDATED_MAX_CONNS && 
				tooNewPeersTotal >= PeerManager.OUTDATED_MIN_TOO_NEW_TOTAL;
		}
	}

	public override short GetPriorityClass() {
		lock (this) {
			if(isOutdated) {
				if(conns == 0)
					return IUserAlert.CRITICAL_ERROR;
				else
					return IUserAlert.ERROR;
			}
			if(peers == 0 && !isOpennetEnabled)
				return IUserAlert.CRITICAL_ERROR;
			if(conns == 0 && !isOpennetEnabled)
				return IUserAlert.ERROR;
			if(conns < 3 && clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD)
				return IUserAlert.ERROR;
			if(conns < 3 && connError > MIN_CONN_ERROR_ALERT_THRESHOLD)
				return IUserAlert.ERROR;
			if(conns < 3 && !isOpennetEnabled)
				return IUserAlert.ERROR;
			if(bwlimitDelayAlertRelevant && (bwlimitDelayTime > NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD))
				return IUserAlert.ERROR;
			if(nodeAveragePingAlertRelevant && (nodeAveragePingTime > NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD))
				return IUserAlert.ERROR;
			if(clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD)
				return IUserAlert.ERROR;
			if(neverConn > MAX_NEVER_CONNECTED_PEER_ALERT_THRESHOLD)
				return IUserAlert.WARNING;
			if(connError > MIN_CONN_ERROR_ALERT_THRESHOLD)
				return IUserAlert.WARNING;
			if(disconnDarknetPeers > MAX_DISCONN_PEER_ALERT_THRESHOLD && !darknetDefinitelyPortForwarded && !darknetAssumeNAT)
				return IUserAlert.WARNING;
			if(darknetConns > MAX_DARKNET_CONN_ALERT_THRESHOLD)
				return IUserAlert.WARNING;
			if(oldestNeverConnectedPeerAge > MAX_OLDEST_NEVER_CONNECTED_PEER_AGE_ALERT_THRESHOLD)
				return IUserAlert.WARNING;
			return IUserAlert.ERROR;
		}
	}

	public override bool IsValid() {
		// only update here so we don't get odd behavior with it fluctuating
		Update();
		bool ret;
		lock (this) {
			ret = ((peers == 0 && !isOpennetEnabled) ||
				(conns < 3 && !isOpennetEnabled) ||
				(neverConn > MAX_NEVER_CONNECTED_PEER_ALERT_THRESHOLD) ||
				(disconnDarknetPeers > MAX_DISCONN_PEER_ALERT_THRESHOLD && !darknetDefinitelyPortForwarded && !darknetAssumeNAT) ||
				(darknetConns > MAX_DARKNET_CONN_ALERT_THRESHOLD) ||
				(clockProblem > MIN_CLOCK_PROBLEM_PEER_ALERT_THRESHOLD) ||
				(connError > MIN_CONN_ERROR_ALERT_THRESHOLD) ||
				(bwlimitDelayAlertRelevant && (bwlimitDelayTime > NodeStats.MAX_BWLIMIT_DELAY_TIME_ALERT_THRESHOLD)) ||
				(nodeAveragePingAlertRelevant && (nodeAveragePingTime > NodeStats.MAX_NODE_AVERAGE_PING_TIME_ALERT_THRESHOLD)) ||
				(oldestNeverConnectedPeerAge > MAX_OLDEST_NEVER_CONNECTED_PEER_AGE_ALERT_THRESHOLD));
		}
		if(!ret)
			ret = isOutdated;
		return ret;
	}

	private void Update() {
		bwlimitDelayTime = (int) n.GetBwlimitDelayTime();
		nodeAveragePingTime = (int) n.GetNodeAveragePingTime();
		oldestNeverConnectedPeerAge = (int) n.peers.GetOldestNeverConnectedDarknetPeerAge();
		bwlimitDelayAlertRelevant = n.bwlimitDelayAlertRelevant;
		nodeAveragePingAlertRelevant = n.nodeAveragePingAlertRelevant;
		isOutdated = CalculateIsOutdated();
		// FIXME move PeerManager.updatePMUserAlert here.
		// FIXME then make this subscribe to PeerManager's listener thingy.
	}
	
}
