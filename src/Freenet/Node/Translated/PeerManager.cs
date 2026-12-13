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
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
using FRIEND_VISIBILITY = Freenet.Node.DarknetPeerNode.FRIEND_VISIBILITY;
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * @author amphibian
 * 
 * Maintains:
 * - A list of peers we want to connect to.
 * - A list of peers we are actually connected to.
 * - Each peer's Location.
 */
public partial class PeerManager {

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PeerManager));

	/** Our Node */
	internal Freenet.Node.Node node;
	/** All the peers we want to connect to */
	private PeerNode[] myPeers;
	/** All the peers we are actually connected to */
	private PeerNode[] connectedPeers;
	private string darkFilename;
        private string openFilename;
        private string oldOpennetPeersFilename;
        // FIXME MEMORY use a hash. Not hashCode() though.
        // FIXME Strip metadata, except for peer locations.
        private string darknetPeersStringCache;
        private string opennetPeersStringCache;
        private string oldOpennetPeersStringCache;
        private PeerManagerUserAlert ua;	// Peers stuff
	/** age of oldest never connected peer (milliseconds) */
	private long oldestNeverConnectedDarknetPeerAge;
	/** Next time to update oldestNeverConnectedPeerAge */
	private long nextOldestNeverConnectedDarknetPeerAgeUpdateTime = -1;
	/** oldestNeverConnectedPeerAge update interval (milliseconds) */
	private const long oldestNeverConnectedPeerAgeUpdateInterval = 5000;
	/** Next time to log the PeerNode status summary */
	private long nextPeerNodeStatusLogTime = -1;
	/** PeerNode status summary log interval (milliseconds) */
	private const long peerNodeStatusLogInterval = 5000;
	/** Statuses for all PeerNode's */
	private readonly PeerStatusTracker<int> allPeersStatuses;
	/** Statuses for darknet PeerNode's */
	private readonly PeerStatusTracker<int> darknetPeersStatuses;
	/** PeerNode routing backoff reasons, by reason (realtime) */
	private readonly PeerStatusTracker<string> peerNodeRoutingBackoffReasonsRT;
	/** PeerNode routing backoff reasons, by reason (bulk) */
	private readonly PeerStatusTracker<string> peerNodeRoutingBackoffReasonsBulk;
	/** Next time to update routableConnectionStats */
	private long nextRoutableConnectionStatsUpdateTime = -1;
	/** routableConnectionStats update interval (milliseconds) */
	private static readonly long routableConnectionStatsUpdateInterval = ((long)(7) * 1000);

	/** Should update the peer-file ? */
	private volatile bool shouldWritePeersDarknet;
	private volatile bool shouldWritePeersOpennet;
	private static readonly long MIN_WRITEPEERS_DELAY = ((long)(5) * 60000); // Urgent stuff calls write*PeersUrgent.
	private readonly IRunnable writePeersRunnable;
	
	protected internal virtual void WritePeersNow(bool rotateBackups) {
		WritePeersDarknetNow(rotateBackups);
		WritePeersOpennetNow(rotateBackups);
	}

	private void WritePeersDarknetNow(bool rotateBackups) {
		if(shouldWritePeersDarknet) {
			shouldWritePeersDarknet = false;
			WritePeersInnerDarknet(rotateBackups);
		}
	}

	private void WritePeersOpennetNow(bool rotateBackups) {
		if(shouldWritePeersOpennet) {
			shouldWritePeersOpennet = false;
			WritePeersInnerOpennet(rotateBackups);
		}
	}

	public const int PEER_NODE_STATUS_CONNECTED = 1;
	public const int PEER_NODE_STATUS_ROUTING_BACKED_OFF = 2;
	public const int PEER_NODE_STATUS_TOO_NEW = 3;
	public const int PEER_NODE_STATUS_TOO_OLD = 4;
	public const int PEER_NODE_STATUS_DISCONNECTED = 5;
	public const int PEER_NODE_STATUS_NEVER_CONNECTED = 6;
	public const int PEER_NODE_STATUS_DISABLED = 7;
	public const int PEER_NODE_STATUS_BURSTING = 8;
	public const int PEER_NODE_STATUS_LISTENING = 9;
	public const int PEER_NODE_STATUS_LISTEN_ONLY = 10;
	public const int PEER_NODE_STATUS_CLOCK_PROBLEM = 11;
	public const int PEER_NODE_STATUS_CONN_ERROR = 12;
	public const int PEER_NODE_STATUS_DISCONNECTING = 13;
	public const int PEER_NODE_STATUS_ROUTING_DISABLED = 14;
	public const int PEER_NODE_STATUS_NO_LOAD_STATS = 15;
	
	/** The list of listeners that needs to be notified when peers' statuses changed.
	 * FIXME use this for PeerManagerUserAlert.
	 * FIXME don't register with each PeerNode separately, just provide an
	 * interface for listening for all of them. (Possibly excluding 
	 * status changes on seed servers and seed clients). 
	 * */
	private IList<IPeerStatusChangeListener> listeners=new CopyOnWriteArrayList<IPeerStatusChangeListener>();

	/**
	 * Create a PeerManager by reading a list of peers from
	 * a file.
	 * @param node
	 * @param shutdownHook
	 */
	public PeerManager(Freenet.Node.Node node, SemiOrderedShutdownHook shutdownHook) { this.darknetPeersStringCache = null; this.opennetPeersStringCache = null; this.oldOpennetPeersStringCache = null; this.shouldWritePeersDarknet = false; this.shouldWritePeersOpennet = false; this.writePeersRunnable = new Runnable(() => {
			try {
				WritePeersNow(false);
			} finally {
				node.GetTicker().QueueTimedJob(writePeersRunnable, MIN_WRITEPEERS_DELAY);
			}
		}); this.ctrDisconn = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			node.GetNodeStats().DisconnBytesReceived(x);
		}; __a.sentBytes_ = (x) => {
			node.GetNodeStats().DisconnBytesSent(x);
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; });
		Logger.Normal(this, "Creating PeerManager");
		peerNodeRoutingBackoffReasonsRT = new PeerStatusTracker<string>();
		peerNodeRoutingBackoffReasonsBulk = new PeerStatusTracker<string>();
		allPeersStatuses = new PeerStatusTracker<int>();
		darknetPeersStatuses = new PeerStatusTracker<int>();
		Console.WriteLine("Creating PeerManager");
		myPeers = new PeerNode[0];
		connectedPeers = new PeerNode[0];
		this.node = node;
		shutdownHook.AddEarlyJob(new Thread_Anon1(this));
	}

	/**
	 * Attempt to read a file full of noderefs. Try the file as named first, then the .bak if it is empty or
	 * otherwise doesn't work. WARNING: Only call this AFTER the Node constructor has completed! Methods may 
	 * be called on Node!
	 * @param filename The filename to read from. If this doesn't work, we try the .bak file.
	 * @param crypto The cryptographic identity which these nodes are connected to.
	 * @param opennet The opennet manager for the nodes. Only needed (for constructing the nodes) if isOpennet.
	 * @param isOpennet Whether the file contains opennet peers.
	 * @param oldOpennetPeers If true, don't add the nodes to the routing table, pass them to the opennet
	 * manager as "old peers" i.e. inactive nodes which may try to reconnect.
	 */
	internal virtual void TryReadPeers(string filename, NodeCrypto crypto, OpennetManager opennet, bool isOpennet, bool oldOpennetPeers) {
		lock (writePeersSync) {
			if(!oldOpennetPeers)
				if(isOpennet)
					openFilename = filename;
				else
					darkFilename = filename;
		}
		int maxBackups = isOpennet ? BACKUPS_OPENNET : BACKUPS_DARKNET;
		for(int i=0;i<=maxBackups;i++) {
			FileInfo peersFile = this.GetBackupFilename(filename, i);
			// Try to read the node list from disk
			if(peersFile.JExists())
				if(ReadPeers(peersFile, crypto, opennet, oldOpennetPeers)) {
					string msg;
					if (oldOpennetPeers) {
						msg = "Read " + opennet.CountOldOpennetPeers() + " old-opennet-peers from " + peersFile;
					} else if(isOpennet) {
						msg = "Read " + GetOpennetPeers().Length + " opennet peers from " + peersFile;
					} else {
						msg = "Read " + GetDarknetPeers().Length + " darknet peers from " + peersFile;
					}
					Logger.Normal(this, msg);
					Console.WriteLine(msg);
					return;
				}
		}
		if (!isOpennet) {
			Console.WriteLine("No darknet peers file found.");
		}
		// The other cases are less important.
	}

	private bool ReadPeers(FileInfo peersFile, NodeCrypto crypto, OpennetManager opennet, bool oldOpennetPeers) {
		bool someBroken = false;
		Stream fis;
		try {
			fis = JavaIO.OpenRead(peersFile);
		} catch(FileNotFoundException e4) {
			Logger.Normal(this, "Peers file not found: " + peersFile);
			return false;
		}
		TextReader ris = JavaCharsets.NewReader(fis, Encoding.UTF8);
		TextReader br = ris;
		FileInfo brokenPeersFile = new FileInfo(peersFile.GetPath() + ".broken");
		DroppedOldPeersUserAlert droppedOldPeers = new DroppedOldPeersUserAlert(brokenPeersFile);
		IList<SimpleFieldSet> peerEntries = new List<SimpleFieldSet>();
		// read the peers file
		try {
			while (true) {
				peerEntries.JAdd(new SimpleFieldSet(br, false, true));
			}
		} catch(EOFException e) {
			// End of file, fine
		} catch(IOException e1) {
			Logger.Error(this, "Could not read peers file: " + e1, e1);
		}

		IList<PeerNode> createdNodes = new List<PeerNode>();
		foreach (SimpleFieldSet fs in peerEntries) {
			try {
				createdNodes.JAdd(PeerNode.Create(fs, node, crypto, opennet, this));
			} catch (FSParseException e2) {
				Logger.Error(this, "Could not parse peer due to broken fieldset syntax: " + e2 + '\n' + fs.ToString(), e2);
				Console.Error.WriteLine("Cannot parse a friend from the peers file due to broken fieldset syntax: "+e2);
				someBroken = true;
			} catch (PeerParseException e2) {
				Logger.Error(this, "Could not parse peer: " + e2 + '\n' + fs.ToString(), e2);
				Console.Error.WriteLine("Cannot parse a friend from the peers file: "+e2);
				someBroken = true;
			} catch (ReferenceSignatureVerificationException e2) {
				Logger.Error(this, "Could not verify signature of peer: " + e2 + '\n' + fs.ToString(), e2);
				Console.Error.WriteLine("Cannot verify signature of a friend from the peers file: "+e2);
				someBroken = true;
			}  catch (PeerTooOldException e) {
				someBroken = true;
				if (crypto.IsOpennet()) {
					// Ignore.
					Logger.Error(this, "Dropping too-old opennet peer");
				} else {
					// A lot more noisy
					droppedOldPeers.JAdd(e, fs.JGet("myName"));
				}
			} catch (Exception e2) {
				Logger.Error(this, "Could not parse peer: " + e2 + '\n' + fs.ToString(), e2);
				Console.Error.WriteLine("Cannot parse a friend from the peers file: " + e2);
				someBroken = true;
				// FIXME tell the user???
			}
		}

		foreach (PeerNode pn in createdNodes) {
				if (oldOpennetPeers) {
					if (!(pn is OpennetPeerNode)) {
						Logger.Error(this, "Darknet node in old opennet peers?!: "+pn);
					} else {
						opennet.AddOldOpennetNode((OpennetPeerNode)pn);
					}
				} else {
					AddPeer(pn, true, false);
                }
		}
		try {
			br.Close();
		} catch(IOException e3) {
			Logger.Error(this, "Ignoring " + e3 + " caught reading " + peersFile, e3);
		}
		if (someBroken) {
			try {
				brokenPeersFile.JDelete();
				Stream fos = JavaIO.OpenWrite(brokenPeersFile);
				fis = JavaIO.OpenRead(peersFile);
				FileUtil.Copy(fis, fos, -1);
				fos.Close();
				fis.Close();
				Console.Error.WriteLine("Broken peers file copied to " + brokenPeersFile);
			} catch (IOException e) {
				Console.Error.WriteLine("Unable to copy broken peers file.");
			}
		}
		if (!droppedOldPeers.JIsEmpty()) {
			try {
				node.GetClientCore().GetAlerts().Register(droppedOldPeers);
				Logger.Error(this, droppedOldPeers.GetText());
			} catch (Exception t) {
				// Startup MUST complete, don't let client layer problems kill it.
				Logger.Error(this, "Caught error telling user about dropped peers", t);
			}
		}
		return !someBroken;
	}

    public virtual bool AddPeer(PeerNode pn) {
		return AddPeer(pn, false, false);
	}

	/**
	 * Add a peer.
	 * @param pn The node to add to the routing table.
	 * @param ignoreOpennet If true, don't check for opennet peers. If false, check for opennet peers and if so,
	 * if opennet is enabled auto-add them to the opennet LRU, otherwise fail.
	 * @param reactivate If true, re-enable the peer if it is in state DISCONNECTING before re-adding it.
	 * @return True if the node was successfully added. False if it was already present, or if we tried to add
	 * an opennet peer when opennet was disabled.
	 */
	internal virtual bool AddPeer(PeerNode pn, bool ignoreOpennet, bool reactivate) {
		; // Assert (pn != null)
		if(reactivate)
			pn.ForceCancelDisconnecting();
		lock (this) {
			foreach (PeerNode myPeer in myPeers) {
				if(myPeer.JEquals(pn)) {
					if(logMINOR)
						Logger.Minor(this, "Can't add peer " + pn + " because already have " + myPeer, new Exception("debug"));
					return false;
				}
			}
			myPeers = JavaArrays.CopyOf(myPeers, myPeers.Length + 1);
			myPeers[myPeers.Length - 1] = pn;
			Logger.Normal(this, "Added " + pn);
		}
		if(pn.RecordStatus())
			AddPeerNodeStatus(pn.GetPeerNodeStatus(), pn, false);
		pn.SetPeerNodeStatus(Java.CurrentTimeMillis());
		if((!ignoreOpennet) && pn is OpennetPeerNode) {
			OpennetManager opennet = node.GetOpennet();
			if(opennet != null)
				opennet.ForceAddPeer((OpennetPeerNode)pn, true);
			else {
				Logger.Error(this, "Adding opennet peer when no opennet enabled!!!: " + pn + " - removing...");
				RemovePeer(pn);
				return false;
			}
		}
		NotifyPeerStatusChangeListeners();
		if(!pn.IsSeed()) {
			// LOCKING: addPeer() can be called inside PM lock, so must do this on a separate thread.
			node.GetExecutor().Execute(new Runnable(() => {
					UpdatePMUserAlert();
				}));
		}
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool HavePeer(PeerNode pn) {
		foreach (PeerNode myPeer in myPeers) {
			if(myPeer == pn)
				return true;
		}
		return false;
	}

	/** Remove a PeerNode. LOCKING: Caller should not hold locks on any PeerNode. */
	private bool RemovePeer(PeerNode pn) {
		if(logMINOR)
			Logger.Minor(this, "Removing " + pn);
		bool isInPeers = false;
		lock (this) {
			foreach (PeerNode myPeer in myPeers) {
				if (myPeer == pn) {
					isInPeers = true;
					break;
				}
			}
			if(pn is DarknetPeerNode)
				((DarknetPeerNode) pn).RemoveExtraPeerDataDir();
			if(isInPeers) {
				int peerNodeStatus = pn.GetPeerNodeStatus();
				if(pn.RecordStatus())
					RemovePeerNodeStatus(peerNodeStatus, pn, !isInPeers);
				string peerNodePreviousRoutingBackoffReason = pn.GetPreviousBackoffReason(true);
				if(peerNodePreviousRoutingBackoffReason != null)
					RemovePeerNodeRoutingBackoffReason(peerNodePreviousRoutingBackoffReason, pn, true);
				peerNodePreviousRoutingBackoffReason = pn.GetPreviousBackoffReason(false);
				if(peerNodePreviousRoutingBackoffReason != null)
					RemovePeerNodeRoutingBackoffReason(peerNodePreviousRoutingBackoffReason, pn, false);

				// removing from connectedPeers
				List<PeerNode> a = new List<PeerNode>();
				foreach (PeerNode mp in myPeers) {
					if((mp != pn) && mp.IsConnected() && mp.IsRealConnection())
						a.JAdd(mp);
				}

				PeerNode[] newConnectedPeers = new PeerNode[a.Size()];
				newConnectedPeers = a.ToArray();
				connectedPeers = newConnectedPeers;

				// removing from myPeers
				PeerNode[] newMyPeers = new PeerNode[myPeers.Length - 1];
				int positionInNewArray = 0;
				foreach (PeerNode mp in myPeers) {
					if(mp != pn) {
						newMyPeers[positionInNewArray] = mp;
						positionInNewArray++;
					}
				}
				myPeers = newMyPeers;

				Logger.Normal(this, "Removed " + pn);
			}
		}
		pn.OnRemove();
		if(isInPeers && !pn.IsSeed())
			UpdatePMUserAlert();
		NotifyPeerStatusChangeListeners();
		UpdatePMUserAlert();
		return true;
	}

	public virtual bool RemoveAllPeers() {
		Logger.Normal(this, "removeAllPeers!");
		PeerNode[] oldPeers;
		lock (this) {
			oldPeers = myPeers;
			myPeers = new PeerNode[0];
			connectedPeers = new PeerNode[0];
		}
		foreach (PeerNode oldPeer in oldPeers)
			oldPeer.OnRemove();
		NotifyPeerStatusChangeListeners();
		return true;
	}

	public virtual bool Disconnected(PeerNode pn) {
		lock (this) {
			bool isInPeers = false;
			foreach (PeerNode connectedPeer in connectedPeers) {
				if (connectedPeer == pn) {
					isInPeers = true;
					break;
				}
			}
			if(!isInPeers)
				return false;
			// removing from connectedPeers
			List<PeerNode> a = new List<PeerNode>();
			foreach (PeerNode mp in myPeers) {
				if((mp != pn) && mp.IsRoutable())
					a.JAdd(mp);
			}
			PeerNode[] newConnectedPeers = new PeerNode[a.Size()];
			newConnectedPeers = a.ToArray();
			connectedPeers = newConnectedPeers;
		}
                if(!pn.IsSeed())
                    UpdatePMUserAlert();
		node.GetLocationManager().AnnounceLocChange();
		return true;
	}
	internal long timeFirstAnyConnections = 0;

	public virtual long GetTimeFirstAnyConnections() {
		return timeFirstAnyConnections;
	}

	public virtual void AddConnectedPeer(PeerNode pn) {
		if(!pn.IsRealConnection()) {
			if(logMINOR)
				Logger.Minor(this, "Not a real connection: " + pn);
			return;
		}
		if(!pn.IsConnected()) {
			if(logMINOR)
				Logger.Minor(this, "Not connected: " + pn);
			return;
		}
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(timeFirstAnyConnections == 0)
				timeFirstAnyConnections = now;
			foreach (PeerNode connectedPeer in connectedPeers) {
				if(connectedPeer == pn) {
					if(logMINOR)
						Logger.Minor(this, "Already connected: " + pn);
					return;
				}
			}
			bool inMyPeers = false;
			foreach (PeerNode mp in myPeers) {
				if(mp == pn) {
					inMyPeers = true;
					break;
				}
			}
			if(!inMyPeers) {
				Logger.Error(this, "Connecting to " + pn + " but not in peers!");
				// FIXME LOCKING calling inside PM lock - safe???
				AddPeer(pn);
			}
			if(logMINOR)
				Logger.Minor(this, "Connecting: " + pn);
			connectedPeers = JavaArrays.CopyOf(connectedPeers, connectedPeers.Length + 1);
			connectedPeers[connectedPeers.Length - 1] = pn;
			if(logMINOR)
				Logger.Minor(this, "Connected peers: " + connectedPeers.Length);
		}
		if(!pn.IsSeed())
                    UpdatePMUserAlert();
		node.GetLocationManager().AnnounceLocChange();
	}
//    NodePeer route(double targetLocation, RoutingContext ctx) {
//        double minDist = 1.1;
//        NodePeer best = null;
//        for(NodePeer p: connectedPeers) {
//            if(ctx.alreadyRoutedTo(p)) continue;
//            double loc = p.getLocation().getValue();
//            double dist = Math.abs(loc - targetLocation);
//            if(dist < minDist) {
//                minDist = dist;
//                best = p;
//            }
//        }
//        return best;
//    }
//    
//    NodePeer route(Location target, RoutingContext ctx) {
//        return route(target.getValue(), ctx);
//    }
//
	/**
	 * Find the node with the given Peer address. Used by FNPPacketMangler to try to 
	 * quickly identify a peer by the address of the packet. Includes 
	 * non-isRealConnection()'s since they can also be connected.
	 */
	public virtual PeerNode GetByPeer(Peer peer) {
		PeerNode[] peerList = MyPeers();
		foreach (PeerNode pn in peerList) {
			if(pn.IsDisabled()) continue;
			if(pn.MatchesPeerAndPort(peer))
				return pn;
		}
		// Try a match by IP address if we can't match exactly by IP:port.
		FreenetInetAddress addr = peer.GetFreenetAddress();
		foreach (PeerNode pn in peerList) {
			if(pn.IsDisabled()) continue;
			if(pn.MatchesIP(addr, false))
				return pn;
		}
		return null;
	}
	
	/**
	 * Find the node with the given Peer address, or IP address. Checks the outgoing
	 * packet mangler as well.
	 * @param peer
	 * @param mangler
	 * @return
	 */
	public virtual PeerNode GetByPeer(Peer peer, FNPPacketMangler mangler) {
		PeerNode[] peerList = MyPeers();
		foreach (PeerNode pn in peerList) {
			if(pn.IsDisabled()) continue;
			if(pn.MatchesPeerAndPort(peer) && pn.GetOutgoingMangler() == mangler)
				return pn;
		}
		// Try a match by IP address if we can't match exactly by IP:port.
		FreenetInetAddress addr = peer.GetFreenetAddress();
		foreach (PeerNode pn in peerList) {
			if(pn.IsDisabled()) continue;
			if(pn.MatchesIP(addr, false) && pn.GetOutgoingMangler() == mangler)
				return pn;
		}
		return null;
	}

	/**
	 * Find nodes with a given IP address.
	 */
	public virtual List<PeerNode> GetAllConnectedByAddress(FreenetInetAddress a, bool strict) {
		List<PeerNode> found = null;
		
		PeerNode[] peerList = MyPeers();
		// Try a match by IP address if we can't match exactly by IP:port.
		foreach (PeerNode pn in peerList) {
			if(!pn.IsConnected()) continue;
			if(!pn.IsRoutable()) continue;
			if(pn.MatchesIP(a, strict)) {
				if(found == null) found = new List<PeerNode>();
				found.JAdd(pn);
			}
		}
		return found;
	}

	/**
	 * Connect to a node provided the fieldset representing it.
	 * @throws PeerTooOldException 
	 */
	public virtual void Connect(SimpleFieldSet noderef, IOutgoingPacketMangler mangler, FRIEND_TRUST trust, FRIEND_VISIBILITY visibility) {
		PeerNode pn = node.CreateNewDarknetNode(noderef, trust, visibility);
		PeerNode[] peerList = MyPeers();
		foreach (PeerNode mp in peerList) {
			if(JavaArrays.Equals(mp.peerECDSAPubKeyHash, pn.peerECDSAPubKeyHash))
				return;
		}
		AddPeer(pn);
	}
	
	public virtual void DisconnectAndRemove(PeerNode pn, bool sendDisconnectMessage, bool waitForAck, bool purge) {
		Disconnect(pn, sendDisconnectMessage, waitForAck, purge, false, true, Node.MAX_PEER_INACTIVITY);
	}

	/**
	 * Disconnect from a specified node
	 * @param sendDisconnectMessage If false, don't send the FNPDisconnected message.
	 * @param waitForAck If false, don't wait for the ack for the FNPDisconnected message.
	 * @param purge If true, set the purge flag on the disconnect, causing the other peer
	 * to purge this node from e.g. its old opennet peers list.
	 * @param dumpMessagesNow If true, dump queued messages immediately, before the 
	 * disconnect completes.
	 * @param remove If true, remove the node from the routing table and tell the peer to do so.
	 */
	public virtual void Disconnect(PeerNode pn, bool sendDisconnectMessage, bool waitForAck, bool purge, bool dumpMessagesNow, bool remove, long timeout) {
		if(logMINOR)
			Logger.Minor(this, "Disconnecting " + pn.ShortToString(), new Exception("debug"));
		lock (this) {
			if(!HavePeer(pn))
				return;
		}
		if(pn.NotifyDisconnecting(dumpMessagesNow)) {
			if(logMINOR)
				Logger.Minor(this, "Already disconnecting "+pn.ShortToString());
			return;
		}
		if(sendDisconnectMessage) {
			Message msg = DMT.CreateFNPDisconnect(remove, purge, -1, new ShortBuffer(new byte[0]));
			try {
				pn.SendAsync(msg, new AsyncMessageCallback_Anon1(this, pn, remove, waitForAck), ctrDisconn);
			} catch(NotConnectedException e) {
				if(remove) {
					if(pn.IsDisconnecting() && RemovePeer(pn) && !pn.IsSeed())
						WritePeersUrgent(pn.IsOpennet());
				}
				return;
			}
			if(!pn.IsSeed()) {
				node.GetTicker().QueueTimedJob(new Runnable(() => {
						if(pn.IsDisconnecting()) {
							if(remove) {
								if(RemovePeer(pn)) {
									if(!pn.IsSeed()) {
										WritePeersUrgent(pn.IsOpennet());
									}
								}
							}
							pn.Disconnected(true, true);
						}
					}), timeout);
			}
		} else {
			if(remove) {
				if(RemovePeer(pn) && !pn.IsSeed())
					WritePeersUrgent(pn.IsOpennet());
			}
		}
	}
	internal IByteCounter ctrDisconn;

	/**
	 * @return An array of the current locations (as doubles) of all
	 * our connected peers or double[0] if Node.shallWePublishOurPeersLocation() is false
	 */
	public virtual double[] GetPeerLocationDoubles(bool pruneBackedOffPeers) {
		double[] locs;
		if(!node.ShallWePublishOurPeersLocation())
			return new double[0];
		PeerNode[] conns = ConnectedPeers();
		locs = new double[conns.Length];
		int x = 0;
		foreach (PeerNode conn in conns) {
			if(conn.IsRoutable()) {
				if(!pruneBackedOffPeers || !conn.ShouldBeExcludedFromPeerList()) {
					locs[x++] = conn.GetLocation();
				}
			}
		}
		// Wipe out any information contained in the order
		JavaArrays.Sort(locs, 0, x);
		if(x != locs.Length)
			return JavaArrays.CopyOf(locs, x);
		else
			return locs;
	}

	/**
	 * @return A random routable connected peer.
	 * FIXME: should this take performance into account?
	 * DO NOT remove the "synchronized". See below for why.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual PeerNode GetRandomPeer(PeerNode exclude) {
		if(connectedPeers.Length == 0)
			return null;
		for(int i = 0; i < 5; i++) {
			PeerNode pn = connectedPeers[node.GetRandom().NextInt(connectedPeers.Length)];
			if(pn == exclude)
				continue;
			if(pn.IsRoutable())
				return pn;
		}
		// None of them worked
		// Move the un-connected ones out
		// This is safe as they will add themselves when they
		// reconnect, and they can't do it yet as we are synchronized.
		List<PeerNode> v = new List<PeerNode>(connectedPeers.Length);
		foreach (PeerNode pn in myPeers) {
			if(pn == exclude)
				continue;
			if(pn.IsRoutable())
				v.JAdd(pn);
			else
				if(logMINOR)
					Logger.Minor(this, "Excluding " + pn + " because is disconnected");
		}
		int lengthWithoutExcluded = v.Size();
		if((exclude != null) && exclude.IsRoutable())
			v.JAdd(exclude);
		PeerNode[] newConnectedPeers = new PeerNode[v.Size()];
		newConnectedPeers = v.ToArray();
		if(logMINOR)
			Logger.Minor(this, "Connected peers (in getRandomPeer): " + newConnectedPeers.Length + " was " + connectedPeers.Length);
		connectedPeers = newConnectedPeers;
		if(lengthWithoutExcluded == 0)
			return null;
		return connectedPeers[node.GetRandom().NextInt(lengthWithoutExcluded)];
	}

	public virtual void LocalBroadcast(Message msg, bool ignoreRoutability, 
	        bool onlyRealConnections, IByteCounter ctr) {
	    LocalBroadcast(msg, ignoreRoutability, onlyRealConnections, ctr, 
	            int.MinValue, int.MaxValue);
	}
	
	/**
	 * Asynchronously send this message to every connected peer.
	 * @param maxVersion Only send the message if the version >= maxVersion.
	 * @param minVersion Only send the message if the version <= minVersion.
	 */
	public virtual void LocalBroadcast(Message msg, bool ignoreRoutability, 
	        bool onlyRealConnections, IByteCounter ctr, int minVersion, int maxVersion) {
		// myPeers not connectedPeers as connectedPeers only contains
		// ROUTABLE peers, and we may want to send to non-routable peers
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(ignoreRoutability) {
				if(!peer.IsConnected())
					continue;
			} else
				if(!peer.IsRoutable())
					continue;
			if(onlyRealConnections && !peer.IsRealConnection())
				continue;
			int version = peer.GetVersionNumber();
			if(version < minVersion) continue;
			if(version > maxVersion) continue;
			try {
				peer.SendAsync(msg, null, ctr);
			} catch(NotConnectedException e) {
				// Ignore
			}
		}
	}

	/**
	 * Asynchronously send a differential node reference to every isConnected() peer.
	 */
	public virtual void LocallyBroadcastDiffNodeRef(SimpleFieldSet fs, bool toDarknetOnly, bool toOpennetOnly) {
		// myPeers not connectedPeers as connectedPeers only contains
		// ROUTABLE peers and we want to also send to non-routable peers
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(!peer.IsConnected())
				continue;
			if(toDarknetOnly && !peer.IsDarknet())
				continue;
			if(toOpennetOnly && !peer.IsOpennet())
				continue;
			peer.SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_DIFFNODEREF, false, 0, false);
		}
	}

	public virtual PeerNode GetRandomPeer() {
		return GetRandomPeer(null);
	}

	public virtual PeerNode CloserPeer(PeerNode pn, ISet<PeerNode> routedTo, double loc, bool ignoreSelf, bool calculateMisrouting,
	        int minVersion, IList<double> addUnpickedLocsTo, Key key, short outgoingHTL, long ignoreBackoffUnder, bool isLocal, bool realTime, bool excludeMandatoryBackoff) {
		return CloserPeer(pn, routedTo, loc, ignoreSelf, calculateMisrouting, minVersion, addUnpickedLocsTo, 2.0, key, outgoingHTL, ignoreBackoffUnder, isLocal, realTime, null, false, Java.CurrentTimeMillis(), excludeMandatoryBackoff);
	}

	/**
	 * Find the peer, if any, which is closer to the target location than we are, and is not included in the provided set.
	 * If ignoreSelf==false, and we are closer to the target than any peers, this function returns null.
	 * This function returns two values, the closest such peer which is backed off, and the same which is not backed off.
	 * It is possible for either to be null independent of the other, 'closest' is the closer of the two in either case, and
	 * will not be null if any of the other two return values is not null. LOCKING: This will briefly take
	 * various locks, try to avoid calling it with lots of locks held.
	 * @param addUnpickedLocsTo Add all locations we didn't choose which we could have routed to to 
	 * this array. Remove the location of the peer we pick from it.
	 * @param maxDistance If a node is further away from the target than this distance, ignore it.
	 * @param key The original key, if we have it, and if we want to consult with the FailureTable
	 * to avoid routing to nodes which have recently failed for the same key.
	 * @param isLocal We don't just check pn == null because in some cases pn can be null here: If an insert is forked, for
	 * a remote requests, we can route back to the originator, so we set pn to null. Whereas for stats we want to know 
	 * accurately whether this was originated remotely.
	 * @param recentlyFailed If non-null, we should check for recently failed: If we have routed to, and got
	 * a failed response from, and are still connected to and within the timeout for, our top two routing choices,
	 * *and* the same is true of at least 3 nodes, we fill in this object and return null. This will cause a
	 * RecentlyFailed message to be returned to the originator, allowing them to retry in a little while. Note that the
	 * scheduler is not clever enough to retry immediately when that timeout elapses, and even if it was, it probably
	 * wouldn't be a good idea due to introducing a round-trip-to-request-originator; FIXME consider this.
	 */
	public virtual PeerNode CloserPeer(PeerNode pn, ISet<PeerNode> routedTo, double target, bool ignoreSelf,
	        bool calculateMisrouting, int minVersion, IList<double> addUnpickedLocsTo, double maxDistance, Key key, short outgoingHTL, long ignoreBackoffUnder, bool isLocal, bool realTime,
	        RecentlyFailedReturn recentlyFailed, bool ignoreTimeout, long now, bool newLoadManagement) {
		
		int countWaiting = 0;
		long soonestTimeoutWakeup = long.MaxValue;
		
		PeerNode[] peers = ConnectedPeers();
		if(!node.IsEnablePerNodeFailureTables())
			key = null;
		if(logMINOR)
			Logger.Minor(this, "Choosing closest peer: connectedPeers=" + peers.Length+" key "+key);
		
		double myLoc = node.GetLocation();
		
		double maxDiff = double.MaxValue;
		if(!ignoreSelf)
			maxDiff = Location.Distance(myLoc, target);
		
		double prevLoc = -1.0;
		if(pn != null) prevLoc = pn.GetLocation();

		/**
		 * Routing order:
		 * - Non-timed-out non-backed-off peers, in order of closeness to the target.
		 * - Timed-out, non-backed-off peers, least recently timed out first.
		 * - Non-timed-out backed-off peers, in order of closeness to the target.
		 * - Timed out, backed-off peers, least recently timed out first.
		 * - 
		 */
		double closestDistance = double.MaxValue;
		// If closestDistance is FOAF, this is the real distance.
		// Reset every time closestDistance is.
		double closestRealDistance = double.MaxValue;

		PeerNode closestBackedOff = null;
		double closestBackedOffDistance = double.MaxValue;
		double closestRealBackedOffDistance = double.MaxValue;

		PeerNode closestNotBackedOff = null;
		double closestNotBackedOffDistance = double.MaxValue;
		double closestRealNotBackedOffDistance = double.MaxValue;

		PeerNode leastRecentlyTimedOut = null;
		long timeLeastRecentlyTimedOut = long.MaxValue;
		double leastRecentlyTimedOutDistance = double.MaxValue;

		PeerNode leastRecentlyTimedOutBackedOff = null;
		long timeLeastRecentlyTimedOutBackedOff = long.MaxValue;
		double leastRecentlyTimedOutBackedOffDistance = double.MaxValue;
		
		ITimedOutNodesList entry = null;

		if(key != null)
			entry = node.GetFailureTable().GetTimedOutNodesList(key);
		
		double[] selectionRates = new double[peers.Length];
		double totalSelectionRate = 0.0;
		for(int i=0;i<peers.Length;i++) {
			selectionRates[i] = peers[i].SelectionRate();
			totalSelectionRate += selectionRates[i];
		}
		bool enableFOAFMitigationHack = (peers.Length >= PeerNode.SELECTION_MIN_PEERS) && (totalSelectionRate > 0.0);

		// Locations not to consider for routing: our own location, and locations already routed to
		ISet<double> excludeLocations = new HashSet<double>();
		excludeLocations.JAdd(myLoc);
		excludeLocations.JAdd(prevLoc);
		foreach (PeerNode routedToNode in routedTo) {
			excludeLocations.JAdd(routedToNode.GetLocation());
		}

		for(int i = 0; i < peers.Length; i++) {
			PeerNode p = peers[i];
			if(routedTo.JContains(p)) {
				if(logMINOR)
					Logger.Minor(this, "Skipping (already routed to): " + p.GetPeer());
				continue;
			}
			if(p == pn) {
				if(logMINOR)
					Logger.Minor(this, "Skipping (req came from): " + p.GetPeer());
				continue;
			}
			if(!p.IsRoutable()) {
				if(logMINOR)
					Logger.Minor(this, "Skipping (not connected): " + p.GetPeer());
				continue;
			}
			if(p.IsDisconnecting()) {
				if(logMINOR)
					Logger.Minor(this, "Skipping (disconnecting): "+p.GetPeer());
				continue;
			}
			if(newLoadManagement && p.GetOutputLoadTracker(realTime).GetLastIncomingLoadStats() == null) {
				if(logMINOR)
					Logger.Minor(this, "Skipping (no load stats): "+p.GetPeer());
				continue;
			}
			if(minVersion > 0 && Version.GetArbitraryBuildNumber(p.GetVersion(), -1) < minVersion) {
				if(logMINOR)
					Logger.Minor(this, "Skipping old version: " + p.GetPeer());
				continue;
			}
			if(enableFOAFMitigationHack) {
				double selectionPercentage = 100.0 * selectionRates[i] / totalSelectionRate;
				if(selectionPercentage > PeerNode.SELECTION_PERCENTAGE_WARNING) {
					if(logMINOR)
						Logger.Minor(this, "Skipping over-selected peer(" + selectionPercentage + "%): " + p.GetPeer());
					continue;
				}
			}
			if(newLoadManagement && p.IsInMandatoryBackoff(now, realTime)) {
				if(logMINOR) Logger.Minor(this, "Skipping (mandatory backoff): "+p.GetPeer());
				continue;
			}
			
			/** For RecentlyFailed i.e. request quenching */
			long timeoutRF = -1;
			/** For per-node failure tables i.e. routing */
			long timeoutFT = -1;
			if(entry != null && !ignoreTimeout) {
				timeoutFT = entry.GetTimeoutTime(p, outgoingHTL, now, true);
				timeoutRF = entry.GetTimeoutTime(p, outgoingHTL, now, false);
				if(timeoutRF > now) {
					soonestTimeoutWakeup = Math.Min(soonestTimeoutWakeup, timeoutRF);
					countWaiting++;
				}
			}
			bool timedOut = timeoutFT > now;
			//To help avoid odd race conditions, get the location only once and use it for all calculations.
			double loc = p.GetLocation();
			bool direct = true;
			double realDiff = Location.Distance(loc, target);
			double diff = realDiff;
			
			if (p.ShallWeRouteAccordingToOurPeersLocation(outgoingHTL)) {
				double l = p.GetClosestPeerLocation(target, excludeLocations);
				if (!double.IsNaN(l)) {
					double newDiff = Location.Distance(l, target);
					if(newDiff < diff) {
						loc = l;
						diff = newDiff;
						direct = false;
					}
				}
				if(logMINOR)
					Logger.Minor(this, "The peer "+p+" has published his peer's locations and the closest we have found to the target is "+diff+" away.");
			}
			
			if(diff > maxDistance)
				continue;
			if((!ignoreSelf) && (diff > maxDiff)) {
				if(logMINOR)
					Logger.Minor(this, "Ignoring, further than self >maxDiff=" + maxDiff);
				continue;
			}
			if(logMINOR)
				Logger.Minor(this, "p.loc=" + loc + ", target=" + target + ", d=" + Location.Distance(loc, target) + " usedD=" + diff + " timedOut=" + timedOut + " for " + p.GetPeer());
			bool chosen = false;
			if(diff < closestDistance || (Math.Abs(diff - closestDistance) < double.Epsilon*2 && (direct || realDiff < closestRealDistance))) {
				closestDistance = diff;
				chosen = true;
				closestRealDistance = realDiff;
				if(logMINOR)
					Logger.Minor(this, "New best: " + diff + " (" + loc + " for " + p.GetPeer());
			}
			bool backedOff = p.IsRoutingBackedOff(ignoreBackoffUnder, realTime);
			if(backedOff && (diff < closestBackedOffDistance || (Math.Abs(diff - closestBackedOffDistance) < double.Epsilon*2 && (direct || realDiff < closestRealBackedOffDistance))) && !timedOut) {
				closestBackedOffDistance = diff;
				closestBackedOff = p;
				chosen = true;
				closestRealBackedOffDistance = realDiff;
				if(logMINOR)
					Logger.Minor(this, "New best-backed-off: " + diff + " (" + loc + " for " + p.GetPeer());
			}
			if(!backedOff && (diff < closestNotBackedOffDistance || (Math.Abs(diff - closestNotBackedOffDistance) < double.Epsilon*2 && (direct || realDiff < closestRealNotBackedOffDistance))) && !timedOut) {
				closestNotBackedOffDistance = diff;
				closestNotBackedOff = p;
				chosen = true;
				closestRealNotBackedOffDistance = realDiff;
				if(logMINOR)
					Logger.Minor(this, "New best-not-backed-off: " + diff + " (" + loc + " for " + p.GetPeer());
			}
			if(timedOut)
				if(!backedOff) {
					if(timeoutFT < timeLeastRecentlyTimedOut) {
						timeLeastRecentlyTimedOut = timeoutFT;
						leastRecentlyTimedOut = p;
						leastRecentlyTimedOutDistance = diff;
					}
				} else
					if(timeoutFT < timeLeastRecentlyTimedOutBackedOff) {
						timeLeastRecentlyTimedOutBackedOff = timeoutFT;
						leastRecentlyTimedOutBackedOff = p;
						leastRecentlyTimedOutBackedOffDistance = diff;
					}
			if(addUnpickedLocsTo != null && !chosen) {
				Double d = loc;
				// Here we can directly compare double's because they aren't processed in any way, and are finite and (probably) nonzero.
				if(!addUnpickedLocsTo.JContains(d))
					addUnpickedLocsTo.JAdd(d);
			}
		}

		PeerNode best = closestNotBackedOff;
		double bestDistance = closestNotBackedOffDistance;
		
		/**
		 * Various things are "advisory" i.e. they are taken into account but do not cause a request not to be routed at all:
		 * - Backoff: A node is backed off for a period after it rejects a request; 
		 * this is randomised and increases exponentially if no requests are accepted; 
		 * a longer period is imposed for timeouts after a request has been accepted 
		 * and transfer failures.
		 * - Recent failures: After various kinds of failures we impose a timeout, 
		 * until when we will try to avoid sending the same key to that node. This is 
		 * part of per-node failure tables.
		 * Combining these:
		 * - If there are nodes which are both not backed off and not timed out, we 
		 * route to whichever of those nodes is closest to the target location. If we 
		 * are still here, all nodes are either backed off or timed out.
		 * - If there are nodes which are timed out but not backed off, choose the node
		 * whose timeout expires soonest. Hence if a single key is requested 
		 * continually, we round-robin between nodes. If we still don't have a winner,
		 * we know all nodes are backed off.
		 * - If there are nodes which are backed off but not timed out, choose the node
		 * which is closest to the target but is not backed off. If we still don't have
		 * a winner, all nodes are backed off AND timed out.
		 * - Choose the backed off node whose timeout expires soonest.
		 */
		if(best == null) {
			if(leastRecentlyTimedOut != null) {
				// FIXME downgrade to DEBUG
				best = leastRecentlyTimedOut;
				bestDistance = leastRecentlyTimedOutDistance;
				if(logMINOR)
					Logger.Minor(this, "Using least recently failed in-timeout-period peer for key: " + best.ShortToString() + " for " + key);
			} else if(closestBackedOff != null) {
				best = closestBackedOff;
				bestDistance = closestBackedOffDistance;
				if(logMINOR)
					Logger.Minor(this, "Using best backed-off peer for key: " + best.ShortToString());
			} else if(leastRecentlyTimedOutBackedOff != null) {
				best = leastRecentlyTimedOutBackedOff;
				bestDistance = leastRecentlyTimedOutBackedOffDistance;
				if(logMINOR)
					Logger.Minor(this, "Using least recently failed in-timeout-period backed-off peer for key: " + best.ShortToString() + " for " + key);
			}
		}
		
		if(recentlyFailed != null && logMINOR)
			Logger.Minor(this, "Count waiting: "+countWaiting);
		int maxCountWaiting = MaxCountWaiting(peers);
		if(recentlyFailed != null && countWaiting >= maxCountWaiting && 
				node.IsEnableULPRDataPropagation() /* dangerous to do RecentlyFailed if we won't track/propagate offers */) {
			// Recently failed is possible.
			// Route twice, each time ignoring timeout.
			// If both return a node which is in timeout, we should do RecentlyFailed.
			PeerNode first = CloserPeer(pn, routedTo, target, ignoreSelf, false, minVersion, null, maxDistance, key, outgoingHTL, ignoreBackoffUnder, isLocal, realTime, null, true, now, newLoadManagement);
			if(first != null) {
				long firstTime;
				long secondTime;
				if((firstTime = entry.GetTimeoutTime(first, outgoingHTL, now, false)) > now) {
					if(logMINOR) Logger.Minor(this, "First choice is past now");
					HashSet<PeerNode> newRoutedTo = new HashSet<PeerNode>(routedTo);
					newRoutedTo.JAdd(first);
					PeerNode second = CloserPeer(pn, newRoutedTo, target, ignoreSelf, false, minVersion, null, maxDistance, key, outgoingHTL, ignoreBackoffUnder, isLocal, realTime, null, true, now, newLoadManagement);
					if(second != null) {
						if((secondTime = entry.GetTimeoutTime(first, outgoingHTL, now, false)) > now) {
							if(logMINOR) Logger.Minor(this, "Second choice is past now");
							// Recently failed!
							// Return the time at which this will change.
							// This is the sooner of the two top nodes' timeouts.
							// We also take into account the sooner of any timed out node, IF there are exactly 3 nodes waiting.
							long until = Math.Min(secondTime, firstTime);
							if(countWaiting == maxCountWaiting) {
								// Count the others as well if there are only 3.
								// If there are more than that they won't matter.
								until = Math.Min(until, soonestTimeoutWakeup);
								if(logMINOR) Logger.Minor(this, "Recently failed: "+(int)Math.Min(int.MaxValue, (soonestTimeoutWakeup - now))+"ms");
							}
							
							long check;
							if(best == closestNotBackedOff)
								// We are routing to the perfect node, so no node coming out of backoff/FailureTable will make any difference; don't check.
								check = long.MaxValue;
							else
								// A node waking up from backoff or FailureTable might well change the decision, which limits the length of a RecentlyFailed.
								check = CheckBackoffsForRecentlyFailed(peers, best, target, bestDistance, myLoc, prevLoc, now, entry, outgoingHTL);
							if(check < until) {
								if(logMINOR) Logger.Minor(this, "Reducing RecentlyFailed from "+(until-now)+"ms to "+(check-now)+"ms because of check for peers to wakeup");
								until = check;
							}
							if(until > now + MIN_DELTA) {
								if(until > now + FailureTable.RECENTLY_FAILED_TIME) {
									Logger.Error(this, "Wakeup time is too long: "+TimeUtil.FormatTime(until-now));
									until = now + FailureTable.RECENTLY_FAILED_TIME;
								}
								if(!node.GetFailureTable().HadAnyOffers(key)) {
									recentlyFailed.Fail(countWaiting, until);
									return null;
								} else {
									if(logMINOR) Logger.Minor(this, "Have an offer for the key so not sending RecentlyFailed");
								}
							} else {
								// Waking up too soon. Don't RecentlyFailed.
								if(logMINOR) Logger.Minor(this, "Not sending RecentlyFailed because will wake up in "+(check-now)+"ms");
							}
						}
					} else {
						if(logMINOR) Logger.Minor(this, "Second choice is not in timeout (for recentlyfailed): "+second);
					}
				} else {
					if(logMINOR) Logger.Minor(this, "First choice is not in timeout (for recentlyfailed): "+first);
				}
			}
		}

		// DO NOT PUT A ELSE HERE: we need to re-check the value!
		if(best != null) {
			//racy... getLocation() could have changed
			if(calculateMisrouting) {
				int numberOfConnected = GetPeerNodeStatusSize(PEER_NODE_STATUS_CONNECTED, false);
				int numberOfRoutingBackedOff = GetPeerNodeStatusSize(PEER_NODE_STATUS_ROUTING_BACKED_OFF, false);
				if(numberOfRoutingBackedOff + numberOfConnected > 0)
					node.GetNodeStats().backedOffPercent.Report((double) numberOfRoutingBackedOff / (double) (numberOfRoutingBackedOff + numberOfConnected));
			}
			//racy... getLocation() could have changed
			if(addUnpickedLocsTo != null)
				//Add the location which we did not pick, if it exists.
				if(closestNotBackedOff != null && closestBackedOff != null)
					addUnpickedLocsTo.JAdd(closestBackedOff.GetLocation());
					
		}
		
		return best;
	}

	/**
	 * @param peers 
	 * @return The minimum number of peers which are waiting for timeouts due to RecentlyFailed or 
	 * DNF's for which we will terminate the request with a RecentlyFailed of our own.
	 */
	private int MaxCountWaiting(PeerNode[] peers) {
		int count = CountConnectedPeers(peers);
		return Math.Min((int)10, Math.Max((int)3, count / 4));
	}

	internal const int MIN_DELTA = 2000;
	
	/** Check whether the routing situation will change soon because of a node coming out of backoff or of
	 * a FailureTable timeout.
	 * 
	 * If we have routed to a backed off node, or a node due to a failure-table timeout, there is a good
	 * chance that the ideal node will change shortly.
	 * 
	 * @return The time at which there will be a different best location to route to for this key, or
	 * Long.MAX_VALUE if we cannot predict a better peer after any amount of time.
	 */
	private long CheckBackoffsForRecentlyFailed(PeerNode[] peers, PeerNode best, double target, double bestDistance, double myLoc, double prevLoc, long now, ITimedOutNodesList entry, short outgoingHTL) {
		long overallWakeup = long.MaxValue;

		ISet<double> excludeLocations = new HashSet<double>();
		excludeLocations.JAdd(myLoc);
		excludeLocations.JAdd(prevLoc);

		foreach (PeerNode p in peers) {
			if(p == best) continue;
			if(!p.IsRoutable()) continue;
			
			// Is it further from the target than what we've chosen?
			// It probably is, but if there is backoff or failure tables involved it might not be.
			
			double loc = p.GetLocation();
			double realDiff = Location.Distance(loc, target);
			double diff = realDiff;
			
			if (p.ShallWeRouteAccordingToOurPeersLocation(outgoingHTL)) {
				double l = p.GetClosestPeerLocation(target, excludeLocations);
				if (!double.IsNaN(l)) {
					double newDiff = Location.Distance(l, target);
					if(newDiff < diff) {
						loc = l;
						diff = newDiff;
					}
				}
				if(logMINOR)
					Logger.Minor(this, "The peer "+p+" has published his peer's locations and the closest we have found to the target is "+diff+" away.");
			}
			
			if(diff >= bestDistance) continue;
			
			// The peer is of interest.
			// It will be relevant to routing at max(wakeup from backoff, failure table timeout, recentlyfailed timeout).
			
			long wakeup = 0;
			
			long timeoutFT = entry.GetTimeoutTime(p, outgoingHTL, now, true);
			long timeoutRF = entry.GetTimeoutTime(p, outgoingHTL, now, false);
			
			if(timeoutFT > now)
				wakeup = Math.Max(wakeup, timeoutFT);
			if(timeoutRF > now)
				wakeup = Math.Max(wakeup, timeoutRF);
			
			long bulkBackoff = p.GetRoutingBackedOffUntilBulk();
			long rtBackoff = p.GetRoutingBackedOffUntilRT();
			
			// Whichever backoff is sooner, but ignore if not backed off.
			
			if(bulkBackoff > now && rtBackoff <= now)
				wakeup = Math.Max(wakeup, bulkBackoff);
			else if(bulkBackoff <= now && rtBackoff > now)
				wakeup = Math.Max(wakeup, rtBackoff);
			else if(bulkBackoff > now && rtBackoff > now)
				wakeup = Math.Max(wakeup, Math.Min(bulkBackoff, rtBackoff));
			if(wakeup > now) {
				if(logMINOR) Logger.Minor(this, "Peer "+p+" will wake up from backoff, failure table and recentlyfailed in "+(wakeup-now)+"ms");
				overallWakeup = Math.Min(overallWakeup, wakeup);
			} else {
				// Race condition??? Just come out of backoff and we used the other one?
				// Don't take it into account.
				if(logMINOR) Logger.Minor(this, "Better node in check backoffs for RecentlyFailed??? "+p);
			}
		}
		return overallWakeup;
	}

	/**
	 * @return Some status information
	 */
	public virtual string GetStatus() {
		StringBuilder sb = new StringBuilder();
		PeerNode[] peers = MyPeers();
		string[] status = new string[peers.Length];
		for(int i = 0; i < peers.Length; i++) {
			PeerNode pn = peers[i];
			status[i] = pn.GetStatus(true).ToString();
		}
		JavaArrays.Sort(status);
		foreach (string s in status) {
			sb.Append(s);
			sb.Append('\n');
		}
		return sb.ToString();
	}

	/**
	 * @return TMCI peer list
	 */
	public virtual string GetTMCIPeerList() {
		StringBuilder sb = new StringBuilder();
		PeerNode[] peers = MyPeers();
		string[] peerList = new string[peers.Length];
		for(int i = 0; i < peers.Length; i++) {
			PeerNode pn = peers[i];
			peerList[i] = pn.GetTMCIPeerInfo();
		}
		JavaArrays.Sort(peerList);
		foreach (string p in peerList) {
			sb.Append(p);
			sb.Append('\n');
		}
		return sb.ToString();
	}

	private readonly object writePeersSync = new object();
	private readonly object writePeerFileSync = new object();
	
	internal virtual void WritePeers(bool opennet) {
		if(opennet)
			WritePeersOpennet();
		else
			WritePeersDarknet();
	}

	internal virtual void WritePeersUrgent(bool opennet) {
		if(opennet)
			WritePeersOpennetUrgent();
		else
			WritePeersDarknetUrgent();
	}
	
	internal virtual void WritePeersOpennetUrgent() {
		node.GetExecutor().Execute(new PrioRunnable(() => {
				WritePeersOpennetNow(true);
			}, NativeThread.HIGH_PRIORITY));
	}

	internal virtual void WritePeersDarknetUrgent() {
		node.GetExecutor().Execute(new PrioRunnable(() => {
				WritePeersDarknetNow(true);
			}, NativeThread.HIGH_PRIORITY));
	}

	internal virtual void WritePeersDarknet() {
		shouldWritePeersDarknet = true;
	}
	
	internal virtual void WritePeersOpennet() {
		shouldWritePeersOpennet = true;
	}
	
	protected internal virtual string GetDarknetPeersString() {
		StringBuilder sb = new StringBuilder();
		PeerNode[] peers = MyPeers();
		foreach (PeerNode pn in peers) {
			if(pn is DarknetPeerNode)
				sb.Append(pn.ExportDiskFieldSet().ToOrderedString());
		}
		
		return sb.ToString();
	}
	
	protected internal virtual string GetOpennetPeersString() {
		StringBuilder sb = new StringBuilder();
		PeerNode[] peers = MyPeers();
		foreach (PeerNode pn in peers) {
			if(pn is OpennetPeerNode)
				sb.Append(pn.ExportDiskFieldSet().ToOrderedString());
		}
		
		return sb.ToString();
	}
	
	protected internal virtual string GetOldOpennetPeersString(OpennetManager om) {
		StringBuilder sb = new StringBuilder();
		foreach (PeerNode pn in om.GetOldPeers()) {
			if(pn is OpennetPeerNode)
				sb.Append(pn.ExportDiskFieldSet().ToOrderedString());
		}
		
		return sb.ToString();
	}
	
	private const int BACKUPS_OPENNET = 1;
	private const int BACKUPS_DARKNET = 10;
	
	private void WritePeersInnerDarknet(bool rotateBackups) {
        string newDarknetPeersString = null;
		lock (writePeersSync) {
			if(darkFilename != null)
				newDarknetPeersString = GetDarknetPeersString();
		}
		lock (writePeerFileSync) {
			if(newDarknetPeersString != null && !newDarknetPeersString.JEquals(darknetPeersStringCache))
				WritePeersInner(darkFilename, darknetPeersStringCache = newDarknetPeersString, BACKUPS_DARKNET, rotateBackups);
		}
	}

	private void WritePeersInnerOpennet(bool rotateBackups) {
        string newOpennetPeersString = null;
        string newOldOpennetPeersString = null;
		lock (writePeersSync) {
			OpennetManager om = node.GetOpennet();
			if(om != null) {
				if(openFilename != null)
					newOpennetPeersString = GetOpennetPeersString();
				oldOpennetPeersFilename = om.GetOldPeersFilename();
				newOldOpennetPeersString = GetOldOpennetPeersString(om);
			}
		}
		lock (writePeerFileSync) {
			if(newOpennetPeersString != null && !newOpennetPeersString.JEquals(opennetPeersStringCache)) {
				WritePeersInner(openFilename, opennetPeersStringCache = newOpennetPeersString, BACKUPS_OPENNET, rotateBackups);
			}
			if(newOldOpennetPeersString != null && !newOldOpennetPeersString.JEquals(oldOpennetPeersStringCache)) {
				WritePeersInner(oldOpennetPeersFilename, oldOpennetPeersStringCache = newOldOpennetPeersString, BACKUPS_OPENNET, rotateBackups);
			}
		}
	}
	
	/**
	 * Write the peers file to disk
	 * @param rotateBackups If true, rotate backups. If false, just clobber the latest file.
	 */
	private void WritePeersInner(string filename, string sb, int maxBackups, bool rotateBackups) {
		; // Assert(maxBackups >= 1)
		lock (writePeerFileSync) {
			Stream fos = null;
			FileInfo f;
			FileInfo full = new FileInfo(filename).GetAbsoluteFile();
			try {
				f = JavaFile.CreateTempFile(full.GetName()+".", ".tmp", full.GetParentFile());
			} catch (IOException e2) {
				Logger.Error(this, "Cannot write peers to disk: Cannot create temp file - " + e2, e2);
				Closer.Close(fos);
				return;
			}
			try {
				fos = JavaIO.OpenWrite(f);
			} catch(FileNotFoundException e2) {
				Logger.Error(this, "Cannot write peers to disk: Cannot create " + f + " - " + e2, e2);
				Closer.Close(fos);
				f.JDelete();
				return;
			}
			TextWriter w = JavaCharsets.NewWriter(fos, Encoding.UTF8);
			try {
				w.Write(sb);
				w.Flush();
				JavaIO.Sync(fos);
				w.Close();
				w = null;
				
				if(rotateBackups) {
					FileInfo prevFile = null;
					for(int i=maxBackups;i>=0;i--) {
						FileInfo thisFile = GetBackupFilename(filename, i);
						if(prevFile == null) {
							thisFile.JDelete();
						} else {
							if(thisFile.JExists()) {
								FileUtil.MoveTo(thisFile, prevFile);
							}
						}
						prevFile = thisFile;
					}
					FileUtil.MoveTo(f, prevFile);
				} else {
					FileUtil.MoveTo(f, GetBackupFilename(filename, 0));
				}
			} catch(IOException e) {
				try {
					fos.Close();
				} catch(IOException e1) {
					Logger.Error(this, "Cannot close peers file: " + e, e);
				}
				Logger.Error(this, "Cannot write file: " + e, e);
				f.JDelete();
				return; // don't overwrite old file!
			} finally {
				Closer.Close(w);
				Closer.Close(fos);
				f.JDelete();
			}
		}
	}

	private FileInfo GetBackupFilename(string filename, int i) {
		if(i == 0) return new FileInfo(filename);
		if(i == 1) return new FileInfo(filename+".bak");
		return new FileInfo(filename+".bak."+i);
	}

	/**
	 * Update the numbers needed by our PeerManagerUserAlert on the UAM.
	 * Also run the node's onConnectedPeers() method if applicable.
	 * LOCKING: Do not call inside PeerNode lock.
	 */
	public virtual void UpdatePMUserAlert() {
		if(ua == null)
			return;
		int peers, darknetPeers, opennetPeers;
		lock (this) {
			darknetPeers = this.GetDarknetPeers().Length;
			opennetPeers = this.GetOpennetPeers().Length;
			peers = darknetPeers + opennetPeers; // Seednodes don't count.
		}
		OpennetManager om = node.GetOpennet();

		bool opennetDefinitelyPortForwarded;
		bool opennetEnabled;
		bool opennetAssumeNAT;
		if(om != null) {
			opennetEnabled = true;
			opennetDefinitelyPortForwarded = om.GetCrypto().DefinitelyPortForwarded();
			opennetAssumeNAT = om.GetCrypto().GetConfig().AlwaysHandshakeAggressively();
		} else {
			opennetEnabled = false;
			opennetDefinitelyPortForwarded = false;
			opennetAssumeNAT = false;
		}
		bool darknetDefinitelyPortForwarded = node.DarknetDefinitelyPortForwarded();
		bool darknetAssumeNAT = node.GetDarknetCrypto().GetConfig().AlwaysHandshakeAggressively();
		lock (ua) {
			ua.opennetDefinitelyPortForwarded = opennetDefinitelyPortForwarded;
			ua.darknetDefinitelyPortForwarded = darknetDefinitelyPortForwarded;
			ua.opennetAssumeNAT = opennetAssumeNAT;
			ua.darknetAssumeNAT = darknetAssumeNAT;
			ua.darknetConns = GetPeerNodeStatusSize(PEER_NODE_STATUS_CONNECTED, true) +
				GetPeerNodeStatusSize(PEER_NODE_STATUS_ROUTING_BACKED_OFF, true);
			ua.conns = GetPeerNodeStatusSize(PEER_NODE_STATUS_CONNECTED, false) +
				GetPeerNodeStatusSize(PEER_NODE_STATUS_ROUTING_BACKED_OFF, false);
			ua.darknetPeers = darknetPeers;
			ua.disconnDarknetPeers = darknetPeers - ua.darknetConns;
			ua.peers = peers;
			ua.neverConn = GetPeerNodeStatusSize(PEER_NODE_STATUS_NEVER_CONNECTED, true);
			ua.clockProblem = GetPeerNodeStatusSize(PEER_NODE_STATUS_CLOCK_PROBLEM, false);
			ua.connError = GetPeerNodeStatusSize(PEER_NODE_STATUS_CONN_ERROR, true);
			ua.isOpennetEnabled = opennetEnabled;
			ua.tooNewPeersDarknet = GetPeerNodeStatusSize(PEER_NODE_STATUS_TOO_NEW, true);
			ua.tooNewPeersTotal = GetPeerNodeStatusSize(PEER_NODE_STATUS_TOO_NEW, false);
		}
		if(AnyConnectedPeers())
			node.OnConnectedPeer();
	}

	public virtual bool AnyConnectedPeers() {
		PeerNode[] conns = ConnectedPeers();
		foreach (PeerNode conn in conns) {
			if(conn.IsRoutable())
				return true;
		}
		return false;
	}
	
	public virtual bool AnyDarknetPeers() {
		PeerNode[] conns = ConnectedPeers();
		foreach (PeerNode p in conns)
			if(p.IsDarknet())
				return true;
		return false;
	}

	/**
	 * Ask each PeerNode to read in it's extra peer data
	 */
	public virtual void ReadExtraPeerData() {
		DarknetPeerNode[] peers = GetDarknetPeers();
		foreach (DarknetPeerNode peer in peers) {
			try {
				peer.ReadExtraPeerData();
			} catch(Exception e) {
				Logger.Error(this, "Got exception while reading extra peer data", e);
			}
		}
		string msg = "Extra peer data reading and processing completed";
		Logger.Normal(this, msg);
		Console.WriteLine(msg);
	}

	public virtual void Start() {
		ua = new PeerManagerUserAlert(node.GetNodeStats(), node.GetNodeUpdater());
		UpdatePMUserAlert();
		node.GetClientCore().GetAlerts().Register(ua);
		node.GetTicker().QueueTimedJob(writePeersRunnable, 0);
	}

	public virtual int CountNonBackedOffPeers(bool realTime) {
		PeerNode[] peers = ConnectedPeers();
		// even if myPeers peers are connected they won't be routed to
		int countNoBackoff = 0;
		foreach (PeerNode peer in peers) {
			if(peer.IsRoutable())
				if(!peer.IsRoutingBackedOff(realTime))
					countNoBackoff++;
		}
		return countNoBackoff;
	}
	// Stats stuff
	/**
	 * Update oldestNeverConnectedPeerAge if the timer has expired
	 */
	public virtual void MaybeUpdateOldestNeverConnectedDarknetPeerAge(long now) {
		PeerNode[] peerList;
		lock (this) {
			if(now <= nextOldestNeverConnectedDarknetPeerAgeUpdateTime)
				return;
			nextOldestNeverConnectedDarknetPeerAgeUpdateTime = now + oldestNeverConnectedPeerAgeUpdateInterval;
			peerList = myPeers;
		}
		oldestNeverConnectedDarknetPeerAge = 0;
		foreach (PeerNode pn in peerList) {
			if(!pn.IsDarknet()) continue;
			if(pn.GetPeerNodeStatus() == PEER_NODE_STATUS_NEVER_CONNECTED)
				if((now - pn.GetPeerAddedTime()) > oldestNeverConnectedDarknetPeerAge)
					oldestNeverConnectedDarknetPeerAge = now - pn.GetPeerAddedTime();
		}
		if(oldestNeverConnectedDarknetPeerAge > 0 && logMINOR)
			Logger.Minor(this, "Oldest never connected peer is " + oldestNeverConnectedDarknetPeerAge + "ms old");
		nextOldestNeverConnectedDarknetPeerAgeUpdateTime = now + oldestNeverConnectedPeerAgeUpdateInterval;
	}

	public virtual long GetOldestNeverConnectedDarknetPeerAge() {
		return oldestNeverConnectedDarknetPeerAge;
	}

	/**
	 * Log the current PeerNode status summary if the timer has expired
	 */
	public virtual void MaybeLogPeerNodeStatusSummary(long now) {
		if(now > nextPeerNodeStatusLogTime) {
			if((now - nextPeerNodeStatusLogTime) > ((long)(10) * 1000) && nextPeerNodeStatusLogTime > 0)
				Logger.Error(this, "maybeLogPeerNodeStatusSummary() not called for more than 10 seconds (" + (now - nextPeerNodeStatusLogTime) + ").  PacketSender getting bogged down or something?");

			int numberOfConnected = 0;
			int numberOfRoutingBackedOff = 0;
			int numberOfTooNew = 0;
			int numberOfTooOld = 0;
			int numberOfDisconnected = 0;
			int numberOfNeverConnected = 0;
			int numberOfDisabled = 0;
			int numberOfListenOnly = 0;
			int numberOfListening = 0;
			int numberOfBursting = 0;
			int numberOfClockProblem = 0;
			int numberOfConnError = 0;
			int numberOfDisconnecting = 0;
			int numberOfRoutingDisabled = 0;
			int numberOfNoLoadStats = 0;

			PeerNode[] peers = this.MyPeers();
			
			foreach (PeerNode peer in peers) {
				if(peer == null) {
					Logger.Error(this, "getPeerNodeStatuses(true) == null!");
					continue;
				}
				int status = peer.GetPeerNodeStatus();
				switch(status) {
					case PEER_NODE_STATUS_CONNECTED:
						numberOfConnected++;
						break;
					case PEER_NODE_STATUS_ROUTING_BACKED_OFF:
						numberOfRoutingBackedOff++;
						break;
					case PEER_NODE_STATUS_TOO_NEW:
						numberOfTooNew++;
						break;
					case PEER_NODE_STATUS_TOO_OLD:
						numberOfTooOld++;
						break;
					case PEER_NODE_STATUS_DISCONNECTED:
						numberOfDisconnected++;
						break;
					case PEER_NODE_STATUS_NEVER_CONNECTED:
						numberOfNeverConnected++;
						break;
					case PEER_NODE_STATUS_DISABLED:
						numberOfDisabled++;
						break;
					case PEER_NODE_STATUS_LISTEN_ONLY:
						numberOfListenOnly++;
						break;
					case PEER_NODE_STATUS_LISTENING:
						numberOfListening++;
						break;
					case PEER_NODE_STATUS_BURSTING:
						numberOfBursting++;
						break;
					case PEER_NODE_STATUS_CLOCK_PROBLEM:
						numberOfClockProblem++;
						break;
					case PEER_NODE_STATUS_CONN_ERROR:
						numberOfConnError++;
						break;
					case PEER_NODE_STATUS_DISCONNECTING:
						numberOfDisconnecting++;
						break;
					case PEER_NODE_STATUS_ROUTING_DISABLED:
						numberOfRoutingDisabled++;
						break;
					case PEER_NODE_STATUS_NO_LOAD_STATS:
						numberOfNoLoadStats++;
						break;
					default:
						Logger.Error(this, "Unknown peer status value : " + status);
						break;
				}
			}
			Logger.Normal(this, "Connected: " + numberOfConnected + "  Routing Backed Off: " + numberOfRoutingBackedOff + "  Too New: " + numberOfTooNew + "  Too Old: " + numberOfTooOld + "  Disconnected: " + numberOfDisconnected + "  Never Connected: " + numberOfNeverConnected + "  Disabled: " + numberOfDisabled + "  Bursting: " + numberOfBursting + "  Listening: " + numberOfListening + "  Listen Only: " + numberOfListenOnly + "  Clock Problem: " + numberOfClockProblem + "  Connection Problem: " + numberOfConnError + "  Disconnecting: " + numberOfDisconnecting + " RoutingDisabled " + numberOfRoutingDisabled + " No load stats: "+numberOfNoLoadStats);
			nextPeerNodeStatusLogTime = now + peerNodeStatusLogInterval;
		}
	}
	
	public virtual void ChangePeerNodeStatus(PeerNode peerNode, int oldPeerNodeStatus,
			int peerNodeStatus, bool noLog) {
		this.allPeersStatuses.ChangePeerNodeStatus(peerNode, oldPeerNodeStatus, peerNodeStatus, noLog);
		if(!peerNode.IsOpennet())
			this.darknetPeersStatuses.ChangePeerNodeStatus(peerNode, oldPeerNodeStatus, peerNodeStatus, noLog);
		node.GetExecutor().Execute(new Runnable(() => {
				UpdatePMUserAlert();
			}));
	}

	/**
	 * Add a PeerNode status to the map. Used internally when a peer is added.
	 */
	private void AddPeerNodeStatus(int pnStatus, PeerNode peerNode, bool noLog) {
		this.allPeersStatuses.AddStatus(pnStatus, peerNode, noLog);
		if(!peerNode.IsOpennet())
			this.darknetPeersStatuses.AddStatus(pnStatus, peerNode, noLog);
	}

	/**
	 * How many PeerNodes have a particular status?
	 * @param darknet If true, only count darknet nodes, if false, count all nodes.
	 */
	public virtual int GetPeerNodeStatusSize(int pnStatus, bool darknet) {
		if(darknet)
			return darknetPeersStatuses.StatusSize(pnStatus);
		else
			return allPeersStatuses.StatusSize(pnStatus);
	}

	/**
	 * Remove a PeerNode status from the map. Used internally when a peer is removed.
	 * @param noLog If true, don't produce an error log.
	 */
	private void RemovePeerNodeStatus(int pnStatus, PeerNode peerNode, bool noLog) {
		this.allPeersStatuses.RemoveStatus(pnStatus, peerNode, noLog);
		if(!peerNode.IsOpennet())
			this.darknetPeersStatuses.RemoveStatus(pnStatus, peerNode, noLog);
	}

	/**
	 * Add a PeerNode routing backoff reason to the map
	 */
	public virtual void AddPeerNodeRoutingBackoffReason(string peerNodeRoutingBackoffReason, PeerNode peerNode, bool realTime) {
		if(peerNodeRoutingBackoffReason == null) {
			Logger.Error(this, "Impossible backoff reason null on "+peerNode+" realtime="+realTime, new Exception("error"));
			return;
		}
		PeerStatusTracker<string> peerNodeRoutingBackoffReasons =
			realTime ? peerNodeRoutingBackoffReasonsRT : peerNodeRoutingBackoffReasonsBulk;
		peerNodeRoutingBackoffReasons.AddStatus(peerNodeRoutingBackoffReason, peerNode, false);
	}

	/**
	 * What are the currently tracked PeerNode routing backoff reasons?
	 */
	public virtual string[] GetPeerNodeRoutingBackoffReasons(bool realTime) {
		List<string> list = new List<string>();
		PeerStatusTracker<string> peerNodeRoutingBackoffReasons =
			realTime ? peerNodeRoutingBackoffReasonsRT : peerNodeRoutingBackoffReasonsBulk;
		peerNodeRoutingBackoffReasons.AddStatusList(list);
		return list.JToArray<string>();
	}

	/**
	 * How many PeerNodes have a particular routing backoff reason?
	 */
	public virtual int GetPeerNodeRoutingBackoffReasonSize(string peerNodeRoutingBackoffReason, bool realTime) {
		PeerStatusTracker<string> peerNodeRoutingBackoffReasons =
			realTime ? peerNodeRoutingBackoffReasonsRT : peerNodeRoutingBackoffReasonsBulk;
		return peerNodeRoutingBackoffReasons.StatusSize(peerNodeRoutingBackoffReason);
	}

	/**
	 * Remove a PeerNode routing backoff reason from the map
	 */
	public virtual void RemovePeerNodeRoutingBackoffReason(string peerNodeRoutingBackoffReason, PeerNode peerNode, bool realTime) {
		PeerStatusTracker<string> peerNodeRoutingBackoffReasons =
			realTime ? peerNodeRoutingBackoffReasonsRT : peerNodeRoutingBackoffReasonsBulk;
		peerNodeRoutingBackoffReasons.RemoveStatus(peerNodeRoutingBackoffReason, peerNode, false);
	}

	public virtual PeerNodeStatus[] GetPeerNodeStatuses(bool noHeavy) {
		PeerNode[] peers = MyPeers();
		PeerNodeStatus[] _peerNodeStatuses = new PeerNodeStatus[peers.Length];
		for(int peerIndex = 0, peerCount = peers.Length; peerIndex < peerCount; peerIndex++) {
			_peerNodeStatuses[peerIndex] = peers[peerIndex].GetStatus(noHeavy);
		}
		return _peerNodeStatuses;
	}

	public virtual DarknetPeerNodeStatus[] GetDarknetPeerNodeStatuses(bool noHeavy) {
		DarknetPeerNode[] peers = GetDarknetPeers();
		DarknetPeerNodeStatus[] _peerNodeStatuses = new DarknetPeerNodeStatus[peers.Length];
		for(int peerIndex = 0, peerCount = peers.Length; peerIndex < peerCount; peerIndex++) {
			_peerNodeStatuses[peerIndex] = (DarknetPeerNodeStatus) peers[peerIndex].GetStatus(noHeavy);
		}
		return _peerNodeStatuses;
	}

	public virtual OpennetPeerNodeStatus[] GetOpennetPeerNodeStatuses(bool noHeavy) {
		OpennetPeerNode[] peers = GetOpennetPeers();
		OpennetPeerNodeStatus[] _peerNodeStatuses = new OpennetPeerNodeStatus[peers.Length];
		for(int peerIndex = 0, peerCount = peers.Length; peerIndex < peerCount; peerIndex++) {
			_peerNodeStatuses[peerIndex] = (OpennetPeerNodeStatus) peers[peerIndex].GetStatus(noHeavy);
		}
		return _peerNodeStatuses;
	}

	/**
	 * Update hadRoutableConnectionCount/routableConnectionCheckCount on peers if the timer has expired
	 */
	public virtual void MaybeUpdatePeerNodeRoutableConnectionStats(long now) {
		PeerNode[] peerList;
		lock (this) {
			if(now <= nextRoutableConnectionStatsUpdateTime)
				return;
			nextRoutableConnectionStatsUpdateTime = now + routableConnectionStatsUpdateInterval;
			peerList = myPeers;
		}
		if(-1 != nextRoutableConnectionStatsUpdateTime) {
			foreach (PeerNode pn in peerList) {
				pn.CheckRoutableConnectionStatus();
			}
		}
	}

	/**
	 * Get the darknet peers list.
	 * FIXME: optimise
	 */
	public virtual DarknetPeerNode[] GetDarknetPeers() {
		PeerNode[] peers = MyPeers();
		// FIXME optimise! Maybe maintain as a separate list?
		List<PeerNode> v = new List<PeerNode>(peers.Length);
		foreach (PeerNode peer in peers) {
			if(peer is DarknetPeerNode)
				v.JAdd(peer);
		}
		return v.JToArray<DarknetPeerNode>();
	}

	/** Get the currently connected seednodes.
	 * @param exclude Set of peer public keys to exclude.
	 */
	public virtual IList<SeedServerPeerNode> GetConnectedSeedServerPeersVector(HashSet<ByteArrayWrapper> exclude) {
		PeerNode[] peers = MyPeers();
		// FIXME optimise! Maybe maintain as a separate list?
		List<SeedServerPeerNode> v = new List<SeedServerPeerNode>(peers.Length);
		foreach (PeerNode p in peers) {
			if(p is SeedServerPeerNode) {
				SeedServerPeerNode sspn = (SeedServerPeerNode) p;
				if(exclude != null && exclude.JContains(new ByteArrayWrapper(sspn.GetPubKeyHash()))) {
					if(logMINOR)
						Logger.Minor(this, "Not including in getConnectedSeedServerPeersVector() as in exclude set: " + sspn.UserToString());
					continue;
				}
				if(!sspn.IsConnected()) {
					if(logMINOR)
						Logger.Minor(this, "Not including in getConnectedSeedServerPeersVector() as disconnected: " + sspn.UserToString());
					continue;
				}
				v.JAdd(sspn);
			}
		}
		return v;
	}

	public virtual IList<SeedServerPeerNode> GetSeedServerPeersVector() {
		PeerNode[] peers = MyPeers();
		// FIXME optimise! Maybe maintain as a separate list?
		IList<SeedServerPeerNode> v = new List<SeedServerPeerNode>(peers.Length);
		foreach (PeerNode peer in peers) {
			if(peer is SeedServerPeerNode)
				v.JAdd((SeedServerPeerNode)peer);
		}
		return v;
	}

	/**
	 * Get the opennet peers list.
	 */
	public virtual OpennetPeerNode[] GetOpennetPeers() {
		PeerNode[] peers = MyPeers();
		// FIXME optimise! Maybe maintain as a separate list?
		List<PeerNode> v = new List<PeerNode>(peers.Length);
		foreach (PeerNode peer in peers) {
			if(peer is OpennetPeerNode)
				v.JAdd(peer);
		}
		return v.JToArray<OpennetPeerNode>();
	}
	
	public virtual PeerNode[] GetOpennetAndSeedServerPeers() {
		PeerNode[] peers = MyPeers();
		// FIXME optimise! Maybe maintain as a separate list?
		List<PeerNode> v = new List<PeerNode>(peers.Length);
		foreach (PeerNode peer in peers) {
			if(peer is OpennetPeerNode)
				v.JAdd(peer);
			else if(peer is SeedServerPeerNode)
				v.JAdd(peer);
		}
		return v.JToArray<PeerNode>();
	}

	public virtual bool AnyConnectedPeerHasAddress(FreenetInetAddress addr, PeerNode pn) {
		PeerNode[] peers = MyPeers();
		foreach (PeerNode p in peers) {
			if(p == pn)
				continue;
			if(!p.IsConnected())
				continue;
			if(!p.IsRealConnection())
				continue; // Ignore non-searchable peers i.e. bootstrapping peers
			// If getPeer() is null then presumably !isConnected().
			if(p.IsDarknet() && !pn.IsDarknet()) {
				// Darknet is only affected by other darknet peers.
				// Opennet peers with the same IP will NOT cause darknet peers to be dropped, even if one connection per IP is set for darknet, and even if it isn't set for opennet.
				// (Which would be a perverse configuration anyway!)
				// FIXME likewise, FOAFs should not boot darknet connections.
				continue;
			}
			if(p.GetPeer().GetFreenetAddress().JEquals(addr))
				return true;
		}
		return false;
	}

	public virtual void RemoveOpennetPeers() {
		lock (this) {
			List<PeerNode> keep = new List<PeerNode>();
			List<PeerNode> conn = new List<PeerNode>();
			foreach (PeerNode pn in myPeers) {
				if(pn is OpennetPeerNode)
					continue;
				keep.JAdd(pn);
				if(pn.IsConnected())
					conn.JAdd(pn);
			}
			myPeers = keep.JToArray<PeerNode>();
			connectedPeers = keep.JToArray<PeerNode>();
		}
		UpdatePMUserAlert();
		NotifyPeerStatusChangeListeners();
	}

	public virtual PeerNode ContainsPeer(PeerNode pn) {
		PeerNode[] peers = pn.IsOpennet() ? GetOpennetAndSeedServerPeers() : GetDarknetPeers();

		foreach (PeerNode peer in peers)
			if(JavaArrays.Equals(pn.GetPubKeyHash(), peer.GetPubKeyHash()))
				return peer;

		return null;
	}

	public virtual int CountConnectedDarknetPeers() {
		int count = 0;
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(peer == null)
				continue;
			if(!(peer is DarknetPeerNode))
				continue;
			if(peer.IsOpennet())
				continue;
			if(!peer.IsRoutable())
				continue;
			count++;
		}
		if(logMINOR) Logger.Minor(this, "countConnectedDarknetPeers() returning "+count);
		return count;
	}
	
	public virtual int CountConnectedPeers() {
		return CountConnectedPeers(MyPeers());
	}

	private int CountConnectedPeers(PeerNode[] peers) {
		int count = 0;
		foreach (PeerNode peer in peers) {
			if(peer == null)
				continue;
			if(!peer.IsRoutable())
				continue;
			count++;
		}
		return count;
	}

	public virtual int CountAlmostConnectedDarknetPeers() {
		int count = 0;
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(peer == null)
				continue;
			if(!(peer is DarknetPeerNode))
				continue;
			if(peer.IsOpennet())
				continue;
			if(!peer.IsConnected())
				continue;
			count++;
		}
		return count;
	}

	public virtual int CountCompatibleDarknetPeers() {
		int count = 0;
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(peer == null)
				continue;
			if(!(peer is DarknetPeerNode))
				continue;
			if(peer.IsOpennet())
				continue;
			if(!peer.IsConnected())
				continue;
			if(!peer.IsRoutingCompatible())
				continue;
			count++;
		}
		return count;
	}

	public virtual int CountCompatibleRealPeers() {
		int count = 0;
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(peer == null)
				continue;
			if(!peer.IsRealConnection())
				continue;
			if(!peer.IsConnected())
				continue;
			if(!peer.IsRoutingCompatible())
				continue;
			count++;
		}
		return count;
	}

	public virtual int CountConnectedOpennetPeers() {
		int count = 0;
		PeerNode[] peers = ConnectedPeers();
		foreach (PeerNode peer in peers) {
			if(peer == null)
				continue;
			if(!(peer is OpennetPeerNode))
				continue;
			if(!peer.IsRoutable())
				continue;
			count++;
		}
		return count;
	}

	/**
	 * How many peers do we have that actually may connect? Don't include seednodes, disabled nodes, etc.
	 */
	public virtual int CountValidPeers() {
		PeerNode[] peers = MyPeers();
		int count = 0;
		foreach (PeerNode peer in peers) {
			if(!peer.IsRealConnection())
				continue;
			if(peer.IsDisabled())
				continue;
			count++;
		}
		return count;
	}
	
	/**
	 * How many peers do we have that actually may connect? Don't include seednodes, disabled nodes, etc.
	 */
	public virtual int CountConnectiblePeers() {
		PeerNode[] peers = MyPeers();
		int count = 0;
		foreach (PeerNode peer in peers) {
			if(peer.IsDisabled())
				continue;
			if(peer is DarknetPeerNode) {
				if(((DarknetPeerNode)peer).IsListenOnly())
					continue;
			}
			count++;
		}
		return count;
	}
	
	public virtual int CountSeednodes() {
		int count = 0;
		foreach (PeerNode peer in MyPeers()) {
			if(peer is SeedServerPeerNode || 
					peer is SeedClientPeerNode)
				count++;
		}
		return count;
	}
	
	public virtual int CountBackedOffPeers(bool realTime) {
		PeerNode[] peers = MyPeers();
		int count = 0;
		foreach (PeerNode peer in peers) {
			if(!peer.IsRealConnection())
				continue;
			if(peer.IsDisabled())
				continue;
			if(peer.IsRoutingBackedOff(realTime))
				count++;
		}
		return count;
	}

	public virtual PeerNode GetByPubKeyHash(byte[] pkHash) {
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(JavaArrays.Equals(peer.peerECDSAPubKeyHash, pkHash))
				return peer;
		}
		return null;
	}
	
	internal virtual void IncrementSelectionSamples(long now, PeerNode pn) {
		// TODO: reimplement with a bit field to spare memory
		pn.IncrementNumberOfSelections(now);
	}
	
	/** Notifies the listeners about status change*/
	private void NotifyPeerStatusChangeListeners(){
		foreach (IPeerStatusChangeListener l in listeners){
			l.OnPeerStatusChange();
			foreach (PeerNode pn in MyPeers()){
				pn.RegisterPeerNodeStatusChangeListener(l);
			}
		}
	}
	
	/** Registers a listener to be notified when peers' statuses changes
	 * @param listener - the listener to be registered*/
	public virtual void AddPeerStatusChangeListener(IPeerStatusChangeListener listener){
		listeners.JAdd(listener);
		foreach (PeerNode pn in MyPeers()){
			pn.RegisterPeerNodeStatusChangeListener(listener);
		}
	}
	
	/** Removes a listener
	 * @param listener - The listener to be removed*/
	public virtual void RemovePeerStatusChangeListener(IPeerStatusChangeListener listener){
		listeners.JRemove(listener);
	}
	
	/** A listener interface that can be used to be notified about peer status change events*/
	public partial interface IPeerStatusChangeListener{
		/** Peers status have changed*/
		public void OnPeerStatusChange();
	}
	
	/** Get a non-copied snapshot of the peers list. NOTE: LOW LEVEL:
	 * Should be up to date (but not guaranteed when exit lock), DO NOT
	 * MODIFY THE RETURNED DATA! Package-local - stuff outside node/ 
	 * should use the copying getters (which are a little more expensive). */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual PeerNode[] MyPeers() {
		return myPeers;
	}
	
	/** Get the last snapshot of the connected peers list. NOTE: This is
	 * not as reliable as using the copying getters (or even using myPeers()
	 * and then checking each peer). But it is fast.
	 * 
	 * FIXME: Check all callers. Should they use myPeers and check for 
	 * connectedness, and/or should they use a copying method? I'm not sure
	 * how reliable updating of connectedPeers is ...
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual PeerNode[] ConnectedPeers() {
		return connectedPeers;
	}

	/** Count the number of PeerNode's with a given status (right now, not 
	 * based on a snapshot). Note you should not call this if holding lots 
	 * of locks! */
	public virtual int CountByStatus(int status) {
		int count = 0;
		PeerNode[] peers = MyPeers();
		foreach (PeerNode peer in peers) {
			if(peer.GetPeerNodeStatus() == status)
				count++;
		}
		return count;
	}

	// We can't trust our strangers, so need a consensus.
	public const int OUTDATED_MIN_TOO_NEW_TOTAL = 5;
	// We can trust our friends, so only 1 is needed.
	public const int OUTDATED_MIN_TOO_NEW_DARKNET = 1;
	public const int OUTDATED_MAX_CONNS = 5;
	
	public virtual bool IsOutdated() {
		
		int tooNewDarknet = GetPeerNodeStatusSize(PEER_NODE_STATUS_TOO_NEW, true);
		
		if(tooNewDarknet >= OUTDATED_MIN_TOO_NEW_DARKNET)
			return true;
		
		int tooNewOpennet = GetPeerNodeStatusSize(PEER_NODE_STATUS_TOO_NEW, false);
		
		// FIXME arbitrary constants.
		// We cannot count on the version announcements.
		// Until we actually get a validated update jar it's all potentially bogus.
		
		int connections = GetPeerNodeStatusSize(PEER_NODE_STATUS_CONNECTED, false) +
			GetPeerNodeStatusSize(PEER_NODE_STATUS_ROUTING_BACKED_OFF, false);
		
		if(tooNewOpennet >= OUTDATED_MIN_TOO_NEW_TOTAL) {
			return connections < OUTDATED_MAX_CONNS;
		} else return false;
	}
	

	public partial class Thread_Anon1 : JavaThread {
	internal PeerManager outer;

		internal Thread_Anon1(PeerManager outer) : base() { this.outer = outer; }

			public override void Run() {
				// Ensure we're not waiting 5mins here
				outer.WritePeersDarknet();
				outer.WritePeersOpennet();
				outer.WritePeersNow(false);
			}
		
	}

	public partial class AsyncMessageCallback_Anon1 : IAsyncMessageCallback {
	internal PeerManager outer;

		internal PeerNode pn;
		internal bool remove;
		internal bool waitForAck;
		internal AsyncMessageCallback_Anon1(PeerManager outer, PeerNode pn, bool remove, bool waitForAck) { this.outer = outer; this.pn = pn; this.remove = remove; this.waitForAck = waitForAck; }


					internal bool done = false;

					public virtual void Acknowledged() {
						Done();
					}

					public virtual void Disconnected() {
						Done();
					}

					public virtual void FatalError() {
						Done();
					}

					public virtual void Sent() {
						if(!waitForAck)
							Done();
					}

					internal virtual void Done() {
						lock (this) {
							if(done)
								return;
							done = true;
						}
						if(remove) {
							if(outer.RemovePeer(pn) && !pn.IsSeed())
								outer.WritePeersUrgent(pn.IsOpennet());
						}
					}
				
	}
}
