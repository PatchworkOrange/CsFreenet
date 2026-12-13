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
using Status = Freenet.IO.AddressTracker.Status;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/**
 * Tracks all known IP address detection plugins, and runs them when appropriate.
 * Normally there would only be one, but sometimes there may be more than one.
 */
public partial class IPDetectorPluginManager : IForwardPortCallback {
	
	public partial class PortForwardAlert : AbstractUserAlert {
	internal IPDetectorPluginManager outer;
	internal PortForwardAlert(IPDetectorPluginManager outer) { this.outer = outer; }


		internal int[] portsNotForwarded;
		
		internal short maxPriorityShown;
		internal int maxPortsLength;
		
		internal bool valid;
		
		public override string Anchor() {
			return "port-forward:"+base.GetHashCode();
		}

		public override string DismissButtonText() {
			return NodeL10n.GetBase().GetString("UserAlert.hide");
		}

		public override HTMLNode GetHTMLText() {
			HTMLNode div = new HTMLNode("div");
			string url = Freenet.Clients.Http.ExternalLinkToadlet.Escape(HTMLEncoder.Encode(outer.L10n("portForwardHelpURL")));
			bool maybeForwarded = true;
			foreach (int portNotForwarded in portsNotForwarded) {
				if (portNotForwarded < 0) {
					maybeForwarded = false;
					break;
				}
			}
			string keySuffix = maybeForwarded ? "MaybeForwarded" : "NotForwarded";
			if(portsNotForwarded.Length == 1) {
				NodeL10n.GetBase().AddL10nSubstitution(div, "IPDetectorPluginManager.forwardPort"+keySuffix, 
				        new string[] { "port", "link" },
				        new HTMLNode[] { HTMLNode.Text(Math.Abs(portsNotForwarded[0])), HTMLNode.Link(url) });
			} else if(portsNotForwarded.Length == 2) {
				NodeL10n.GetBase().AddL10nSubstitution(div, "IPDetectorPluginManager.forwardTwoPorts"+keySuffix, 
				        new string[] { "port1", "port2", "link", "connectivity" },
				        new HTMLNode[] { HTMLNode.Text(Math.Abs(portsNotForwarded[0])),
				                HTMLNode.Text(Math.Abs(portsNotForwarded[1])),
				                HTMLNode.Link(url),
				                HTMLNode.Link(ConnectivityToadlet.PATH) });
			} else {
				Logger.Error(this, "Unknown number of ports to forward: "+portsNotForwarded.Length);
			}
			if(InnerGetPriorityClass() == IUserAlert.ERROR) {
				div.AddChild("#", " " + outer.L10n("symmetricPS"));
			}
			return div;
		}

		public override short GetPriorityClass() {
			return InnerGetPriorityClass();
		}
		
		public virtual short InnerGetPriorityClass() {
			if(outer.connectionType == DetectedIP.SYMMETRIC_NAT || outer.connectionType == DetectedIP.SYMMETRIC_UDP_FIREWALL)
				// Only able to connect to directly connected / full cone nodes.
				return IUserAlert.ERROR;
			if(portsNotForwarded != null) {
				foreach (int portNotForwarded in portsNotForwarded)
					if(portNotForwarded < 0) return IUserAlert.ERROR;
			}
			return IUserAlert.MINOR;
		}

		public override string GetShortText() {
			string prefix = InnerGetPriorityClass() == IUserAlert.ERROR ?
					outer.L10n("seriousConnectionProblems") : outer.L10n("connectionProblems");
			prefix += " ";
			bool maybeForwarded = true;
			foreach (int portNotForwarded in portsNotForwarded) {
				if (portNotForwarded < 0) {
					maybeForwarded = false;
					break;
				}
			}
			string keySuffix = maybeForwarded ? "MaybeForwarded" : "NotForwarded";
			if(portsNotForwarded.Length == 1) {
				return prefix + outer.L10n("forwardPortShort"+keySuffix, "port", JavaString.ValueOf(Math.Abs(portsNotForwarded[0])));
			} else if(portsNotForwarded.Length == 2) {
				return prefix + outer.L10n("forwardTwoPortsShort"+keySuffix, new string[] { "port1", "port2" },
						new string[] { JavaString.ValueOf(Math.Abs(portsNotForwarded[0])), JavaString.ValueOf(Math.Abs(portsNotForwarded[1])) });
			} else {
				Logger.Error(this, "Unknown number of ports to forward: "+portsNotForwarded.Length);
				return "";
			}
		}

		public override string GetText() {
			string url = outer.L10n("portForwardHelpURL");
			bool maybeForwarded = true;
			foreach (int portNotForwarded in portsNotForwarded) {
				if (portNotForwarded < 0) {
					maybeForwarded = false;
					break;
				}
			}
			string keySuffix = maybeForwarded ? "MaybeForwarded" : "NotForwarded";
			if(portsNotForwarded.Length == 1) {
				return outer.L10n("forwardPort"+keySuffix, new string[] { "port", "link", "/link" }, 
						new string[] { JavaString.ValueOf(Math.Abs(portsNotForwarded[0])), "", " ("+url+")" });
			} else if(portsNotForwarded.Length == 2) {
				return outer.L10n("forwardTwoPorts"+keySuffix, new string[] { "port1", "port2", "link", "/link" },
						new string[] { JavaString.ValueOf(Math.Abs(portsNotForwarded[0])), JavaString.ValueOf(Math.Abs(portsNotForwarded[1])), "", " ("+url+")" });
			} else {
				Logger.Error(this, "Unknown number of ports to forward: "+portsNotForwarded.Length);
				return "";
			}
		}

		public override string GetTitle() {
			return GetShortText();
		}

		public override bool IsValid() {
			portsNotForwarded = outer.GetUDPPortsNotForwarded();
			if(portsNotForwarded.Length > maxPortsLength) {
				valid = true;
				maxPortsLength = portsNotForwarded.Length;
			}
			short prio = InnerGetPriorityClass();
			if(prio < maxPriorityShown) {
				valid = true;
				maxPriorityShown = prio;
			}
			if(portsNotForwarded.Length == 0) return false;
			return valid;
		}

		public override void IsValid(bool validity) {
			valid = validity;
		}

		public override void OnDismiss() {
			valid = false;
		}

		public override bool ShouldUnregisterOnDismiss() {
			return false;
		}

		public override bool UserCanDismiss() {
			return true;
		}

		public override bool IsEventNotification() {
			return false;
		}
		
	}
	
	public partial class MyUserAlert : AbstractUserAlert {
	internal IPDetectorPluginManager outer;


		internal bool suggestPortForward;
		internal int[] portsNotForwarded;
		
		public MyUserAlert(IPDetectorPluginManager outer, string title, string text, bool suggestPortForward, short code) : base(false, title, text, title, null, code, true, NodeL10n.GetBase().GetString("UserAlert.hide"), false, null) { this.outer = outer;
			this.suggestPortForward = suggestPortForward;
			portsNotForwarded = new int[] { };
		}

		public override HTMLNode GetHTMLText() {
			HTMLNode div = new HTMLNode("div");
			div.AddChild("#", base.GetText());
			if(suggestPortForward) {
				if(portsNotForwarded.Length == 1) {
					NodeL10n.GetBase().AddL10nSubstitution(div,
					        "IPDetectorPluginManager.suggestForwardPortWithLink",
					        new string[] { "link", "port" },
					        new HTMLNode[] { HTMLNode.Link(Freenet.Clients.Http.ExternalLinkToadlet.Escape(
					                "http://wiki.freenetproject.org/FirewallAndRouterIssues")),
					                HTMLNode.Text(portsNotForwarded[0])});
				} else {
					NodeL10n.GetBase().AddL10nSubstitution(div,
					        "IPDetectorPluginManager.suggestForwardTwoPortsWithLink",
					        new string[] { "link", "port1", "port2" },
					        new HTMLNode[] { HTMLNode.Link(Freenet.Clients.Http.ExternalLinkToadlet.Escape(
					                "http://wiki.freenetproject.org/FirewallAndRouterIssues")),
					                HTMLNode.Text(portsNotForwarded[0]),
					                HTMLNode.Text(portsNotForwarded[1]) });
				}
			}
			return div;
		}

		public override string GetText() {
			if(!suggestPortForward) return base.GetText();
			StringBuilder sb = new StringBuilder();
			sb.Append(base.GetText());
			if(portsNotForwarded.Length == 1) {
				sb.Append(outer.L10n("suggestForwardPort", "port", JavaString.ValueOf(Math.Abs(portsNotForwarded[0]))));
			} else if(portsNotForwarded.Length >= 2) {
				sb.Append(outer.L10n("suggestForwardTwoPorts", new string[] { "port1", "port2" }, 
						new string[] { JavaString.ValueOf(Math.Abs(portsNotForwarded[0])), JavaString.ValueOf(Math.Abs(portsNotForwarded[1])) }));
				if(portsNotForwarded.Length > 2)
					Logger.Error(this, "Not able to tell user about more than 2 ports to forward! ("+portsNotForwarded.Length+")");
			}
			
			return sb.ToString();
		}

		public override void IsValid(bool validity) {
			valid = validity;
		}

		public override bool IsValid() {
			portsNotForwarded = outer.GetUDPPortsNotForwarded();
			return valid && (portsNotForwarded.Length > 0);
		}
		
		public override void OnDismiss() {
			valid = false;
		}
		
		public override bool UserCanDismiss() {
			return false;
		}

	}

	private static bool logMINOR;
	private static bool logDEBUG;

	private readonly NodeIPDetector detector;
	private readonly Freenet.Node.Node node;
	internal IFredPluginIPDetector[] plugins;
	internal IFredPluginPortForward[] portForwardPlugins;
	private readonly MyUserAlert noConnectionAlert;
	private readonly MyUserAlert symmetricAlert;
	private readonly MyUserAlert portRestrictedAlert;
	private readonly MyUserAlert restrictedAlert;
	private short connectionType;
	private ProxyUserAlert proxyAlert;
	private readonly PortForwardAlert portForwardAlert;
	private bool started;
	
	internal IPDetectorPluginManager(Freenet.Node.Node node, NodeIPDetector detector) {
		plugins = new IFredPluginIPDetector[0];
		portForwardPlugins = new IFredPluginPortForward[0];
		this.node = node;
		this.detector = detector;
		noConnectionAlert = new MyUserAlert(this,  L10n("noConnectivityTitle"), L10n("noConnectivity"), 
				true, IUserAlert.ERROR);
		symmetricAlert = new MyUserAlert(this, L10n("symmetricTitle"), L10n("symmetric"), 
				true, IUserAlert.ERROR);
		portRestrictedAlert = new MyUserAlert(this, L10n("portRestrictedTitle"), L10n("portRestricted"), 
				true, IUserAlert.WARNING);
		restrictedAlert = new MyUserAlert(this, L10n("restrictedTitle"), L10n("restricted"), 
				false, IUserAlert.MINOR);
		portForwardAlert = new PortForwardAlert(this);
	}

	/**
	 * Return all the ports that we have reason to believe are not forwarded. E.g. for the user-alert, which only
	 * shows if what we return is of nonzero length.
	 */
	public virtual int[] GetUDPPortsNotForwarded() {
		OpennetManager om = node.GetOpennet();
		Status darknetStatus = (node.GetPeers().AnyDarknetPeers() ? node.GetDarknetCrypto().GetDetectedConnectivityStatus() : AddressTracker.Status.DONT_KNOW);
		Status opennetStatus = om == null ? Status.DONT_KNOW : om.GetCrypto().GetDetectedConnectivityStatus();
		if(om == null || opennetStatus.Ordinal() >= AddressTracker.Status.DONT_KNOW.Ordinal()) {
			if(darknetStatus.Ordinal() >= AddressTracker.Status.DONT_KNOW.Ordinal()) {
				return new int[] { };
			} else {
				return new int[] { (darknetStatus.Ordinal() < AddressTracker.Status.MAYBE_NATED.Ordinal() ? -1 : 1) * node.GetDarknetPortNumber() };
			}
		} else {
			if(darknetStatus.Ordinal() >= AddressTracker.Status.DONT_KNOW.Ordinal()) {
				return new int[] { (opennetStatus.Ordinal() < AddressTracker.Status.MAYBE_NATED.Ordinal() ? -1 : 1 ) * om.GetCrypto().GetPortNumber() };
			} else {
				return new int[] { ((darknetStatus.Ordinal() < AddressTracker.Status.MAYBE_NATED.Ordinal()) ? -1 : 1 ) * node.GetDarknetPortNumber(), 
						(opennetStatus.Ordinal() < AddressTracker.Status.MAYBE_NATED.Ordinal() ? -1 : 1 ) * om.GetCrypto().GetPortNumber() };
			}
		}
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("IPDetectorPluginManager."+key);
	}

	public virtual string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("IPDetectorPluginManager."+key, new string[] { pattern }, new string[] { value });
	}

	public virtual string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("IPDetectorPluginManager."+key, patterns, values);
	}

	/** Start the detector plugin manager. This includes running the plugin, if there
	 * is one, and if it is necessary to do so. */
	internal virtual void Start() {
		// Cannot be initialized until UserAlertManager has been created.
		proxyAlert = new ProxyUserAlert(node.GetClientCore().GetAlerts(), false);
		node.GetClientCore().GetAlerts().Register(portForwardAlert);
		started = true;
		TryMaybeRun();
	}
	
	/**
	 * Start the plugin detection, if necessary. Either way, schedule another attempt in
	 * 1 minute's time.
	 */
	private void TryMaybeRun() {
		try {
			MaybeRun();
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t, t);
		}
		node.GetTicker().QueueTimedJob(new Runnable(() => {
				TryMaybeRun();
			}), ((long)(1) * 60000));
	}

	/**
	 * Register a plugin.
	 */
	public virtual void RegisterDetectorPlugin(IFredPluginIPDetector d) {
		if(d == null) throw new NullReferenceException();
		lock (this) {
			lastDetectAttemptEndedTime = -1;
			plugins = JavaArrays.CopyOf(plugins, plugins.Length+1);
			plugins[plugins.Length-1] = d;
		}
		if(logMINOR) Logger.Minor(this, "Registering a new plugin : " + d);
		MaybeRun();
	}

	/**
	 * Remove a plugin.
	 */
	public virtual void UnregisterDetectorPlugin(IFredPluginIPDetector d) {
		DetectorRunner runningDetector;
		lock (this) {
			int count = 0;
			foreach (IFredPluginIPDetector plugin in plugins) {
				if(plugin == d) count++;
			}
			if(count == 0) return;
			IFredPluginIPDetector[] newPlugins = new IFredPluginIPDetector[plugins.Length - count];
			int x = 0;
			foreach (IFredPluginIPDetector plugin in plugins) {
				if(plugin != d) newPlugins[x++] = plugin;
			}
			plugins = newPlugins;
			// Will be removed when returns in the DetectorRunner
			runningDetector = runners.JGet(d);
		}
                if(runningDetector != null)
                    runningDetector.Kill();
	}

	
	/* When should we run an IP address detection? This is for things like STUN, so
	 * there may conceivably be some exposure or risk, or limited resources, so not 
	 * all the time.
	 * 
	 * If we don't get a real IP address from a detection, we should not run another
	 * one for 5 minutes. This indicated that we were not on the internet *at all*.
	 * 
	 * If we have a directly detected IP, and:
	 * - We have no peers older than 30 minutes OR
	 * - We have successfully connected to two different peers with different real 
	 *   internet addresses to us since startup
	 *
	 * Then we should not run a detection. (However, we don't entirely exclude it 
	 * because we may be behind a firewall).
	 * 
	 * If we have no peers, and we haven't run a detection in the last 6 hours (don't
	 * save this time over startups), we should run a detection.
	 * 
	 * Otherwise, we have peers, and if we have run a detection in the last hour we 
	 * should not run another one.
	 * 
	 * If we have one or two connected peers, both of which report the same IP 
	 * address, and we have other nodes which have been connected recently, and this 
	 * state has persisted for 2 minutes, we should run a detection.
	 * (To protect against bogus IP address reports)
	 * 
	 * If we have no connected peers with real internet addresses, and this state has
	 * persisted for 2 minutes, and we have disconnected peers, then we should run a 
	 * detection. (every hour that we are down)
	 * (To detect new IP address)
	 */ 
	
	private IDictionary<IFredPluginIPDetector,DetectorRunner> runners = new JavaHashMap<IFredPluginIPDetector,DetectorRunner>();
	private HashSet<IFredPluginIPDetector> failedRunners = new HashSet<IFredPluginIPDetector>();
	private long lastDetectAttemptEndedTime;
	private long firstTimeUrgent;
	
	/**
	 * Do we need to run a plugin?
	 */
	public virtual void MaybeRun() {
		if(!started) return;
		if(logMINOR) Logger.Minor(this, "Maybe running IP detection plugins", new Exception("debug"));
		PeerNode[] peers = node.GetPeerNodes();
		PeerNode[] conns = node.GetConnectedPeers();
		int peerCount = node.GetPeers().CountValidPeers();
		FreenetInetAddress[] nodeAddrs = detector.GetPrimaryIPAddress(true);
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(plugins.Length == 0) {
				if(logMINOR) Logger.Minor(this, "No IP detection plugins");
				detector.HasDetectedPM();
				return;
			}
			if(runners.Size() == plugins.Length) {
				if(logMINOR) Logger.Minor(this, "Already running all IP detection plugins");
				return;
			}
			
			// If detect attempt failed to produce an IP in the last 5 minutes, don't
			// try again yet.
			if(failedRunners.Size() == plugins.Length) {
				if(now - lastDetectAttemptEndedTime < ((long)(5) * 60000)) {
					if(logMINOR) Logger.Minor(this, "Last detect failed less than 5 minutes ago");
					return;
				} else {
					if(logMINOR) Logger.Minor(this, "Last detect failed, redetecting");
					StartDetect();
					return;
				}
			}
			if(detector.HasDirectlyDetectedIP()) {
				
				if(!ShouldDetectDespiteRealIP(now, conns, nodeAddrs)) return;
				
			}
			
			if(peerCount == 0) {
				
				if(ShouldDetectNoPeers(now)) StartDetect();
				
			} else {
				
				if(ShouldDetectWithPeers(now, peers, conns, nodeAddrs)) StartDetect();
				
			}
		}
		
	}

	/**
	 * Given that we have no peers, should we run the detection plugins?
	 * Algorithm: Run the detection once every 6 hours.
	 * @param now The time at the start of the calling method.
	 * @return True if we should run a detection.
	 */
	private bool ShouldDetectNoPeers(long now) {
		if(now - lastDetectAttemptEndedTime < ((long)(6) * 3600000)) {
			// No peers, only try every 6 hours.
			if(logMINOR) Logger.Minor(this, "No peers but detected less than 6 hours ago");
			return false;
		} else {
			// Must try once!
			return true;
		}
	}

	/**
	 * Given that we have some peers, should we run the detection plugins?
	 * @param now The time at the beginning of the calling method.
	 * @param peers The node's peers.
	 * @param conns The node's connected peers.
	 * @return True if we should run a detection.
	 */
	private bool ShouldDetectWithPeers(long now, PeerNode[] peers, PeerNode[] conns, FreenetInetAddress[] nodeAddrs) {
		
		bool detect = false;
		
		// If we have no connections, and several disconnected but enabled 
		// peers, then run a detection.
		
		int realConnections = 0;
		int realDisconnected = 0;
		int recentlyConnected = 0;
		
		if(logMINOR) Logger.Minor(this, "Checking whether should detect with "+peers.Length+" peers and "+conns.Length+" conns, counting peers...");
		foreach (PeerNode p in peers) {
			if(p.IsDisabled()) continue;
			// Don't count localhost, LAN addresses.
			Peer peer = p.GetPeer();
			if(peer == null) continue;
			FreenetInetAddress a = peer.GetFreenetAddress();
			if(a == null) continue; // Not much chance of connecting.
			InetAddress addr = a.GetAddress(false);
			if(addr != null) {
				if(!IPUtil.IsValidAddress(addr, false)) continue;
			}
			bool skip = false;
			foreach (FreenetInetAddress nodeAddr in nodeAddrs) {
				if(a.JEquals(nodeAddr)) {
					skip = true;
					break;
				}
			}
			if(skip) continue;
			if(p.IsConnected())
				realConnections++;
			else {
				realDisconnected++;
				if(now - p.LastReceivedPacketTime() < ((long)(5) * 60000))
					recentlyConnected++;
			}
		}
		
		// If we have no connections, and several disconnected nodes, we should do a
		// detection soon.
		if(logMINOR) Logger.Minor(this, "Real connections: "+realConnections+" disconnected "+realDisconnected);
		if(realConnections == 0 && realDisconnected > 0) {
			if(firstTimeUrgent <= 0)
				firstTimeUrgent = now;
			
			if(detector.oldIPAddress != null && detector.oldIPAddress.IsRealInternetAddress(false, false, false)) {
				if(logDEBUG) Logger.Debug(this, "Detecting in 2 minutes as have oldIPAddress");
				// Allow 2 minutes to get incoming connections and therefore detect from them.
				// In the meantime, *hopefully* our oldIPAddress is valid.
				// If not, we'll find out in 2 minutes.
				if(now - firstTimeUrgent > ((long)(2) * 60000)) {
					detect = true;
					firstTimeUrgent = now; // Reset now rather than on next round.
					if(logMINOR) Logger.Minor(this, "Detecting now as 2 minutes are up (have oldIPAddress)");
				}
			} else {
				if(logMINOR) Logger.Minor(this, "Detecting now (no oldIPAddress)");
				// Detect immediately
				detect = true;
			}
		} else if(realConnections == 0 && realDisconnected == 0) {
			return ShouldDetectNoPeers(now);
		} else {
			if(logDEBUG) Logger.Minor(this, "Not urgent; conns="+conns.Length+", peers="+peers.Length);
			firstTimeUrgent = 0;
		}
		
		// If we have no connections, and have lost several connections recently, we should 
		// do a detection soon, regardless of the 1 detection per hour throttle.
		if(realConnections == 0 && realDisconnected > 0 && recentlyConnected > 2) {
			if(now - lastDetectAttemptEndedTime > ((long)(6) * 60000)) {
				return true;
			}
		}
		
		// If it appears to be an SNAT, do a detection at least once to verify that, and to
		// check whether our IP is bogus.
		if(detector.maybeSymmetric && lastDetectAttemptEndedTime <= 0)
			return true;
		
		if(detect) {
			if(now - lastDetectAttemptEndedTime < ((long)(1) * 3600000)) {
				// Only try every hour
				if(logMINOR) Logger.Minor(this, "Only trying once per hour");
				return false;
			}
			
			return true;
		} else {
			return false;
		}
	}

	/**
	 * Should we run the detection plugins despite having a directly detected IP address?
	 * @param now The time at the beginning of the calling method.
	 * @param peers The node's peers.
	 * @param nodeAddrs Our peers' addresses.
	 * @return True if we should run a detection.
	 */
	private bool ShouldDetectDespiteRealIP(long now, PeerNode[] peers, FreenetInetAddress[] nodeAddrs) {
		// We might still be firewalled?
		// First, check only once per day or startup
		if(now - lastDetectAttemptEndedTime < ((long)(12) * 3600000)) {
			if(logMINOR) Logger.Minor(this, "Node has directly detected IP and we have checked less than 12 hours ago");
			return false;
		}
		
		if(logMINOR) Logger.Minor(this, "Checking whether should detect despite real IP...");
		// Now, if we have two nodes with unique IPs which aren't ours
		// connected, we don't need to detect.
		HashSet<InetAddress> addressesConnected = null;
		bool hasOldPeers = false;
		foreach (PeerNode p in peers) {
			if(p.IsConnected() || (now - p.LastReceivedPacketTime() < ((long)(24) * 3600000))) {
				// Has been connected in the last 24 hours.
				// Unique IP address?
				Peer peer = p.GetPeer();
				if(peer != null){
					InetAddress addr = peer.GetAddress(false);
					if(p.IsConnected() && (addr != null) && IPUtil.IsValidAddress(peer.GetAddress(), false)) {
						// Connected node, on a real internet IP address.
						// Is it internal?
						bool @internal = false;
						foreach (FreenetInetAddress nodeAddr in nodeAddrs) {
							if(addr.JEquals(nodeAddr.GetAddress(false))) {
								// Internal
								@internal = true;
								break;
							}
						}
						if(!@internal) {
							// Real IP address
							if(addressesConnected == null)
								addressesConnected = new HashSet<InetAddress>();
							addressesConnected.JAdd(addr);
							if(addressesConnected.Size() > 2) {
								// 3 connected addresses, lets assume we have connectivity.
								if(logMINOR) Logger.Minor(this, "Node has directly detected IP and has connected to 3 real IPs");
								return false;
							}
						}
					}
				}
				long l = p.GetPeerAddedTime();
				if((l <= 0) || (now - l > ((long)(30) * 60000))) {
					hasOldPeers = true;
				}
			}
		}
		if(!hasOldPeers) {
			// No peers older than 30 minutes
			if(logMINOR) Logger.Minor(this, "Not detecting as less than 30 minutes old");
			return false;
		}
		return true;
	}

	private void StartDetect() {
		if(logMINOR) Logger.Minor(this, "Detecting...");
		lock (this) {
			failedRunners.Clear();
			foreach (IFredPluginIPDetector plugin in plugins) {
				if(runners.ContainsKey(plugin)) continue;
				DetectorRunner d = new DetectorRunner(this, plugin);
				runners.JPut(plugin, d);
				node.GetExecutor().Execute(d, "Plugin detector runner for "+plugin.GetType());
			}
		}
	}

	public partial class DetectorRunner : IRunnable {
	internal IPDetectorPluginManager outer;

		
		internal IFredPluginIPDetector plugin;

		public DetectorRunner(IPDetectorPluginManager outer, IFredPluginIPDetector detector) { this.outer = outer;
			plugin = detector;
		}

		public virtual void Kill() {
			outer.node.GetPluginManager().KillPlugin((IFredPlugin)plugin, 0);
		}

		public virtual void Run() {
			try {
				RealRun();
			} catch (Exception t) {
				Logger.Error(this, "Caught "+t, t);
			}
		}
		
		public virtual void RealRun() {
			if(logMINOR) Logger.Minor(this, "Running plugin detection");
			try {
				IList<DetectedIP> v = new List<DetectedIP>();
				DetectedIP[] detected = null;
				try {
					detected = plugin.GetAddress();
				} catch (Exception t) {
					Logger.Error(this, "Caught "+t, t);
				}
				if(detected != null) {
					foreach (DetectedIP d in detected)
						v.JAdd(d);
				}
				lock (outer) {
					outer.lastDetectAttemptEndedTime = Java.CurrentTimeMillis();
					bool failed = false;
					if(v.JIsEmpty()) {
						if(logMINOR) Logger.Minor(this, "No IPs found");
						failed = true;
					} else {
						failed = true;
						foreach (DetectedIP ip in v) {
							if(logMINOR) Logger.Minor(this, "Detected IP: "+ip+" for "+plugin);
							if(!((ip.publicAddress == null) || !IPUtil.IsValidAddress(ip.publicAddress, false))) {
								if(logMINOR) Logger.Minor(this, "Address checked out");
								failed = false;
							}
						}
					}
					if(failed) {
						if(logMINOR) Logger.Minor(this, "Failed");
						outer.failedRunners.JAdd(plugin);
						return;
					}
				}
				
				// Node does not know about individual interfaces, so just process the lot.
				
				// FIXME if we use the interfaces we should simply take the most popular conclusion for each one.
				
//				// Now tell the node
//				HashMap map = new LinkedHashMap();
//				for(int i=0;i<v.size();i++) {
//					DetectedIP d = (DetectedIP) v.get(i);
//					InetAddress addr = d.publicAddress;
//					if(!map.containsKey(addr)) {
//						map.put(addr, d);
//					} else {
//						DetectedIP oldD = (DetectedIP) map.get(addr);
//						if(!oldD.equals(d)) {
//							if(d.natType != DetectedIP.NOT_SUPPORTED) {
//								if(oldD.natType < d.natType) {
//									// Higher value = more restrictive.
//									// Assume the worst.
//									map.put(addr, d);
//								}
//							}
//						}
//					}
//				}
//				DetectedIP[] list = (DetectedIP[]) map.values().toArray(new DetectedIP[map.size()]);
				DetectedIP[] list = v.JToArray<DetectedIP>();
				int countOpen = 0;
				int countFullCone = 0;
				int countRestricted = 0;
				int countPortRestricted = 0;
				int countSymmetric = 0;
				int countClosed = 0;
				foreach (DetectedIP d in list) {
					Logger.Normal(this, "Detected IP: "+d.publicAddress+ " : type "+d.natType);
					Console.WriteLine("Detected IP: "+d.publicAddress+ " : type "+d.natType);
					switch(d.natType) {
					case DetectedIP.FULL_CONE_NAT:
						countFullCone++;
						break;
					case DetectedIP.FULL_INTERNET:
						countOpen++;
						break;
					case DetectedIP.NO_UDP:
						countClosed++;
						break;
					case DetectedIP.NOT_SUPPORTED:
						// Ignore
						break;
					case DetectedIP.RESTRICTED_CONE_NAT:
						countRestricted++;
						break;
					case DetectedIP.PORT_RESTRICTED_NAT:
						countPortRestricted++;
						break;
					case DetectedIP.SYMMETRIC_NAT:
					case DetectedIP.SYMMETRIC_UDP_FIREWALL:
						countSymmetric++;
						break;
					}
				}
				
				if(countClosed > 0 && (countOpen + countFullCone + countRestricted + countPortRestricted + countSymmetric) == 0) {
					outer.proxyAlert.SetAlert(outer.noConnectionAlert);
					outer.proxyAlert.IsValid(true);
					outer.connectionType = DetectedIP.NO_UDP;
				} else if(countSymmetric > 0 && (countOpen + countFullCone + countRestricted + countPortRestricted == 0)) {
					outer.proxyAlert.SetAlert(outer.symmetricAlert);
					outer.proxyAlert.IsValid(true);
					outer.connectionType = DetectedIP.SYMMETRIC_NAT;
				} else if(countPortRestricted > 0 && (countOpen + countFullCone + countRestricted == 0)) {
					outer.proxyAlert.SetAlert(outer.portRestrictedAlert);
					outer.proxyAlert.IsValid(true);
					outer.connectionType = DetectedIP.PORT_RESTRICTED_NAT;
				} else if(countRestricted > 0 && (countOpen + countFullCone == 0)) {
					outer.proxyAlert.SetAlert(outer.restrictedAlert);
					outer.proxyAlert.IsValid(true);
					outer.connectionType = DetectedIP.RESTRICTED_CONE_NAT;
				} else if(countFullCone > 0 && countOpen == 0) {
					outer.proxyAlert.IsValid(false);
					outer.connectionType = DetectedIP.FULL_CONE_NAT;
				} else if(countOpen > 0) {
					outer.proxyAlert.IsValid(false);
				}
				outer.detector.ProcessDetectedIPs(list);
				if(outer.connectionType == DetectedIP.NO_UDP) {
					SimpleUserAlert toRegister = null;
					lock (this) {
						if(outer.noConnectivityAlert == null)
							outer.noConnectivityAlert = toRegister =
								new SimpleUserAlert(false, outer.L10n("noConnectivityTitle"), outer.L10n("noConnectivity"), outer.L10n("noConnectivityShort"), IUserAlert.ERROR);
					}
					if(toRegister != null)
						outer.node.GetClientCore().GetAlerts().Register(toRegister);
				} else {
					IUserAlert toKill;
					lock (this) {
						toKill = outer.noConnectivityAlert;
						outer.noConnectivityAlert = null;
					}
					if(toKill != null)
						outer.node.GetClientCore().GetAlerts().Unregister(toKill);
				}
			} finally {
				bool finished;
				lock (outer) {
					outer.runners.JRemove(plugin);
					finished = outer.runners.JIsEmpty();
				}
				if(finished)
					outer.detector.HasDetectedPM();
			}
		}

	}
	
	private SimpleUserAlert noConnectivityAlert;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsEmpty() {
		return plugins.Length == 0;
	}

	public virtual void RegisterPortForwardPlugin(IFredPluginPortForward forward) {
		if(forward == null) throw new NullReferenceException();
		lock (this) {
			portForwardPlugins = JavaArrays.CopyOf(portForwardPlugins, portForwardPlugins.Length+1);
			portForwardPlugins[portForwardPlugins.Length-1] = forward;
		}
		if(logMINOR) Logger.Minor(this, "Registering a new port forward plugin : " + forward);
		forward.OnChangePublicPorts(node.GetPublicInterfacePorts(), this);
	}

	/**
	 * Remove a plugin.
	 */
	public virtual void UnregisterPortForwardPlugin(IFredPluginPortForward forward) {
		lock (this) {
			int count = 0;
			foreach (IFredPluginPortForward portForwardPlugin in portForwardPlugins) {
				if(portForwardPlugin == forward) count++;
			}
			if(count == 0) return;
			IFredPluginPortForward[] newPlugins = new IFredPluginPortForward[portForwardPlugins.Length - count];
			int x = 0;
			foreach (IFredPluginPortForward portForwardPlugin in portForwardPlugins) {
				if(portForwardPlugin != forward) newPlugins[x++] = portForwardPlugin;
			}
			portForwardPlugins = newPlugins;
		}
	}

	internal virtual void NotifyPortChange(ISet<ForwardPort> newPorts) {
		IFredPluginPortForward[] plugins;
		lock (this) {
			plugins = portForwardPlugins;
		}
		foreach (IFredPluginPortForward plugin in plugins) {
			node.GetExecutor().Execute(new Runnable_Anon1(this, newPorts, plugin), "Notify "+plugin+" of ports list change");
		}
	}

	public virtual void PortForwardStatus(IDictionary<ForwardPort, ForwardPortStatus> statuses) {
		ISet<ForwardPort> currentPorts = node.GetPublicInterfacePorts();
		foreach (ForwardPort p in currentPorts) {
			ForwardPortStatus status = statuses.JGet(p);
			if(status == null) continue;
			if(status.status == ForwardPortStatus.DEFINITE_SUCCESS) {
				Logger.Normal(this, "Succeeded forwarding "+p.name+" port "+p.portNumber+" for "+p.protocol+" - port forward definitely succeeded "+status.reasonString);
			} else if(status.status == ForwardPortStatus.PROBABLE_SUCCESS) {
				Logger.Normal(this, "Probably succeeded forwarding "+p.name+" port "+p.portNumber+" for "+p.protocol+" - port forward probably succeeded "+status.reasonString);
			} else if(status.status == ForwardPortStatus.MAYBE_SUCCESS) {
				Logger.Normal(this, "Maybe succeeded forwarding "+p.name+" port "+p.portNumber+" for "+p.protocol+" - port forward may have succeeded but strongly recommend out of band verification "+status.reasonString);
			} else if(status.status == ForwardPortStatus.DEFINITE_FAILURE) {
				Logger.Error(this, "Failed forwarding "+p.name+" port "+p.portNumber+" for "+p.protocol+" - port forward definitely failed "+status.reasonString);
			} else if(status.status == ForwardPortStatus.PROBABLE_FAILURE) {
				Logger.Error(this, "Probably failed forwarding "+p.name+" port "+p.portNumber+" for "+p.protocol+" - port forward probably failed "+status.reasonString);
			}
			// Not much more we can do / want to do for now
			// FIXME use status.externalPort.
		}
		node.GetExecutor().Execute(new Runnable(() => {
				MaybeRun();
			}), "Redetect IP after port forward changed");
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasDetectors() {
		return plugins.Length > 0;
	}

	public virtual void AddConnectionTypeBox(HTMLNode contentNode) {
		if(node.GetClientCore() == null) return;
		if(node.GetClientCore().GetAlerts() == null) return;
		if(proxyAlert == null) {
			Logger.Error(this, "start() not called yet?", new Exception("debug"));
			return;
		}
		if(proxyAlert.IsValid())
			contentNode.AddChild(node.GetClientCore().GetAlerts().RenderAlert(proxyAlert));
	}

	public virtual bool HasJSTUN() {
		return node.GetPluginManager().IsPluginLoadedOrLoadingOrWantLoad("JSTUN");
	}
	

	public partial class Runnable_Anon1 : IRunnable {
	internal IPDetectorPluginManager outer;

		internal ISet<ForwardPort> newPorts;
		internal IFredPluginPortForward plugin;
		internal Runnable_Anon1(IPDetectorPluginManager outer, ISet<ForwardPort> newPorts, IFredPluginPortForward plugin) : base() { this.outer = outer; this.newPorts = newPorts; this.plugin = plugin; }


				public virtual void Run() {
					try {
						plugin.OnChangePublicPorts(newPorts, outer);
					} catch (Exception t) {
						Logger.Error(this, "Changing public ports list on "+plugin+" threw: "+t, t);
					}
				}
				
			
	}
	public bool JIsEmpty() => IsEmpty();
}
