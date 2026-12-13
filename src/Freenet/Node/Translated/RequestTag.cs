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
 * Tag for a request.
 * 
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class RequestTag : UIDTag {
	
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestTag));

	
	public partial class START : JavaEnum<START> {
	public static readonly START ASYNC_GET = new START(0, "ASYNC_GET");
	public static readonly START LOCAL = new START(1, "LOCAL");
	public static readonly START REMOTE = new START(2, "REMOTE");

	internal START(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	internal START start;
	internal bool isSSK;
	private bool servedFromDatastore;
	private WeakReference<RequestSender> sender;
	private bool sent;
	private int requestSenderFinishedCode = RequestSender.NOT_FINISHED;
	private Exception handlerThrew;
	private bool rejected;
	private bool handlerDisconnected;
	private WeakReference<PeerNode> waitingForOpennet;
	private bool handlerTransferring;
	private bool senderTransferring;
	/** Set if transferring */
	private NodeCHK key;

	public RequestTag(bool isSSK, START start, PeerNode source, bool realTimeFlag, long uid, Freenet.Node.Node node) : base(source, realTimeFlag, uid, node) {
		this.start = start;
		this.isSSK = isSSK;
	}

	public virtual void SetRequestSenderFinished(int status) {
		bool noRecordUnlock;
		lock (this) {
			if(status == RequestSender.NOT_FINISHED) throw new ArgumentException();
			requestSenderFinishedCode = status;
			if(!MustUnlock()) return;
			noRecordUnlock = this.noRecordUnlock;
		}
		InnerUnlock(noRecordUnlock);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetSender(RequestSender rs, bool coalesced) {
		// If it's because of transfer coalescing, we won't get anything from the RequestSender, so we should not wait for it.
		if(!coalesced) {
			sent = true;
		}
		sender = new WeakReference<RequestSender>(rs);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal override bool MustUnlock() {
		if(sent && requestSenderFinishedCode == RequestSender.NOT_FINISHED) return false;
		if(waitingForOpennet != null && waitingForOpennet.Get() != null) return false;
		return base.MustUnlock();
	}

	protected internal override void InnerUnlock(bool noRecordUnlock) {
		bool handlerFinished;
		bool senderFinished;
		NodeCHK k = null;
		RequestSender s = null;
		lock (this) {
			handlerFinished = this.handlerTransferring;
			handlerTransferring = false;
			senderFinished = this.senderTransferring;
			if(senderFinished) {
				Logger.Error(this, "Nobody called senderTransferEnds() for "+this, new Exception("debug"));
				k = key;
				s = sender.Get();
			}
			senderTransferring = false;
		}
		base.InnerUnlock(noRecordUnlock);
		if(handlerFinished)
			tracker.RemoveTransferringRequestHandler(uid);
		if(senderFinished) {
			; // Assert(k != null)
			; // Assert(s != null)
			tracker.RemoveTransferringSender(k, s);
		}
	}

	/** The handler threw a Throwable, i.e. failed due to a serious bug.
	 * Unlock the handler, and record the throwable in case of future problems.
	 * @param t The Throwable thrown by the RequestHandler. */
	public virtual void HandlerThrew(Exception t) {
		lock (this) {
			this.handlerThrew = t;
		}
		UnlockHandler(); // FIXME optimise synchronization in a clean way.
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetServedFromDatastore() {
		servedFromDatastore = true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetRejected() {
		rejected = true;
	}

	public override void LogStillPresent(long uid) {
		StringBuilder sb = new StringBuilder();
		sb.Append("Still present after ").Append(TimeUtil.FormatTime(Age()));
		sb.Append(" : ").Append(uid).Append(" : start=").Append(start);
		sb.Append(" ssk=").Append(isSSK).Append(" from store=").Append(servedFromDatastore);
		if(sender == null) {
			sb.Append(" sender hasn't been set!");
		} else {
			RequestSender s = sender.Get();
			if(s == null) {
				sb.Append(" sender=null");
			} else {
				sb.Append(" sender=").Append(s);
				sb.Append(" status=");
				sb.Append(s.GetStatusString());
			}
		}
		if(sent)
			sb.Append(" sent");
		sb.Append(" finishedCode=").Append(requestSenderFinishedCode);
		sb.Append(" rejected=").Append(rejected);
		if(handlerThrew != null)
			sb.Append(" thrown=").Append(handlerThrew);
		if(handlerDisconnected)
			sb.Append(" handlerDisconnected=true");
		if(waitingForOpennet != null) {
			PeerNode pn = waitingForOpennet.Get();
			sb.Append(" waitingForOpennet=");
			sb.Append(pn == null ? "(null)" : pn.ShortToString());
		}
		sb.Append(" : ");
		sb.Append(base.ToString());
		if(handlerThrew != null)
			Logger.Error(this, sb.ToString(), handlerThrew);
		else
			Logger.Error(this, sb.ToString());
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void HandlerDisconnected() {
		handlerDisconnected = true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override int ExpectedTransfersIn(bool ignoreLocalVsRemote,
			int outwardTransfersPerInsert, bool forAccept) {
		if(!accepted) return 0;
		return notRoutedOnwards ? 0 : 1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override int ExpectedTransfersOut(bool ignoreLocalVsRemote,
			int outwardTransfersPerInsert, bool forAccept) {
		if(!accepted) return 0;
		if(completedDownstreamTransfers) return 0;
		if(forAccept && (sourceRestarted || unlockedHandler)) return 0;
		return ((!IsLocal()) || ignoreLocalVsRemote) ? 1 : 0;
	}
	
	private bool completedDownstreamTransfers;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void CompletedDownstreamTransfers() {
		this.completedDownstreamTransfers = true;
	}

	public override bool IsSSK() {
		return isSSK;
	}

	public override bool IsInsert() {
		return false;
	}

	public override bool IsOfferReply() {
		return false;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void WaitingForOpennet(PeerNode next) {
		if(waitingForOpennet != null)
			Logger.Error(this, "Have already waited for opennet: "+waitingForOpennet.Get()+" on "+this, new Exception("error"));
		this.waitingForOpennet = next.myRef;
	}

	public virtual void FinishedWaitingForOpennet(PeerNode next) {
		bool noRecordUnlock;
		lock (this) {
			if(waitingForOpennet == null) {
				if(logMINOR) Logger.Minor(this, "Not waiting for opennet!");
				return;
			}
			PeerNode got = waitingForOpennet.Get();
			if(got != next) {
				Logger.Error(this, "Finished waiting for opennet on "+next+" but was waiting for "+got);
			}
			waitingForOpennet = null;
			if(!MustUnlock()) return;
			noRecordUnlock = this.noRecordUnlock;
		}
		InnerUnlock(noRecordUnlock);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool CurrentlyRoutingTo(PeerNode peer) {
		if(waitingForOpennet != null && waitingForOpennet == peer.myRef)
			return true;
		return base.CurrentlyRoutingTo(peer);
	}

	public virtual void HandlerTransferBegins() {
		lock (this) {
			if(handlerTransferring) return;
			handlerTransferring = true;
		}
		tracker.AddTransferringRequestHandler(uid);
	}

	public virtual void SenderTransferBegins(NodeCHK k, RequestSender requestSender) {
		lock (this) {
			if(senderTransferring) return;
			senderTransferring = true;
			if(this.sender == null || this.sender.Get() != requestSender)
				throw new InvalidOperationException("Set RequestSender first!");
			this.key = k;
		}
		tracker.AddTransferringSender(k, requestSender);
	}

	public virtual void SenderTransferEnds(NodeCHK key, RequestSender requestSender) {
		lock (this) {
			if(!senderTransferring)
				// Already unlocked. This is okay.
				return;
			senderTransferring = false;
			; // Assert(this.sender != null && this.sender.Get() == requestSender)
			; // Assert(this.key != null && this.key.JEquals(key))
			this.key = null;
		}
		tracker.RemoveTransferringSender(key, requestSender);
	}
	
}
