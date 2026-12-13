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

namespace Freenet.Node;

/**
 * Detect the IP address of the node. Doesn't return port numbers, doesn't have access to per-port
 * information (NodeCrypto - UdpSocketHandler etc).
 */
public partial class NodeIPDetector {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeIPDetector));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NodeIPDetector));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/** Parent node */
	internal Freenet.Node.Node node;
	/** Ticker */
	/** Explicit forced IP address */
	internal FreenetInetAddress overrideIPAddress;
	/** Explicit forced IP address in string form because we want to keep it even if it's invalid and therefore unused */
	internal string overrideIPAddressString;
	/** config: allow bindTo localhost? */
	internal bool allowBindToLocalhost;
	/** IP address from last time */
	internal FreenetInetAddress oldIPAddress;
	/** Detected IP's and their NAT status from plugins */
	internal DetectedIP[] pluginDetectedIPs;
	/** Last detected IP address */
	internal FreenetInetAddress[] lastIPAddress;
	
	public partial class MinimumMTU {
	internal NodeIPDetector outer;
	internal MinimumMTU(NodeIPDetector outer) { this.outer = outer; }

		
		/** The minimum reported MTU on all detected interfaces */
		internal int minimumMTU = int.MaxValue;

		/** Report a new MTU from an interface or detector.
		 * If the minimum MTU has changed, returns true. */
		internal virtual bool Report(int mtu) {
			if(mtu <= 0) return false;
			if(mtu < minimumMTU) {
				Logger.Normal(this, "Reducing the MTU to "+minimumMTU);
				minimumMTU = mtu;
				return true;
			}
			return false;
		}

		public virtual int Get() {
			return minimumMTU > 0 ? minimumMTU : 1500;
		}

		public int JGet() => Get();
}
	
	private readonly MinimumMTU minimumMTUIPv4;
	private readonly MinimumMTU minimumMTUIPv6;
	
	/** IP address detector */
	private readonly IPAddressDetector ipDetector;
	/** Plugin manager for plugin IP address detectors e.g. STUN */
	internal IPDetectorPluginManager ipDetectorManager;
	/** UserAlert shown when ipAddressOverride has a hostname/IP address syntax error */
	private InvalidAddressOverrideUserAlert invalidAddressOverrideAlert;
	private bool hasValidAddressOverride;
	/** UserAlert shown when we can't detect an IP address */
	private IPUndetectedUserAlert primaryIPUndetectedAlert;
	// FIXME redundant? see lastIPAddress
	internal FreenetInetAddress[] lastIP;
	/** Set when we have grounds to believe that we may be behind a symmetric NAT. */
	internal bool maybeSymmetric;
	/** Have the detector plugins been queried (or found to be non-existent)? */
	private bool hasDetectedPM;
	/** Have we checked peers and local interfaces for our IP address? */
	private bool hasDetectedIAD;
	/** Subsidiary detectors: NodeIPPortDetector's which rely on this object */
	private NodeIPPortDetector[] portDetectors;
	private bool hasValidIP;
	private bool firstDetection;
	
	internal SimpleUserAlert maybeSymmetricAlert;
	
	public NodeIPDetector(Freenet.Node.Node node) { this.minimumMTUIPv4 = new MinimumMTU(this); this.minimumMTUIPv6 = new MinimumMTU(this); this.firstDetection = true;
		this.node = node;
		ipDetectorManager = new IPDetectorPluginManager(node, this);
		ipDetector = new IPAddressDetector(((long)(10) * 1000), this);
		invalidAddressOverrideAlert = new InvalidAddressOverrideUserAlert(node);
		primaryIPUndetectedAlert = new IPUndetectedUserAlert(node);
		portDetectors = new NodeIPPortDetector[0];
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddPortDetector(NodeIPPortDetector detector) {
		portDetectors = JavaArrays.CopyOf(portDetectors, portDetectors.Length+1);
		portDetectors[portDetectors.Length - 1] = detector;
	}
	
	/**
	 * What is my IP address? Use all globally available information (everything which isn't
	 * specific to a given port i.e. opennet or darknet) to determine our current IP addresses.
	 * Will include more than one IP in many cases when we are not strictly multi-homed. For 
	 * example, if we have a DNS name set, we will usually return an IP as well.
	 * 
	 * Will warn the user with a UserAlert if we don't have sufficient information.
	 */
	internal virtual FreenetInetAddress[] DetectPrimaryIPAddress(bool dumpLocalAddresses) {
		bool addedValidIP = false;
		Logger.Minor(this, "Redetecting IPs...");
		List<FreenetInetAddress> addresses = new List<FreenetInetAddress>();
		if(overrideIPAddress != null) {
			// If the IP is overridden and the override is valid, the override has to be the first element.
			// overrideIPAddress will be null if the override is invalid
			addresses.JAdd(overrideIPAddress);
			if(overrideIPAddress.IsRealInternetAddress(false, true, allowBindToLocalhost))
				addedValidIP = true;
		}
		
		if(!node.DontDetect()) {
			addedValidIP |= InnerDetect(addresses);
		}
		
	   	if(node.GetClientCore() != null) {
	   		bool hadValidIP;
	   		lock (this) {
	   			hadValidIP = hasValidIP;
	   			hasValidIP = addedValidIP;
	   			if(firstDetection) {
	   				hadValidIP = !addedValidIP;
	   				firstDetection = false;
	   			}
	   		}
	   		if(hadValidIP != addedValidIP) {
	   			if (addedValidIP) {
	   				if(logMINOR) Logger.Minor(this, "Got valid IP");
	   				OnAddedValidIP();
	   			} else {
	   				if(logMINOR) Logger.Minor(this, "No valid IP");
	   				OnNotAddedValidIP();
	   			}
	   		}
	   	} else if(logMINOR)
	   		Logger.Minor(this, "Client core not loaded");
	   	lock (this) {
	   		hasValidIP = addedValidIP;
	   	}
	   	lastIPAddress = addresses.JToArray<FreenetInetAddress>();
	   	if(dumpLocalAddresses) {
	   		List<FreenetInetAddress> filtered = new List<FreenetInetAddress>(lastIPAddress.Length);
	   		foreach (FreenetInetAddress addr in lastIPAddress) {
	   			if(addr == null) continue;
	   			if(addr == overrideIPAddress && addr.HasHostnameNoIP())
	   				filtered.JAdd(addr);
	   			else if(addr.HasHostnameNoIP()) continue;
	   			else if(IPUtil.IsValidAddress(addr.GetAddress(), false))
	   				filtered.JAdd(addr);
	   		}
	   		return filtered.JToArray<FreenetInetAddress>();
	   	}
	   	return lastIPAddress;
	}
	
	internal virtual bool HasValidIP() {
		lock (this) {
			return hasValidIP;
		}
	}
	
	private void OnAddedValidIP() {
		node.GetClientCore().GetAlerts().Unregister(primaryIPUndetectedAlert);
		node.OnAddedValidIP();
	}
	
	private void OnNotAddedValidIP() {
		node.GetClientCore().GetAlerts().Register(primaryIPUndetectedAlert);
	}
	
	/**
	 * Core of the IP detection algorithm.
	 * @param addresses
	 * @return whether the IP was valid and was added.
	 */
	private bool InnerDetect(IList<FreenetInetAddress> addresses) {
		bool addedValidIP = false;
		InetAddress[] detectedAddrs = ipDetector.GetAddressNoCallback();
		; // Assert(detectedAddrs != null)
		lock (this) {
			hasDetectedIAD = true;
		}
		foreach (InetAddress detectedAddr in detectedAddrs) {
			FreenetInetAddress addr = new FreenetInetAddress(detectedAddr);
			if(!addresses.JContains(addr)) {
				Logger.Normal(this, "Detected IP address: "+addr);
				addresses.JAdd(addr);
				if(addr.IsRealInternetAddress(false, false, false))
					addedValidIP = true;
			}
		}
		
		if((pluginDetectedIPs != null) && (pluginDetectedIPs.Length > 0)) {
			foreach (DetectedIP pluginDetectedIP in pluginDetectedIPs) {
				InetAddress addr = pluginDetectedIP.publicAddress;
				if(addr == null) continue;
				FreenetInetAddress a = new FreenetInetAddress(addr);
				if(!addresses.JContains(a)) {
					Logger.Normal(this, "Plugin detected IP address: "+a);
					addresses.JAdd(a);
					if(a.IsRealInternetAddress(false, false, false))
						addedValidIP = true;
				}
			}
		}
		
		bool hadAddedValidIP = addedValidIP;
		
		int confidence = 0;
		
		// Try to pick it up from our connections
		if(node.GetPeers() != null) {
			PeerNode[] peerList = node.GetPeers().MyPeers();
			IDictionary<FreenetInetAddress,int> countsByPeer = new JavaHashMap<FreenetInetAddress,int>();
			// FIXME use a standard mutable int object, we have one somewhere
			foreach (PeerNode pn in peerList) {
				if(!pn.IsConnected()) {
					if(logDEBUG) Logger.Minor(this, "Not connected");
					continue;
				}
				if(!pn.IsRealConnection()) {
					// Only let seed server connections through.
					// We have to trust them anyway.
					if(!(pn is SeedServerPeerNode)) continue;
					if(logMINOR) Logger.Minor(this, "Not a real connection and not a seed node: "+pn);
				}
				if(logMINOR) Logger.Minor(this, "Maybe a usable connection for IP: "+pn);
				Peer p = pn.GetRemoteDetectedPeer();
				if(logMINOR) Logger.Minor(this, "Remote detected peer: "+p);
				if(p == null || p.IsNull()) continue;
				FreenetInetAddress addr = p.GetFreenetAddress();
				if(logMINOR) Logger.Minor(this, "Address: "+addr);
				if(addr == null) continue;
				if(!IPUtil.IsValidAddress(addr.GetAddress(false), false)) {
					if(logMINOR) Logger.Minor(this, "Address not valid");
					continue;
				}
				if(logMINOR)
					Logger.Minor(this, "Peer "+pn.GetPeer()+" thinks we are "+addr);
				if(countsByPeer.ContainsKey(addr)) {
					countsByPeer.JPut(addr, countsByPeer.JGet(addr) + 1);
				} else {
					countsByPeer.JPut(addr, 1);
				}
			}
			if(countsByPeer.Size() == 1) {
                KeyValuePair<FreenetInetAddress, int> countByPeer = countsByPeer.Iterator().Next();
				FreenetInetAddress addr = countByPeer.GetKey();
				confidence = countByPeer.GetValue();
				Logger.Minor(this, "Everyone agrees we are "+addr);
				if(!addresses.JContains(addr)) {
					if(addr.IsRealInternetAddress(false, false, false))
						addedValidIP = true;
					addresses.JAdd(addr);
				}
			} else if(countsByPeer.Size() > 1) {
				// Take two most popular addresses.
				FreenetInetAddress best = null;
				FreenetInetAddress secondBest = null;
				int bestPopularity = 0;
				int secondBestPopularity = 0;
				foreach (KeyValuePair<FreenetInetAddress,int> entry in countsByPeer) {
					FreenetInetAddress cur = entry.GetKey();
					int curPop = entry.GetValue();
					Logger.Minor(this, "Detected peer: "+cur+" popularity "+curPop);
					if(curPop >= bestPopularity) {
						secondBestPopularity = bestPopularity;
						bestPopularity = curPop;
						secondBest = best;
						best = cur;
					}
				}
				if(best != null) {
					bool hasRealDetectedAddress = false;
					foreach (InetAddress detectedAddr in detectedAddrs) {
						if(IPUtil.IsValidAddress(detectedAddr, false))
							hasRealDetectedAddress = true;
					}
					if((bestPopularity > 1) || !hasRealDetectedAddress) {
 						if(!addresses.JContains(best)) {
							Logger.Minor(this, "Adding best peer "+best+" ("+bestPopularity+ ')');
							addresses.JAdd(best);
							if(best.IsRealInternetAddress(false, false, false))
								addedValidIP = true;
						}
 						confidence = bestPopularity;
						if((secondBest != null) && (secondBestPopularity > 1)) {
							if(!addresses.JContains(secondBest)) {
								Logger.Minor(this, "Adding second best peer "+secondBest+" ("+secondBest+ ')');
								addresses.JAdd(secondBest);
								if(secondBest.IsRealInternetAddress(false, false, false))
									addedValidIP = true;
							}
						}
					}
				}
			}
		}
		
		// Add the old address only if we have no choice, or if we only have the word of two peers to go on.
		if((!(hadAddedValidIP || confidence > 2)) && (oldIPAddress != null) && !oldIPAddress.JEquals(overrideIPAddress)) {
			addresses.JAdd(oldIPAddress);
			// Don't set addedValidIP.
			// There is an excellent chance that this is out of date.
			// So we still want to nag the user, until we have some confirmation.
		}
		
	   	return addedValidIP;
	}
	
	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("NodeIPDetector."+key);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("NodeIPDetector."+key, pattern, value);
	}

	internal virtual FreenetInetAddress[] GetPrimaryIPAddress(bool dumpLocal) {
		if(lastIPAddress == null) return DetectPrimaryIPAddress(dumpLocal);
		return lastIPAddress;
	}
	
	public virtual bool HasDirectlyDetectedIP() {
		InetAddress[] addrs = ipDetector.GetAddress(node.GetExecutor());
		if(addrs == null || addrs.Length == 0) return false;
		foreach (InetAddress addr in addrs) {
			if(IPUtil.IsValidAddress(addr, false)) {
				if(logMINOR)
					Logger.Minor(this, "Has a directly detected IP: "+addr);
				return true;
			}
		}
		return false;
	}

	/**
	 * Process a list of DetectedIP's from the IP detector plugin manager.
	 * DetectedIP's can tell us what kind of NAT we are behind as well as our public
	 * IP address.
	 */
	public virtual void ProcessDetectedIPs(DetectedIP[] list) {
		pluginDetectedIPs = list;
		foreach (DetectedIP pluginDetectedIP in pluginDetectedIPs)
		    ReportMTU(pluginDetectedIP.mtu, pluginDetectedIP.publicAddress is Inet6Address);
		RedetectAddress();
	}

	/**
	 * Is called by IPAddressDetector to inform NodeIPDetector about the MTU
	 * associated to this interface
	 */
        public virtual void ReportMTU(int mtu, bool forIPv6) {
	    bool mtuChanged = false;
	    if(forIPv6)
		mtuChanged |= minimumMTUIPv6.Report(mtu);
	    else	
		mtuChanged |= minimumMTUIPv4.Report(mtu);

	    if (mtuChanged) node.UpdateMTU();
        }

	public virtual void RedetectAddress() {
		FreenetInetAddress[] newIP = DetectPrimaryIPAddress(false);
		NodeIPPortDetector[] detectors;
		lock (this) {
			if(JavaArrays.Equals(newIP, lastIP)) return;
			lastIP = newIP;
			detectors = portDetectors;
		}
		foreach (NodeIPPortDetector detector in detectors)
			detector.Update();
		node.WriteNodeFile();
	}

	public virtual void SetOldIPAddress(FreenetInetAddress freenetAddress) {
		this.oldIPAddress = freenetAddress;
	}

	public virtual int RegisterConfigs(SubConfig nodeConfig, int sortOrder) {
		// IP address override
		nodeConfig.Register("ipAddressOverride", "", sortOrder++, true, false, "NodeIPDectector.ipOverride", 
				"NodeIPDectector.ipOverrideLong", 
				new StringCallback_Anon1(this));
		
		hasValidAddressOverride = true;
		overrideIPAddressString = nodeConfig.GetString("ipAddressOverride");
		if(overrideIPAddressString.JIsEmpty())
			overrideIPAddress = null;
		else {
			try {
				overrideIPAddress = new FreenetInetAddress(overrideIPAddressString, false, true);
			} catch (HostnameSyntaxException e) {
				lock (this) {
					hasValidAddressOverride = false;
				}
				string msg = "Invalid IP override syntax: "+overrideIPAddressString+" in config: "+e.Message;
				Logger.Error(this, msg);
				Console.Error.WriteLine(msg+" but starting up anyway, ignoring the configured IP override");
				overrideIPAddress = null;
			} catch (UnknownHostException e) {
				// **FIXME** This never happens for this reason with current FreenetInetAddress(String, boolean, boolean) code; perhaps it needs review?
				string msg = "Unknown host: "+overrideIPAddressString+" in config: "+e.Message;
				Logger.Error(this, msg);
				Console.Error.WriteLine(msg+" but starting up anyway with no IP override");
				overrideIPAddress = null;
			}
		}
		
		// Temporary IP address hint
		
		nodeConfig.Register("tempIPAddressHint", "", sortOrder++, true, false, "NodeIPDectector.tempAddressHint", "NodeIPDectector.tempAddressHintLong", new StringCallback_Anon2(this));
		
		string ipHintString = nodeConfig.GetString("tempIPAddressHint");
		if(!ipHintString.JIsEmpty()) {
			try {
				oldIPAddress = new FreenetInetAddress(ipHintString, false);
			} catch (UnknownHostException e) {
				string msg = "Unknown host: "+ipHintString+" in config: "+e.Message;
				Logger.Error(this, msg);
				Console.Error.WriteLine(msg);
				oldIPAddress = null;
			}
		}

		// allow binding to localhost, 127.0.0.1, ...?

		nodeConfig.Register("allowBindToLocalhost", false, sortOrder++, true, false, "NodeIPDetector.allowBindToLocalhost", "NodeIPDetector.allowBindToLocalhostLong", BooleanCallback.From(
		  () => allowBindToLocalhost,
		  value => {
			if (!Equals(allowBindToLocalhost, value)) {
				allowBindToLocalhost = value;
				throw new NodeNeedRestartException("allowBindToLocalhost needs a restart");
			}
		  }));
		allowBindToLocalhost = nodeConfig.GetBoolean("allowBindToLocalhost");

		return sortOrder;
	}

	/** Start all IP detection related processes */
	public virtual void Start() {
		bool haveValidAddressOverride = HasValidAddressOverride();
		if(!haveValidAddressOverride) {
			OnNotGetValidAddressOverride();
		}
		node.GetExecutor().Execute(ipDetector, "IP address re-detector");
		RedetectAddress();
		// 60 second delay for inserting ARK to avoid reinserting more than necessary if we don't detect IP on startup.
		// Not a FastRunnable as it can take a while to start the insert
		node.GetTicker().QueueTimedJob(new Runnable_Anon1(this), ((long)(60) * 1000));
	}

	public virtual void OnConnectedPeer() {
		// Run off thread, but at high priority.
		// Initial messages don't need an up to date IP for the node itself, but
		// announcements do. However announcements are not sent instantly.
		node.GetExecutor().Execute(new PrioRunnable(() => {
				ipDetectorManager.MaybeRun();
			}, NativeThread.HIGH_PRIORITY));
	}

	public virtual void RegisterIPDetectorPlugin(IFredPluginIPDetector detector) {
		ipDetectorManager.RegisterDetectorPlugin(detector);
	}

	public virtual void UnregisterIPDetectorPlugin(IFredPluginIPDetector detector) {
		ipDetectorManager.UnregisterDetectorPlugin(detector);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsDetecting() {
		return !(hasDetectedPM && hasDetectedIAD);
	}

	internal virtual void HasDetectedPM() {
		if(logMINOR)
			Logger.Minor(this, "hasDetectedPM() called", new Exception("debug"));
		lock (this) {
			hasDetectedPM = true;
		}
	}

	public virtual int GetMinimumDetectedMTU(bool ipv6) {
		return ipv6 ? minimumMTUIPv6.Get() : minimumMTUIPv4.Get();
	}

	public virtual int GetMinimumDetectedMTU() {
		return Math.Min(minimumMTUIPv4.Get(), minimumMTUIPv6.Get());
	}

	public virtual void SetMaybeSymmetric() {
		if(ipDetectorManager != null && ipDetectorManager.JIsEmpty()) {
			if(maybeSymmetricAlert == null) {
				maybeSymmetricAlert = new SimpleUserAlert(true, L10n("maybeSymmetricTitle"), 
						L10n("maybeSymmetric"), L10n("maybeSymmetricShort"), IUserAlert.ERROR);
			}
			if(node.GetClientCore() != null && node.GetClientCore().GetAlerts() != null)
				node.GetClientCore().GetAlerts().Register(maybeSymmetricAlert);
		} else {
			if(maybeSymmetricAlert != null)
				node.GetClientCore().GetAlerts().Unregister(maybeSymmetricAlert);
		}
	}

	public virtual void RegisterPortForwardPlugin(IFredPluginPortForward forward) {
		ipDetectorManager.RegisterPortForwardPlugin(forward);
	}

	public virtual void UnregisterPortForwardPlugin(IFredPluginPortForward forward) {
		ipDetectorManager.UnregisterPortForwardPlugin(forward);
	}
	
	//TODO: ugly: deal with multiple instances properly
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RegisterBandwidthIndicatorPlugin(IFredPluginBandwidthIndicator indicator) {
		bandwidthIndicator = indicator;
	}
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UnregisterBandwidthIndicatorPlugin(IFredPluginBandwidthIndicator indicator) {
		bandwidthIndicator = null;
	}
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IFredPluginBandwidthIndicator GetBandwidthIndicator() {
		return bandwidthIndicator;
	}
	private IFredPluginBandwidthIndicator bandwidthIndicator;
	
	internal virtual bool HasValidAddressOverride() {
		lock (this) {
			return hasValidAddressOverride;
		}
	}
	
	private void OnGetValidAddressOverride() {
		node.GetClientCore().GetAlerts().Unregister(invalidAddressOverrideAlert);
	}
	
	private void OnNotGetValidAddressOverride() {
		node.GetClientCore().GetAlerts().Register(invalidAddressOverrideAlert);
	}

	public virtual void AddConnectionTypeBox(HTMLNode contentNode) {
		ipDetectorManager.AddConnectionTypeBox(contentNode);
	}

	public virtual bool NoDetectPlugins() {
		return !ipDetectorManager.HasDetectors();
	}

	public virtual bool HasJSTUN() {
		return ipDetectorManager.HasJSTUN();
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class StringCallback_Anon1 : StringCallback {
	internal NodeIPDetector outer;

		internal StringCallback_Anon1(NodeIPDetector outer) : base() { this.outer = outer; }


			public override string Get() {
				if(outer.overrideIPAddressString == null) return "";
				else return outer.overrideIPAddressString;
			}
			
			public override void Set(string val) {
				bool hadValidAddressOverride = outer.HasValidAddressOverride();
				// FIXME do we need to tell anyone?
				if(val.JIsEmpty()) {
					// Set to null
					outer.overrideIPAddressString = val;
					outer.overrideIPAddress = null;
					outer.lastIPAddress = null;
					outer.RedetectAddress();
					return;
				}
				FreenetInetAddress addr;
				try {
					addr = new FreenetInetAddress(val, false, true);
				} catch (HostnameSyntaxException e) {
					throw new InvalidConfigValueException(outer.L10n("unknownHostErrorInIPOverride", "error", "hostname or IP address syntax error"));
				} catch (UnknownHostException e) {
					throw new InvalidConfigValueException(outer.L10n("unknownHostErrorInIPOverride", "error", e.Message));
				}
				// Compare as IPs.
				if(addr.JEquals(outer.overrideIPAddress)) return;
				outer.overrideIPAddressString = val;
				outer.overrideIPAddress = addr;
				outer.lastIPAddress = null;
				lock (this) {
					outer.hasValidAddressOverride = true;
				}
				if(!hadValidAddressOverride) {
					outer.OnGetValidAddressOverride();
				}
				outer.RedetectAddress();
			}
		
		public string JGet() => Get();
}

	public partial class StringCallback_Anon2 : StringCallback {
	internal NodeIPDetector outer;

		internal StringCallback_Anon2(NodeIPDetector outer) : base() { this.outer = outer; }


			public override string Get() {
				return "";
			}
			
			public override void Set(string val) {
				if(val.JIsEmpty()) {
					return;
				}
				if(outer.overrideIPAddress != null) return;
				try {
					outer.oldIPAddress = new FreenetInetAddress(val, false);
				} catch (UnknownHostException e) {
					throw new InvalidConfigValueException("Unknown host: "+e.Message);
				}
				outer.RedetectAddress();
			}
		
		public string JGet() => Get();
}

	public partial class Runnable_Anon1 : IRunnable {
	internal NodeIPDetector outer;

		internal Runnable_Anon1(NodeIPDetector outer) : base() { this.outer = outer; }

			public virtual void Run() {
				NodeIPPortDetector[] detectors;
				lock (this) {
					detectors = outer.portDetectors;
				}
				foreach (NodeIPPortDetector detector in detectors)
					detector.StartARK();
			}
		
	}
}
