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
using IBlockReceiverCompletion = Freenet.IO.Xfer.BlockReceiver.IBlockReceiverCompletion;
using IBlockReceiverTimeoutHandler = Freenet.IO.Xfer.BlockReceiver.IBlockReceiverTimeoutHandler;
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
 * @author amphibian
 * 
 * Handle an incoming insert request.
 * This corresponds to RequestHandler.
 */
public partial class CHKInsertHandler : IPrioRunnable, IByteCounter {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(CHKInsertHandler));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

    internal static readonly long DATA_INSERT_TIMEOUT = ((long)(10) * 1000);

    internal Freenet.Node.Node node;
    internal long uid;
    internal PeerNode source;
    internal NodeCHK key;
    internal long startTime;
    private short htl;
    private CHKInsertSender sender;
    private byte[] headers;
    private BlockReceiver br;
    private Thread runThread;
    internal PartiallyReceivedBlock prb;
    internal InsertTag tag;
    private bool canWriteDatastore;
	private readonly bool forkOnCacheable;
	private readonly bool preferInsert;
	private readonly bool ignoreLowBackoff;
	private readonly bool realTimeFlag;

    internal CHKInsertHandler(NodeCHK key, short htl, PeerNode source, long id, Freenet.Node.Node node, long startTime, InsertTag tag, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) { this.canCommit = false; this.sentCompletion = false; this.myTimeoutHandler = new BlockReceiverTimeoutHandler_Anon1(this);
        this.node = node;
        this.uid = id;
        this.source = source;
        this.startTime = startTime;
        this.tag = tag;
        this.key = key;
        this.htl = htl;
        canWriteDatastore = node.CanWriteDatastoreInsert(htl);
        this.forkOnCacheable = forkOnCacheable;
        this.preferInsert = preferInsert;
        this.ignoreLowBackoff = ignoreLowBackoff;
        this.realTimeFlag = realTimeFlag;
    }
    
    public override string ToString() {
        return base.ToString()+" for "+uid;
    }
    
    public virtual void Run() {
        try {
            RealRun();
        } catch (Exception t) {
            Logger.Error(this, "Caught in run() "+t, t);
            tag.HandlerThrew(t);
        } finally {
        	if(logMINOR) Logger.Minor(this, "Exiting CHKInsertHandler.run() for "+uid);
        	tag.UnlockHandler();
        }
    }

    private void RealRun() {
        runThread = Thread.CurrentThread;
        
        // FIXME implement rate limiting or something!
        // Send Accepted
        Message accepted = DMT.CreateFNPAccepted(uid);
        try {
			//Using sendSync here will help the next message filter not timeout... wait here or at the message filter.
			source.SendSync(accepted, this, realTimeFlag);
		} catch (NotConnectedException e1) {
			if(logMINOR) Logger.Minor(this, "Lost connection to source");
			return;
		} catch (SyncSendWaitedTooLongException e) {
			Logger.Error(this, "Unable to send "+accepted+" in a reasonable time to "+source);
			return;
		}
		
        // Source will send us a DataInsert
        
        MessageFilter mf;
        mf = MakeDataInsertFilter(DATA_INSERT_TIMEOUT);
        
        Message msg;
        try {
            msg = node.GetUSM().WaitFor(mf, this);
        } catch (DisconnectedException e) {
            Logger.Normal(this, "Disconnected while waiting for DataInsert on "+uid);
            return;
        }
        
        if(logMINOR) Logger.Minor(this, "Received "+msg);
        
        if(msg == null) {
        	HandleNoDataInsert();
        	return;
        }
        
        if(msg.GetSpec() == DMT.FNPDataInsertRejected) {
        	try {
				source.SendAsync(DMT.CreateFNPDataInsertRejected(uid, msg.GetShort(DMT.DATA_INSERT_REJECTED_REASON)), null, this);
			} catch (NotConnectedException e) {
				// Ignore.
			}
        	return;
        }
        
        // We have a DataInsert
        headers = ((ShortBuffer)msg.GetObject(DMT.BLOCK_HEADERS)).GetData();
        // FIXME check the headers
        
        // Now create an CHKInsertSender, or use an existing one, or
        // discover that the data is in the store.

        // From this point onwards, if we return cleanly we must go through finish().
        
        prb = new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE);
        if(htl > 0)
            sender = node.MakeInsertSender(key, htl, uid, tag, source, headers, prb, false, false, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
        br = new BlockReceiver(node.GetUSM(), source, uid, prb, this, node.GetTicker(), false, realTimeFlag, myTimeoutHandler, false);
        
        // Receive the data, off thread
        IRunnable dataReceiver = new DataReceiver(this);
		receiveStarted = true;
        node.GetExecutor().Execute(dataReceiver, "CHKInsertHandler$DataReceiver for UID "+uid);

        // Wait...
        // What do we want to wait for?
        // If the data receive completes, that's very nice,
        // but doesn't really matter. What matters is what
        // happens to the CHKInsertSender. If the data receive
        // fails, that does matter...
        
        // We are waiting for a terminal status on the CHKInsertSender,
        // including SUCCESS.
        // If we get transfer failed, we can check whether the receive
        // failed first. If it did it's not our fault.
        // If the receive failed, and we haven't started transferring
        // yet, we probably want to kill the sender.
        // So we call the wait method on the CHKInsertSender, but we
        // also have a flag locally to indicate the receive failed.
        // And if it does, we interrupt.
        
        bool receivedRejectedOverload = false;
        
        while(true) {
            lock (sender) {
                try {
                	if(sender.GetStatus() == CHKInsertSender.NOT_FINISHED)
                		Monitor.Wait(sender, (int)Math.Min(int.MaxValue, 5000));
                } catch (ThreadInterruptedException e) {
                    // Cool, probably this is because the receive failed...
                }
            }
            if(ReceiveFailed()) {
                // Nothing else we can do
                Finish(CHKInsertSender.RECEIVE_FAILED);
                return;
            }
            
            if((!receivedRejectedOverload) && sender.ReceivedRejectedOverload()) {
            	receivedRejectedOverload = true;
            	// Forward it
            	// Does not need to be sent synchronously since is non-terminal.
            	Message m = DMT.CreateFNPRejectedOverload(uid, false, true, realTimeFlag);
            	try {
					source.SendAsync(m, null, this);
				} catch (NotConnectedException e) {
					if(logMINOR) Logger.Minor(this, "Lost connection to source");
					return;
				}
            }
            
            int status = sender.GetStatus();
            
            if(status == CHKInsertSender.NOT_FINISHED) {
                continue;
            }

            // Local RejectedOverload's (fatal).
            // Internal error counts as overload. It'd only create a timeout otherwise, which is the same thing anyway.
            if((status == CHKInsertSender.TIMED_OUT) ||
            		(status == CHKInsertSender.GENERATED_REJECTED_OVERLOAD) ||
            		(status == CHKInsertSender.INTERNAL_ERROR)) {
                msg = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
                try {
					source.SendSync(msg, this, realTimeFlag);
				} catch (NotConnectedException e) {
					if(logMINOR) Logger.Minor(this, "Lost connection to source");
					return;
				} catch (SyncSendWaitedTooLongException e) {
					Logger.Error(this, "Took too long to send "+msg+" to "+source);
					return;
				}
                // Might as well store it anyway.
                if((status == CHKInsertSender.TIMED_OUT) ||
                		(status == CHKInsertSender.GENERATED_REJECTED_OVERLOAD))
                	canCommit = true;
                Finish(status);
                return;
            }
            
            if((status == CHKInsertSender.ROUTE_NOT_FOUND) || (status == CHKInsertSender.ROUTE_REALLY_NOT_FOUND)) {
                msg = DMT.CreateFNPRouteNotFound(uid, sender.GetHTL());
                try {
					source.SendSync(msg, this, realTimeFlag);
				} catch (NotConnectedException e) {
					if(logMINOR) Logger.Minor(this, "Lost connection to source");
					return;
				} catch (SyncSendWaitedTooLongException e) {
					Logger.Error(this, "Took too long to send "+msg+" to "+source);
					return;
				}
                canCommit = true;
                Finish(status);
                return;
            }
            
            if(status == CHKInsertSender.RECEIVE_FAILED) {
            	// Probably source's fault.
            	Finish(status);
            	return;
            }
            
            if(status == CHKInsertSender.SUCCESS) {
            	msg = DMT.CreateFNPInsertReply(uid);
            	try {
					source.SendSync(msg, this, realTimeFlag);
				} catch (NotConnectedException e) {
					Logger.Minor(this, "Lost connection to source");
					return;
				} catch (SyncSendWaitedTooLongException e) {
					Logger.Error(this, "Took too long to send "+msg+" to "+source);
					return;
				}
                canCommit = true;
                Finish(status);
                return;
            }
            
            // Otherwise...?
            Logger.Error(this, "Unknown status code: "+sender.GetStatusString());
            msg = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
            try {
				source.SendSync(msg, this, realTimeFlag);
			} catch (NotConnectedException e) {
				// Ignore
			} catch (SyncSendWaitedTooLongException e) {
				// Ignore
			}
            Finish(CHKInsertSender.INTERNAL_ERROR);
            return;
        }
	}

	private MessageFilter MakeDataInsertFilter(long timeout) {
    	MessageFilter mfDataInsert = MessageFilter.Create().SetType(DMT.FNPDataInsert).SetField(DMT.UID, uid).SetSource(source).SetTimeout(timeout);
    	// DataInsertRejected means the transfer failed upstream so a DataInsert will not be sent.
    	MessageFilter mfDataInsertRejected = MessageFilter.Create().SetType(DMT.FNPDataInsertRejected).SetField(DMT.UID, uid).SetSource(source).SetTimeout(timeout);
    	return mfDataInsert.Or(mfDataInsertRejected);
	}

	private void HandleNoDataInsert() {
    	try {
    		// Nodes wait until they have the DataInsert before forwarding, so there is absolutely no excuse: There is a local problem here!
    		if(source.IsConnected() && (startTime > (source.TimeLastConnectionCompleted()+Node.HANDSHAKE_TIMEOUT*4)))
    			Logger.Warning(this, "Did not receive DataInsert on "+uid+" from "+source+" !");
    		Message tooSlow = DMT.CreateFNPRejectedTimeout(uid);
    		source.SendAsync(tooSlow, null, this);
    		Message m = DMT.CreateFNPInsertTransfersCompleted(uid, true);
    		source.SendAsync(m, null, this);
    		prb = new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE);
    		br = new BlockReceiver(node.GetUSM(), source, uid, prb, this, node.GetTicker(), false, realTimeFlag, null, false);
    		prb.Abort(RetrievalException.NO_DATAINSERT, "No DataInsert", true);
    		source.LocalRejectedOverload("TimedOutAwaitingDataInsert", realTimeFlag);
    		
    		// Two stage timeout. Don't go fatal unless no response in 60 seconds.
    		// Yes it's ugly everywhere but since we have a longish connection timeout it's necessary everywhere. :|
    		// FIXME review two stage timeout everywhere with some low level networking guru.
    		MessageFilter mf = MakeDataInsertFilter(((long)(60) * 1000));
    		node.GetUSM().AddAsyncFilter(mf, Anon.Of(new Anon_SlowAsyncMessageFilterCallback(), __a => { __a.onMatched_ = (m) => {
    				// Okay, great.
    				// Either we got a DataInsert, in which case the transfer was aborted above, or we got a DataInsertRejected, which means it never started.
    				// FIXME arguably we should wait until we have the message before sending the transfer cancel in case the message gets lost? Or maybe not?
    				// FIXME unlock here rather than in finally block in realRun??? Unlocking in the finally block is safe (won't cause rejects), unlocking here might be more accurate ...
    			}; __a.shouldTimeout_ = () => {
    				return false;
    			}; __a.onTimeout_ = () => {
    				Logger.Error(__a, "No DataInsert for "+this+" from "+source+" ("+source.GetVersionNumber()+")");
    				// Fatal timeout. Something is seriously busted.
    				// We've waited long enough that we know it's not just a connectivity problem - if it was we'd have disconnected by now.
    	    		source.FatalTimeout();
    			}; __a.onDisconnect_ = (ctx) => {
    				// Okay. Somewhat expected, it was having problems.
    			}; __a.onRestarted_ = (ctx) => {
    				// Okay.
    			}; __a.getPriority_ = () => {
    				return NativeThread.NORM_PRIORITY;
    			}; }), this);
    		return;
    	} catch (NotConnectedException e) {
    		if(logMINOR) Logger.Minor(this, "Lost connection to source");
			return;
    	} catch (DisconnectedException e) {
    		if(logMINOR) Logger.Minor(this, "Lost connection to source");
			return;
		}
	}

	private bool canCommit;
    private bool sentCompletion;
    private object sentCompletionLock = new object();
    
    /**
     * If canCommit, and we have received all the data, and it
     * verifies, then commit it.
     */
    private void Finish(int code) {
    	if(logMINOR) Logger.Minor(this, "Waiting for receive");
    	long transferTimeout = realTimeFlag ?
    			CHKInsertSender.TRANSFER_COMPLETION_ACK_TIMEOUT_REALTIME :
    				CHKInsertSender.TRANSFER_COMPLETION_ACK_TIMEOUT_BULK;
		lock (this) {
			while(receiveStarted && !receiveCompleted) {
				try {
					Monitor.Wait(this, (int)Math.Min(int.MaxValue, ((long)(100) * 1000)));
				} catch (ThreadInterruptedException e) {
					// Ignore
				}
			}
    	}
		
		CHKBlock block = Verify();
		// If we wanted to reduce latency at the cost of security (bug 3338), we'd commit here, or even on the receiver thread.
		
        // Wait for completion
        bool sentCompletionWasSet;
        lock (sentCompletionLock) {
        	sentCompletionWasSet = sentCompletion;
        	sentCompletion = true;
        }
        
		Message m=null;
		
		bool routingTookTooLong = false;
        if((sender != null) && (!sentCompletionWasSet)) {
            if(logMINOR) Logger.Minor(this, "Waiting for completion");
            long startedTime = Java.CurrentTimeMillis();
			//If there are downstream senders, our final success report depends on there being no timeouts in the chain.
        	while(true) {
        		lock (sender) {
        			if(sender.Completed()) {
        				break;
        			}
        			try {
        				int t = (int)Math.Min(int.MaxValue, startedTime + transferTimeout - Java.CurrentTimeMillis());
        				if(t > 0) Monitor.Wait(sender, (int)Math.Min(int.MaxValue, t));
        				else {
        					routingTookTooLong = true;
        					break;
        				}
        			} catch (ThreadInterruptedException e) {
        				// Loop
        			}
        		}
        	}
        	if(routingTookTooLong) {
        		tag.TimedOutToHandlerButContinued();
        		sentCompletionWasSet = true;
        		try {
        			source.SendAsync(DMT.CreateFNPInsertTransfersCompleted(uid, true), null, this);
        		} catch (NotConnectedException e) {
        			// Ignore.
        		}
        		
        		Logger.Error(this, "Insert took too long, telling downstream that it's finished and reassigning to self on "+this);
        		
        		// Still waiting.
        		while(true) {
        			lock (sender) {
        				if(sender.Completed()) {
        					break;
        				}
        				try {
        					Monitor.Wait(sender, (int)Math.Min(int.MaxValue, ((long)(10) * 1000)));
        				} catch (ThreadInterruptedException e) {
        					// Loop
        				}
        			}
        		}
        		if(logMINOR) Logger.Minor(this, "Completed after telling downstream on "+this);
        	}
        	bool failed = sender.AnyTransfersFailed();
        	if(!sentCompletionWasSet)
        		m = DMT.CreateFNPInsertTransfersCompleted(uid, failed);
		}
		
		if((sender == null) && (!sentCompletionWasSet) && (canCommit)) {
			//There are no downstream senders, but we stored the data locally, report successful transfer.
			//Note that this is done even if the verify fails.
			m = DMT.CreateFNPInsertTransfersCompleted(uid, false /* no timeouts */);
		}		
		
		// Don't commit until after we have received all the downstream transfer completion notifications.
		// We don't want an attacker to see a ULPR notice from the inserter before he sees it from the end of the chain (bug 3338).
		if(block != null) {
			Commit(block);
			block = null;
		}
		
		// Be generous with unlocking incoming requests, and cautious with
		// unlocking outgoing requests, hence avoid problems. If we wait until
		// the completion has been acknowledged, then there will be a period
		// during which the originator thinks we have unlocked but we haven't, 
		// which will cause unnecessary rejects and thus mandatory backoff.
    	tag.UnlockHandler();
        
    	if(m != null) {
        	try {
        		// We do need to sendSync here so we have accurate byte counter totals.
        		source.SendSync(m, this, realTimeFlag);
        		if(logMINOR) Logger.Minor(this, "Sent completion: "+m+" for "+this);
        	} catch (NotConnectedException e1) {
        		if(logMINOR) Logger.Minor(this, "Not connected: "+source+" for "+this);
        		// May need to commit anyway...
        	} catch (SyncSendWaitedTooLongException e) {
        		Logger.Error(this, "Took too long to send "+m+" to "+source);
        		// May need to commit anyway...
			}
    	}
		        
        if(code != CHKInsertSender.TIMED_OUT && code != CHKInsertSender.GENERATED_REJECTED_OVERLOAD && 
        		code != CHKInsertSender.INTERNAL_ERROR && code != CHKInsertSender.ROUTE_REALLY_NOT_FOUND &&
        		code != CHKInsertSender.RECEIVE_FAILED && !ReceiveFailed()) {
        	int totalSent = GetTotalSentBytes();
        	int totalReceived = GetTotalReceivedBytes();
        	if(sender != null) {
        		totalSent += sender.GetTotalSentBytes();
        		totalReceived += sender.GetTotalReceivedBytes();
        	}
        	if(logMINOR) Logger.Minor(this, "Remote CHK insert cost "+totalSent+ '/' +totalReceived+" bytes ("+code+ ") receive failed = "+ReceiveFailed());
        	node.GetNodeStats().remoteChkInsertBytesSentAverage.Report(totalSent);
        	node.GetNodeStats().remoteChkInsertBytesReceivedAverage.Report(totalReceived);
        	if(code == CHKInsertSender.SUCCESS) {
        		// Report both sent and received because we have both a Handler and a Sender
        		if(sender != null && sender.StartedSendingData())
        			node.GetNodeStats().successfulChkInsertBytesSentAverage.Report(totalSent);
        		node.GetNodeStats().successfulChkInsertBytesReceivedAverage.Report(totalReceived);
        	}
        }
    }
    
    /**
     * Verify data, or send DataInsertRejected.
     */
    private CHKBlock Verify() {
        Message toSend = null;
        
        CHKBlock block = null;
        
        lock (this) {
        	if((prb == null) || prb.IsAborted()) return null;
            try {
                if(!canCommit) return null;
                if(!prb.AllReceived()) return null;
                block = new CHKBlock(prb.GetBlock(), headers, key);
            } catch (CHKVerifyException e) {
            	Logger.Error(this, "Verify failed in CHKInsertHandler: "+e+" - headers: "+HexUtil.BytesToHex(headers), e);
                toSend = DMT.CreateFNPDataInsertRejected(uid, DMT.DATA_INSERT_REJECTED_VERIFY_FAILED);
            } catch (AbortedException e) {
            	Logger.Error(this, "Receive failed: "+e);
            	// Receiver thread (below) will handle sending the failure notice
            }
        }
        if(toSend != null) {
            try {
                source.SendAsync(toSend, null, this);
            } catch (NotConnectedException e) {
                // :(
            	if(logMINOR) Logger.Minor(this, "Lost connection in "+this+" when sending FNPDataInsertRejected");
            }
        }
        return block;
	}
    
    private void Commit(CHKBlock block) {
        try {
			node.Store(block, node.ShouldStoreDeep(key, source, sender == null ? new PeerNode[0] : sender.GetRoutedTo()), false, canWriteDatastore, false);
		} catch (KeyCollisionException e) {
			// Impossible with CHKs.
		}
        if(logMINOR) Logger.Minor(this, "Committed");
    }

	/** Has the receive failed? If so, there's not much more that can be done... */
    private bool receiveFailed;
    
    private bool receiveStarted;
    private bool receiveCompleted;

    public partial class DataReceiver : IPrioRunnable {
	internal CHKInsertHandler outer;
	internal DataReceiver(CHKInsertHandler outer) { this.outer = outer; }


        public virtual void Run() {
        	if(logMINOR) Logger.Minor(this, "Receiving data for "+outer);
        	// Don't log whether the transfer succeeded or failed as the transfer was initiated by the source therefore could be unreliable evidence.
        	outer.br.Receive(Anon.Of(new Anon_BlockReceiverCompletion(), __a => { __a.blockReceived_ = (buf) => {
        			if(logMINOR) Logger.Minor(__a, "Received data for "+outer);
        			lock (outer) {
        				outer.receiveCompleted = true;
        				Monitor.PulseAll(outer);
        			}
   					outer.node.GetNodeStats().SuccessfulBlockReceive(outer.realTimeFlag, false);
        		}; __a.blockReceiveFailed_ = (e) => {
        			lock (outer) {
        				outer.receiveCompleted = true;
        				outer.receiveFailed = true;
        				Monitor.PulseAll(outer);
        			}
        			// Cancel the sender
        			if(outer.sender != null)
        				outer.sender.OnReceiveFailed(); // tell it to stop if it hasn't already failed... unless it's sending from store
        			outer.runThread.Interrupt();
        			outer.tag.TimedOutToHandlerButContinued(); // sender is finished, or will be very soon; we may however be waiting for the sendAborted downstream.
        			Message msg = DMT.CreateFNPDataInsertRejected(outer.uid, DMT.DATA_INSERT_REJECTED_RECEIVE_FAILED);
        			try {
        				outer.source.SendSync(msg, outer, outer.realTimeFlag);
        			} catch (NotConnectedException ex) {
        				//If they are not connected, that's probably why the receive failed!
        				if (logMINOR) Logger.Minor(__a, "Can't send "+msg+" to "+outer.source+": "+ex);
        			} catch (SyncSendWaitedTooLongException ex) {
        				Logger.Error(__a, "Took too long to send "+msg+" to "+outer.source);
					}
        			if (e.GetReason()==RetrievalException.SENDER_DISCONNECTED)
        				Logger.Normal(__a, "Failed to retrieve (disconnect): "+e+" for "+outer, e);
        			else
        				// Annoying, but we have stats for this; no need to call attention to it, it's unlikely to be a bug.
        				Logger.Normal(__a, "Failed to retrieve ("+e.GetReason()+"/"+RetrievalException.GetErrString(e.GetReason())+"): "+e+" for "+outer, e);
        			
        			if(!outer.prb.AbortedLocally())
        				outer.node.GetNodeStats().FailedBlockReceive(false, false, outer.realTimeFlag, false);
        			return;
        		}; }));
        }

        public override string ToString() {
        	return base.ToString()+" for "+outer.uid;
        }

		public virtual int GetPriority() {
			return NativeThread.HIGH_PRIORITY;
		}
        
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool ReceiveFailed() {
    	return receiveFailed;
    }
    
    private readonly object totalSync = new object();
    private int totalSentBytes;
    private int totalReceivedBytes;
    
	public virtual void SentBytes(int x) {
		lock (totalSync) {
			totalSentBytes += x;
		}
		node.GetNodeStats().InsertSentBytes(false, x);
	}

	public virtual void ReceivedBytes(int x) {
		lock (totalSync) {
			totalReceivedBytes += x;
		}
		node.GetNodeStats().InsertReceivedBytes(false, x);
	}

	public virtual int GetTotalSentBytes() {
		return totalSentBytes;
	}
	
	public virtual int GetTotalReceivedBytes() {
		return totalReceivedBytes;
	}

	public virtual void SentPayload(int x) {
		node.SentPayload(x);
		node.GetNodeStats().InsertSentBytes(false, -x);
	}

	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}
	
	private IBlockReceiverTimeoutHandler myTimeoutHandler;
    

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class BlockReceiverTimeoutHandler_Anon1 : IBlockReceiverTimeoutHandler {
	internal CHKInsertHandler outer;

		internal BlockReceiverTimeoutHandler_Anon1(CHKInsertHandler outer) : base() { this.outer = outer; }


		/** We timed out waiting for a block from the request sender. We do not know 
		 * whether it is the fault of the request sender or that of some previous node.
		 * The PRB will be cancelled, resulting in all outgoing transfers for this insert
		 * being cancelled quickly. If the problem occurred on a previous node, we will
		 * receive a cancel. So we are consistent with the nodes we routed to, and it is
		 * safe to wait for the node that routed to us to send an explicit cancel. We do
		 * not need to do anything yet. */
		public virtual void OnFirstTimeout() {
			// Do nothing.
		}

		/** We timed out, and the sender did not send us a timeout message, even after we
		 * told it we were cancelling. Hence, we know that it was at fault. We need to 
		 * take action against it.
		 */
		public virtual void OnFatalTimeout(IPeerContext receivingFrom) {
			Logger.Error(this, "Fatal timeout receiving insert "+outer+" from "+receivingFrom);
			((PeerNode)receivingFrom).FatalTimeout();
		}
		
	
	}
}
