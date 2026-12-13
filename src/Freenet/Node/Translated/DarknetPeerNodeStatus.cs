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
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
using FRIEND_VISIBILITY = Freenet.Node.DarknetPeerNode.FRIEND_VISIBILITY;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

public partial class DarknetPeerNodeStatus : PeerNodeStatus {

	private readonly string name;

	private readonly bool burstOnly;

	private readonly bool listening;

	private readonly bool disabled;

	private readonly string privateDarknetCommentNote;
	
	private FRIEND_TRUST trustLevel;

	private FRIEND_VISIBILITY ourVisibility;
	private FRIEND_VISIBILITY theirVisibility;
	private FRIEND_VISIBILITY overallVisibility;
	
	public DarknetPeerNodeStatus(DarknetPeerNode peerNode, bool noHeavy) : base(peerNode, noHeavy) {
		this.name = peerNode.GetName();
		this.burstOnly = peerNode.IsBurstOnly();
		this.listening = peerNode.IsListenOnly();
		this.disabled = peerNode.IsDisabled();
		this.privateDarknetCommentNote = peerNode.GetPrivateDarknetCommentNote();
		this.trustLevel = peerNode.GetTrustLevel();
		this.ourVisibility = peerNode.GetOurVisibility();
		this.theirVisibility = peerNode.GetTheirVisibility();
		if(ourVisibility.IsStricterThan(theirVisibility))
			this.overallVisibility = ourVisibility;
		else
			this.overallVisibility = theirVisibility;
	}
	
	/**
	 * @return The peer's trust level.
	 */
	public virtual FRIEND_TRUST GetTrustLevel() {
		return trustLevel;
	}
	
	/**
	 * @return the name
	 */
	public virtual string GetName() {
		return name;
	}

	/**
	 * @return the burstOnly
	 */
	public virtual bool IsBurstOnly() {
		return burstOnly;
	}

	/**
	 * @return the disabled
	 */
	public virtual bool IsDisabled() {
		return disabled;
	}

	/**
	 * @return the listening
	 */
	public virtual bool IsListening() {
		return listening;
	}

	/**
	 * @return the privateDarknetCommentNote
	 */
	public virtual string GetPrivateDarknetCommentNote() {
		return privateDarknetCommentNote;
	}

	public override string ToString() {
		return name + ' ' + base.ToString();
	}

	public virtual FRIEND_VISIBILITY GetOurVisibility() {
		return ourVisibility;
	}
	
	public virtual FRIEND_VISIBILITY GetTheirVisibility() {
		if(theirVisibility == null)
			return FRIEND_VISIBILITY.NO;
		return theirVisibility;
	}
	
	public virtual FRIEND_VISIBILITY GetOverallVisibility() {
		return overallVisibility;
	}
}
