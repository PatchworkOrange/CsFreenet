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

/**
 * Tag tracking an offer reply.
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class OfferReplyTag : UIDTag {

	internal bool ssk;
	
	public OfferReplyTag(bool isSSK, PeerNode source, bool realTimeFlag, long uid, Freenet.Node.Node node) : base(source, realTimeFlag, uid, node) {
		ssk = isSSK;
	}

	public override void LogStillPresent(long uid) {
		StringBuilder sb = new StringBuilder();
		sb.Append("Still present after ").Append(TimeUtil.FormatTime(Age()));
		sb.Append(" : ssk=").Append(ssk);
		Logger.Error(this, sb.ToString());
	}

	public override int ExpectedTransfersIn(bool ignoreLocalVsRemote,
			int outwardTransfersPerInsert, bool forAccept) {
		return 0;
	}

	public override int ExpectedTransfersOut(bool ignoreLocalVsRemote,
			int outwardTransfersPerInsert, bool forAccept) {
		return 1;
	}

	public override bool IsSSK() {
		return ssk;
	}

	public override bool IsInsert() {
		return false;
	}

	public override bool IsOfferReply() {
		return true;
	}

}
