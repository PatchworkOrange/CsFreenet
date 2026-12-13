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
using IBlockTransmitterCompletion = Freenet.IO.Xfer.BlockTransmitter.IBlockTransmitterCompletion;
using IReceiverAbortHandler = Freenet.IO.Xfer.BlockTransmitter.IReceiverAbortHandler;
using IAllSentCallback = Freenet.IO.Xfer.BulkTransmitter.IAllSentCallback;
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using INoderefCallback = Freenet.Node.OpennetManager.INoderefCallback;
using WaitedTooLongForOpennetNoderefException = Freenet.Node.OpennetManager.WaitedTooLongForOpennetNoderefException;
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
 * Handle an incoming request. Does not do the actual fetching; that
 * is separated off into RequestSender so we get transfer coalescing
 * and both ends for free. 
 */
public partial class RequestHandler : IPrioRunnable, IHighHtlAware, IByteCounter, IRequestSenderListener {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestHandler));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}
	internal Freenet.Node.Node node;
	internal long uid;
	private readonly short htl;
	internal PeerNode source;
	private bool needsPubKey;
	internal Key key;
	private bool finalTransferFailed;
	/** The RequestSender, if any */
	private RequestSender rs;
	private int status = RequestSender.NOT_FINISHED;
	private bool appliedByteCounts;
	private bool sentRejectedOverload;
	private long searchStartTime;
	private long responseDeadline;
	private BlockTransmitter bt;
	private readonly RequestTag tag;
	private readonly bool realTimeFlag;
	internal IKeyBlock passedInKeyBlock;

	public override string ToString() {
		return base.ToString() + " for " + uid;
	}

	/**
	 * @param source
	 * @param id
	 * @param n
	 * @param htl
	 * @param key
	 * @param tag
	 * @param passedInKeyBlock We ALWAYS look up in the datastore before starting a request.
	 * SECURITY: Do not pass messages into handler constructors. See note at top of NodeDispatcher.
	 * @param realTimeFlag
	 * @param needsPubKey
	 */
	public RequestHandler(PeerNode source, long id, Freenet.Node.Node n, short htl, Key key, RequestTag tag, IKeyBlock passedInKeyBlock, bool realTimeFlag, bool needsPubKey) { this.finalTransferFailed = false; this.appliedByteCounts = false; this.sentRejectedOverload = false; this.disconnected = false; this.sendTerminalCalled = false;
		node = n;
		uid = id;
		this.realTimeFlag = realTimeFlag;
		this.source = source;
		this.htl = htl;
		this.tag = tag;
		this.key = key;
		this.passedInKeyBlock = passedInKeyBlock;
		this.needsPubKey = needsPubKey;
	}

	public virtual void Run() {
		try {
			RealRun();
		//The last thing that realRun() does is register as a request-sender listener, so any exception here is the end.
		} catch(NotConnectedException e) {
			Logger.Normal(this, "requestor gone, could not start request handler wait");
			tag.HandlerThrew(e);
		} catch(Exception t) {
			Logger.Error(this, "Caught " + t, t);
			tag.HandlerThrew(t);
		}
	}
	
	private void ApplyByteCounts() {
		lock (this) {
			if(disconnected) {
				Logger.Normal(this, "Not applying byte counts as request source disconnected during receive");
				return;
			}
			if(appliedByteCounts) {
				return;
			}
			appliedByteCounts = true;
			if(!((!finalTransferFailed) && rs != null && status != RequestSender.TIMED_OUT && status != RequestSender.GENERATED_REJECTED_OVERLOAD && status != RequestSender.INTERNAL_ERROR))
				return;
		}
		int sent, rcvd;
		lock (bytesSync) {
			sent = sentBytes;
			rcvd = receivedBytes;
		}
		sent += rs.GetTotalSentBytes();
		rcvd += rs.GetTotalReceivedBytes();
		if(key is NodeSSK) {
			if(logMINOR)
				Logger.Minor(this, "Remote SSK fetch cost " + sent + '/' + rcvd + " bytes (" + status + ')');
			node.GetNodeStats().remoteSskFetchBytesSentAverage.Report(sent);
			node.GetNodeStats().remoteSskFetchBytesReceivedAverage.Report(rcvd);
			if(status == RequestSender.SUCCESS) {
				// Can report both parts, because we had both a Handler and a Sender
				node.GetNodeStats().successfulSskFetchBytesSentAverage.Report(sent);
				node.GetNodeStats().successfulSskFetchBytesReceivedAverage.Report(rcvd);
			}
		} else {
			if(logMINOR)
				Logger.Minor(this, "Remote CHK fetch cost " + sent + '/' + rcvd + " bytes (" + status + ')');
			node.GetNodeStats().remoteChkFetchBytesSentAverage.Report(sent);
			node.GetNodeStats().remoteChkFetchBytesReceivedAverage.Report(rcvd);
			if(status == RequestSender.SUCCESS) {
				// Can report both parts, because we had both a Handler and a Sender
				node.GetNodeStats().successfulChkFetchBytesSentAverage.Report(sent);
				node.GetNodeStats().successfulChkFetchBytesReceivedAverage.Report(rcvd);
			}
		}
	}

	private void RealRun() {
		if(logMINOR)
			Logger.Minor(this, "Handling a request: " + uid);

		Message accepted = DMT.CreateFNPAccepted(uid);
		source.SendAsync(accepted, null, this);
		
		object o;
		if(passedInKeyBlock != null) {
			tag.SetServedFromDatastore();
			ReturnLocalData(passedInKeyBlock);
			passedInKeyBlock = null; // For GC
			return;
		} else
			o = node.MakeRequestSender(key, htl, uid, tag, source, false, true, false, false, false, realTimeFlag);

		if(o == null) { // ran out of htl?
			Message dnf = DMT.CreateFNPDataNotFound(uid);
			status = RequestSender.DATA_NOT_FOUND; // for byte logging
			node.GetFailureTable().OnFinalFailure(key, null, htl, htl, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
			SendTerminal(dnf);
			node.GetNodeStats().RemoteRequest(key is NodeSSK, false, false, htl, key.ToNormalizedDouble(), realTimeFlag, false);
			return;
		} else {
			long queueTime = source.GetProbableSendQueueTime();
			lock (this) {
				rs = (RequestSender) o;
				//If we cannot respond before this time, the 'source' node has already fatally timed out (and we need not return packets which will not be claimed)
				searchStartTime = Java.CurrentTimeMillis();
				responseDeadline = searchStartTime + rs.FetchTimeout() + queueTime;
			}
			rs.AddListener(this);
		}
	}

	public virtual void OnReceivedRejectOverload() {
		try {
			if(!sentRejectedOverload) {
				if(logMINOR) Logger.Minor(this, "Propagating RejectedOverload on "+this);
				// Forward RejectedOverload
				//Note: This message is only discernible from the terminal messages by the IS_LOCAL flag being false. (!IS_LOCAL)->!Terminal
				Message msg = DMT.CreateFNPRejectedOverload(uid, false, true, realTimeFlag);
				source.SendAsync(msg, null, this);
				//If the status changes (e.g. to SUCCESS), there is little need to send yet another reject overload.
				sentRejectedOverload = true;
			}
		} catch(NotConnectedException e) {
			Logger.Normal(this, "requestor is gone, can't forward reject overload");
		}
	}
	private bool disconnected;

	public virtual void OnCHKTransferBegins() {
		if(tag.HasSourceReallyRestarted()) {
			Logger.Normal(this, "requestor is gone, can't send terminal message");
			ApplyByteCounts();
			UnregisterRequestHandlerWithNode();
			return;
		}
		if(logMINOR) Logger.Minor(this, "CHK transfer start on "+this);
		try {
			// Is a CHK.
			Message df = DMT.CreateFNPCHKDataFound(uid, rs.GetHeaders());
			source.SendAsync(df, null, this);

			PartiallyReceivedBlock prb = rs.GetPRB();
			bt =
				new BlockTransmitter(node.GetUSM(), node.GetTicker(), source, uid, prb, this, Anon.Of(new Anon_ReceiverAbortHandler(), __a => { __a.onAbort_ = () => {
						RequestSender rs = this.rs;
						if(rs != null && rs.uid != this.uid) {
							if(logMINOR) Logger.Minor(__a, "Not cancelling transfer because was coalesced on "+this);
							// No need to reassign tag since this UID will end immediately; the RequestSender is on a different one.
							return false;
						}
						if(node.HasKey(key, false, false)) return true; // Don't want it
						if(rs != null && rs.IsTransferCoalesced()) {
							if(logMINOR) Logger.Minor(__a, "Not cancelling transfer because others want the data on "+this);
							// We do need to reassign the tag because the RS has the same UID.
							node.GetTracker().ReassignTagToSelf(tag);
							return false;
						}
						if(node.GetFailureTable().PeersWantKey(key, source)) {
							// This may indicate downstream is having trouble communicating with us.
							Logger.Error(__a, "Downstream transfer successful but upstream transfer to "+source.ShortToString()+" failed. Reassigning tag to self because want the data for peers on "+this);
							node.GetTracker().ReassignTagToSelf(tag);
							return false; // Want it
						}
						if(node.GetClientCore() != null && node.GetClientCore().WantKey(key)) {
							/** REDFLAG SECURITY JUSTIFICATION:
							 * Theoretically if A routes to us and then we route to B,
							 * and Mallory controls both A and B, and A cancels the transfer,
							 * and we don't cancel the transfer from B, then Mallory knows
							 * we want the key. However, to exploit this he would have to
							 * rule out other nodes having asked for the key i.e. he would
							 * have to surround the node, or he would have to rely on
							 * probabilistic attacks (which will give us away much more quickly).
							 * 
							 * Plus, it is (almost?) always going to be safer to keep transferring
							 * data than to start a new request which potentially exposes us
							 * to distant attackers.
							 * 
							 * With onion routing or other such schemes obviously we would be
							 * initiating requests at a distance so everything calling these
							 * methods would need to be reconsidered.
							 * 
							 * SECURITY: Also, always keeping transferring the data would open
							 * up DoS opportunities, unless we disallow receiver cancels of 
							 * transfers, which would require getting rid of turtles. See the 
							 * discussion in BlockReceiver's top comments.
							 */
							Logger.Error(__a, "Downstream transfer successful but upstream transfer to "+source.ShortToString()+" failed. Reassigning tag to self because want the data for ourselves on "+this);
							node.GetTracker().ReassignTagToSelf(tag);
							return false; // Want it
						}
						return true;
					}; }),
				Anon.Of(new Anon_BlockTransmitterCompletion(), __a => { __a.blockTransferFinished_ = (success) => {
						lock (this) {
							if(transferCompleted) {
								Logger.Error(__a, "Transfer already completed on "+__a, new Exception("debug"));
								return;
							}
							transferCompleted = true;
							transferSuccess = success;
							if(!waitingForTransferSuccess) return;
						}
						TransferFinished(success);
					}; }), realTimeFlag, node.GetNodeStats());
			tag.HandlerTransferBegins();
			bt.SendAsync();
		} catch(NotConnectedException e) {
			lock (this) {
				disconnected = true;
			}
			tag.HandlerDisconnected();
			Logger.Normal(this, "requestor is gone, can't begin CHK transfer");
		}
	}
	
	/** Has the transfer completed? */
	internal bool transferCompleted;
	/** Did it succeed? */
	internal bool transferSuccess;
	/** Are we waiting for the transfer to complete? */
	internal bool waitingForTransferSuccess;
	
	/** Once the transfer has finished and we have the final status code, either path fold
	 * or just unregister.
	 * @param success Whether the block transfer succeeded.
	 */
	protected internal virtual void TransferFinished(bool success) {
		if(logMINOR) Logger.Minor(this, "Transfer finished (success="+success+")");
		if(success) {
			status = rs.GetStatus();
			// Run off-thread because, on the onRequestSenderFinished path, RequestSender won't start to wait for the noderef until we return!
			// FIXME make waitForOpennetNoderef asynchronous.
			node.GetExecutor().Execute(new PrioRunnable(() => {
					// Successful CHK transfer, maybe path fold
					try {
						FinishOpennetChecked();
					} catch (NotConnectedException e) {
						// Not a big deal as the transfer succeeded.
					}
				}, NativeThread.HIGH_PRIORITY));
		} else {
			finalTransferFailed = true;
			status = rs.GetStatus();
			//for byte logging, since the block is the 'terminal' message.
			ApplyByteCounts();
			UnregisterRequestHandlerWithNode();
		}
	}

	/** Called when we have the final status and can thus complete as soon as the transfer
	 * finishes.
	 * @return True if we have finished the transfer as well and can therefore go to 
	 * transferFinished(). 
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool ReadyToFinishTransfer() {
		if(waitingForTransferSuccess) {
			Logger.Error(this, "waitAndFinishCHKTransferOffThread called twice on "+this);
			return false;
		}
		waitingForTransferSuccess = true;
		if(!transferCompleted) {
			if(logMINOR) Logger.Minor(this, "Waiting for transfer to finish on "+this);
			return false; // Wait
		}
		return true;
	}

	public virtual void OnRequestSenderFinished(int status, bool fromOfferedKey, RequestSender rs) {
		if(tag.HasSourceReallyRestarted()) {
			Logger.Normal(this, "requestor is gone, can't send terminal message");
			ApplyByteCounts();
			UnregisterRequestHandlerWithNode();
			return;
		}
		if(logMINOR) Logger.Minor(this, "onRequestSenderFinished("+status+") on "+this);
		long now = Java.CurrentTimeMillis();

		bool tooLate;
		lock (this) {
			if(this.status == RequestSender.NOT_FINISHED)
				this.status = status;
			else {
				if(logMINOR) Logger.Minor(this, "Ignoring onRequestSenderFinished as status is already "+this.status);
				return;
			}
			tooLate = responseDeadline > 0 && now > responseDeadline;
		}
		
		node.GetNodeStats().RemoteRequest(key is NodeSSK, status == RequestSender.SUCCESS, false, htl, key.ToNormalizedDouble(), realTimeFlag, fromOfferedKey);

		if(tooLate) {
			if(logMINOR) Logger.Minor(this, "Too late");
			// Offer the data if there is any.
			node.GetFailureTable().OnFinalFailure(key, null, htl, htl, -1, -1, source);
			PeerNode routedLast = rs == null ? null : rs.RoutedLast();
			// A certain number of these are normal.
			Logger.Normal(this, "requestsender took too long to respond to requestor (" + TimeUtil.FormatTime((now - searchStartTime), 2, true) + "/" + (rs == null ? "null" : rs.GetStatusString()) + ") routed to " + (routedLast == null ? "null" : routedLast.ShortToString()));
			// We need to send the RejectedOverload (or whatever) anyway, for two-stage timeout.
			// Otherwise the downstream node will assume it's our fault.
		}

		if(status == RequestSender.NOT_FINISHED)
			Logger.Error(this, "onFinished() but not finished?");

		
		
		try {
			switch(status) {
				case RequestSender.NOT_FINISHED:
				case RequestSender.DATA_NOT_FOUND:
					Message dnf = DMT.CreateFNPDataNotFound(uid);
					SendTerminal(dnf);
					return;
				case RequestSender.RECENTLY_FAILED:
					Message rf = DMT.CreateFNPRecentlyFailed(uid, rs.GetRecentlyFailedTimeLeft());
					SendTerminal(rf);
					return;
				case RequestSender.GENERATED_REJECTED_OVERLOAD:
				case RequestSender.TIMED_OUT:
				case RequestSender.INTERNAL_ERROR:
					// Locally generated.
					// Propagate back to source who needs to reduce send rate
					///@bug: we may not want to translate fatal timeouts into non-fatal timeouts.
					Message reject = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
					SendTerminal(reject);
					return;
				case RequestSender.ROUTE_NOT_FOUND:
					// Tell source
					Message rnf = DMT.CreateFNPRouteNotFound(uid, rs.GetHTL());
					SendTerminal(rnf);
					return;
				case RequestSender.SUCCESS:
					if(key is NodeSSK)
						SendSSK(rs.GetHeaders(), rs.GetSSKData(), needsPubKey, (rs.GetSSKBlock().GetKey()).GetPubKey());
					else {
						MaybeCompleteTransfer();
					}
					return;
				case RequestSender.VERIFY_FAILURE:
				case RequestSender.GET_OFFER_VERIFY_FAILURE:
					if(key is NodeCHK) {
						MaybeCompleteTransfer();
						return;
					}
					reject = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
					SendTerminal(reject);
					return;
				case RequestSender.TRANSFER_FAILED:
				case RequestSender.GET_OFFER_TRANSFER_FAILED:
					if(key is NodeCHK) {
						MaybeCompleteTransfer();
						return;
					}
					Logger.Error(this, "finish(TRANSFER_FAILED) should not be called on SSK?!?!", new Exception("error"));
					return;
				default:
					// Treat as internal error
					reject = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
					SendTerminal(reject);
					throw new InvalidOperationException("Unknown status code " + status);
			}
		} catch(NotConnectedException e) {
			Logger.Normal(this, "requestor is gone, can't send terminal message");
			ApplyByteCounts();
			UnregisterRequestHandlerWithNode();
		}
	}

	/** After we have reached a terminal status that might involve a transfer - success,
	 * transfer fail or verify failure - check for disconnection, check that we actually
	 * started the transfer, complete if we have already completed the transfer, or set
	 * a flag so that we will complete when we do.
	 * @throws NotConnectedException If we didn't start the transfer and were not 
	 * connected to the source.
	 */
	private void MaybeCompleteTransfer() {
		Message reject = null;
		bool disconn = false;
		bool xferFinished = false;
		bool xferSuccess = false;
		lock (this) {
			if(disconnected)
				disconn = true;
			else if(bt == null) {
				// Bug! This is impossible!
				Logger.Error(this, "Status is "+status+" but we never started a transfer on " + uid);
				// Obviously this node is confused, send a terminal reject to make sure the requestor is not waiting forever.
				reject = DMT.CreateFNPRejectedOverload(uid, true, false, false);
			} else {
				xferFinished = ReadyToFinishTransfer();
				xferSuccess = transferSuccess;
			}
		}
		if(disconn)
			UnregisterRequestHandlerWithNode();
		else if(reject != null)
			SendTerminal(reject);
		else if(xferFinished)
			TransferFinished(xferSuccess);
	}
	
	private void SendSSK(byte[] headers, byte[] data, bool needsPubKey2, DSAPublicKey pubKey) {
		// SUCCESS requires that BOTH the pubkey AND the data/headers have been received.
		// The pubKey will have been set on the SSK key, and the SSKBlock will have been constructed.
		MultiMessageCallback mcb = null;
		mcb = new MultiMessageCallback_Anon1(this, data);
		Message headersMsg = DMT.CreateFNPSSKDataFoundHeaders(uid, headers, realTimeFlag);
		source.SendAsync(headersMsg, mcb.Make(), this);
		Message dataMsg = DMT.CreateFNPSSKDataFoundData(uid, data, realTimeFlag);
		if(needsPubKey) {
			Message pk = DMT.CreateFNPSSKPubKey(uid, pubKey, realTimeFlag);
			source.SendAsync(pk, mcb.Make(), this);
		}
		source.SendAsync(dataMsg, mcb.Make(), this);
		if(mcb != null) mcb.Arm();
	}

	internal static void SendSSK(byte[] headers, byte[] data, bool needsPubKey, DSAPublicKey pubKey, PeerNode source, long uid, IByteCounter ctr, bool realTimeFlag) {
		// SUCCESS requires that BOTH the pubkey AND the data/headers have been received.
		// The pubKey will have been set on the SSK key, and the SSKBlock will have been constructed.
		WaitingMultiMessageCallback mcb = null;
		mcb = new WaitingMultiMessageCallback();
		Message headersMsg = DMT.CreateFNPSSKDataFoundHeaders(uid, headers, realTimeFlag);
		source.SendAsync(headersMsg, mcb.Make(), ctr);
		Message dataMsg = DMT.CreateFNPSSKDataFoundData(uid, data, realTimeFlag);
		source.SendAsync(dataMsg, mcb.Make(), ctr);

		if(needsPubKey) {
			Message pk = DMT.CreateFNPSSKPubKey(uid, pubKey, realTimeFlag);
			source.SendAsync(pk, mcb.Make(), ctr);
		}
		
		mcb.Arm();
		mcb.WaitFor();
		ctr.SentPayload(data.Length);
	}

	/**
	 * Return data from the datastore.
	 * @param block The block we found in the datastore.
	 * @throws NotConnectedException If we lose the connected to the request source.
	 */
	private void ReturnLocalData(IKeyBlock block) {
		if(key is NodeSSK) {
			SendSSK(block.GetRawHeaders(), block.GetRawData(), needsPubKey, ((SSKBlock) block).GetPubKey());
			status = RequestSender.SUCCESS; // for byte logging
			// Assume local SSK sending will succeed?
			node.GetNodeStats().RemoteRequest(true, true, true, htl, key.ToNormalizedDouble(), realTimeFlag, false);
		} else if(block is CHKBlock) {
			Message df = DMT.CreateFNPCHKDataFound(uid, block.GetRawHeaders());
			PartiallyReceivedBlock prb =
				new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE, block.GetRawData());
			BlockTransmitter bt =
				new BlockTransmitter(node.GetUSM(), node.GetTicker(), source, uid, prb, this, BlockTransmitter.NEVER_CASCADE,
						Anon.Of(new Anon_BlockTransmitterCompletion(), __a => { __a.blockTransferFinished_ = (success) => {
						if(success) {
							// for byte logging
							status = RequestSender.SUCCESS;
							// We've fetched it from our datastore, so there won't be a downstream noderef.
							// But we want to send at least an FNPOpennetCompletedAck, otherwise the request source
							// may have to timeout waiting for one. That will be the terminal message.
							try {
								FinishOpennetNoRelay();
							} catch (NotConnectedException e) {
								Logger.Normal(__a, "requestor gone, could not start request handler wait");
								tag.HandlerThrew(e);
							}
						} else {
							//also for byte logging, since the block is the 'terminal' message.
							ApplyByteCounts();
							UnregisterRequestHandlerWithNode();
						}
						node.GetNodeStats().RemoteRequest(false, success, true, htl, key.ToNormalizedDouble(), realTimeFlag, false);
					}; }), realTimeFlag, node.GetNodeStats());
			tag.HandlerTransferBegins();
			source.SendAsync(df, null, this);
			bt.SendAsync();
		} else
			throw new InvalidOperationException();
	}

	private void UnregisterRequestHandlerWithNode() {
		RequestSender r;
		lock (this) {
			r = rs;
		}
		if(r != null) {
			PeerNode p = r.SuccessFrom();
			if(p != null)
				tag.FinishedWaitingForOpennet(p);
		}
		tag.UnlockHandler();
	}

	/**
	 * Sends the 'final' packet of a request in such a way that the thread can be freed (made non-runnable/exit)
	 * and the byte counter will still be accurate.
	 */
	private void SendTerminal(Message msg) {
		if(logMINOR)
			Logger.Minor(this, "sendTerminal(" + msg + ")", new Exception("debug"));
		if(sendTerminalCalled)
			throw new InvalidOperationException("sendTerminal should only be called once");
		else
			sendTerminalCalled = true;

		// Unlock handler immediately.
		// Otherwise the request sender will think the slot is free as soon as it
		// receives it, but we won't, so we may reject his requests and get a mandatory backoff.
		tag.UnlockHandler();
		try {
			source.SendAsync(msg, new TerminalMessageByteCountCollector(this), this);
		} catch (NotConnectedException e) {
			// Will have called the callback, so caller doesn't need to worry about it.
		}
	}
	internal bool sendTerminalCalled;

	public virtual bool IsHighHtl() {
		return this.htl >= (node.MaxHTL() - 1);
	}

	/**
	 * Note well! These functions are not executed on the RequestHandler thread.
	 */
	public partial class TerminalMessageByteCountCollector : IAsyncMessageCallback {
	internal RequestHandler outer;
	internal TerminalMessageByteCountCollector(RequestHandler outer) { this.outer = outer; }


		internal bool completed = false;

		public virtual void Acknowledged() {
			if(logMINOR)
				Logger.Minor(this, "Acknowledged terminal message: " + outer);
			//terminalMessage ack'd by remote peer
			Complete();
		}

		public virtual void Disconnected() {
			if(logMINOR)
				Logger.Minor(this, "Peer disconnected before terminal message sent for " + outer);
			Complete();
		}

		public virtual void FatalError() {
			Logger.Error(this, "Error sending terminal message?! for " + outer);
			Complete();
		}

		public virtual void Sent() {
			if(logMINOR)
				Logger.Minor(this, "Sent terminal message: " + outer);
			Complete();
		}

		internal virtual void Complete() {
			lock (this) {
				if(completed)
					return;
				completed = true;
			}
			if(logMINOR)
				Logger.Minor(this, "Completing: " + outer);
			//For byte counting, this relies on the fact that the callback will only be excuted once.
			outer.ApplyByteCounts();
			outer.UnregisterRequestHandlerWithNode();
		}
	}

	/**
	 * Either send an ack, indicating we've finished and aren't interested in opennet, 
	 * or wait for a noderef and relay it and wait for a response and relay that,
	 * or send our own noderef and wait for a response and add that.
	 * 
	 * One way or another this method must call applyByteCounts; unregisterRequestHandlerWithNode.
	 * This happens asynchronously via ackOpennet() if we are unable to send a noderef. It
	 * happens explicitly otherwise.
	 */
	private void FinishOpennetChecked() {
		OpennetManager om = node.GetOpennet();
		if(om != null &&
			(node.PassOpennetRefsThroughDarknet() || source.IsOpennet())) {
			FinishOpennetInner(om);
		} else {
			AckOpennet();
		}
	}

	/**
	 * There is no noderef to pass downstream. If we want a connection, send our 
	 * noderef and wait for a reply, otherwise just send an ack.
	 */
	private void FinishOpennetNoRelay() {
		OpennetManager om = node.GetOpennet();

		if(om != null && (source.IsOpennet() || node.PassOpennetRefsThroughDarknet())) {
			FinishOpennetNoRelayInner(om);
		} else {
			AckOpennet();
		}
	}
	
	/** Acknowledge the opennet path folding attempt without sending a reference. Once
	 * the send completes (asynchronously), unlock everything. */
	private void AckOpennet() {
		Message msg = DMT.CreateFNPOpennetCompletedAck(uid);
		SendTerminal(msg);
	}

	/**
	 * @param om
	 * Completion: Will either call ackOpennet(), sending an ack downstream and then 
	 * unlocking after this has been sent (asynchronously), or will unlock itself if we
	 * sent a noderef (after we have handled the incoming noderef / ack / timeout). 
	 */
	private void FinishOpennetInner(OpennetManager om) {
		if(logMINOR) Logger.Minor(this, "Finish opennet on "+this);
		byte[] noderef;
		try {
			noderef = rs.WaitForOpennetNoderef();
		} catch (WaitedTooLongForOpennetNoderefException e) {
			// Send the timeout info upstream (towards higher HTL)
			SendTerminal(DMT.CreateFNPOpennetCompletedTimeout(uid));
			return;
		}
		if(noderef == null) {
			if(logMINOR) Logger.Minor(this, "Not relaying as no noderef on "+this);
			FinishOpennetNoRelayInner(om);
			return;
		}
		if(noderef != null && node.GetRandom().NextInt(OpennetManager.RESET_PATH_FOLDING_PROB) == 0) {
			
			// Check whether it is actually the noderef of the peer.
			// If so, we need to relay it anyway.
			
			SimpleFieldSet @ref = OpennetManager.ValidateNoderef(noderef, 0, noderef.Length, source, false);
			
			if(@ref == null || om.AlreadyHaveOpennetNode(@ref)) {
				// Okay, let it through.
			} else {
				if(logMINOR) Logger.Minor(this, "Resetting path folding on "+this);
				// Reset path folding.
				// We need to tell the source of the noderef that we are not going to use it.
				// RequestSender didn't because it expected us to use the ref.
				rs.AckOpennet(rs.SuccessFrom());
				FinishOpennetNoRelayInner(om);
				return;
			}
		}

		FinishOpennetRelay(noderef, om);
	}

	/**
	 * Send our noderef to the request source, wait for a reply, if we get one add it. Called when either the request
	 * wasn't routed, or the node it was routed to didn't return a noderef.
	 * 
	 * Completion: Will ack downstream if necessary (if we didn't send a noderef), and will
	 * in any case call applyByteCounts(); unregisterRequestHandlerWithNode() asynchronously,
	 * either after receiving the noderef, or after sending the ack.
	 * 
	 * In all cases we do not interact with dataSource. The caller must have already
	 * sent an ack to dataSource if necessary (but in most cases dataSource has timed out or 
	 * something similar has happened).
	 */
	private void FinishOpennetNoRelayInner(OpennetManager om) {
		if(logMINOR)
			Logger.Minor(this, "Finishing opennet: sending own reference on "+this, new Exception("debug"));
		if(!om.WantPeer(null, false, false, false, ConnectionType.PATH_FOLDING)) {
			AckOpennet();
			return; // Don't want a reference
		}

		try {
			om.SendOpennetRef(false, uid, source, om.GetCrypto().MyCompressedFullRef(), this);
		} catch(NotConnectedException e) {
			Logger.Normal(this, "Can't send opennet ref because node disconnected on " + this);
			// Oh well...
			ApplyByteCounts();
			UnregisterRequestHandlerWithNode();
			return;
		}

		// Wait for response
		
		OpennetManager.WaitForOpennetNoderef(true, source, uid, this, new NoderefCallback_Anon1(this, om), node);
	}

	private void FinishOpennetNoRelayInner(OpennetManager om, byte[] noderef) {
		if(noderef == null)
			return;

		SimpleFieldSet @ref = OpennetManager.ValidateNoderef(noderef, 0, noderef.Length, source, false);

		if(@ref == null)
			return;

		try {
			if(node.AddNewOpennetNode(@ref, ConnectionType.PATH_FOLDING) == null)
				Logger.Normal(this, "Asked for opennet ref but didn't want it for " + this + " :\n" + @ref);
			else
				Logger.Normal(this, "Added opennet noderef in " + this);
		} catch(FSParseException e) {
			Logger.Error(this, "Could not parse opennet noderef for " + this + " from " + source, e);
		} catch(PeerParseException e) {
			Logger.Error(this, "Could not parse opennet noderef for " + this + " from " + source, e);
		} catch(ReferenceSignatureVerificationException e) {
			Logger.Error(this, "Bad signature on opennet noderef for " + this + " from " + source + " : " + e, e);
		}
	}

	/**
	 * Called when the node we routed the request to returned a valid noderef, and we don't want it.
	 * So we relay it downstream to somebody who does, and wait to relay the response back upstream.
	 * 
	 * Completion: Will call applyByteCounts(); unregisterRequestHandlerWithNode() asynchronously 
	 * after this method returns.
	 * @param noderef
	 * @param om
	 */
	private void FinishOpennetRelay(byte[] noderef, OpennetManager om) {
		PeerNode dataSource = rs.SuccessFrom();
		if(logMINOR)
			Logger.Minor(this, "Finishing opennet: relaying reference from " + dataSource+" on "+this);
		// Send it back to the handler, then wait for the ConnectReply

		try {
			om.SendOpennetRef(false, uid, source, noderef, this);
		} catch(NotConnectedException e) {
			rs.AckOpennet(dataSource);
			// Lost contact with request source, nothing we can do
			ApplyByteCounts();
			UnregisterRequestHandlerWithNode();
			return;
		}

		// Now wait for reply from the request source.
		
		// We do not need to worry about timeouts here, because we have already sent our noderef.
		
		// We have sent a noderef. Therefore we must unlock, not ack.
		
		OpennetManager.WaitForOpennetNoderef(true, source, uid, this, Anon.Of(new Anon_NoderefCallback(), __a => { __a.gotNoderef_ = (newNoderef) => {
				
				if(newNoderef == null) {
					tag.UnlockHandler();
					rs.AckOpennet(dataSource);
				} else {
					
					// Send it forward to the data source, if it is valid.
					
					if(OpennetManager.ValidateNoderef(newNoderef, 0, newNoderef.Length, source, false) != null) {
						try {
							if(logMINOR) Logger.Minor(__a, "Relaying noderef from source to data source for "+this);
							om.SendOpennetRef(true, uid, dataSource, newNoderef, this, Anon.Of(new Anon_AllSentCallback(), __a => { __a.allSent_ = (bulkTransmitter, anyFailed) => {
									// As soon as the originator receives the three blocks, he can reuse the slot.
									tag.FinishedWaitingForOpennet(dataSource);
									tag.UnlockHandler();
									ApplyByteCounts();
									// Note that sendOpennetRef() does not wait for an acknowledgement or even for the blocks to have been sent!
									// So this will be called well after gotNoderef() exits.
								}; }));
						} catch(NotConnectedException e) {
							// How sad
						}
					}
					tag.FinishedWaitingForOpennet(dataSource);
					tag.UnlockHandler();
					ApplyByteCounts();
				}
			}; __a.timedOut_ = () => {
				tag.UnlockHandler();
				try {
					dataSource.SendAsync(DMT.CreateFNPOpennetCompletedTimeout(uid), rs.FinishOpennetOnAck(dataSource), this);
				} catch (NotConnectedException e) {
					// Ignore
				}
				rs.AckOpennet(rs.SuccessFrom());
				ApplyByteCounts();
			}; __a.acked_ = (timedOutMessage) => {
				tag.UnlockHandler(); // will remove transfer
				rs.AckOpennet(dataSource);
				ApplyByteCounts();
			}; }), node);

	}
	private int sentBytes;
	private int receivedBytes;
	private volatile object bytesSync = new object();

	public virtual void SentBytes(int x) {
		lock (bytesSync) {
			sentBytes += x;
		}
		node.GetNodeStats().RequestSentBytes(key is NodeSSK, x);
		if(logMINOR)
			Logger.Minor(this, "sentBytes(" + x + ") on " + this);
	}

	public virtual void ReceivedBytes(int x) {
		lock (bytesSync) {
			receivedBytes += x;
		}
		node.GetNodeStats().RequestReceivedBytes(key is NodeSSK, x);
	}

	public virtual void SentPayload(int x) {
		/*
		 * Do not add payload to sentBytes. sentBytes() is called with the actual sent bytes,
		 * and we do not deduct the alreadyReportedBytes, which are only used for accounting
		 * for the bandwidth throttle.
		 */
		node.SentPayload(x);
		node.GetNodeStats().RequestSentBytes(key is NodeSSK, -x);
		if(logMINOR)
			Logger.Minor(this, "sentPayload(" + x + ") on " + this);
	}

	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}

	public virtual void OnNotStarted(bool internalError) {
		// Impossible
		; // Assert(false)
	}

	public virtual void OnDataFoundLocally() {
		// Can't happen.
		; // Assert(false)
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class MultiMessageCallback_Anon1 : MultiMessageCallback {
	internal RequestHandler outer;

		internal byte[] data;
		internal MultiMessageCallback_Anon1(RequestHandler outer, byte[] data) : base() { this.outer = outer; this.data = data; }

			internal override void Finish(bool success) {
				outer.SentPayload(data.Length); // FIXME report this at the time when that message is acked for more accurate reporting???
				outer.ApplyByteCounts();
				// Will call unlockHandler.
				// This is okay, it can be called twice safely, and it ensures that even if sent() is not called it will still be unlocked.
				outer.UnregisterRequestHandlerWithNode();
			}
			internal override void Sent(bool success) {
				// As soon as the originator receives the messages, he can reuse the slot.
				// Unlocking on sent is a reasonable compromise between:
				// 1. Unlocking immediately avoids problems with the recipient reusing the slot when he's received the data, therefore us rejecting the request and getting a mandatory backoff, and
				// 2. However, we do want SSK requests from the datastore to be counted towards the total when accepting requests.
				// This is safe however.
				// We have already done the request so there is no outgoing request.
				// A node might be able to get a few more slots in flight by not acking the SSK messages, but it would quickly stall.
				// Furthermore, we would start sending hard rejections when the send queue gets past a certain point.
				// So it is neither beneficial for the node nor a viable DoS.
				// Alternative solution would be to wait until the pubkey and data have been acked before unlocking and sending the headers, but this appears not to be necessary.
				outer.tag.UnlockHandler();
			}
		
	}

	public partial class NoderefCallback_Anon1 : INoderefCallback {
	internal RequestHandler outer;

		internal OpennetManager om;
		internal NoderefCallback_Anon1(RequestHandler outer, OpennetManager om) : base() { this.outer = outer; this.om = om; }


			// We have already sent ours, so we don't need to worry about timeouts.
			
			public virtual void GotNoderef(byte[] noderef) {
				// We have sent a noderef. It is not appropriate for the caller to call ackOpennet():
				// in all cases he should unlock.
				if(logMINOR) Logger.Minor(this, "Got noderef on "+outer);
				outer.FinishOpennetNoRelayInner(om, noderef);
				outer.ApplyByteCounts();
				outer.UnregisterRequestHandlerWithNode();
			}

			public virtual void TimedOut() {
				if(logMINOR) Logger.Minor(this, "Timed out waiting for noderef from "+outer.source+" on "+outer);
				GotNoderef(null);
			}

			public virtual void Acked(bool timedOutMessage) {
				if(logMINOR) Logger.Minor(this, "Noderef acknowledged from "+outer.source+" on "+outer);
				GotNoderef(null);
			}
			
		
	}
}
