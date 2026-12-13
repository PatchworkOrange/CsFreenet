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
 * Represents an insert.
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class InsertTag : UIDTag {
	
	internal bool ssk;
	
	public partial class START : JavaEnum<START> {
	public static readonly START LOCAL = new START(0, "LOCAL");
	public static readonly START REMOTE = new START(1, "REMOTE");

	internal START(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	internal START start;
	private Exception handlerThrew;
	private bool senderStarted;
	private bool senderFinished;
	
	internal InsertTag(bool ssk, START start, PeerNode source, bool realTimeFlag, long uid, Freenet.Node.Node node) : base(source, realTimeFlag, uid, node) {
		this.start = start;
		this.ssk = ssk;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void StartedSender() {
		senderStarted = true;
	}
	
	public virtual void FinishedSender() {
		bool noRecordUnlock;
		lock (this) {
			senderFinished = true;
			if(!MustUnlock()) return;
			noRecordUnlock = this.noRecordUnlock;
		}
		InnerUnlock(noRecordUnlock);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal override bool MustUnlock() {
		if(senderStarted && !senderFinished) return false;
		return base.MustUnlock();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void HandlerThrew(Exception t) {
		handlerThrew = t;
	}

	public override void LogStillPresent(long uid) {
		StringBuilder sb = new StringBuilder();
		sb.Append("Still present after ").Append(TimeUtil.FormatTime(Age()));
		sb.Append(" : ").Append(uid).Append(" : start=").Append(start);
		sb.Append(" ssk=").Append(ssk);
		sb.Append(" thrown=").Append(handlerThrew);
		sb.Append(" : ");
		sb.Append(base.ToString());
		if(handlerThrew != null)
			Logger.Error(this, sb.ToString(), handlerThrew);
		else
			Logger.Error(this, sb.ToString());
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override int ExpectedTransfersIn(bool ignoreLocalVsRemote,
			int outwardTransfersPerInsert, bool forAccept) {
		if(!accepted) return 0;
		return ((!IsLocal()) || ignoreLocalVsRemote) ? 1 : 0;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override int ExpectedTransfersOut(bool ignoreLocalVsRemote,
			int outwardTransfersPerInsert, bool forAccept) {
		if(!accepted) return 0;
		if(notRoutedOnwards) return 0;
		else return outwardTransfersPerInsert;
	}

	public override bool IsSSK() {
		return ssk;
	}

	public override bool IsInsert() {
		return true;
	}

	public override bool IsOfferReply() {
		return false;
	}

}
