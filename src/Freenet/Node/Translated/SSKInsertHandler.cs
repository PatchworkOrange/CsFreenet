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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Handles an incoming SSK insert.
 * SSKs need their own insert/request classes, see comments in SSKInsertSender.
 */
public partial class SSKInsertHandler : IPrioRunnable, IByteCounter {

	private static bool logMINOR;
	
    internal const int DATA_INSERT_TIMEOUT = 30000;
    
    internal Freenet.Node.Node node;
    internal long uid;
    internal PeerNode source;
    internal NodeSSK key;
    internal long startTime;
    private SSKBlock block;
    private DSAPublicKey pubKey;
    private short htl;
    private SSKInsertSender sender;
    private byte[] data;
    private byte[] headers;
    private bool canCommit;
    internal InsertTag tag;
    private readonly bool canWriteDatastore;
	private readonly bool forkOnCacheable;
	private readonly bool preferInsert;
	private readonly bool ignoreLowBackoff;
	private readonly bool realTimeFlag;

	private bool collided = false;
    
    internal SSKInsertHandler(NodeSSK key, byte[] data, byte[] headers, short htl, PeerNode source, long id, Freenet.Node.Node node, long startTime, InsertTag tag, bool canWriteDatastore, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) {
        this.node = node;
        this.uid = id;
        this.source = source;
        this.startTime = startTime;
        this.key = key;
        this.htl = htl;
        this.data = data;
        this.headers = headers;
        this.tag = tag;
        this.canWriteDatastore = canWriteDatastore;
        byte[] pubKeyHash = key.GetPubKeyHash();
        pubKey = node.GetGetPubKey().GetKey(pubKeyHash, false, false, null);
        canCommit = false;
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
            Logger.Error(this, "Caught "+t, t);
        } finally {
            if(logMINOR) Logger.Minor(this, "Exiting InsertHandler.run() for "+uid);
            tag.UnlockHandler();
        }
    }

    private void RealRun() {
        // Send Accepted
        Message accepted = DMT.CreateFNPSSKAccepted(uid, pubKey == null);
        
        try {
			source.SendAsync(accepted, null, this);
		} catch (NotConnectedException e1) {
			if(logMINOR) Logger.Minor(this, "Lost connection to source");
			return;
		}
		
		while(headers == null || data == null || pubKey == null) {
			MessageFilter mfDataInsertRejected = MessageFilter.Create().SetType(DMT.FNPDataInsertRejected).SetField(DMT.UID, uid).SetSource(source).SetTimeout(DATA_INSERT_TIMEOUT);
			MessageFilter mf = mfDataInsertRejected;
			if(headers == null) {
				MessageFilter m = MessageFilter.Create().SetType(DMT.FNPSSKInsertRequestHeaders).SetField(DMT.UID, uid).SetSource(source).SetTimeout(DATA_INSERT_TIMEOUT);
				mf = m.Or(mf);
			}
			if(data == null) {
				MessageFilter m = MessageFilter.Create().SetType(DMT.FNPSSKInsertRequestData).SetField(DMT.UID, uid).SetSource(source).SetTimeout(DATA_INSERT_TIMEOUT);
				mf = m.Or(mf);
			}
			if(pubKey == null) {
				MessageFilter m = MessageFilter.Create().SetType(DMT.FNPSSKPubKey).SetField(DMT.UID, uid).SetSource(source).SetTimeout(DATA_INSERT_TIMEOUT);
				mf = m.Or(mf);
			}
			Message msg;
			try {
				msg = node.GetUSM().WaitFor(mf, this);
			} catch (DisconnectedException e) {
				if(logMINOR) Logger.Minor(this, "Lost connection to source on "+uid);
				return;
			}
			if(msg == null) {
				Logger.Normal(this, "Failed to receive all parts (data="+(data==null?"null":"ok")+" headers="+(headers==null?"null":"ok")+" pk="+pubKey+") for "+uid);
				Message failed = DMT.CreateFNPDataInsertRejected(uid, DMT.DATA_INSERT_REJECTED_RECEIVE_FAILED);
				try {
					source.SendSync(failed, this, realTimeFlag);
				} catch (NotConnectedException e) {
					// Ignore
				} catch (SyncSendWaitedTooLongException e) {
					// Ignore
				}
				return;
			} else if(msg.GetSpec() == DMT.FNPSSKInsertRequestHeaders) {
				headers = ((ShortBuffer)msg.GetObject(DMT.BLOCK_HEADERS)).GetData();
			} else if(msg.GetSpec() == DMT.FNPSSKInsertRequestData) {
				data = ((ShortBuffer)msg.GetObject(DMT.DATA)).GetData();
			} else if(msg.GetSpec() == DMT.FNPSSKPubKey) {
				byte[] pubkeyAsBytes = ((ShortBuffer)msg.GetObject(DMT.PUBKEY_AS_BYTES)).GetData();
				try {
					pubKey = DSAPublicKey.Create(pubkeyAsBytes);
					if(logMINOR) Logger.Minor(this, "Got pubkey on "+uid+" : "+pubKey);
					Message confirm = DMT.CreateFNPSSKPubKeyAccepted(uid);
					try {
						source.SendAsync(confirm, null, this);
					} catch (NotConnectedException e) {
						if(logMINOR) Logger.Minor(this, "Lost connection to source on "+uid);
						return;
					}
				} catch (CryptFormatException e) {
					Logger.Error(this, "Invalid pubkey from "+source+" on "+uid);
					msg = DMT.CreateFNPDataInsertRejected(uid, DMT.DATA_INSERT_REJECTED_SSK_ERROR);
					try {
						source.SendSync(msg, this, realTimeFlag);
					} catch (NotConnectedException ee) {
						// Ignore
					} catch (SyncSendWaitedTooLongException ee) {
						// Ignore
					}
					return;
				}
			} else if(msg.GetSpec() == DMT.FNPDataInsertRejected) {
	        	try {
					source.SendAsync(DMT.CreateFNPDataInsertRejected(uid, msg.GetShort(DMT.DATA_INSERT_REJECTED_REASON)), null, this);
				} catch (NotConnectedException e) {
					// Ignore.
				}
				return;
			} else {
				Logger.Error(this, "Unexpected message? "+msg+" on "+this);
			}
		}
		
		try {
			key.SetPubKey(pubKey);
			block = new SSKBlock(data, headers, key, false);
		} catch (SSKVerifyException e1) {
			Logger.Error(this, "Invalid SSK from "+source, e1);
			Message msg = DMT.CreateFNPDataInsertRejected(uid, DMT.DATA_INSERT_REJECTED_SSK_ERROR);
			try {
				source.SendSync(msg, this, realTimeFlag);
			} catch (NotConnectedException e) {
				// Ignore
			} catch (SyncSendWaitedTooLongException e) {
				// Ignore
			}
			return;
		}
		
		SSKBlock storedBlock = node.Fetch(key, false, false, false, canWriteDatastore, false, null);
		
		if((storedBlock != null) && !storedBlock.JEquals(block)) {
			try {
				RequestHandler.SendSSK(storedBlock.GetRawHeaders(), storedBlock.GetRawData(), false, pubKey, source, uid, this, realTimeFlag);
			} catch (NotConnectedException e1) {
				if(logMINOR) Logger.Minor(this, "Lost connection to source on "+uid);
				return;
			} catch (WaitedTooLongException e1) {
				Logger.Error(this, "Took too long to send ssk datareply to "+uid+" (because of throttling)");
				return;
			} catch (PeerRestartedException e) {
				if(logMINOR) Logger.Minor(this, "Source restarted on "+uid);
				return;
			} catch (SyncSendWaitedTooLongException e) {
				Logger.Error(this, "Took too long to send ssk datareply to "+uid);
				return;
			}
			block = storedBlock;
		}
		
		if(logMINOR) Logger.Minor(this, "Got block for "+key+" for "+uid);
		
        if(htl > 0)
            sender = node.MakeInsertSender(block, htl, uid, tag, source, false, false, canWriteDatastore, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
        
        bool receivedRejectedOverload = false;
        
        while(true) {
            lock (sender) {
                try {
                	if(sender.GetStatus() == SSKInsertSender.NOT_FINISHED)
                		Monitor.Wait(sender, (int)Math.Min(int.MaxValue, 5000));
                } catch (ThreadInterruptedException e) {
                	// Ignore
                }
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
            
            if(sender.HasRecentlyCollided()) {
            	// Forward collision
            	data = sender.GetData();
            	headers = sender.GetHeaders();
            	collided = true;
        		try {
					block = new SSKBlock(data, headers, key, true);
				} catch (SSKVerifyException e1) {
					// Is verified elsewhere...
					throw new Exception("Impossible: " + e1, e1);
				}
				try {
					RequestHandler.SendSSK(headers, data, false, pubKey, source, uid, this, realTimeFlag);
				} catch (NotConnectedException e1) {
					if(logMINOR) Logger.Minor(this, "Lost connection to source on "+uid);
					return;
				} catch (WaitedTooLongException e1) {
					Logger.Error(this, "Took too long to send ssk datareply to "+uid+" because of bwlimiting");
					return;
				} catch (PeerRestartedException e) {
					Logger.Error(this, "Peer restarted on "+uid);
					return;
				} catch (SyncSendWaitedTooLongException e) {
					Logger.Error(this, "Took too long to send ssk datareply to "+uid);
					return;
				}
            }
            
            int status = sender.GetStatus();
            
            if(status == SSKInsertSender.NOT_FINISHED) {
           		continue;
            }
            
            // Local RejectedOverload's (fatal).
            // Internal error counts as overload. It'd only create a timeout otherwise, which is the same thing anyway.
            // We *really* need a good way to deal with nodes that constantly R_O!
            if((status == SSKInsertSender.TIMED_OUT) ||
            		(status == SSKInsertSender.GENERATED_REJECTED_OVERLOAD) ||
            		(status == SSKInsertSender.INTERNAL_ERROR)) {
            	// Unlock early for originator, late for target; see UIDTag comments.
            	tag.UnlockHandler();
                Message msg = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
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
                if((status == SSKInsertSender.TIMED_OUT) ||
                		(status == SSKInsertSender.GENERATED_REJECTED_OVERLOAD))
                	canCommit = true;
                Finish(status);
                return;
            }
            
            if((status == SSKInsertSender.ROUTE_NOT_FOUND) || (status == SSKInsertSender.ROUTE_REALLY_NOT_FOUND)) {
            	// Unlock early for originator, late for target; see UIDTag comments.
            	tag.UnlockHandler();
                Message msg = DMT.CreateFNPRouteNotFound(uid, sender.GetHTL());
                try {
					source.SendSync(msg, this, realTimeFlag);
				} catch (NotConnectedException e) {
					if(logMINOR) Logger.Minor(this, "Lost connection to source");
					return;
				} catch (SyncSendWaitedTooLongException e) {
					Logger.Error(this, "Took too long to send "+msg+" to source");
				}
                canCommit = true;
                Finish(status);
                return;
            }
            
            if(status == SSKInsertSender.SUCCESS) {
            	// Unlock early for originator, late for target; see UIDTag comments.
            	tag.UnlockHandler();
            	Message msg = DMT.CreateFNPInsertReply(uid);
            	try {
					source.SendSync(msg, this, realTimeFlag);
				} catch (NotConnectedException e) {
					if(logMINOR) Logger.Minor(this, "Lost connection to source");
					return;
				} catch (SyncSendWaitedTooLongException e) {
					Logger.Error(this, "Took too long to send "+msg+" to "+source);
				}
                canCommit = true;
                Finish(status);
                return;
            }
            
            // Otherwise...?
            Logger.Error(this, "Unknown status code: "+sender.GetStatusString());
        	// Unlock early for originator, late for target; see UIDTag comments.
        	tag.UnlockHandler();
            Message msg_1 = DMT.CreateFNPRejectedOverload(uid, true, true, realTimeFlag);
            try {
				source.SendSync(msg_1, this, realTimeFlag);
			} catch (NotConnectedException e) {
				// Ignore
			} catch (SyncSendWaitedTooLongException e) {
				Logger.Error(this, "Took too long to send "+msg_1+" to "+source);
			}
            Finish(status);
            return;
        }
    }

    /**
     * If canCommit, and we have received all the data, and it
     * verifies, then commit it.
     */
    private void Finish(int code) {
    	if(logMINOR) Logger.Minor(this, "Finishing");
    	
    	if(canCommit) {
    		Commit();
    	}
    	
        if(code != SSKInsertSender.TIMED_OUT && code != SSKInsertSender.GENERATED_REJECTED_OVERLOAD &&
        		code != SSKInsertSender.INTERNAL_ERROR && code != SSKInsertSender.ROUTE_REALLY_NOT_FOUND) {
        	int totalSent = GetTotalSentBytes();
        	int totalReceived = GetTotalReceivedBytes();
        	if(sender != null) {
        		totalSent += sender.GetTotalSentBytes();
        		totalReceived += sender.GetTotalReceivedBytes();
        	}
        	if(logMINOR) Logger.Minor(this, "Remote SSK insert cost "+totalSent+ '/' +totalReceived+" bytes ("+code+ ')');
        	node.GetNodeStats().remoteSskInsertBytesSentAverage.Report(totalSent);
        	node.GetNodeStats().remoteSskInsertBytesReceivedAverage.Report(totalReceived);
        	if(code == SSKInsertSender.SUCCESS) {
        		// Can report both sides
        		node.GetNodeStats().successfulSskInsertBytesSentAverage.Report(totalSent);
        		node.GetNodeStats().successfulSskInsertBytesReceivedAverage.Report(totalReceived);
        	}
        }

    }

    private void Commit() {
		try {
			node.Store(block, node.ShouldStoreDeep(key, source, sender == null ? new PeerNode[0] : sender.GetRoutedTo()), collided, false, canWriteDatastore, false);
		} catch (KeyCollisionException e) {
			Logger.Normal(this, "Collision on "+this);
		}
	}

	private readonly object totalBytesSync = new object();
    private int totalBytesSent;
    private int totalBytesReceived;
    
	public virtual void SentBytes(int x) {
		lock (totalBytesSync) {
			totalBytesSent += x;
		}
		node.GetNodeStats().InsertSentBytes(true, x);
	}

	public virtual void ReceivedBytes(int x) {
		lock (totalBytesSync) {
			totalBytesReceived += x;
		}
		node.GetNodeStats().InsertReceivedBytes(true, x);
	}
	
	public virtual int GetTotalSentBytes() {
		return totalBytesSent;
	}
	
	public virtual int GetTotalReceivedBytes() {
		return totalBytesReceived;
	}

	public virtual void SentPayload(int x) {
		node.SentPayload(x);
		node.GetNodeStats().InsertSentBytes(true, -x);
	}

	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}
    
}
