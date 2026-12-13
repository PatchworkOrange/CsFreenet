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
 * Combine the detected IP address with the NodeCrypto's port number and the port numbers we have
 * on connections in the given class to get a list of Peer's.
 * @author toad
 */
public partial class NodeIPPortDetector {

	/** The Node object */
	internal Freenet.Node.Node node;
	/** The NodeIPDetector which determines the node's IP address but not its port number */
	internal NodeIPDetector ipDetector;
	/** The NodeCrypto with the node's port number and list of peers */
	internal NodeCrypto crypto;
	/** ARK inserter. */
	private readonly NodeARKInserter arkPutter;
	/** Last detected IP address */
	internal Peer[] lastPeers;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeIPPortDetector));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	internal NodeIPPortDetector(Freenet.Node.Node node, NodeIPDetector ipDetector, NodeCrypto crypto, bool enableARKs) {
		this.node = node;
		this.ipDetector = ipDetector;
		this.crypto = crypto;
		arkPutter = new NodeARKInserter(node, crypto, this, enableARKs);
		ipDetector.AddPortDetector(this);
	}

	/**
	 * Combine the NodeIPDetector's output with any per-port information we may have to get a definitive
	 * (for that port/NodeCrypto) list of IP addresses (still without port numbers).
	 */
	internal virtual FreenetInetAddress[] DetectPrimaryIPAddress() {
		FreenetInetAddress addr = crypto.GetBindTo();
		if(addr.IsRealInternetAddress(false, true, ipDetector.allowBindToLocalhost)) {
			// Binding to a real internet address => don't want us to use the others, most likely
			// he is on a multi-homed box where only one IP can be used for Freenet.
			return new FreenetInetAddress[] { addr };
		}
		return ipDetector.DetectPrimaryIPAddress(!crypto.GetConfig().includeLocalAddressesInNoderefs);
	}

	/**
	 * Get our Peer's. This is a list of IP:port's at which we might be contactable. Some of them
	 * will have the same port as the listenPort, but if we are behind a NAT which rewrites our
	 * port number, some of them may not. (If we're behind a symmetric NAT which rewrites it 
	 * differently for each connection, we're stuffed, and we tell the user).
	 */
	internal virtual Peer[] DetectPrimaryPeers() {
		bool logMINOR = NodeIPPortDetector.logMINOR;
		List<Peer> addresses = new List<Peer>();
		FreenetInetAddress[] addrs = DetectPrimaryIPAddress();
		foreach (FreenetInetAddress addr in addrs) {
			addresses.JAdd(new Peer(addr, crypto.GetPortNumber()));
			if(logMINOR)
				Logger.Minor(this, "Adding "+addr);
		}
		// Now try to get the rewritten port number from our peers.
		// Only considering those within this crypto port, this time.
		
		PeerNode[] peerList = crypto.GetPeerNodes();
		
		if(peerList != null) {
			IDictionary<Peer,int> countsByPeer = new JavaHashMap<Peer,int>();
			// FIXME use a standard mutable int object, we have one somewhere
			foreach (PeerNode pn in peerList) {
				Peer p = pn.GetRemoteDetectedPeer();
				if((p == null) || p.IsNull()) continue;
				// DNSRequester doesn't deal with our own node
				if(!IPUtil.IsValidAddress(p.GetAddress(true), false)) continue;
				if(logMINOR)
					Logger.Minor(this, "Peer "+pn.GetPeer()+" thinks we are "+p);
				if(countsByPeer.ContainsKey(p)) {
					countsByPeer.JPut(p, countsByPeer.JGet(p) + 1);
				} else {
					countsByPeer.JPut(p, 1);
				}
			}
			if(countsByPeer.Size() == 1) {
				IRemovableIterator<Peer> it = countsByPeer.KeysIterator();
				Peer p = (it.Next());
				Logger.Minor(this, "Everyone agrees we are "+p);
				if(!addresses.JContains(p)) {
					addresses.JAdd(p);
				}
			} else if(countsByPeer.Size() > 1) {
				// Take two most popular addresses.
				Peer best = null;
				Peer secondBest = null;
				int bestPopularity = 0;
				int secondBestPopularity = 0;
				foreach (KeyValuePair<Peer,int> entry in countsByPeer) {
					Peer cur = entry.GetKey();
					int curPop = entry.GetValue();
					Logger.Normal(this, "Detected peer: "+cur+" popularity "+curPop);
					if(curPop >= bestPopularity) {
						secondBestPopularity = bestPopularity;
						bestPopularity = curPop;
						secondBest = best;
						best = cur;
					}
				}
				if(best != null) {
					if((bestPopularity > 1) || (addrs.Length == 0)) {
 						if(!addresses.JContains(best)) {
							Logger.Normal(this, "Adding best peer "+best+" ("+bestPopularity+ ')');
							addresses.JAdd(best);
						}
						if((secondBest != null) && (secondBestPopularity > 1)) {
							if(!addresses.JContains(secondBest)) {
								Logger.Normal(this, "Adding second best peer "+secondBest+" ("+secondBest+ ')');
								addresses.JAdd(secondBest);
							}
							if(best.GetAddress().JEquals(secondBest.GetAddress()) && bestPopularity == 1) {
								Logger.Error(this, "Hrrrm, maybe this is a symmetric NAT? Expect trouble connecting!");
								Console.Error.WriteLine("Hrrrm, maybe this is a symmetric NAT? Expect trouble connecting!");
								
								ipDetector.SetMaybeSymmetric();
								
								Peer p = new Peer(best.GetFreenetAddress(), crypto.GetPortNumber());
								if(!addresses.JContains(p))
									addresses.JAdd(p);

							}
						}
					}
				}
			}
		}
		lastPeers = addresses.JToArray<Peer>();
		if(logMINOR)
			Logger.Minor(this, "Returning for port "+crypto.GetPortNumber()+" : "+JavaArrays.ToString(lastPeers));
		return lastPeers;
	}
	
	internal virtual void Update() {
		arkPutter.Update();
	}

	internal virtual void StartARK() {
		arkPutter.Start();
	}

	public virtual Peer[] GetPrimaryPeers() {
		if(lastPeers == null)
			return DetectPrimaryPeers();
		else
			return lastPeers;
	}

	public virtual bool Includes(FreenetInetAddress addr) {
		FreenetInetAddress[] a = DetectPrimaryIPAddress();
		foreach (FreenetInetAddress ai in a)
			if(ai.JEquals(addr)) return true;
		return false;
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
