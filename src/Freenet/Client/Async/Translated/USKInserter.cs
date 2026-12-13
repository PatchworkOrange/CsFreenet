using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Insert a USK. The algorithm is simply to do a thorough search for the latest edition, and insert at the
 * following slot. Thereafter, if we get a collision, increment our slot; if we get more than 5 consecutive
 * collisions, search for the latest slot again.
 */
public class USKInserter : IClientPutState, IUSKFetcherCallback, IPutCompletionCallback{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKInserter));

	
	// Stuff to be passed on to the SingleBlockInserter
	internal BaseClientPutter parent;
	internal IBucket data;
	internal short compressionCodec;
	internal InsertContext ctx;
	internal IPutCompletionCallback cb;
	internal bool isMetadata;
	internal int sourceLength;
	internal int token;
	public readonly object tokenObject;
	internal bool persistent;
	internal bool realTimeFlag;
	
	internal InsertableUSK privUSK;
	internal USK pubUSK;
	/** Scanning for latest slot */
	private USKFetcherTag fetcher;
	/** Insert the actual SSK */
	private SingleBlockInserter sbi;
	private long edition;
	/** Number of collisions while trying to insert so far */
	private int consecutiveCollisions;
	private bool finished;
	/** After attempting inserts on this many slots, go back to the Fetcher */
	private const long MAX_TRIED_SLOTS = 10;
	private bool freeData;
	internal int hashCode;
	private readonly int extraInserts;
	internal byte cryptoAlgorithm;
	internal byte[] forceCryptoKey;
	
	public virtual void Schedule(ClientContext context) {
		// Caller calls schedule()
		// schedule() calls scheduleFetcher()
		// scheduleFetcher() creates a Fetcher (set up to tell us about author-errors as well as valid inserts)
		// (and starts it)
		// when this completes, onFoundEdition() calls scheduleInsert()
		// scheduleInsert() starts a SingleBlockInserter
		// if that succeeds, we complete
		// if that fails, we increment our index and try again (in the callback)
		// if that continues to fail 5 times, we go back to scheduleFetcher()
		ScheduleFetcher(context);
	}

	/**
	 * Schedule a Fetcher to find us the latest inserted key of the USK.
	 * The Fetcher must be insert-mode, in other words, it must know that we want the latest edition,
	 * including author errors and so on.
	 */
	private void ScheduleFetcher(ClientContext context) {
		lock (this) {
			if(logMINOR)
				Logger.Minor(this, "scheduling fetcher for "+pubUSK.GetURI());
			if(finished) return;
			fetcher = context.uskManager.GetFetcherForInsertDontSchedule(persistent ? pubUSK.Copy() : pubUSK, parent.priorityClass, this, parent.GetClient(), context, persistent, ctx.ignoreUSKDatehints);
			if(logMINOR)
				Logger.Minor(this, "scheduled: "+fetcher);
		}
		fetcher.Schedule(context);
	}

	public virtual void OnFoundEdition(long l, USK key, ClientContext context, bool lastContentWasMetadata, short codec, byte[] hisData, bool newKnownGood, bool newSlotToo) {
		bool alreadyInserted = false;
		lock (this) {
			edition = Math.Max(l, edition);
			consecutiveCollisions = 0;
			if((lastContentWasMetadata == isMetadata) && hisData != null
					&& (codec == compressionCodec)) {
				try {
					byte[] myData = BucketTools.ToByteArray(data);
					if(JavaArrays.Equals(myData, hisData)) {
						// Success
						alreadyInserted = true;
						finished = true;
						sbi = null;
					}
				} catch (IOException e) {
					Logger.Error(this, "Could not decode: "+e, e);
				}
			}
			if(persistent) {
				fetcher = null;
			}
		}
		if(alreadyInserted) {
			// Success!
			parent.CompletedBlock(true, context);
			cb.OnEncode(pubUSK.Copy(edition), this, context);
			InsertSucceeded(context, l);
			if(freeData) {
				data.Free();
			}
		} else {
			ScheduleInsert(context);
		}
	}

	private void InsertSucceeded(ClientContext context, long edition) {
		if(ctx.ignoreUSKDatehints) {
			if(logMINOR) Logger.Minor(this, "Inserted to edition "+edition);
			cb.OnSuccess(this, context);
			return;
		}
		if(logMINOR) Logger.Minor(this, "Inserted to edition "+edition+" - inserting USK date hints...");
		USKDateHint hint = USKDateHint.Now();
		MultiPutCompletionCallback m = new MultiPutCompletionCallback(cb, parent, tokenObject, persistent, true);
		byte[] hintData = hint.GetData(edition).JGetBytesUtf8();
		FreenetURI[] hintURIs = hint.GetInsertURIs(privUSK);
		bool added = false;
		foreach (FreenetURI uri in hintURIs) {
			try {
				IBucket bucket = BucketTools.MakeImmutableBucket(context.GetBucketFactory(persistent), hintData);
				SingleBlockInserter sb = 
					new SingleBlockInserter(parent, bucket, (short) -1, uri,
							ctx, realTimeFlag, m, false, sourceLength, token, true, true /* we don't use it */, null, context, persistent, true, extraInserts, cryptoAlgorithm, forceCryptoKey);
				Logger.Normal(this, "Inserting "+uri+" with "+sb+" for insert of "+pubUSK);
				m.JAdd(sb);
				sb.Schedule(context);
				added = true;
			} catch (IOException e) {
				Logger.Error(this, "Unable to insert USK date hints due to disk I/O error: "+e, e);
				if(!added) {
					cb.OnFailure(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, pubUSK.GetSSK(edition).GetURI()), this, context);
					return;
				} // Else try to insert the other hints.
			} catch (InsertException e) {
				Logger.Error(this, "Unable to insert USK date hints due to error: "+e, e);
				if(!added) {
					cb.OnFailure(e, this, context);
					return;
				} // Else try to insert the other hints.
			}
		}
		cb.OnTransition(this, m, context);
		m.Arm(context);
	}

	private void ScheduleInsert(ClientContext context) {
		long edNo = Math.Max(edition, context.uskManager.LookupLatestSlot(pubUSK)+1);
		lock (this) {
			if(finished) return;
			edition = edNo;
			if(logMINOR)
				Logger.Minor(this, "scheduling insert for "+pubUSK.GetURI()+ ' ' +edition);
			sbi = new SingleBlockInserter(parent, data, compressionCodec, privUSK.GetInsertableSSK(edition).GetInsertURI(),
					ctx, realTimeFlag, this, isMetadata, sourceLength, token, false, true /* we don't use it */, tokenObject, context, persistent, false, extraInserts, cryptoAlgorithm, forceCryptoKey);
		}
		try {
			sbi.Schedule(context);
		} catch (InsertException e) {
			lock (this) {
				finished = true;
			}
			if(freeData) {
				data.Free();
				lock (this) {
					data = null;
				}
			}
			cb.OnFailure(e, this, context);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnSuccess(IClientPutState state, ClientContext context) {
		USK newEdition = pubUSK.Copy(edition);
		finished = true;
		sbi = null;
		FreenetURI targetURI = pubUSK.GetSSK(edition).GetURI();
		FreenetURI realURI = ((SingleBlockInserter)state).GetURI(context);
		if(!targetURI.JEquals(realURI))
			Logger.Error(this, "URI should be "+targetURI+" actually is "+realURI);
		else {
			if(logMINOR)
				Logger.Minor(this, "URI should be "+targetURI+" actually is "+realURI);
			context.uskManager.UpdateKnownGood(pubUSK, edition, context);
		}
		if(freeData) {
			data.Free();
			data = null;
		}
		cb.OnEncode(newEdition, this, context);
		InsertSucceeded(context, edition);
		// FINISHED!!!! Yay!!!
	}

	public virtual void OnFailure(InsertException e, IClientPutState state, ClientContext context) {
		lock (this) {
			sbi = null;
			if(e.GetMode() == InsertExceptionMode.COLLISION) {
				// Try the next slot
				edition++;
				consecutiveCollisions++;
				if(consecutiveCollisions > MAX_TRIED_SLOTS)
					ScheduleFetcher(context);
				else
					ScheduleInsert(context);
			} else {
				IBucket d = null;
				lock (this) {
					finished = true;
					if(freeData) {
						d = data;
						data = null;
					}
				}
				if(freeData) {
					d.Free();
				}
				cb.OnFailure(e, state, context);
			}
		}
	}

	public int GetHashCode() {
		return hashCode;
	}
	
	public USKInserter(BaseClientPutter parent, IBucket data, short compressionCodec, FreenetURI uri, 
			InsertContext ctx, IPutCompletionCallback cb, bool isMetadata, int sourceLength, int token, 
			bool addToParent, object tokenObject, ClientContext context, bool freeData, bool persistent, bool realTimeFlag, int extraInserts, byte cryptoAlgorithm, byte[] forceCryptoKey) {
		this.hashCode = base.GetHashCode();
		this.tokenObject = tokenObject;
		this.persistent = persistent;
		this.parent = parent;
		this.data = data;
		this.compressionCodec = compressionCodec;
		this.ctx = ctx;
		this.cb = cb;
		this.isMetadata = isMetadata;
		this.sourceLength = sourceLength;
		this.token = token;
		if(addToParent) {
			parent.AddMustSucceedBlocks(1);
			parent.NotifyClients(context);
		}
		privUSK = InsertableUSK.CreateInsertable(uri, persistent);
		pubUSK = privUSK.GetUSK();
		edition = pubUSK.suggestedEdition;
		this.freeData = freeData;
		this.extraInserts = extraInserts;
		this.cryptoAlgorithm = cryptoAlgorithm;
		this.forceCryptoKey = forceCryptoKey;
		this.realTimeFlag = realTimeFlag;
	}
	
	protected internal USKInserter() {
	    // For serialization.
	    this.hashCode = 0;
	    this.tokenObject = null;
	    this.persistent = false;
	    this.parent = null;
	    this.data = null;
	    this.compressionCodec = 0;
	    this.ctx = null;
	    this.cb = null;
	    this.isMetadata = false;
	    this.sourceLength = 0;
	    this.token = 0;
	    this.privUSK = null;
	    this.pubUSK = null;
	    this.edition = 0;
	    this.freeData = false;
	    this.extraInserts = 0;
	    this.cryptoAlgorithm = 0;
	    this.forceCryptoKey = null;
	    this.realTimeFlag = false;
	}

	public virtual BaseClientPutter GetParent() {
		return parent;
	}

	public virtual void Cancel(ClientContext context) {
		USKFetcherTag tag;
		lock (this) {
			if(finished) return;
			finished = true;
			tag = fetcher;
			fetcher = null;
		}
		if(tag != null) {
			tag.Cancel(context);
		}
		if(sbi != null) {
			sbi.Cancel(context); // will call onFailure, which will removeFrom()
		}
		if(freeData) {
			if(data == null) {
				Logger.Error(this, "data == null in cancel() on "+this, new Exception("error"));
			} else {
				data.Free();
				lock (this) {
					data = null;
				}
			}
		}
		cb.OnFailure(new InsertException(InsertExceptionMode.CANCELLED), this, context);
	}

	public virtual void OnFailure(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Fetcher failed to find the given edition or any later edition on "+this);
		ScheduleInsert(context);
	}

	public virtual void OnCancelled(ClientContext context) {
		lock (this) {
		    fetcher = null;
			if(finished) return;
		}
		Logger.Error(this, "Unexpected onCancelled()", new Exception("error"));
		Cancel(context);
	}

	public virtual void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
		// Ignore
	}

	public virtual void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context) {
		// Shouldn't happen
		Logger.Error(this, "Got onTransition("+oldState+ ',' +newState+ ')');
	}

	public virtual void OnMetadata(Metadata m, IClientPutState state, ClientContext context) {
		// Shouldn't happen
		Logger.Error(this, "Got onMetadata("+m+ ',' +state+ ')');
	}

	public virtual void OnBlockSetFinished(IClientPutState state, ClientContext context) {
		// Ignore
	}

	public virtual object GetToken() {
		return tokenObject;
	}

	public virtual void OnFetchable(IClientPutState state) {
		// Ignore
	}

	public virtual short GetPollingPriorityNormal() {
		return parent.GetPriorityClass();
	}

	public virtual short GetPollingPriorityProgress() {
		return parent.GetPriorityClass();
	}

	public virtual void OnMetadata(IBucket meta, IClientPutState state, ClientContext context) {
		Logger.Error(this, "onMetadata on "+this+" from "+state, new Exception("error"));
		meta.Free();
	}
	
	private bool resumed = false;

    public virtual void OnResume(ClientContext context) {
        if(resumed) return;
        resumed = true;
        if(data != null) data.OnResume(context);
        if(cb != null && cb != parent) cb.OnResume(context);
        if(fetcher != null) fetcher.OnResume(context);
        if(sbi != null) sbi.OnResume(context);
    }

    public virtual void OnShutdown(ClientContext context) {
        SingleBlockInserter sbi;
        lock (this) {
            sbi = this.sbi;
        }
        if(sbi != null) sbi.OnShutdown(context);
    }

}
