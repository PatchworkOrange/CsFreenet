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
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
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
/** A high level insert. */
public class ClientPutter : BaseClientPutter, IPutCompletionCallback {
    /** Callback for when the insert completes. */
	internal IClientPutCallback client;
	/** The data to insert. */
	internal IRandomAccessBucket data;
	/** The URI to insert it to. Can be CHK@. */
	internal FreenetURI targetURI;
	/** The ClientMetadata i.e. the MIME type and any other client-visible metadata. */
	internal ClientMetadata cm;
	/** Config settings for this insert - what kind of splitfile to use if needed etc. */
	internal InsertContext ctx;
	/** Target filename. If specified, we create manifest metadata so that the file can be accessed at
	 * [ final key ] / [ target filename ]. */
	internal string targetFilename;
	/** The current state of the insert. */
	private IClientPutState currentState;
	/** Whether the insert has finished. */
	private bool finished;
	/** Are we inserting metadata? */
	private readonly bool isMetadata;
	private bool startedStarting;
	/** Are we inserting a binary blob? */
	private readonly bool binaryBlob;
	/** The final URI for the data. */
	private FreenetURI uri;
	private readonly byte[] overrideSplitfileCrypto;
	/** Random or overridden splitfile cryptokey. Valid after start(). */
	private byte[] cryptoKey;
	/** When positive, means we will return metadata rather than a URI, once the
	 * metadata is under this length. If it is too short it is still possible to
	 * return a URI, but we won't return both. */
	private readonly long metadataThreshold;
	private bool gotFinalMetadata;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientPutter));


	/**
	 * @param client The object to call back when we complete, or don't.
	 * @param data The data to insert. This will be freed when the insert has completed, whether 
	 * it succeeds or not, so wrap it in a @link freenet.support.io.NoFreeBucket if you don't want 
	 * it to be freed.
	 * @param targetURI
	 * @param cm
	 * @param ctx
	 * @param priorityClass
	 * @param isMetadata
	 * @param targetFilename If set, create a one-file manifest containing this filename pointing to this file.
	 * @param binaryBlob
	 * @param context The client object for purposes of round-robin client balancing.
	 * @param overrideSplitfileCrypto
	 * @param metadataThreshold
	 */
	public ClientPutter(IClientPutCallback client, IRandomAccessBucket data, FreenetURI targetURI, ClientMetadata cm, InsertContext ctx,
			short priorityClass,
			bool isMetadata, string targetFilename, bool binaryBlob, ClientContext context, byte[] overrideSplitfileCrypto,
			long metadataThreshold) : base(priorityClass, client.GetRequestClient()) {
		this.cm = cm;
		this.isMetadata = isMetadata;
		this.client = client;
		this.data = data;
		this.targetURI = targetURI;
		this.ctx = ctx;
		this.finished = false;
		this.cancelled = false;
		this.targetFilename = targetFilename;
		this.binaryBlob = binaryBlob;
		this.overrideSplitfileCrypto = overrideSplitfileCrypto;
		this.metadataThreshold = metadataThreshold;
	}

	/** Start the insert.
	 * @param earlyEncode If true, try to find the final URI as quickly as possible, and insert the upper
	 * layers as soon as we can, rather than waiting for the lower layers. The default behaviour is safer,
	 * because an attacker can usually only identify the datastream once he has the top block, or once you
	 * have announced the key.
	 * @param context Contains some useful transient fields such as the schedulers.
	 * @throws InsertException If the insert cannot be started for some reason.
	 */
	public virtual void Start(ClientContext context) {
		Start(false, context);
	}

	/** Start the insert.
	 * @param restart If true, restart the insert even though it has completed before.
	 * @param context Contains some useful transient fields such as the schedulers.
	 * @throws InsertException If the insert cannot be started for some reason.
	 */
	public virtual bool Start(bool restart, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Starting "+this+" for "+targetURI);
		byte cryptoAlgorithm;
		CompatibilityMode mode = ctx.GetCompatibilityMode();
		if(!(mode == CompatibilityMode.COMPAT_CURRENT || mode.Ordinal() >= CompatibilityMode.COMPAT_1416.Ordinal()))
			cryptoAlgorithm = Key.ALGO_AES_PCFB_256_SHA256;
		else
			cryptoAlgorithm = Key.ALGO_AES_CTR_256_SHA256;
		try {
			this.targetURI.CheckInsertURI();
			// If the top level key is an SSK, all CHK blocks and particularly splitfiles below it should have
			// randomised keys. This substantially improves security by making it impossible to identify blocks
			// even if you know the content. In the user interface, we will offer the option of inserting as a
			// random SSK to take advantage of this.
			bool randomiseSplitfileKeys = RandomiseSplitfileKeys(targetURI, ctx, Persistent());

			if(data == null)
				throw new InsertException(InsertExceptionMode.BUCKET_ERROR, "No data to insert", null);

			bool cancel = false;
			lock (this) {
				if(restart) {
					ClearCountersOnRestart();
					if(currentState != null && !finished) {
						if(logMINOR) Logger.Minor(this, "Can't restart, not finished and currentState != null : "+currentState);
						return false;
					}
					if(finished)
					    startedStarting = false;
					finished = false;
				}
				if(startedStarting) {
					if(logMINOR) Logger.Minor(this, "Can't "+(restart?"restart":"start")+" : startedStarting = true");
					return false;
				}
				startedStarting = true;
				if(currentState != null) {
					if(logMINOR) Logger.Minor(this, "Can't "+(restart?"restart":"start")+" : currentState != null : "+currentState);
					return false;
				}
				cancel = this.cancelled;
				cryptoKey = null;
				if(overrideSplitfileCrypto != null) {
					cryptoKey = overrideSplitfileCrypto;
					if (cryptoKey.Length != 32)
						throw new InsertException(InsertExceptionMode.INVALID_URI, "overrideSplitfileCryptoKey must be of length 32", null);
				} else if(randomiseSplitfileKeys) {
					cryptoKey = new byte[32];
					context.random.NextBytes(cryptoKey);
				}
				if(!cancel) {
					if(!binaryBlob) {
						ClientMetadata meta = cm;
						if(meta != null) meta = Persistent() ? meta.Clone() : meta;
						currentState =
							new SingleFileInserter(this, this, new InsertBlock(data, meta, targetURI), isMetadata, ctx, realTimeFlag, 
									false, false, null, null, false, targetFilename, false, Persistent(), 0, 0, null, cryptoAlgorithm, cryptoKey, metadataThreshold);
					} else
						currentState =
							new BinaryBlobInserter(data, this, GetClient(), false, priorityClass, ctx, context);
				}
			}
			if(cancel) {
				OnFailure(new InsertException(InsertExceptionMode.CANCELLED), null, context);
				return false;
			}
			lock (this) {
				cancel = cancelled;
			}
			if(cancel) {
				OnFailure(new InsertException(InsertExceptionMode.CANCELLED), null, context);
				return false;
			}
			if(logMINOR)
				Logger.Minor(this, "Starting insert: "+currentState);
			if(currentState is SingleFileInserter)
				((SingleFileInserter)currentState).Start(context);
			else
				currentState.Schedule(context);
			lock (this) {
				cancel = cancelled;
			}
			if(cancel) {
				OnFailure(new InsertException(InsertExceptionMode.CANCELLED), null, context);
				return false;
			}
		} catch (InsertException e) {
			Logger.Error(this, "Failed to start insert: "+e, e);
			lock (this) {
				finished = true;
				currentState = null;
			}
			// notify the client that the insert could not even be started
			if (this.client!=null) {
				this.client.OnFailure(e, this);
			}
		} catch (IOException e) {
			Logger.Error(this, "Failed to start insert: "+e, e);
			lock (this) {
				finished = true;
				currentState = null;
			}
			// notify the client that the insert could not even be started
			if (this.client!=null) {
				this.client.OnFailure(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null), this);
			}
		} catch (BinaryBlobFormatException e) {
			Logger.Error(this, "Failed to start insert: "+e, e);
			lock (this) {
				finished = true;
				currentState = null;
			}
			// notify the client that the insert could not even be started
			if (this.client!=null) {
				this.client.OnFailure(new InsertException(InsertExceptionMode.BINARY_BLOB_FORMAT_ERROR, e, null), this);
			}
		}
		if(logMINOR)
			Logger.Minor(this, "Started "+this);
		return true;
	}

	public static bool RandomiseSplitfileKeys(FreenetURI targetURI, InsertContext ctx, bool persistent) {
		// If the top level key is an SSK, all CHK blocks and particularly splitfiles below it should have
		// randomised keys. This substantially improves security by making it impossible to identify blocks
		// even if you know the content. In the user interface, we will offer the option of inserting as a
		// random SSK to take advantage of this.
		bool randomiseSplitfileKeys = targetURI.IsSSK() || targetURI.IsKSK() || targetURI.IsUSK();
		if(randomiseSplitfileKeys) {
			CompatibilityMode cmode = ctx.GetCompatibilityMode();
			if(!(cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal()))
				randomiseSplitfileKeys = false;
		}
		return randomiseSplitfileKeys;
	}

	/** Called when the insert succeeds. */
	public virtual void OnSuccess(IClientPutState state, ClientContext context) {
		lock (this) {
			finished = true;
			currentState = null;
		}
		if(base.failedBlocks > 0 || base.fatallyFailedBlocks > 0 || base.successfulBlocks < base.totalBlocks) {
			// USK auxiliary inserts are allowed to fail.
			// If only generating the key, splitfile may not have reported the blocks as inserted.
			if (!uri.IsUSK() && !ctx.getCHKOnly)
				Logger.Error(this, "Failed blocks: "+failedBlocks+", Fatally failed blocks: "+fatallyFailedBlocks+
						", Successful blocks: "+successfulBlocks+", Total blocks: "+totalBlocks+" but success?! on "+this+" from "+state,
						new Exception("debug"));
		}
		client.OnSuccess(this);
	}

	/** Called when the insert fails. */
	public virtual void OnFailure(InsertException e, IClientPutState state, ClientContext context) {
		if(logMINOR) Logger.Minor(this, "onFailure() for "+this+" : "+state+" : "+e, e);
		lock (this) {
			finished = true;
			currentState = null;
		}
		client.OnFailure(e, this);
	}

	/** Called when we know the final URI of the insert. */
	public virtual void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
		FreenetURI u;
		lock (this) {
		    u = key.GetURI(); 
			if(gotFinalMetadata) {
				Logger.Error(this, "Generated URI *and* sent final metadata??? on "+this+" from "+state);
			}
			if(targetFilename != null)
				u = u.PushMetaString(targetFilename);
			if(this.uri != null) {
			    if(!this.uri.JEquals(u)) {
			        Logger.Error(this, "onEncode() called twice with different URIs: "+this.uri+" -> "+u+" for "+this, new Exception("error"));
			    }
			    return;
			}
            this.uri = u;
		}
		client.OnGeneratedURI(u, this);
	}
	
	/** Called when metadataThreshold was specified and metadata is being returned
	 * instead of a URI. */
	public virtual void OnMetadata(IBucket finalMetadata, IClientPutState state, ClientContext context) {
		bool freeIt = false;
		lock (this) {
			if(uri != null) {
				Logger.Error(this, "Generated URI *and* sent final metadata??? on "+this+" from "+state);
			}
			if(gotFinalMetadata) {
				Logger.Error(this, "onMetadata called twice - already sent metadata to client for "+this);
				freeIt = true;
			} else {
				gotFinalMetadata = true;
			}
		}
		if(freeIt) {
			finalMetadata.Free();
			return;
		}
		client.OnGeneratedMetadata(finalMetadata, this);
	}

	/** Cancel the insert. Will call onFailure() if it is not already cancelled, so the callback will
	 * normally be called. */
	public override void Cancel(ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Cancelling "+this, new Exception("debug"));
		IClientPutState oldState = null;
		lock (this) {
			if(cancelled) return;
			if(finished) return;
			base.Cancel();
			oldState = currentState;
		}
		if(oldState != null) oldState.Cancel(context);
		OnFailure(new InsertException(InsertExceptionMode.CANCELLED), null, context);
	}

	/** Has the insert completed already? */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsFinished() {
		return finished || cancelled;
	}
	
	/**
	 * @return The data {@link Bucket} which is used by this ClientPutter.
	 */
	public virtual IBucket GetData() {
		return data;
	}
	
	/**
	 * Get the target URI with which this insert was started.
	 */
	public virtual FreenetURI GetTargetURI() {
		return targetURI;
	}

	/** Get the final URI to the inserted data */
	public override FreenetURI GetURI() {
		return uri;
	}

	/**
	 * Get used splitfile cryptokey. Valid only after start().
	 */
	public virtual byte[] GetSplitfileCryptoKey() {
		return cryptoKey;
	}

	/** Called when a ClientPutState transitions to a new state. If this is the current state, then we update
	 * it, but it might also be a subsidiary state, in which case we ignore it. */
	public override void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context) {
		if(newState == null) throw new NullReferenceException();

		lock (this) {
			if (currentState == oldState) {
				currentState = newState;
				return;
			}
		}
		if(Persistent())
		    context.jobRunner.SetCheckpointASAP();
		Logger.Normal(this, "onTransition: cur=" + currentState + ", old=" + oldState + ", new=" + newState);
	}

	/** Called when we have generated metadata for the insert. This should not happen, because we should
	 * insert the metadata! */
	public virtual void OnMetadata(Metadata m, IClientPutState state, ClientContext context) {
		Logger.Error(this, "Got metadata on "+this+" from "+state+" (this means the metadata won't be inserted)");
	}

	/** The number of blocks that will be needed to fetch the data. We put this in the top block metadata. */
	protected internal int minSuccessFetchBlocks;
	
	public override int GetMinSuccessFetchBlocks() {
		return minSuccessFetchBlocks;
	}
	
	public virtual void AddBlock() {
		lock (this) {
			minSuccessFetchBlocks++;
		}
		base.AddBlock();
	}
	
	public virtual void AddBlocks(int num) {
		lock (this) {
			minSuccessFetchBlocks+=num;
		}
		base.AddBlocks(num);
	}
	
	/** Add one or more blocks to the number of requires blocks, and don't notify the clients. */
	public virtual void AddMustSucceedBlocks(int blocks) {
		lock (this) {
			minSuccessFetchBlocks += blocks;
		}
		base.AddMustSucceedBlocks(blocks);
	}

	/** Add one or more blocks to the number of requires blocks, and don't notify the clients. 
	 * These blocks are added to the minSuccessFetchBlocks for the insert, but not to the counter for what
	 * the requestor must fetch. */
	public virtual void AddRedundantBlocksInsert(int blocks) {
		base.AddMustSucceedBlocks(blocks);
	}
	
	protected override void ClearCountersOnRestart() {
		minSuccessFetchBlocks = 0;
		base.ClearCountersOnRestart();
	}

	protected override void InnerNotifyClients(ClientContext context) {
	    SplitfileProgressEvent e;
	    lock (this) {
	        e = new SplitfileProgressEvent(
	            this.totalBlocks,
	            this.successfulBlocks,
	            this.latestSuccess,
	            this.failedBlocks,
	            this.fatallyFailedBlocks,
	            this.latestFailure,
	            this.minSuccessBlocks,
	            this.minSuccessFetchBlocks,
	            this.blockSetFinalized);
	    }
		ctx.eventProducer.ProduceEvent(e, context);
	}

	/** Notify listening clients that an insert has been sent to the network. */
	protected override void InnerToNetwork(ClientContext context) {
		ctx.eventProducer.ProduceEvent(new SendingToNetworkEvent(), context);
	}

	/** Called when we know exactly how many blocks will be needed. */
	public virtual void OnBlockSetFinished(IClientPutState state, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Set finished", new Exception("debug"));
		BlockSetFinalized(context);
	}

	/** Called (sometimes) when enough of the data has been inserted that the file can now be fetched. Not
	 * very useful unless earlyEncode was enabled. */
	public virtual void OnFetchable(IClientPutState state) {
		client.OnFetchable(this);
	}

	/** Can we restart the insert? */
	public virtual bool CanRestart() {
		if(currentState != null && !finished) {
			Logger.Minor(this, "Cannot restart because not finished for "+uri);
			return false;
		}
		if(data == null) return false;
		return true;
	}

	/** Restart the insert.
	 * @return True if the insert restarted successfully.
	 * @throws InsertException If the insert could not be restarted for some reason.
	 * */
	public virtual bool Restart(ClientContext context) {
		return Start(true, context);
	}

	public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		// Ignore, at the moment
	    // This exists here because e.g. USKInserter does requests as well as inserts.
	    // FIXME I'm not sure that's a good enough reason though! Get rid ...
	}

	public override void Dump() {
		Console.WriteLine("URI: "+uri);
		Console.WriteLine("Client: "+client);
		Console.WriteLine("Finished: "+finished);
		Console.WriteLine("Data: "+data);
	}
	
    public override byte[] GetClientDetail(ChecksumChecker checker) {
        if(client is IPersistentClientCallback) {
            return GetClientDetail((IPersistentClientCallback)client, checker);
        } else
            return new byte[0];
    }

    protected override void InnerOnResume(ClientContext context) {
        base.InnerOnResume(context);
        if(currentState != null) {
            try {
                currentState.OnResume(context);
            } catch (InsertException e) {
                this.OnFailure(e, null, context);
                return;
            }
        }
        if(data != null)
            data.OnResume(context);
        NotifyClients(context);
    }

    protected override IClientBaseCallback GetCallback() {
        return client;
    }
    
    public override void OnShutdown(ClientContext context) {
        IClientPutState state;
        lock (this) {
            state = currentState;
        }
        if(state != null)
            state.OnShutdown(context);
    }
}
