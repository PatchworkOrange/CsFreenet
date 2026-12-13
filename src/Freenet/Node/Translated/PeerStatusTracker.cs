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

/** Track a collection of PeerNode's for each status. */
public partial class PeerStatusTracker<K> {
	
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PeerStatusTracker<>));


	/** PeerNode statuses, by status. WARNING: LOCK THIS LAST. Must NOT call PeerNode inside this lock. */
	private readonly IDictionary<K, WeakHashSet<PeerNode>> statuses;

	internal PeerStatusTracker() {
		statuses = new JavaHashMap<K, WeakHashSet<PeerNode>>();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddStatus(K peerNodeStatus, PeerNode peerNode, bool noLog) {
		WeakHashSet<PeerNode> statusSet = statuses.JGet(peerNodeStatus);
		if(statusSet != null) {
			if(statusSet.JContains(peerNode)) {
				if(!noLog)
					Logger.Error(this, "addPeerNodeStatus(): node already in peerNodeStatuses: " + peerNode + " status " + peerNodeStatus, new Exception("debug"));
				return;
			}
			statuses.JRemove(peerNodeStatus);
		} else
			statusSet = new WeakHashSet<PeerNode>();
		if(logMINOR)
			Logger.Minor(this, "addPeerNodeStatus(): adding PeerNode for '" + peerNode.GetIdentityString() + "' with status '" + peerNodeStatus + "'");
		statusSet.JAdd(peerNode);
		statuses.JPut(peerNodeStatus, statusSet);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int StatusSize(K pnStatus) {
		WeakHashSet<PeerNode> statusSet = statuses.JGet(pnStatus);
		if(statusSet != null)
			return statusSet.Size();
		else
			return 0;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoveStatus(K peerNodeStatus, PeerNode peerNode,
			bool noLog) {
		WeakHashSet<PeerNode> statusSet = statuses.JGet(peerNodeStatus);
		if(statusSet != null) {
			if(!statusSet.JRemove(peerNode)) {
				if(!noLog)
					Logger.Error(this, "removePeerNodeStatus(): identity '" + peerNode.GetIdentityString() + " for " + peerNode.ShortToString() + "' not in peerNodeStatuses with status '" + peerNodeStatus + "'", new Exception("debug"));
				return;
			}
			if(statusSet.JIsEmpty())
				statuses.JRemove(peerNodeStatus);
		}
		if(logMINOR)
			Logger.Minor(this, "removePeerNodeStatus(): removing PeerNode for '" + peerNode.GetIdentityString() + "' with status '" + peerNodeStatus + "'");
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ChangePeerNodeStatus(PeerNode peerNode, K oldPeerNodeStatus,
			K peerNodeStatus, bool noLog) {
		if(logMINOR) Logger.Minor(this, "Peer status change: "+oldPeerNodeStatus+" -> "+peerNodeStatus+" on "+peerNode);
		RemoveStatus(oldPeerNodeStatus, peerNode, noLog);
		AddStatus(peerNodeStatus, peerNode, noLog);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddStatusList(IList<K> list) {
		list.JAddAll(statuses.Keys);
	}

}
