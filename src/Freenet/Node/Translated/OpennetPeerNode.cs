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
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using LinkLengthClass = Freenet.Node.OpennetManager.LinkLengthClass;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

public partial class OpennetPeerNode : PeerNode {

	internal OpennetManager opennet;
	private long timeLastSuccess;
	// Not persisted across restart, since after restart grace periods don't apply anyway (except disconnection, which is really separate anyway).
	private ConnectionType opennetNodeAddedReason;
	
	public OpennetPeerNode(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto, OpennetManager opennet, bool fromLocal) : base(fs, node2, crypto, fromLocal) {

		if (fromLocal) {
			SimpleFieldSet metadata = fs.Subset("metadata");
			timeLastSuccess = metadata.GetLong("timeLastSuccess", 0);
		}
		
		this.opennet = opennet;
	}

	public override PeerNodeStatus GetStatus(bool noHeavy) {
		return new OpennetPeerNodeStatus(this, noHeavy);
	}

	public override bool IsRoutingCompatible() {
		if(!node.IsOpennetEnabled()) return false;
		return base.IsRoutingCompatible();
	}

	public override bool IsDarknet() {
		return false;
	}

	public override bool IsOpennet() {
		return true;
	}

	public override bool IsSeed() {
		return false;
	}

	public partial class NOT_DROP_REASON : JavaEnum<NOT_DROP_REASON> {
	public static readonly NOT_DROP_REASON DROPPABLE = new NOT_DROP_REASON(0, "DROPPABLE");
	public static readonly NOT_DROP_REASON TOO_NEW_PEER = new NOT_DROP_REASON(1, "TOO_NEW_PEER");
	public static readonly NOT_DROP_REASON TOO_LOW_UPTIME = new NOT_DROP_REASON(2, "TOO_LOW_UPTIME");
	public static readonly NOT_DROP_REASON RECONNECT_GRACE_PERIOD = new NOT_DROP_REASON(3, "RECONNECT_GRACE_PERIOD");

	internal NOT_DROP_REASON(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	public virtual bool IsDroppable(bool ignoreDisconnect) {
		return IsDroppableWithReason(ignoreDisconnect) == NOT_DROP_REASON.DROPPABLE;
	}
		
	/** Is the peer droppable? 
	 * SIDE EFFECT: If we are now outside the grace period, we reset peerAddedTime and opennetPeerAddedReason. 
	 * Note that the caller must check separately whether the node is TOO OLD and connected. */ 
	public virtual NOT_DROP_REASON IsDroppableWithReason(bool ignoreDisconnect) {
		long now = Java.CurrentTimeMillis();
		int status = GetPeerNodeStatus();
		long age = now - GetPeerAddedTime();
		if(age < OpennetManager.DROP_MIN_AGE) {
			if(status == PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED) {
				// New peer, never connected.
				// Allow it 1 minute to connect.
				if(age < OpennetManager.DROP_MIN_AGE_DISCONNECTED)
					return NOT_DROP_REASON.TOO_NEW_PEER;
			} else if(status != PeerManager.PEER_NODE_STATUS_DISCONNECTED) {
				// Based on the time added, *not* the last connected time.
				// This prevents various dubious ways of staying connected while not delivering anything useful.
				return NOT_DROP_REASON.TOO_NEW_PEER; // New node
			}
		} else {
			lock (this) {
				peerAddedTime = 0;
				opennetNodeAddedReason = null;
			}
		}
		if(now - node.GetUSM().GetStartedTime() < OpennetManager.DROP_STARTUP_DELAY)
			return NOT_DROP_REASON.TOO_LOW_UPTIME; // Give them time to connect after we startup
		if(!ignoreDisconnect) {
		lock (this) {
			// This only applies after it has connected, and only if !ignoreDisconnect.
			// Hence only DISCONNECTED and not NEVER CONNECTED.
			if((status == PeerManager.PEER_NODE_STATUS_DISCONNECTED) && (!base.NeverConnected()) && 
					now - timeLastDisconnect < OpennetManager.DROP_DISCONNECT_DELAY &&
					now - timePrevDisconnect > OpennetManager.DROP_DISCONNECT_DELAY_COOLDOWN) {
				// Grace period for node restarting
				return NOT_DROP_REASON.RECONNECT_GRACE_PERIOD;
			}
		}
		}
		return NOT_DROP_REASON.DROPPABLE;
	}
	
	public override void OnSuccess(bool insert, bool ssk) {
		if(insert || ssk) return;
		timeLastSuccess = Java.CurrentTimeMillis();
		opennet.OnSuccess(this);
	}

	public override void OnRemove() {
		opennet.OnRemove(this);
		base.OnRemove();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override SimpleFieldSet ExportMetadataFieldSet(long now) {
		SimpleFieldSet fs = base.ExportMetadataFieldSet(now);
		fs.JPut("timeLastSuccess", timeLastSuccess);
		return fs;
	}

	public virtual long TimeLastSuccess() {
		return timeLastSuccess;
	}
	
	/**
	 * Is the SimpleFieldSet a valid noderef?
	 */
	public static bool ValidateRef(SimpleFieldSet @ref) {
		if(!@ref.GetBoolean("opennet", false)) return false;
		return true;
	}

	public override bool IsRealConnection() {
		return true;
	}

	public override bool RecordStatus() {
		return true;
	}
 
	public bool Equals(object o) {
		if(o == this) return true;
		// Only equal to seednode of its own type.
		if(o is OpennetPeerNode) {
			return base.Equals(o);
		} else return false;
	}
	
	public override bool ShouldDisconnectAndRemoveNow() {
		// Allow announced peers 15 minutes to download the auto-update.
		if(IsConnected() && IsUnroutableOlderVersion()) {
			return ShouldDisconnectTooOld(); 
		}
		return false;
	}

	/** If a node is TOO OLD, we should keep it connected for a brief period for it to
	 * allow it to issue a UOM request, we should keep it connected while the UOM transfer 
	 * is in progress, but otherwise we should disconnect. */
	private bool ShouldDisconnectTooOld() {
		long uptime = Java.CurrentTimeMillis() - TimeLastConnectionCompleted();
		if(uptime < ((long)(30) * 1000))
			// Allow 30 seconds to send the UOM request.
			return false;
		// FIXME remove, paranoia
		if(uptime < ((long)(1) * 3600000))
			return false;
		NodeUpdateManager updater = node.GetNodeUpdater();
		if(updater == null) return true; // Not going to UOM.
		UpdateOverMandatoryManager uom = updater.GetUpdateOverMandatory();
		if(uom == null) return true; // Not going to UOM
		if(uptime > ((long)(2) * 3600000)) {
			// UOM transfers can take ages, but there has to be some limit...
			return true;
		}
		if(TimeSinceSentUOM() < ((long)(60) * 1000)) {
			// Let it finish.
			// 60 seconds extra to ensure it has time to parse the jar and start fetching dependencies.
			return false;
		}
		return true;
	}

	protected internal override void OnConnect() {
		base.OnConnect();
		opennet.GetCrypto().GetSocket().GetAddressTracker().SetPresumedGuiltyAt(Java.CurrentTimeMillis() + ((long)(1) * 3600000));
	}
	
	private bool wasDropped;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetWasDropped() {
		wasDropped = true;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool WasDropped() {
		return wasDropped;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool GrabWasDropped() {
		bool ret = wasDropped;
		wasDropped = false;
		return ret;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override void SetAddedReason(ConnectionType connectionType) {
		opennetNodeAddedReason = connectionType;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override ConnectionType GetAddedReason() {
		return opennetNodeAddedReason;
	}

	/** Opennet nodes need to know when a peer node was added. 
	 * We do NOT clear it on connect, because we use it for determining whether we are in the initial grace period.
	 * However we will reset it after the grace period expires, in isDroppableWithReason(). */
	protected internal override void MaybeClearPeerAddedTimeOnConnect() {
		// Guarantee that it gets cleared.
		node.GetTicker().QueueTimedJob(new FastRunnable(() => {
				IsDroppableWithReason(false);
			}), OpennetManager.DROP_MIN_AGE+1);
	}

	/* Opennet peers do not export the peer added time. It is only relevant for the grace period anyway. */ 
	protected internal override bool ShouldExportPeerAddedTime() {
		return false;
	}

	protected internal override void MaybeClearPeerAddedTimeOnRestart(long now) {
		// Do nothing.
	}

	public override void FatalTimeout() {
		if(node.IsStopping()) return;
		Logger.Error(this, "Disconnecting "+this+" because of fatal timeout");
		// Disconnect.
		ForceDisconnect();
	}
	
	public override bool ShallWeRouteAccordingToOurPeersLocation(int htl) {
		return node.ShallWeRouteAccordingToOurPeersLocation(htl);
	}

	internal override bool DontKeepFullFieldSet() {
		return true;
	}
	
    public virtual LinkLengthClass GetLinkLengthClass() {
        if(!Location.IsValid(GetLocation())) {
            Logger.Error(this, "No location on "+this, new Exception("debug"));
            return LinkLengthClass.SHORT; // FIXME add unknown to enum? Would need more complex error handling...
        }
        // FIXME OPTIMISE This should not change since we don't swap on opennet.
        if(Location.Distance(this, opennet.GetNode().GetLocation()) > OpennetManager.LONG_DISTANCE)
            return LinkLengthClass.LONG;
        else
            return LinkLengthClass.SHORT;
    }

    public override bool IsOpennetForNoderef() {
        return true;
    }

    public override bool CanAcceptAnnouncements() {
        return true;
    }

    protected internal override void WritePeers() {
        node.GetPeers().WritePeers(true);
    }

}
