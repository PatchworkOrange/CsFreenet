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
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class AnnounceSender : IPrioRunnable, IByteCounter {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(AnnounceSender));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}


	// Constants
	internal const int ACCEPTED_TIMEOUT = 10000;
	internal const int ANNOUNCE_TIMEOUT = 120000; // longer than a regular request as have to transfer noderefs hop by hop etc
	internal const int END_TIMEOUT = 30000; // After received the completion message, wait 30 seconds for any late reordered replies

	private readonly PeerNode source;
	private readonly long uid;
	private readonly OpennetManager om;
	private readonly Freenet.Node.Node node;
	private readonly long xferUID;
	private readonly int noderefLength;
	private readonly int paddedLength;
	private byte[] noderefBuf;
	private short htl;
	private readonly double target;
	private readonly IAnnouncementCallback cb;
	private readonly PeerNode onlyNode;
	private int forwardedRefs;

	public AnnounceSender(double target, short htl, long uid, PeerNode source, OpennetManager om, Freenet.Node.Node node, long xferUID, int noderefLength, int paddedLength, IAnnouncementCallback cb) {
		this.source = source;
		this.uid = uid;
		this.om = om;
		this.node = node;
		this.onlyNode = null;
		this.htl = htl;
		this.xferUID = xferUID;
		this.paddedLength = paddedLength;
		this.noderefLength = noderefLength;
		this.target = target;
		this.cb = cb;
	}

	public AnnounceSender(double target, OpennetManager om, Freenet.Node.Node node, IAnnouncementCallback cb, PeerNode onlyNode) {
		source = null;
		this.uid = node.GetRandom().NextLong();
		// Prevent it being routed back to us.
		node.GetTracker().Completed(uid);
		this.om = om;
		this.node = node;
		this.htl = node.MaxHTL();
		this.target = target;
		this.cb = cb;
		this.onlyNode = onlyNode;
		noderefBuf = om.GetCrypto().MyCompressedFullRef();
		this.xferUID = 0;
		this.paddedLength = 0;
		this.noderefLength = 0;
	}

	public virtual void Run() {
		try {
			RealRun();
			node.GetNodeStats().ReportAnnounceForwarded(forwardedRefs, source);
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t+" announcing "+uid+" from "+source, t);
		} finally {
			if(source != null) {
				source.CompletedAnnounce(uid);
			}
			node.GetTracker().Completed(uid);
			if(cb != null)
				cb.Completed();
			node.GetNodeStats().EndAnnouncement(uid);
		}
	}

	private void RealRun() {
		bool hasForwarded = false;
		if(source != null) {
			try {
				source.SendAsync(DMT.CreateFNPAccepted(uid), null, this);
			} catch (NotConnectedException e) {
				return;
			}
			if(!TransferNoderef()) return;
		}

		// Now route it.

		HashSet<PeerNode> nodesRoutedTo = new HashSet<PeerNode>();
		PeerNode next = null;
		while(true) {
			if(logMINOR) Logger.Minor(this, "htl="+htl);
			/*
			 * If we haven't routed to any node yet, decrement according to the source.
			 * If we have, decrement according to the node which just failed.
			 * Because:
			 * 1) If we always decrement according to source then we can be at max or min HTL
			 * for a long time while we visit *every* peer node. This is BAD!
			 * 2) The node which just failed can be seen as the requestor for our purposes.
			 */
			// Decrement at this point so we can DNF immediately on reaching HTL 0.
			if(onlyNode == null)
				htl = node.DecrementHTL(hasForwarded ? next : source, htl);

			if(htl == 0) {
				// No more nodes.
				Complete();
				return;
			}

			if(!node.IsOpennetEnabled()) {
				Complete();
				return;
			}

			if(onlyNode == null) {
				// Route it
				next = node.GetPeers().CloserPeer(source, nodesRoutedTo, target, true, node.IsAdvancedModeEnabled(), -1,
				        null, null, htl, 0, source == null, false, false);
			} else {
				next = onlyNode;
				if(nodesRoutedTo.JContains(onlyNode)) {
					Rnf(onlyNode);
					return;
				}
			}

			if(next == null) {
				// Backtrack
				Rnf(next);
				return;
			}
			if(logMINOR) Logger.Minor(this, "Routing request to "+next);
			if(onlyNode == null)
				next.ReportRoutedTo(target, source == null, false, source, nodesRoutedTo, htl);
			nodesRoutedTo.JAdd(next);

			long xferUID = SendTo(next);
			if(xferUID == -1) continue;

			hasForwarded = true;

			Message msg = null;

			while(true) {

				/**
				 * What are we waiting for?
				 * FNPAccepted - continue
				 * FNPRejectedLoop - go to another node
				 * FNPRejectedOverload - go to another node
				 */

				MessageFilter mfAccepted = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ACCEPTED_TIMEOUT).SetType(DMT.FNPAccepted);
				MessageFilter mfRejectedLoop = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ACCEPTED_TIMEOUT).SetType(DMT.FNPRejectedLoop);
				MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ACCEPTED_TIMEOUT).SetType(DMT.FNPRejectedOverload);
				MessageFilter mfOpennetDisabled = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ACCEPTED_TIMEOUT).SetType(DMT.FNPOpennetDisabled);

				// The order of these filters is performance critical. The last or-filter is checked first.
				// So the last filter in the or-"chain" must be the filter which matches most frequently.
				MessageFilter mf = mfRejectedOverload.Or(mfRejectedLoop.Or(mfOpennetDisabled.Or(mfAccepted)));

				try {
					msg = node.GetUSM().WaitFor(mf, this);
					if(logMINOR) Logger.Minor(this, "first part got "+msg);
				} catch (DisconnectedException e) {
					Logger.Normal(this, "Disconnected from "+next+" while waiting for Accepted on "+uid);
					break;
				}

				if(msg == null) {
					if(logMINOR) Logger.Minor(this, "Timeout waiting for Accepted");
					// Try next node
					msg = null;
					break;
				}

				if(msg.GetSpec() == DMT.FNPRejectedLoop) {
					if(logMINOR) Logger.Minor(this, "Rejected loop");
					// Find another node to route to
					msg = null;
					break;
				}

				if(msg.GetSpec() == DMT.FNPRejectedOverload) {
					if(logMINOR) Logger.Minor(this, "Rejected: overload");
					// Give up on this one, try another
					msg = null;
					break;
				}

				if(msg.GetSpec() == DMT.FNPOpennetDisabled) {
					if(logMINOR) Logger.Minor(this, "Opennet disabled");
					msg = null;
					break;
				}

				if(msg.GetSpec() != DMT.FNPAccepted) {
					Logger.Error(this, "Unrecognized message: "+msg);
					continue;
				}

				break;
			}

			if((msg == null) || (msg.GetSpec() != DMT.FNPAccepted)) {
				// Try another node
				continue;
			}

			if(logMINOR) Logger.Minor(this, "Got Accepted");
			
			if(cb != null)
				cb.AcceptedSomewhere();

			// Send the rest

			try {
				SendRest(next, xferUID);
			} catch (NotConnectedException e1) {
				if(logMINOR)
					Logger.Minor(this, "Not connected while sending noderef on "+next);
				continue;
			}

			// Otherwise, must be Accepted

			// So wait...

			while(true) {

				MessageFilter mfAnnounceCompleted = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPOpennetAnnounceCompleted);
				MessageFilter mfRouteNotFound = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPRouteNotFound);
				MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPRejectedOverload);
				MessageFilter mfAnnounceReply = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPOpennetAnnounceReply);
				MessageFilter mfOpennetDisabled = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPOpennetDisabled);
				MessageFilter mfNotWanted = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPOpennetAnnounceNodeNotWanted);
				MessageFilter mfOpennetNoderefRejected = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ANNOUNCE_TIMEOUT).SetType(DMT.FNPOpennetNoderefRejected);
				MessageFilter mf = mfAnnounceCompleted.Or(mfRouteNotFound.Or(mfRejectedOverload.Or(mfAnnounceReply.Or(mfOpennetDisabled.Or(mfNotWanted.Or(mfOpennetNoderefRejected))))));

				try {
					msg = node.GetUSM().WaitFor(mf, this);
				} catch (DisconnectedException e) {
					Logger.Normal(this, "Disconnected from "+next+" while waiting for announcement");
					break;
				}

				if(logMINOR) Logger.Minor(this, "second part got "+msg);

				if(msg == null) {
					// Fatal timeout, must be terminal (IS_LOCAL==true)
					TimedOut(next);
					return;
				}

				if(msg.GetSpec() == DMT.FNPOpennetNoderefRejected) {
					int reason = msg.GetInt(DMT.REJECT_CODE);
					Logger.Normal(this, "Announce rejected by "+next+" : "+DMT.GetOpennetRejectedCode(reason));
					msg = null;
					break;
				}

				if(msg.GetSpec() == DMT.FNPOpennetAnnounceCompleted) {
					// Send the completion on immediately. We don't want to accumulate 30 seconds per hop!
					Complete();
					mfAnnounceReply.SetTimeout(END_TIMEOUT).SetTimeoutRelativeToCreation(true);
					mfNotWanted.SetTimeout(END_TIMEOUT).SetTimeoutRelativeToCreation(true);
					mfAnnounceReply.ClearOr();
					mfNotWanted.ClearOr();
					mf = mfAnnounceReply.Or(mfNotWanted);
					while(true)  {
						try {
							msg = node.GetUSM().WaitFor(mf, this);
						} catch (DisconnectedException e) {
							return;
						}
						if(msg == null) return;
						if(msg.GetSpec() == DMT.FNPOpennetAnnounceReply) {
							ValidateForwardReply(msg, next);
							continue;
						}
						if(msg.GetSpec() == DMT.FNPOpennetAnnounceNodeNotWanted) {
							if(cb != null)
								cb.NodeNotWanted();
							if(source != null) {
								try {
									SendNotWanted();
								} catch (NotConnectedException e) {
									Logger.Warning(this, "Lost connection to source (announce completed)");
									return;
								}
							}
							continue;
						}
					}
				}

				if(msg.GetSpec() == DMT.FNPRouteNotFound) {
					// Backtrack within available hops
					short newHtl = msg.GetShort(DMT.HTL);
					if(newHtl < 0) newHtl = 0;
					if(newHtl < htl) htl = newHtl;
					break;
				}

				if(msg.GetSpec() == DMT.FNPRejectedOverload) {
					// Give up on this one, try another
					break;
				}

				if(msg.GetSpec() == DMT.FNPOpennetDisabled) {
					Logger.Minor(this, "Opennet disabled");
					msg = null;
					break;
				}

				if(msg.GetSpec() == DMT.FNPOpennetAnnounceReply) {
					ValidateForwardReply(msg, next);
					continue; // There may be more
				}

				if(msg.GetSpec() == DMT.FNPOpennetAnnounceNodeNotWanted) {
					if(cb != null)
						cb.NodeNotWanted();
					if(source != null) {
						try {
							SendNotWanted();
						} catch (NotConnectedException e) {
							Logger.Warning(this, "Lost connection to source (announce not wanted)");
							return;
						}
					}
					continue; // This message is propagated, they will send a Completed or RNF
				}

				Logger.Error(this, "Unexpected message: "+msg);
			}
		}
	}
	
	private int waitingForTransfers = 0;

	/**
	 * Validate a reply, and relay it back to the source.
	 * @param msg2 The AnnouncementReply message.
	 * @return True unless we lost the connection to our request source.
	 */
	private void ValidateForwardReply(Message msg, PeerNode next) {
		long xferUID = msg.GetLong(DMT.TRANSFER_UID);
		int noderefLength = msg.GetInt(DMT.NODEREF_LENGTH);
		int paddedLength = msg.GetInt(DMT.PADDED_LENGTH);
		lock (this) {
			waitingForTransfers++;
		}
		IRunnable r = new Runnable_Anon1(this, next, noderefLength, paddedLength, xferUID);
		try {
			node.GetExecutor().Execute(r);
		} catch (Exception t) {
			lock (this) {
				waitingForTransfers--;
			}
		}
	}

	/**
	 * Send an AnnouncementRequest.
	 * @param next The node to send the announcement to.
	 * @return True if the announcement was successfully sent.
	 */
	private long SendTo(PeerNode next) {
		try {
			return om.StartSendAnnouncementRequest(uid, next, noderefBuf, this, target, htl);
		} catch (NotConnectedException e) {
			if(logMINOR) Logger.Minor(this, "Disconnected");
			return -1;
		}
	}

	/**
	 * Send an AnnouncementRequest.
	 * @param next The node to send the announcement to.
	 * @return True if the announcement was successfully sent.
	 * @throws NotConnectedException
	 */
	private void SendRest(PeerNode next, long xferUID) {
		om.FinishSentAnnouncementRequest(next, noderefBuf, this, xferUID);
	}

	private void TimedOut(PeerNode next) {
		Message msg = DMT.CreateFNPRejectedOverload(uid, true, false, false);
		if(source != null) {
			try {
				source.SendAsync(msg, null, this);
			} catch (NotConnectedException e) {
				// Ok
			}
		}
		if(cb != null) cb.NodeFailed(next, "timed out");
	}

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void WaitForRunningTransfers() {
           while(waitingForTransfers > 0) {
              try {
                 Monitor.Wait(this);
              } catch (ThreadInterruptedException e) {
                 // Ignore.
              }
           }
        }

	private void Rnf(PeerNode next) {
		WaitForRunningTransfers();
		Message msg = DMT.CreateFNPRouteNotFound(uid, htl);
		if(source != null) {
			try {
				source.SendAsync(msg, null, this);
			} catch (NotConnectedException e) {
				// Ok
			}
		}
		if(cb != null) {
			if(next != null) cb.NodeFailed(next, "route not found");
			else cb.NoMoreNodes();
		}
	}

	private void Complete() {
		WaitForRunningTransfers();
		Message msg = DMT.CreateFNPOpennetAnnounceCompleted(uid);
		if(source != null) {
			try {
				source.SendAsync(msg, null, this);
			} catch (NotConnectedException e) {
				// Oh well.
			}
		}
	}

	/**
	 * @return True unless the noderef is bogus.
	 */
	private bool TransferNoderef() {
		noderefBuf = OpennetManager.InnerWaitForOpennetNoderef(xferUID, paddedLength, noderefLength, source, false, uid, true, this, node);
		if(noderefBuf == null) {
			return false;
		}
		SimpleFieldSet fs = OpennetManager.ValidateNoderef(noderefBuf, 0, noderefLength, source, false);
		if(fs == null) {
			OpennetManager.RejectRef(uid, source, DMT.NODEREF_REJECTED_INVALID, this);
			return false;
		}
		// If we want it, add it and send it.
		try {
			// Allow reconnection - sometimes one side has the ref and the other side doesn't.
			if(om.AddNewOpennetNode(fs, ConnectionType.ANNOUNCE, true) != null) {
				SendOurRef(source, om.GetCrypto().MyCompressedFullRef());
			} else {
				if(logMINOR)
					Logger.Minor(this, "Don't need the node");
				SendNotWanted();
				// Okay, just route it.
			}
		} catch (FSParseException e) {
			Logger.Warning(this, "Rejecting noderef: "+e, e);
			OpennetManager.RejectRef(uid, source, DMT.NODEREF_REJECTED_INVALID, this);
			return false;
		} catch (PeerParseException e) {
			Logger.Warning(this, "Rejecting noderef: "+e, e);
			OpennetManager.RejectRef(uid, source, DMT.NODEREF_REJECTED_INVALID, this);
			return false;
		} catch (ReferenceSignatureVerificationException e) {
			Logger.Warning(this, "Rejecting noderef: "+e, e);
			OpennetManager.RejectRef(uid, source, DMT.NODEREF_REJECTED_INVALID, this);
			return false;
		} catch (NotConnectedException e) {
			Logger.Normal(this, "Could not receive noderef, disconnected");
			return false;
		}
		return true;
	}

	private void SendNotWanted() {
		Message msg = DMT.CreateFNPOpennetAnnounceNodeNotWanted(uid);
		source.SendAsync(msg, null, this);
	}

	private void SendOurRef(PeerNode next, byte[] @ref) {
		om.SendAnnouncementReply(uid, next, @ref, this);
	}

	public virtual void SentBytes(int x) {
		node.GetNodeStats().announceByteCounter.SentBytes(x);
	}

	public virtual void ReceivedBytes(int x) {
		node.GetNodeStats().announceByteCounter.ReceivedBytes(x);
	}

	public virtual void SentPayload(int x) {
		node.GetNodeStats().announceByteCounter.SentPayload(x);
		// Doesn't count.
	}

	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal AnnounceSender outer;

		internal PeerNode next;
		internal int noderefLength;
		internal int paddedLength;
		internal long xferUID;
		internal Runnable_Anon1(AnnounceSender outer, PeerNode next, int noderefLength, int paddedLength, long xferUID) : base() { this.outer = outer; this.next = next; this.noderefLength = noderefLength; this.paddedLength = paddedLength; this.xferUID = xferUID; }


			public virtual void Run() {
				try {
					byte[] noderefBuf = OpennetManager.InnerWaitForOpennetNoderef(xferUID, paddedLength, noderefLength, next, false, outer.uid, true, outer, outer.node);
					if(noderefBuf == null) {
						return; // Don't relay
					}
					SimpleFieldSet fs = OpennetManager.ValidateNoderef(noderefBuf, 0, noderefLength, next, false);
					if(fs == null) {
						if(outer.cb != null) outer.cb.BogusNoderef("invalid noderef");
						return; // Don't relay
					}
					if(outer.source != null) {
						// Now relay it
						try {
							outer.forwardedRefs++;
							outer.om.SendAnnouncementReply(outer.uid, outer.source, noderefBuf, outer);
							if(outer.cb != null) {
								outer.cb.RelayedNoderef();
							}
						} catch (NotConnectedException e) {
							// Hmmm...!
							return;
						}
					} else {
						// Add it
						try {
							OpennetPeerNode pn = outer.node.AddNewOpennetNode(fs, ConnectionType.ANNOUNCE);
							if(outer.cb != null) {
								if(pn != null)
									outer.cb.AddedNode(pn);
								else
									outer.cb.NodeNotAdded();
							}
						} catch (FSParseException e) {
							Logger.Normal(this, "Failed to parse reply: "+e, e);
							if(outer.cb != null) outer.cb.BogusNoderef("parse failed: "+e);
						} catch (PeerParseException e) {
							Logger.Normal(this, "Failed to parse reply: "+e, e);
							if(outer.cb != null) outer.cb.BogusNoderef("parse failed: "+e);
						} catch (ReferenceSignatureVerificationException e) {
							Logger.Normal(this, "Failed to parse reply: "+e, e);
							if(outer.cb != null) outer.cb.BogusNoderef("parse failed: "+e);
						}
					}
					return;
				} finally {
					lock (outer) {
						outer.waitingForTransfers--;
						Monitor.PulseAll(outer);
					}
				}
			}
			
		
	}
}
