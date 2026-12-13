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
 * Seed node's representation of a client node connecting in order to announce.
 * @author toad
 */
public partial class SeedClientPeerNode : PeerNode {

	public SeedClientPeerNode(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto) : base(fs, node2, crypto, false) {
	}

	public override PeerNodeStatus GetStatus(bool noHeavy) {
		return new PeerNodeStatus(this, noHeavy);
	}

	public override bool IsDarknet() {
		return false;
	}

	public override bool IsOpennet() {
		return false; // Not exactly
	}

	public override bool IsSeed() {
		return true;
	}

	public override bool IsRealConnection() {
		return false; // We may be connected to the same node as a seed and as a regular connection.
	}

	public bool Equals(object o) {
		if(o == this) return true;
		// Only equal to seednode of its own type.
		// Different to an OpennetPeerNode with the same identity!
		if(o is SeedClientPeerNode) {
			return base.Equals(o);
		} else return false;
	}
	
	public override void OnSuccess(bool insert, bool ssk) {
		// Ignore
	}
	
	public override bool IsRoutingCompatible() {
		return false;
	}

	public override bool CanAcceptAnnouncements() {
		return true;
	}

	public override bool RecordStatus() {
		return false;
	}
	
	public override bool HandshakeUnknownInitiator() {
		return true;
	}

	public override int HandshakeSetupType() {
		return FNPPacketMangler.SETUP_OPENNET_SEEDNODE;
	}
	
	public override bool ShouldSendHandshake() {
		return false;
	}

	public override bool Disconnected(bool dumpMessageQueue, bool dumpTrackers) {
		bool ret = base.Disconnected(true, true);
		node.GetPeers().DisconnectAndRemove(this, false, false, false);
		return ret;
	}

	protected internal override bool IgnoreLastGoodVersion() {
		return true;
	}
	
	internal override void StartARKFetcher() {
		// Do not start an ARK fetcher.
	}
	
	public override bool ShouldDisconnectAndRemoveNow() {
		if(!IsConnected()) {
			// SeedClientPeerNode's always start off unverified.
			// If it doesn't manage to connect in 60 seconds, dump it.
			// However, we don't want to be dumped *before* we connect,
			// so we need to check that first.
			// Synchronize to avoid messy races.
			lock (this) {
				if(TimeLastConnectionCompleted() > 0 &&
						Java.CurrentTimeMillis() - LastReceivedPacketTime() > ((long)(60) * 1000))
				return true;
			}
		} else {
			// Disconnect after an hour in any event.
			if(Java.CurrentTimeMillis() - TimeLastConnectionCompleted() > ((long)(1) * 3600000))
				return true;
		}
		return false;
	}

	protected internal override void MaybeClearPeerAddedTimeOnConnect() {
		// Do nothing
	}

	protected internal override bool ShouldExportPeerAddedTime() {
		return true; // For diagnostic purposes only.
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
	
	protected internal override void OnConnect() {
		OpennetManager om = node.GetOpennet();
		if(om != null)
			om.GetSeedTracker().OnConnectSeed(this);
		base.OnConnect();
	}

	internal override bool DontKeepFullFieldSet() {
		return true;
	}

    public override bool IsOpennetForNoderef() {
        return true;
    }

    protected internal override void WritePeers() {
        // Do not write peers as seed clients are not in the peers list and are not saved.
    }

    protected internal override bool FromAnonymousInitiator() {
        return true;
    }

}
