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
using Type = Freenet.Node.UserAlerts.IUserEvent.Type;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Decide whether to announce, and announce if necessary to a node in the
 * routing table, or to a seednode.
 * @author toad
 */
public partial class Announcer {
	private static bool logMINOR;
	private readonly Freenet.Node.Node node;
	private readonly OpennetManager om;
	private const int STATUS_LOADING = 0;
	private const int STATUS_CONNECTING_SEEDNODES = 1;
	private const int STATUS_NO_SEEDNODES = -1;
	private int runningAnnouncements;
	/** We want to announce to 5 different seednodes. */
	private const int WANT_ANNOUNCEMENTS = 5;
	private int sentAnnouncements;
	private long startTime;
	private long timeAddedSeeds;
	private static readonly long MIN_ADDED_SEEDS_INTERVAL = ((long)(60) * 1000);
	/** After we have sent 3 announcements, wait for 30 seconds before sending 3 more if we still have no connections. */
	internal static readonly long COOLING_OFF_PERIOD = ((long)(30) * 1000);
	/** Pubkey hashes of nodes we have announced to */
	private readonly HashSet<ByteArrayWrapper> announcedToIdentities;
	/** IPs of nodes we have announced to. Maybe this should be first-two-bytes, but I'm not sure how to do that with IPv6. */
	private readonly HashSet<InetAddress> announcedToIPs;
	/** How many nodes to connect to at once? */
	private const int CONNECT_AT_ONCE = 15;
	/** Do not announce if there are more than this many opennet peers connected */
	private const int MIN_OPENNET_CONNECTED_PEERS = 10;
	private static readonly long NOT_ALL_CONNECTED_DELAY = ((long)(60) * 1000);
	private static readonly long RETRY_MISSING_SEEDNODES_DELAY = ((long)(30) * 1000);
	/** Total nodes added by announcement so far */
	private int announcementAddedNodes;
	/** Total nodes that didn't want us so far */
	private int announcementNotWantedNodes;

	internal Announcer(OpennetManager om) { this.announcementDisabledAlert = 
		new SimpleUserAlert_Anon1(this); this.started = false; this.checker = new Runnable(() => {
			int running;
			lock (this) {
				running = runningAnnouncements;
			}
			if(EnoughPeers()) {
				foreach (SeedServerPeerNode pn in node.GetPeers().GetConnectedSeedServerPeersVector(null)) {
					node.GetPeers().DisconnectAndRemove(pn, true, true, false);
				}
				// Re-check every minute. Something bad might happen (e.g. cpu starvation), causing us to have to reseed.
				node.GetTicker().QueueTimedJob(new Runnable(() => {
						MaybeSendAnnouncement();
					}), "Check whether we need to announce", RETRY_DELAY, false, true);
			} else {
				node.GetTicker().QueueTimedJob(new Runnable(() => {
						MaybeSendAnnouncement();
					}), "Check whether we need to announce", RETRY_DELAY, false, true);
				if(running != 0)
					MaybeSendAnnouncement();
			}
		});
		this.om = om;
		this.node = om.GetNode();
		announcedToIdentities = new HashSet<ByteArrayWrapper>();
		announcedToIPs = new HashSet<InetAddress>();
	}

	protected internal virtual void Start() {
		if(!node.IsOpennetEnabled()) return;
		int darkPeers = node.GetPeers().GetDarknetPeers().Length;
		int openPeers = node.GetPeers().GetOpennetPeers().Length;
		int oldOpenPeers = om.CountOldOpennetPeers();
		if(darkPeers + openPeers + oldOpenPeers == 0) {
			// We know opennet is enabled.
			// We have no peers AT ALL.
			// So lets connect to a few seednodes, and attempt an announcement.
			Console.Error.WriteLine("Attempting announcement to seednodes...");
			lock (this) {
				RegisterEvent(STATUS_LOADING);
				started = true;
			}
			ConnectSomeSeednodes();
		} else {
			Console.WriteLine("Not attempting immediate announcement: dark peers="+darkPeers+" open peers="+openPeers+" old open peers="+oldOpenPeers+" - will wait 1 minute...");
			// Wait a minute, then check whether we need to seed.
			node.GetTicker().QueueTimedJob(new Runnable_Anon1(this), MIN_ADDED_SEEDS_INTERVAL);
		}
	}

	private void RegisterEvent(int eventStatus) {
		node.GetClientCore().GetAlerts().Register(new AnnouncementUserEvent(this, eventStatus));
	}

	private void ConnectSomeSeednodes() {
		if(!node.IsOpennetEnabled()) return;
		bool announceNow = false;
		if(logMINOR)
			Logger.Minor(this, "Connecting some seednodes...");
		IList<SimpleFieldSet> seeds = Announcer.ReadSeednodes(NodeFile.Seednodes.GetFile(node));
		Console.WriteLine("Trying to connect to "+seeds.Size()+" seednodes...");
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(now - timeAddedSeeds < MIN_ADDED_SEEDS_INTERVAL) return;
			timeAddedSeeds = now;
			if(seeds.JIsEmpty()) {
				RegisterEvent(STATUS_NO_SEEDNODES);
        /*
         * Developers might run nodes in empty directories instead of one made by an installer.
         * They can copy in the seed nodes file, so check for it periodically to support loading it
         * without the need to restart the node.
         *
         * TODO: If the seed nodes file is found it does not unregister the STATUS_NO_SEEDNODES
         * event.
         */
				node.GetTicker().QueueTimedJob(new Runnable(() => {
						MaybeSendAnnouncement();
					}), Announcer.RETRY_MISSING_SEEDNODES_DELAY);
				return;
			} else {
				RegisterEvent(STATUS_CONNECTING_SEEDNODES);
			}
		}
		// Try to connect to some seednodes.
		// Once they are connected they will report back and we can attempt an announcement.

		int count = ConnectSomeNodesInner(seeds);
		bool stillConnecting = false;
		IList<SeedServerPeerNode> tryingSeeds = node.GetPeers().GetSeedServerPeersVector();
		lock (this) {
			foreach (SeedServerPeerNode seed in tryingSeeds) {
				if(!announcedToIdentities.JContains(new ByteArrayWrapper(seed.peerECDSAPubKeyHash))) {
					// Either:
					// a) we are still trying to connect to this node,
					// b) there is a race condition and we haven't sent the announcement yet despite connecting, or
					// c) something is severely broken and we didn't send an announcement.
					// In any of these cases, we want to delay for 1 minute before resetting the connection process and connecting to everyone.
					stillConnecting = true;
					break;
				}
			}
			if(logMINOR)
				Logger.Minor(this, "count = "+count+
						" announced = "+announcedToIdentities.Size()+" running = "+runningAnnouncements+" still connecting "+stillConnecting);
			if(count == 0 && runningAnnouncements == 0) {
				// No more peers to connect to, and no announcements running.
				// Are there any peers which we are still trying to connect to?
				if(stillConnecting) {
					// Give them another minute.
					if(logMINOR)
						Logger.Minor(this, "Will clear announced-to in 1 minute...");
					node.GetTicker().QueueTimedJob(new Runnable_Anon2(this), NOT_ALL_CONNECTED_DELAY);
				} else {
					// We connected to all the seeds.
					// No point waiting!
					announcedToIdentities.Clear();
					announcedToIPs.Clear();
					announceNow = true;
				}
			}
		}
		node.GetDNSRequester().ForceRun();
		// If none connect in a minute, try some more.
		node.GetTicker().QueueTimedJob(new Runnable_Anon3(this), announceNow ? 0 : MIN_ADDED_SEEDS_INTERVAL);
	}

	// Synchronize to protect announcedToIdentities and prevent running in parallel.
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private int ConnectSomeNodesInner(IList<SimpleFieldSet> seeds) {
		if(logMINOR)
			Logger.Minor(this, "Connecting some seednodes from "+seeds.Size());
		int count = 0;
		while(count < CONNECT_AT_ONCE) {
			if(seeds.JIsEmpty()) break;
			SimpleFieldSet fs = ListUtils.RemoveRandomBySwapLastSimple(node.GetRandom(), seeds);
			try {
				SeedServerPeerNode seed =
					new SeedServerPeerNode(fs, node, om.GetCrypto(), false);
				if(node.WantAnonAuth(true) && JavaArrays.Equals(node.GetOpennetPubKeyHash(), seed.peerECDSAPubKeyHash)) {
                                    if(logMINOR)
                                        Logger.Minor("Not adding: I am a seednode attempting to connect to myself!", seed.UserToString());
                                    continue;
                                }
                                if(announcedToIdentities.JContains(new ByteArrayWrapper(seed.peerECDSAPubKeyHash))) {
					if(logMINOR)
						Logger.Minor(this, "Not adding: already announced-to: "+seed.UserToString());
					continue;
				}
				if(logMINOR)
					Logger.Minor(this, "Trying to connect to seednode "+seed);
				if(node.GetPeers().AddPeer(seed)) {
					count++;
					if(logMINOR)
						Logger.Minor(this, "Connecting to seednode "+seed);
				} else {
					if(logMINOR)
						Logger.Minor(this, "Not connecting to seednode "+seed);
				}
			} catch (FSParseException e) {
				Logger.Error(this, "Invalid seed in file: "+e+" for\n"+fs, e);
				continue;
			} catch (PeerParseException e) {
				Logger.Error(this, "Invalid seed in file: "+e+" for\n"+fs, e);
				continue;
			} catch (ReferenceSignatureVerificationException e) {
				Logger.Error(this, "Invalid seed in file: "+e+" for\n"+fs, e);
				continue;
			} catch (PeerTooOldException e) {
                Logger.Error(this, "Invalid seed in file: "+e+" for\n"+fs, e);
                continue;
            }
		}
		if(logMINOR) Logger.Minor(this, "connectSomeNodesInner() returning "+count);
		return count;
	}

	public static IList<SimpleFieldSet> ReadSeednodes(FileInfo file) {
		IList<SimpleFieldSet> list = new List<SimpleFieldSet>();
		Stream fis = null;
		try {
			fis = JavaIO.OpenRead(file);
			Stream bis = new BufferedInputStream(fis);
			TextReader isr = JavaCharsets.NewReader(bis, Encoding.UTF8);
			TextReader br = isr;
			while(true) {
				try {
					SimpleFieldSet fs = new SimpleFieldSet(br, false, false, true, false);
					if(!fs.JIsEmpty())
						list.JAdd(fs);
				} catch (EOFException e) {
					return list;
				} catch (IOException e) {
					Logger.Error(typeof(Announcer), "Error while reading seednodes from " + file, e);
					// Continue reading. If this entry failed, we still want the following noderefs.
					// Read a line to advance the parsing position and avoid an endless loop.
					br.ReadLine();
				}
			}
		} catch (IOException e) {
			Logger.Error(typeof(Announcer), "Unexpected error while reading seednodes from " + file, e);
			return list;
		} finally {
			Closer.Close(fis);
		}
	}

	protected internal virtual void Stop() {
		// Do nothing at present
	}

	private long timeGotEnoughPeers = -1;
	private readonly object timeGotEnoughPeersLock = new object();
	private bool killedAnnouncementTooOld;

	public virtual int GetAnnouncementThreshold() {
		// First, do we actually need to announce?
		int target = Math.Min(MIN_OPENNET_CONNECTED_PEERS, om.GetNumberOfConnectedPeersToAimIncludingDarknet() / 2);
		return target;
	}

	private SimpleUserAlert announcementDisabledAlert;

	
	/** @return True if we have enough peers that we don't need to announce. */
	internal virtual bool EnoughPeers() {
		if(om.Stopping()) return true;
		// Do we want to send an announcement to the node?
		int opennetCount = node.GetPeers().CountConnectedPeers();
		int target = GetAnnouncementThreshold();
		if(opennetCount >= target) {
			if(logMINOR)
				Logger.Minor(this, "We have enough opennet peers: "+opennetCount+" > "+target+" since "+(Java.CurrentTimeMillis()-timeGotEnoughPeers)+" ms");
			lock (timeGotEnoughPeersLock) {
				if(timeGotEnoughPeers <= 0)
					timeGotEnoughPeers = Java.CurrentTimeMillis();
			}
			return true;
		}
		bool killAnnouncement = false;
		if((!node.GetNodeUpdater().IsEnabled()) ||
				(node.GetNodeUpdater().CanUpdateNow() && !node.GetNodeUpdater().IsArmed())) {
			// If we also have 10 TOO_NEW peers, we should shut down the announcement,
			// because we're obviously broken and would only be spamming the seednodes
			lock (this) {
				// Once we have shut down announcement, this persists until the auto-updater
				// is enabled.
				if(killedAnnouncementTooOld) return true;
			}
			if(node.GetPeers().GetPeerNodeStatusSize(PeerManager.PEER_NODE_STATUS_TOO_NEW, false) > 10) {
				lock (this) {
					if(killedAnnouncementTooOld) return true;
					killedAnnouncementTooOld = true;
					killAnnouncement = true;
				}
				Logger.Error(this, "Shutting down announcement as we are older than the current mandatory build and auto-update is disabled or waiting for user input.");
				Console.Error.WriteLine("Shutting down announcement as we are older than the current mandatory build and auto-update is disabled or waiting for user input.");
				if(node.GetClientCore() != null)
					node.GetClientCore().GetAlerts().Register(announcementDisabledAlert);
			}

		}
		
		if(killAnnouncement) {
			node.GetExecutor().Execute(new Runnable(() => {
					foreach (OpennetPeerNode pn in node.GetPeers().GetOpennetPeers()) {
						node.GetPeers().DisconnectAndRemove(pn, true, true, true);
					}
					foreach (SeedServerPeerNode pn in node.GetPeers().GetSeedServerPeersVector()) {
						node.GetPeers().DisconnectAndRemove(pn, true, true, true);
					}
				}));
			return true;
		} else {
			lock (this) {
				killedAnnouncementTooOld = false;
			}
			if(node.GetClientCore() != null)
				node.GetClientCore().GetAlerts().Unregister(announcementDisabledAlert);
			if(node.GetNodeUpdater().IsEnabled() && node.GetNodeUpdater().IsArmed() &&
					node.GetNodeUpdater().GetUpdateOverMandatory().FetchingFromTwo() &&
					node.GetPeers().GetPeerNodeStatusSize(PeerManager.PEER_NODE_STATUS_TOO_NEW, false) > 5) {
				// No point announcing at the moment, but we might need to if a transfer falls through.
				return true;
			}
		}
		
		lock (timeGotEnoughPeersLock) {
			timeGotEnoughPeers = -1;
		}
		return false;
	}

	/**
	 * Get the earliest time at which we had enough opennet peers. This is reset when we drop
	 * below the threshold.
	 */
	internal virtual long TimeGotEnoughPeers() {
		lock (timeGotEnoughPeersLock) {
			return timeGotEnoughPeers;
		}
	}

	/** 1 minute after we have enough peers, remove all seednodes left (presumably disconnected ones) */
	private static readonly long FINAL_DELAY = ((long)(60) * 1000);
	/** But if we don't have enough peers at that point, wait another minute and if the situation has not improved, reannounce. */
	internal static readonly long RETRY_DELAY = ((long)(60) * 1000);
	private bool started;

	private readonly IRunnable checker;

	public virtual void MaybeSendAnnouncementOffThread() {
		if(EnoughPeers()) return;
		node.GetTicker().QueueTimedJob(new Runnable(() => {
				MaybeSendAnnouncement();
			}), 0);
	}

	protected internal virtual void MaybeSendAnnouncement() {
		lock (this) {
			if(!started) return;
		}
		if(logMINOR)
			Logger.Minor(this, "maybeSendAnnouncement()");
		long now = Java.CurrentTimeMillis();
		if(!node.IsOpennetEnabled()) return;
		if(EnoughPeers()) {
			// Check again in 60 seconds.
			node.GetTicker().QueueTimedJob(checker, "Announcement checker", FINAL_DELAY, false, true);
			return;
		}
		lock (this) {
			// Double check after taking the lock.
			if(EnoughPeers()) {
				// Check again in 60 seconds.
				node.GetTicker().QueueTimedJob(checker, "Announcement checker", FINAL_DELAY, false, true);
				return;
			}
			// Second, do we have many announcements running?
			if(runningAnnouncements > WANT_ANNOUNCEMENTS) {
				if(logMINOR)
					Logger.Minor(this, "Running announcements already");
				return;
			}
			// In cooling-off period?
			if(Java.CurrentTimeMillis() < startTime) {
				if(logMINOR)
					Logger.Minor(this, "In cooling-off period for next "+TimeUtil.FormatTime(startTime - Java.CurrentTimeMillis()));
				return;
			}
			if(sentAnnouncements >= WANT_ANNOUNCEMENTS) {
				if(logMINOR)
					Logger.Minor(this, "Sent enough announcements");
				return;
			}
			// Now find a node to announce to
			IList<SeedServerPeerNode> seeds = node.GetPeers().GetConnectedSeedServerPeersVector(announcedToIdentities);
			while(sentAnnouncements < WANT_ANNOUNCEMENTS) {
				if(seeds.JIsEmpty()) {
					if(logMINOR)
						Logger.Minor(this, "No more seednodes, announcedTo = "+announcedToIdentities.Size());
					break;
				}
				SeedServerPeerNode seed = ListUtils.RemoveRandomBySwapLastSimple(node.GetRandom(), seeds);
				InetAddress[] addrs = seed.GetInetAddresses();
				if(!NewAnnouncedIPs(addrs)) {
					if(logMINOR)
						Logger.Minor(this, "Not announcing to "+seed+" because already used those IPs");
					continue;
				}
				AddAnnouncedIPs(addrs);
				// If it throws, we do not want to increment, so call it first.
				if(SendAnnouncement(seed)) {
					sentAnnouncements++;
					runningAnnouncements++;
					announcedToIdentities.JAdd(new ByteArrayWrapper(seed.peerECDSAPubKeyHash));
				}
			}
			if(runningAnnouncements >= WANT_ANNOUNCEMENTS) {
				if(logMINOR)
					Logger.Minor(this, "Running "+runningAnnouncements+" announcements");
				return;
			}
			// Do we want to connect some more seednodes?
			if(now - timeAddedSeeds < MIN_ADDED_SEEDS_INTERVAL) {
				// Don't connect seednodes yet
				Logger.Minor(this, "Waiting for MIN_ADDED_SEEDS_INTERVAL");
				node.GetTicker().QueueTimedJob(new Runnable_Anon4(this), (timeAddedSeeds + MIN_ADDED_SEEDS_INTERVAL) - now);
				return;
			}
		}
		ConnectSomeSeednodes();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void AddAnnouncedIPs(InetAddress[] addrs) {
		foreach (InetAddress addr in addrs)
	        announcedToIPs.JAdd(addr);
	}

	/**
	 * Have we already announced to this node?
	 * Return true if the node has new non-local addresses we haven't announced to.
	 * Return false if the node has non-local addresses we have announced to.
	 * Return true if the node has no non-local addresses.
	 * @param addrs
	 * @return
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool NewAnnouncedIPs(InetAddress[] addrs) {
		bool hasNonLocalAddresses = false;
		foreach (InetAddress addr in addrs) {
			if(!IPUtil.IsValidAddress(addr, false))
				continue;
			hasNonLocalAddresses = true;
			if(!announcedToIPs.JContains(addr))
				return true;
		}
		return !hasNonLocalAddresses;
	}

	protected internal virtual bool SendAnnouncement(SeedServerPeerNode seed) {
		if(!node.IsOpennetEnabled()) {
			if(logMINOR)
				Logger.Minor(this, "Not announcing to "+seed+" because opennet is disabled");
			return false;
		}
		Console.WriteLine("Announcement to "+seed.UserToString()+" starting...");
		if(logMINOR)
			Logger.Minor(this, "Announcement to "+seed.UserToString()+" starting...");
		AnnounceSender sender = new AnnounceSender(node.GetLocation(), om, node, new AnnouncementCallback_Anon1(this, seed), seed);
		node.GetExecutor().Execute(sender, "Announcer to "+seed);
		return true;
	}

	public partial class AnnouncementUserEvent : AbstractUserEvent {
	internal Announcer outer;


		internal readonly int status;

		public AnnouncementUserEvent(Announcer outer, int status) { this.outer = outer;
			this.status = status;
		}

		public override string DismissButtonText() {
			return NodeL10n.GetBase().GetString("UserAlert.hide");
		}

		public override HTMLNode GetHTMLText() {
			return new HTMLNode("#", GetText());
		}

		public override short GetPriorityClass() {
			return IUserAlert.ERROR;
		}

		public override string GetText() {
			StringBuilder sb = new StringBuilder();
			sb.Append(outer.L10n("announceAlertIntro"));
			if(status == STATUS_NO_SEEDNODES) {
				return outer.L10n("announceAlertNoSeednodes");
			}
			if(status == STATUS_LOADING) {
				return outer.L10n("announceLoading");
			}
			if(outer.node.GetClientCore().IsAdvancedModeEnabled()) {
				// Detail
				sb.Append(' ');
				int addedNodes;
				int refusedNodes;
				int recentSentAnnouncements;
				int runningAnnouncements;
				int connectedSeednodes = 0;
				int disconnectedSeednodes = 0;
				long coolingOffSeconds = Math.Max((int)0, outer.startTime - Java.CurrentTimeMillis()) / 1000;
				lock (this) {
					addedNodes = outer.announcementAddedNodes;
					refusedNodes = outer.announcementNotWantedNodes;
					recentSentAnnouncements = outer.sentAnnouncements;
					runningAnnouncements = outer.runningAnnouncements;

				}
				IList<SeedServerPeerNode> nodes = outer.node.GetPeers().GetSeedServerPeersVector();
				foreach (SeedServerPeerNode seed in nodes) {
					if(seed.IsConnected())
						connectedSeednodes++;
					else
						disconnectedSeednodes++;
				}
				sb.Append(outer.L10n("announceDetails",
						new string[] { "addedNodes", "refusedNodes", "recentSentAnnouncements", "runningAnnouncements", "connectedSeednodes", "disconnectedSeednodes" },
						new string[] {
						JavaString.ValueOf(addedNodes),
						JavaString.ValueOf(refusedNodes),
						JavaString.ValueOf(recentSentAnnouncements),
						JavaString.ValueOf(runningAnnouncements),
						JavaString.ValueOf(connectedSeednodes),
						JavaString.ValueOf(disconnectedSeednodes)
				}));
				if(coolingOffSeconds > 0) {
					sb.Append(' ');
					sb.Append(outer.L10n("coolingOff", "time", JavaString.ValueOf(coolingOffSeconds)));
				}
			}
			return sb.ToString();
		}

		public override string GetTitle() {
			return outer.L10n("announceAlertTitle");
		}

		public override bool IsValid() {
			return (!outer.EnoughPeers()) && outer.node.IsOpennetEnabled();
		}

		public override void IsValid(bool validity) {
			// Ignore
		}

		public override void OnDismiss() {
			// Ignore
		}

		public override bool ShouldUnregisterOnDismiss() {
			return true;
		}

		public override bool UserCanDismiss() {
			return true;
		}

		public override string Anchor() {
			return "announcer:"+GetHashCode();
		}

		public override string GetShortText() {
			return outer.L10n("announceAlertShort");
		}

		public override bool IsEventNotification() {
			return false;
		}

		public override IUserEvent.Type GetEventType() {
			return IUserEvent.Type.Announcer;
		}

	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("Announcer."+key);
	}

	protected internal virtual string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("Announcer."+key, patterns, values);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("Announcer."+key, pattern, value);
	}

	public virtual void Reannounce() {
		Console.WriteLine("Re-announcing...");
		MaybeSendAnnouncementOffThread();
	}

	public virtual bool IsWaitingForUpdater() {
		lock (this) {
			return killedAnnouncementTooOld;
		}
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal Announcer outer;

		internal Runnable_Anon1(Announcer outer) : base() { this.outer = outer; }

				public virtual void Run() {
					lock (outer) {
						outer.started = true;
					}
					try {
						outer.MaybeSendAnnouncement();
					} catch (Exception t) {
						Logger.Error(this, "Caught "+t+" trying to send announcements", t);
					}
				}
			
	}

	public partial class Runnable_Anon2 : IRunnable {
	internal Announcer outer;

		internal Runnable_Anon2(Announcer outer) : base() { this.outer = outer; }

						public virtual void Run() {
							if(logMINOR)
								Logger.Minor(this, "Clearing old announced-to list");
							lock (outer) {
								if(outer.runningAnnouncements != 0) return;
								outer.announcedToIdentities.Clear();
								outer.announcedToIPs.Clear();
							}
							outer.MaybeSendAnnouncement();
						}
					
	}

	public partial class Runnable_Anon3 : IRunnable {
	internal Announcer outer;

		internal Runnable_Anon3(Announcer outer) : base() { this.outer = outer; }

			public virtual void Run() {
				try {
					outer.MaybeSendAnnouncement();
				} catch (Exception t) {
					Logger.Error(this, "Caught "+t+" trying to send announcements", t);
				}
			}
		
	}

	public partial class SimpleUserAlert_Anon1 : SimpleUserAlert {
	internal Announcer outer;

		internal SimpleUserAlert_Anon1(Announcer outer) : base(false, outer.L10n("announceDisabledTooOldTitle"), outer.L10n("announceDisabledTooOld"), outer.L10n("announceDisabledTooOldShort"), IUserAlert.CRITICAL_ERROR) { this.outer = outer; }

		
		public override HTMLNode GetHTMLText() {
			HTMLNode div = new HTMLNode("div");
			div.AddChild("#", outer.L10n("announceDisabledTooOld"));
			if(!outer.node.GetNodeUpdater().IsEnabled()) {
				div.AddChild("#", " ");
				NodeL10n.GetBase().AddL10nSubstitution(div, "Announcer.announceDisabledTooOldUpdateDisabled", new string[] { "config" }, new HTMLNode[] { HTMLNode.Link("/config/node.updater") });
			}
			// No point with !armed() or blown() because they have their own messages.
			return div;
		}
		
		public override string GetText() {
			StringBuilder sb = new StringBuilder();
			sb.Append(outer.L10n("announceDisabledTooOld"));
			sb.Append(" ");
			if(!outer.node.GetNodeUpdater().IsEnabled()) {
				sb.Append(outer.L10n("announceDisabledTooOldUpdateDisabled", new string[] { "config", "/config" }, new string[] { "", "" }));
			}
			return sb.ToString();
		}
		
		public override bool IsValid() {
			if(outer.node.GetNodeUpdater().IsEnabled()) return false;
			// If it is enabled but not armed there will be a message from the updater.
			lock (outer) {
				return outer.killedAnnouncementTooOld;
			}
		}
		
	
	}

	public partial class Runnable_Anon4 : IRunnable {
	internal Announcer outer;

		internal Runnable_Anon4(Announcer outer) : base() { this.outer = outer; }

					public virtual void Run() {
						try {
							outer.MaybeSendAnnouncement();
						} catch (Exception t) {
							Logger.Error(this, "Caught "+t+" trying to send announcements", t);
						}
					}
				
	}

	public partial class AnnouncementCallback_Anon1 : IAnnouncementCallback {
	internal Announcer outer;

		internal SeedServerPeerNode seed;
		internal AnnouncementCallback_Anon1(Announcer outer, SeedServerPeerNode seed) { this.outer = outer; this.seed = seed; }

			internal int totalAdded;
			internal int totalNotWanted;
			internal bool acceptedSomewhere;
			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AcceptedSomewhere() {
				acceptedSomewhere = true;
			}
			public virtual void AddedNode(PeerNode pn) {
				lock (outer) {
					outer.announcementAddedNodes++;
					totalAdded++;
				}
				Logger.Normal(this, "Announcement to "+seed.UserToString()+" added node "+pn+" for a total of "+outer.announcementAddedNodes+" ("+totalAdded+" from this announcement)");
				Console.WriteLine("Announcement to "+seed.UserToString()+" added node "+pn.UserToString()+'.');
				return;
			}
			public virtual void BogusNoderef(string reason) {
				Logger.Normal(this, "Announcement to "+seed.UserToString()+" got bogus noderef: "+reason, new Exception("debug"));
			}
			public virtual void Completed() {
				bool announceNow = false;
				lock (outer) {
					outer.runningAnnouncements--;
					Logger.Normal(this, "Announcement to "+seed.UserToString()+" completed, now running "+outer.runningAnnouncements+" announcements");
					if(outer.runningAnnouncements == 0 && outer.announcementAddedNodes > 0) {
						// No point waiting if no nodes have been added!
						outer.startTime = Java.CurrentTimeMillis() + COOLING_OFF_PERIOD;
						outer.sentAnnouncements = 0;
						// Wait for COOLING_OFF_PERIOD before trying again
						outer.node.GetTicker().QueueTimedJob(new Runnable(() => {
								outer.MaybeSendAnnouncement();
							}), COOLING_OFF_PERIOD);
					} else if(outer.runningAnnouncements == 0) {
						outer.sentAnnouncements = 0;
						announceNow = true;
					}
				}
				// If it takes more than COOLING_OFF_PERIOD to disconnect, we might not be able to reannounce to this
				// node. However, we can't reannounce to it anyway until announcedTo is cleared, which probably will
				// be more than that period in the future.
				outer.node.GetPeers().DisconnectAndRemove(seed, true, false, false);
				int shallow=outer.node.MaxHTL()-(totalAdded+totalNotWanted);
				if(acceptedSomewhere)
					Console.WriteLine("Announcement to "+seed.UserToString()+" completed ("+totalAdded+" added, "+totalNotWanted+" not wanted, "+shallow+" shallow)");
				else
					Console.WriteLine("Announcement to "+seed.UserToString()+" not accepted (version "+seed.GetVersionNumber()+") .");
				if(announceNow)
					outer.MaybeSendAnnouncement();
			}

			public virtual void NodeFailed(PeerNode pn, string reason) {
				Logger.Normal(this, "Announcement to node "+pn.UserToString()+" failed: "+reason);
			}
			public virtual void NoMoreNodes() {
				Logger.Normal(this, "Announcement to "+seed.UserToString()+" ran out of nodes (route not found)");
			}
			public virtual void NodeNotWanted() {
				lock (outer) {
					outer.announcementNotWantedNodes++;
					totalNotWanted++;
				}
				Logger.Normal(this, "Announcement to "+seed.UserToString()+" returned node not wanted for a total of "+outer.announcementNotWantedNodes+" ("+totalNotWanted+" from this announcement)");
			}
			public virtual void NodeNotAdded() {
				Logger.Normal(this, "Announcement to "+seed.UserToString()+" : node not wanted (maybe already have it, opennet just turned off, etc)");
			}
			public virtual void RelayedNoderef() {
				Logger.Error(this, "Announcement to "+seed.UserToString()+" : RELAYED ?!?!?!");
			}
		
	}
}
