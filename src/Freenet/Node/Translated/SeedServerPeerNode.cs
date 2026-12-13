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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Sender's representation of a seed node.
 * @author toad
 */
public partial class SeedServerPeerNode : PeerNode {

	public SeedServerPeerNode(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto, bool fromLocal) : base(fs, node2, crypto, fromLocal) {
	}

	public override PeerNodeStatus GetStatus(bool noHeavy) {
		return new PeerNodeStatus(this, noHeavy);
	}

	public override bool IsDarknet() {
		return false;
	}

	public override bool IsOpennet() {
		return false;
	}

	public override bool IsSeed() {
		return true;
	}

	public override bool IsRealConnection() {
		return false;
	}

	public bool Equals(object o) {
		if(o == this) return true;
		// Only equal to seednode of its own type.
		// Different to an OpennetPeerNode with the same identity!
		if(o is SeedServerPeerNode) {
			return base.Equals(o);
		} else return false;
	}
	
	public override void OnSuccess(bool insert, bool ssk) {
		// Ignore
	}

	public override bool IsRoutingCompatible() {
		return false;
	}

	public override bool RecordStatus() {
		return false;
	}

	protected internal override void SendInitialMessages() {
		base.SendInitialMessages();
		OpennetManager om = node.GetOpennet();
		if(om == null) {
			Logger.Normal(this, "Opennet turned off while connecting to seednodes");
			node.GetPeers().DisconnectAndRemove(this, true, true, true);
		} else {
			// Wait 5 seconds. Another node may connect first, we don't want all the
			// announcements to go to the node which we connect to most quickly.
			node.GetTicker().QueueTimedJob(new Runnable_Anon1(this, om), ((long)(5) * 1000));
		}
	}

	public virtual InetAddress[] GetInetAddresses() {
		List<InetAddress> v = new List<InetAddress>();
		foreach (Peer peer in GetHandshakeIPs()) {
			FreenetInetAddress fa = peer.GetFreenetAddress().DropHostname();
			if(fa == null) continue;
			InetAddress ia = fa.GetAddress();
			if(v.JContains(ia)) continue;
			v.JAdd(ia);
		}
		if(v.JIsEmpty()) {
			Logger.Error(this, "No valid addresses for seed node "+this);
		}
		return v.JToArray<InetAddress>();
	}
	
	public override bool HandshakeUnknownInitiator() {
		return true;
	}

	public override int HandshakeSetupType() {
		return FNPPacketMangler.SETUP_OPENNET_SEEDNODE;
	}

	public override bool Disconnected(bool dumpMessageQueue, bool dumpTrackers) {
		bool ret = base.Disconnected(dumpMessageQueue, dumpTrackers);
		node.GetPeers().DisconnectAndRemove(this, false, false, false);
		return ret;
	}
	
	public override bool ShouldDisconnectAndRemoveNow() {
		OpennetManager om = node.GetOpennet();
		if(om == null) return true;
		if(!om.GetAnnouncer().EnoughPeers()) return false;
		// We have enough peers, but we might fluctuate a bit.
		// Drop the connection once we have consistently had enough opennet peers for 5 minutes.
		return Java.CurrentTimeMillis() - om.GetAnnouncer().TimeGotEnoughPeers() > ((long)(5) * 60000);
	}

	protected internal override void MaybeClearPeerAddedTimeOnConnect() {
		// Do nothing.
	}

	protected internal override bool ShouldExportPeerAddedTime() {
		// For diagnostic purposes only.
		return true;
	}

	protected internal override void MaybeClearPeerAddedTimeOnRestart(long now) {
		// Do nothing.
	}

	public override void FatalTimeout() {
		// Disconnect.
		ForceDisconnect();
	}
	
	public override bool ShallWeRouteAccordingToOurPeersLocation(int htl) {
		return false; // Irrelevant
	}

	internal override bool DontKeepFullFieldSet() {
		return false;
	}

    public override bool IsOpennetForNoderef() {
        return true;
    }

    public override bool CanAcceptAnnouncements() {
        return false; // We do not accept announcements from a seednode.
    }

    protected internal override void WritePeers() {
        // Do not write peers, seeds are kept separately.
    }


	public partial class Runnable_Anon1 : IRunnable {
	internal SeedServerPeerNode outer;

		internal OpennetManager om;
		internal Runnable_Anon1(SeedServerPeerNode outer, OpennetManager om) : base() { this.outer = outer; this.om = om; }

				public virtual void Run() {
					try {
						om.GetAnnouncer().MaybeSendAnnouncement();
					} catch (Exception t) {
						Logger.Error(this, "Caught "+t, t);
					}
				}
			
	}
}
