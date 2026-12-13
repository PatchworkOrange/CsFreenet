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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using BinaryBlobAlreadyClosedException = Freenet.Client.Async.BinaryBlobWriter.BinaryBlobAlreadyClosedException;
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
 * A high level data request. Follows redirects, downloads splitfiles, etc. Similar to what you get from FCP,
 * and is used internally to implement FCP. Also used by fproxy, and plugins, and so on. The current state
 * of the request is stored in currentState. The ClientGetState's do most of the work. SingleFileFetcher for
 * example fetches a key, parses the metadata, and if necessary creates other states to e.g. fetch splitfiles.
 */
public class ClientGetter : BaseClientGetter, IWantsCooldownCallback, IFileGetCompletionCallback{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientGetter));


	/** Will be called when the request completes */
	internal IClientGetCallback clientCallback;
	/** The initial Freenet URI being fetched. */
	internal FreenetURI uri;
	/** Settings for the fetch - max size etc */
	internal FetchContext ctx;
	/** Checks for container loops. */
	internal ArchiveContext actx;
	/** The current state of the request. SingleFileFetcher when processing metadata for fetching a simple
	 * key, SplitFileFetcher when fetching a splitfile, etc. */
	private IClientGetState currentState;
	/** Has the request finished? */
	private bool finished;
	/** Number of times the fetch has been restarted because a container was out of date */
	private int archiveRestarts;
	/** If not null, Bucket to return the data in, otherwise we create one. If non-null, it is the
	 * responsibility of the callback to create and resume this bucket. */
	internal IBucket returnBucket;
	/** If not null, BucketWrapper to return a binary blob in */
	private readonly BinaryBlobWriter binaryBlobWriter;
	/** If true, someone else is responsible for this BlobWriter, usually its a shared one */
	private readonly bool dontFinalizeBlobWriter;
	/** The expected MIME type, if we know it. Should not change. */
	private string expectedMIME;
	/** The expected size of the file, if we know it. */
	private long expectedSize;
	/** If true, the metadata (mostly the expected size) shouldn't change further. */
	private bool finalizedMetadata;
	/** Callback to spy on the metadata at each stage of the request */
	private ISnoopMetadata snoopMeta;
	/** Callback to spy on the data at each stage of the request */
	private ISnoopBucket snoopBucket;
	private HashResult[] hashes;
	private readonly IBucket initialMetadata;
	/** If set, and filtering is enabled, the MIME type we filter with must
	 * be compatible with this extension. */
	internal string forceCompatibleExtension;
	private bool resumedFetcher;

	// Shorter constructors for convenience and backwards compatibility.

	public ClientGetter(IClientGetCallback client,
		    FreenetURI uri, FetchContext ctx, short priorityClass) : this(client, uri, ctx, priorityClass, null, null, null) {
	}

	public ClientGetter(IClientGetCallback client,
		    FreenetURI uri, FetchContext ctx, short priorityClass, IBucket returnBucket) : this(client, uri, ctx, priorityClass, returnBucket, null, null) {
	}

	public ClientGetter(IClientGetCallback client,
		    FreenetURI uri, FetchContext ctx, short priorityClass, IBucket returnBucket, BinaryBlobWriter binaryBlobWriter) : this(client, uri, ctx, priorityClass, returnBucket, binaryBlobWriter, null) {
	}

	public ClientGetter(IClientGetCallback client,
		    FreenetURI uri, FetchContext ctx, short priorityClass, IBucket returnBucket, BinaryBlobWriter binaryBlobWriter, IBucket initialMetadata) : this(client, uri, ctx, priorityClass, returnBucket, binaryBlobWriter, false, initialMetadata) {
	}

	public ClientGetter(IClientGetCallback client,
			FreenetURI uri, FetchContext ctx, short priorityClass, IBucket returnBucket, BinaryBlobWriter binaryBlobWriter, bool dontFinalizeBlobWriter, IBucket initialMetadata) : this(client, uri, ctx, priorityClass, returnBucket, binaryBlobWriter, dontFinalizeBlobWriter, initialMetadata, null) {
	}

	/**
	 * Fetch a key.
	 * @param client The callback we will call when it is completed.
	 * @param uri The URI to fetch.
	 * @param ctx The config settings for the fetch.
	 * @param priorityClass The priority at which to schedule the request.
	 * @param returnBucket The bucket to return the data in. Can be null. If not null, the ClientGetter must either
	 * write the data directly to the bucket, or copy it and free the original temporary bucket. Preferably the
	 * former, obviously!
	 * @param binaryBlobWriter If non-null, we will write all the keys accessed (or that could have been
	 * accessed in the case of redundant structures such as splitfiles) to this binary blob writer.
	 * @param dontFinalizeBlobWriter If true, the caller is responsible for BlobWriter finalization
	 */
	public ClientGetter(IClientGetCallback client,
			FreenetURI uri, FetchContext ctx, short priorityClass, IBucket returnBucket, BinaryBlobWriter binaryBlobWriter, bool dontFinalizeBlobWriter, IBucket initialMetadata, string forceCompatibleExtension) : base(priorityClass, client.GetRequestClient()) {
		this.clientCallback = client;
		this.returnBucket = returnBucket;
		this.uri = uri;
		this.ctx = ctx;
		this.finished = false;
		this.actx = new ArchiveContext(ctx.maxTempLength, ctx.maxArchiveLevels);
		this.binaryBlobWriter = binaryBlobWriter;
		this.dontFinalizeBlobWriter = dontFinalizeBlobWriter;
		this.initialMetadata = initialMetadata;
		archiveRestarts = 0;
		this.forceCompatibleExtension = forceCompatibleExtension;
	}

	/** Required because we implement {@link Serializable}. */
	protected internal ClientGetter() {
	    clientCallback = null;
	    ctx = null;
	    actx = null;
	    returnBucket = null;
	    binaryBlobWriter = null;
	    dontFinalizeBlobWriter = false;
	    initialMetadata = null;
	    forceCompatibleExtension = null;
	}

	public virtual void Start(ClientContext context) {
		Start(false, null, context);
	}

	/** Start the request.
	 * @param restart If true, restart a finished request.
	 * @param overrideURI If non-null, change the URI we are fetching (usually when restarting).
	 * @param context The client context, contains important mostly non-persistent global objects.
	 * @return True if we restarted, false if we didn't (but only in a few cases).
	 * @throws FetchException If we were unable to restart.
	 */
	public virtual bool Start(bool restart, FreenetURI overrideURI, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Starting "+this+" persistent="+Persistent()+" for "+uri);
		try {
			// FIXME synchronization is probably unnecessary.
			// But we DEFINITELY do not want to synchronize while calling currentState.schedule(),
			// which can call onSuccess and thereby almost anything.
			HashResult[] oldHashes = null;
			string overrideMIME = ctx.overrideMIME;
			lock (this) {
				if(restart)
					ClearCountersOnRestart();
				if(overrideURI != null) uri = overrideURI;
				if(finished) {
					if(!restart) return false;
					currentState = null;
					cancelled = false;
					finished = false;
				}
				if(!resumedFetcher) {
				    actx.Clear();
	                expectedMIME = null;
	                expectedSize = 0;
	                oldHashes = hashes;
	                hashes = null;
	                finalBlocksRequired = 0;
	                finalBlocksTotal = 0;
	                ResetBlocks();
				    currentState = SingleFileFetcher.Create(this, this,
				            uri, ctx, actx, ctx.maxNonSplitfileRetries, 0, false, -1, true,
				            true, context, realTimeFlag, initialMetadata != null);
				}
                if(overrideMIME != null)
                    expectedMIME = overrideMIME;
			}
			if(cancelled) Cancel();
			// schedule() may deactivate stuff, so store it now.
			if(currentState != null && !finished) {
				if(initialMetadata != null && currentState is SingleFileFetcher && !resumedFetcher) {
					((SingleFileFetcher)currentState).StartWithMetadata(initialMetadata, context);
				} else
					currentState.Schedule(context);
			}
			if(cancelled) Cancel();
		} catch (MalformedURLException e) {
			throw new FetchException(FetchExceptionMode.INVALID_URI, e);
		}
		return true;
	}

	protected override void ClearCountersOnRestart() {
		this.archiveRestarts = 0;
		this.expectedMIME = null;
		this.expectedSize = 0;
		this.finalBlocksRequired = 0;
		this.finalBlocksTotal = 0;
		base.ClearCountersOnRestart();
	}

	/**
	 * Called when the request succeeds.
	 * @param state The ClientGetState which retrieved the data.
	 */
	public override void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor> decompressors, IClientGetState state, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Succeeded from "+state+" on "+this);
		// Fetching the container is essentially a full success, we should update the latest known good.
		context.uskManager.CheckUSK(uri, Persistent(), false);
		try {
			if (binaryBlobWriter != null && !dontFinalizeBlobWriter) binaryBlobWriter.FinalizeBucket();
		} catch (IOException ioe) {
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to close binary blob stream: "+ioe), null, context);
			return;
		} catch (BinaryBlobAlreadyClosedException e) {
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to close binary blob stream, already closed: "+e, e), null, context);
			return;
		}
		string mimeType = clientMetadata == null ? null : clientMetadata.GetMIMEType();

		if(forceCompatibleExtension != null && ctx.filterData) {
		    if(mimeType == null) {
		        OnFailure(new FetchException(FetchExceptionMode.MIME_INCOMPATIBLE_WITH_EXTENSION, "No MIME type but need specific extension \""+forceCompatibleExtension+"\""), null, context);
		        return;
		    }
			try {
				CheckCompatibleExtension(mimeType);
			} catch (FetchException e) {
				OnFailure(e, null, context);
				return;
			}
		}

		lock (this) {
			finished = true;
			currentState = null;
			expectedMIME = mimeType;

		}
		// Rest of method does not need to be synchronized.
		// Variables will be updated on exit of method, and the only thing that is
		// set is the returnBucket and the result. Not locking not only prevents
		// nested locking resulting in deadlocks, it also prevents long locks due to
		// doing massive encrypted I/Os while holding a lock.

		PipedOutputStream dataOutput = new PipedOutputStream();
		PipedInputStream dataInput = new PipedInputStream();
		Stream output = null;

		DecompressorThreadManager decompressorManager = null;
		ClientGetWorkerThread worker = null;
		IBucket finalResult = null;
		FetchResult result = null;

        long maxLen = -1;
        lock (this) {
            if(expectedSize > 0) {
                maxLen = expectedSize;
            }
        }
        if(ctx.filterData && maxLen >= 0) {
            maxLen = expectedSize * 2 + 1024;
        }
        if(maxLen == -1) {
            maxLen = Math.Max(ctx.maxTempLength, ctx.maxOutputLength);
        }

		FetchException ex = null; // set on failure
		try {
			if(returnBucket == null) finalResult = context.GetBucketFactory(Persistent()).MakeBucket(maxLen);
			else finalResult = returnBucket;
			if(logMINOR) Logger.Minor(this, "Writing final data to "+finalResult+" return bucket is "+returnBucket);
			dataOutput .Connect(dataInput);
			result = new FetchResult(clientMetadata, finalResult);

			// Decompress
			if(decompressors != null) {
				if(logMINOR) Logger.Minor(this, "Decompressing...");
				decompressorManager =  new DecompressorThreadManager(dataInput, decompressors, maxLen);
				dataInput = decompressorManager.Execute();
			}

			output = finalResult.GetOutputStream();
			if(ctx.overrideMIME != null) mimeType = ctx.overrideMIME;
			worker = new ClientGetWorkerThread(new BufferedInputStream(dataInput), output, uri, mimeType, ctx.GetSchemeHostAndPort(), hashes, ctx.filterData, ctx.charset, ctx.prefetchHook, ctx.tagReplacer, context.linkFilterExceptionProvider);
			worker.Start();
			try {
				streamGenerator.WriteTo(dataOutput, context);
			} catch(IOException e) {
				//Check if the worker thread caught an exception
				worker.GetError();
				//If not, throw the original error
				throw e;
			}

			// An error will propagate backwards, so wait for the worker first.

			if(logMINOR) Logger.Minor(this, "Waiting for hashing, filtration, and writing to finish");
			worker.WaitFinished();

			if(decompressorManager != null) {
				if(logMINOR) Logger.Minor(this, "Waiting for decompression to finalize");
				decompressorManager.WaitFinished();
			}

			if(worker.GetClientMetadata() != null) {
				clientMetadata = worker.GetClientMetadata();
				result = new FetchResult(clientMetadata, finalResult);
			}
			// These must be updated for ClientGet.
			lock (this) {
			    this.expectedMIME = result.GetMimeType();
			    this.expectedSize = result.Size();
			}
		} catch(UnsafeContentTypeException e) {
			Logger.Normal(this, "Error filtering content: will not validate", e);
			ex = e.CreateFetchException(ctx.overrideMIME != null ? ctx.overrideMIME : expectedMIME, expectedSize);
			/*Not really the state's fault*/
		} catch(URISyntaxException e) {
			//Impossible
			Logger.Error(this, "URISyntaxException converting a FreenetURI to a URI!: "+e, e);
			ex = new FetchException(FetchExceptionMode.INTERNAL_ERROR, e);
			/*Not really the state's fault*/
		} catch(CompressionOutputSizeException e) {
			Logger.Error(this, "Caught "+e, e);
			ex = new FetchException(FetchExceptionMode.TOO_BIG, e);
		} catch (InsufficientDiskSpaceException e) {
		    ex = new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE);
		} catch(IOException e) {
			Logger.Error(this, "Caught "+e, e);
			ex = new FetchException(FetchExceptionMode.BUCKET_ERROR, e);
		} catch(FetchException e) {
			Logger.Error(this, "Caught "+e, e);
			ex = e;
		} catch(Exception t) {
			Logger.Error(this, "Caught "+t, t);
			ex = new FetchException(FetchExceptionMode.INTERNAL_ERROR, t);
		} finally {
			Closer.Close(dataInput);
			Closer.Close(dataOutput);
			Closer.Close(output);
		}
		if(ex != null) {
			OnFailure(ex, state, context, true);
			if(finalResult != null && finalResult != returnBucket) {
				finalResult.Free();
			}
			if(result != null) {
			IBucket data = result.AsBucket();
			data.Free();
			}
			return;
		}
		context.GetJobRunner(Persistent()).SetCheckpointASAP();
		clientCallback.OnSuccess(result, this);
	}

    public virtual void OnSuccess(FileInfo tempFile, long length, ClientMetadata metadata,
            IClientGetState state, ClientContext context) {
        context.uskManager.CheckUSK(uri, Persistent(), false);
        try {
            if (binaryBlobWriter != null && !dontFinalizeBlobWriter) binaryBlobWriter.FinalizeBucket();
        } catch (IOException ioe) {
            OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to close binary blob stream: "+ioe), null, context);
            return;
        } catch (BinaryBlobAlreadyClosedException e) {
            OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to close binary blob stream, already closed: "+e, e), null, context);
            return;
        }
        FileInfo completionFile = GetCompletionFile();
        // Assert(completionFile != null);
        // Assert(!ctx.filterData);
        Logger.Normal(this, "Succeeding via truncation from "+tempFile+" to "+completionFile);
        FetchException ex = null;
        FileStream raf = null;
        FetchResult result = null;
        try {
            raf = new FileStream(tempFile.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            if(raf.Length < length)
                throw new IOException("File is shorter than target length "+length);
            raf.SetLength(length);
            Stream @is = new BufferedInputStream(raf);
            // Check hashes...

            DecompressorThreadManager decompressorManager = null;
            ClientGetWorkerThread worker = null;

            worker = new ClientGetWorkerThread(@is, new NullOutputStream(), uri, null, ctx.GetSchemeHostAndPort(), hashes, false, null, ctx.prefetchHook, ctx.tagReplacer, context.linkFilterExceptionProvider);
            worker.Start();

            if(logMINOR) Logger.Minor(this, "Waiting for hashing, filtration, and writing to finish");
            worker.WaitFinished();

            @is.Close();
            @is = null;
            raf = null; // FD is closed.

            // We are still here so it worked.

            if(!FileUtil.MoveTo(tempFile.FullName, completionFile.FullName))
                throw new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to rename from temp file "+tempFile);

            // Success!

            lock (this) {
                finished = true;
                currentState = null;
                expectedMIME = metadata.GetMIMEType();
                expectedSize = length;
            }

            result = new FetchResult(metadata, returnBucket);

        } catch (IOException e) {
            Logger.Error(this, "Failed while completing via truncation: "+e, e);
            ex = new FetchException(FetchExceptionMode.BUCKET_ERROR, e);
        } catch (URISyntaxException e) {
            Logger.Error(this, "Impossible failure while completing via truncation: "+e, e);
            ex = new FetchException(FetchExceptionMode.INTERNAL_ERROR, e);
        } catch(FetchException e) {
            // Hashes failed.
            Logger.Error(this, "Caught "+e, e);
            ex = e;
        } catch (Exception e) {
            Logger.Error(this, "Failed while completing via truncation: "+e, e);
            ex = new FetchException(FetchExceptionMode.INTERNAL_ERROR, e);
        }
        if(ex != null) {
            OnFailure(ex, state, context, true);
            if(raf != null)
                try {
                    raf.Close();
                } catch (IOException e) {
                    // Ignore.
                }
            tempFile.JDelete();
        } else {
            context.GetJobRunner(Persistent()).SetCheckpointASAP();
            clientCallback.OnSuccess(result, this);
        }
    }

	/**
	 * Called when the request fails. Retrying will have already been attempted by the calling state, if
	 * appropriate; we have tried to get the data, and given up.
	 * @param e The reason for failure, in the form of a FetchException.
	 * @param state The failing state.
	 */
	public override void OnFailure(FetchException e, IClientGetState state, ClientContext context) {
		OnFailure(e, state, context, false);
	}

	/**
	 * Internal version. Adds one parameter.
	 * @param force If true, finished may already have been set. This is usually
	 * set when called from onSuccess after it has set finished = true.
	 */
	public virtual void OnFailure(FetchException e, IClientGetState state, ClientContext context, bool force) {
		if(logMINOR)
			Logger.Minor(this, "Failed from "+state+" : "+e+" on "+this, e);
		IClientGetState oldState = null;
		if(expectedSize > 0 && (e.expectedSize <= 0 || finalBlocksTotal != 0))
			e.expectedSize = expectedSize;

		context.GetJobRunner(Persistent()).SetCheckpointASAP();

		if(e.mode == FetchExceptionMode.TOO_BIG && ctx.filterData) {
			// Check for MIME type issues first. Because of the filtering behaviour the user needs to see these first.
			if(e.FinalizedSize()) {
				// Since the size is finalized, so must the MIME type be.
				string mime = e.GetExpectedMimeType();
				if(ctx.overrideMIME != null)
					mime = ctx.overrideMIME;
				if(mime != null && !mime.JIsEmpty()) {
					// Even if it's the default, it is set because we have the final size.
					UnsafeContentTypeException @unsafe = ContentFilter.CheckMIMEType(mime);
					if(@unsafe != null) {
						e = @unsafe.RecreateFetchException(e, mime);
					}
				}
			}
		}

		while(true) {
			if(e.mode == FetchExceptionMode.ARCHIVE_RESTART) {
				int ar;
				lock (this) {
					archiveRestarts++;
					ar = archiveRestarts;
				}
				if(logMINOR)
					Logger.Minor(this, "Archive restart on "+this+" ar="+ar);
				if(ar > ctx.maxArchiveRestarts)
					e = new FetchException(FetchExceptionMode.TOO_MANY_ARCHIVE_RESTARTS);
				else {
					try {
						Start(context);
					} catch (FetchException e1) {
						e = e1;
						continue;
					}
					return;
				}
			}
			bool alreadyFinished = false;
			lock (this) {
				if(finished && !force) {
					if(!cancelled)
						Logger.Error(this, "Already finished - not calling callbacks on "+this, new Exception("error"));
					alreadyFinished = true;
				}
				finished = true;
				oldState = currentState;
				currentState = null;
				string mime = e.GetExpectedMimeType();
				if(mime != null)
				    this.expectedMIME = mime;
			}
			if(!alreadyFinished) {
				try {
					if (binaryBlobWriter != null && !dontFinalizeBlobWriter) binaryBlobWriter.FinalizeBucket();
				} catch (IOException ioe) {
					// the request is already failed but fblob creation failed too
					// the invalid fblob must be told, more important then an valid but incomplete fblob (ADNF for example)
					if(e.mode != FetchExceptionMode.CANCELLED && !force)
						e = new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to close binary blob stream: "+ioe);
				} catch (BinaryBlobAlreadyClosedException ee) {
					if(e.mode != FetchExceptionMode.BUCKET_ERROR && e.mode != FetchExceptionMode.CANCELLED && !force)
						e = new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to close binary blob stream, already closed: "+ee, ee);
				}
			}
			if(e.errorCodes != null && e.errorCodes.IsOneCodeOnly())
				e = new FetchException(e.errorCodes.GetFirstCodeFetch());
			if(e.mode == FetchExceptionMode.DATA_NOT_FOUND && base.successfulBlocks > 0)
				e = new FetchException(e, FetchExceptionMode.ALL_DATA_NOT_FOUND);
			if(logMINOR) Logger.Minor(this, "onFailure("+e+", "+state+") on "+this+" for "+uri, e);
			FetchException e1_1 = e;
			if(!alreadyFinished)
				clientCallback.OnFailure(e1_1, this);
			return;
		}
	}

	/**
	 * Cancel the request. This must result in onFailure() being called in order to
	 * send the client a cancel FetchException, and to removeFrom() the state.
	 */
	public override void Cancel(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Cancelling "+this, new Exception("debug"));
		IClientGetState s;
		lock (this) {
			if(base.Cancel()) {
				if(logMINOR) Logger.Minor(this, "Already cancelled "+this);
				return;
			}
			s = currentState;
		}
		if(s != null) {
			if(logMINOR) Logger.Minor(this, "Cancelling "+s+" for "+this+" instance "+base.ToString());
			s.Cancel(context);
		} else {
			if(logMINOR) Logger.Minor(this, "Nothing to cancel");
		}
	}

	/** Has the fetch completed? */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsFinished() {
		return finished || cancelled;
	}

	/** What was the URI we were fetching? */
	public override FreenetURI GetURI() {
		return uri;
	}

	/**
	 * Notify clients listening to our ClientEventProducer of the current progress, in the form of a
	 * SplitfileProgressEvent.
	 */
	protected override void InnerNotifyClients(ClientContext context) {
	    SplitfileProgressEvent e;
	    lock (this) {
	        int total = this.totalBlocks;
	        int minSuccess = this.minSuccessBlocks;
	        bool finalized = blockSetFinalized;
	        if(this.finalBlocksRequired != 0) {
	            total = finalBlocksTotal;
	            minSuccess = finalBlocksRequired;
	            finalized = true;
	        }
	        e = new SplitfileProgressEvent(total,
	            this.successfulBlocks,
	            this.latestSuccess,
	            this.failedBlocks,
	            this.fatallyFailedBlocks,
	            this.latestFailure,
	            minSuccess,
	            0,
	            finalized);
	    }
	    // Already off-thread.
		ctx.eventProducer.ProduceEvent(e, context);
	}

	/**
	 * Notify clients that some part of the request has been sent to the network i.e. we have finished
	 * checking the datastore for at least some part of the request. Sent once only for any given request.
	 */
	protected override void InnerToNetwork(ClientContext context) {
	    context.GetJobRunner(Persistent()).QueueNormalOrDrop(new PersistentJob(context => {
                ctx.eventProducer.ProduceEvent(new SendingToNetworkEvent(), context);
                return false;
            }));
	}

	/**
	 * Called when no more blocks will be added to the total, and therefore we can confidently display a
	 * percentage for the overall progress. Will notify clients with a SplitfileProgressEvent.
	 */
	public override void OnBlockSetFinished(IClientGetState state, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Set finished", new Exception("debug"));
		BlockSetFinalized(context);
	}

	/**
	 * Called when the current state creates a new state and we switch to that. For example, a
	 * SingleFileFetcher might switch to a SplitFileFetcher. Sometimes this will be called with oldState
	 * not equal to our currentState; this means that a subsidiary request has changed state, so we
	 * ignore it.
	 */
	public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		lock (this) {
			if(currentState == oldState) {
				currentState = newState;
				if(logMINOR) Logger.Minor(this, "Transition: "+oldState+" -> "+newState+" on "+this+" persistent = "+Persistent()+" instance = "+base.ToString(), new Exception("debug"));
			} else {
				if(logMINOR) Logger.Minor(this, "Ignoring transition: "+oldState+" -> "+newState+" because current = "+currentState+" on "+this+" persistent = "+Persistent(), new Exception("debug"));
				return;
			}
		}
		if(Persistent())
		    context.jobRunner.SetCheckpointASAP();
	}

	/**
	 * Can the request be restarted?
	 */
	public virtual bool CanRestart() {
		if(currentState != null && !finished) {
			if(logMINOR) Logger.Minor(this, "Cannot restart because not finished for "+uri);
			return false;
		}
		return true;
	}

	/**
	 * Restart the request.
	 * @param redirect Use this URI instead of the old one.
	 * @param filterData
	 * @param context The database. We must be on the database thread! See ClientContext for convenience
	 * methods.
	 * @return True if we successfully restarted, false if we can't restart.
	 * @throws FetchException If something went wrong.
	 */
	public virtual bool Restart(FreenetURI redirect, bool filterData, ClientContext context) {
		ctx.filterData = filterData;
		return Start(true, redirect, context);
	}

	public string ToString() {
		return base.ToString();
	}

	// FIXME not persisting binary blob stuff - any stream won't survive shutdown...

	/**
	 * Add a block to the binary blob.
	 */
	protected internal virtual void AddKeyToBinaryBlob(IClientKeyBlock block, ClientContext context) {
		if(binaryBlobWriter == null) return;
		lock (this) {
		    if(finished) {
		        if(logMINOR) Logger.Minor(this, "Add key to binary blob for "+this+" but already finished");
		        return;
		    }
		}
		if(logMINOR)
			Logger.Minor(this, "Adding key "+block.GetClientKey().GetURI()+" to "+this, new Exception("debug"));
		try {
			binaryBlobWriter.AddKey(block, context);
		} catch (IOException e) {
			Logger.Error(this, "Failed to write key to binary blob stream: "+e, e);
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to write key to binary blob stream: "+e), null, context);
		} catch (BinaryBlobAlreadyClosedException e) {
			Logger.Error(this, "Failed to write key to binary blob stream (already closed??): "+e, e);
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, "Failed to write key to binary blob stream (already closed??): "+e), null, context);
		}
	}

	/** Are we collecting a binary blob? */
	protected internal virtual bool CollectingBinaryBlob() {
		return binaryBlobWriter != null;
	}

	/** Called when we know the MIME type of the final data
	 * @throws FetchException */
	public override void OnExpectedMIME(ClientMetadata clientMetadata, ClientContext context) {
		if(finalizedMetadata) return;
		string mime = null;
		if(!clientMetadata.IsTrivial())
			mime = clientMetadata.GetMIMEType();
		if(ctx.overrideMIME != null)
			mime = ctx.overrideMIME;
		if(mime == null || mime.JIsEmpty()) return;
        lock (this) {
            expectedMIME = mime;
        }
		if(ctx.filterData) {
			UnsafeContentTypeException e = ContentFilter.CheckMIMEType(mime);
			if(e != null) {
				throw e.CreateFetchException(mime, expectedSize);
			}
			if(forceCompatibleExtension != null)
				CheckCompatibleExtension(mime);
		}
		context.GetJobRunner(Persistent()).QueueNormalOrDrop(new PersistentJob(context => {
                string mime;
                lock (this) {
                    mime = expectedMIME;
                }
                ctx.eventProducer.ProduceEvent(new ExpectedMIMEEvent(mime), context);
                return false;
            }));
	}

	private void CheckCompatibleExtension(string mimeType) {
		FilterMIMEType type = ContentFilter.GetMIMEType(mimeType);
		if(type == null)
			// Not our problem, will be picked up elsewhere.
			return;
		if(!DefaultMIMETypes.IsValidExt(mimeType, forceCompatibleExtension))
			throw new FetchException(FetchExceptionMode.MIME_INCOMPATIBLE_WITH_EXTENSION);
	}

	/** Called when we have some idea of the length of the final data */
	public override void OnExpectedSize(long size, ClientContext context) {
		if(finalizedMetadata) return;
		if(finalBlocksRequired != 0) return;
		expectedSize = size;
		context.GetJobRunner(Persistent()).QueueNormalOrDrop(new PersistentJob(context => {
                ctx.eventProducer.ProduceEvent(new ExpectedFileSizeEvent(size), context);
                return false;
            }));
	}

	/** Called when we are fairly sure that the expected MIME and size won't change */
	public override void OnFinalizedMetadata() {
		finalizedMetadata = true;
	}

	/** Are we sure the expected MIME and size won't change? */
	public virtual bool FinalizedMetadata() {
		return finalizedMetadata;
	}

	/** @return The expected MIME type, if we know it. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string ExpectedMIME() {
	    return expectedMIME;
	}

	/** @return The expected size of the returned data, if we know it. Could change. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long ExpectedSize() {
	    return expectedSize;
	}

	/** @return The callback to be notified when we complete the request. */
	public virtual IClientGetCallback GetClientCallback() {
		return clientCallback;
	}

	/** Get the metadata snoop callback */
	public virtual ISnoopMetadata GetMetaSnoop() {
		return snoopMeta;
	}

	/** Set a callback to snoop on metadata during fetches. Call this before
	 * starting the request. */
	public virtual ISnoopMetadata SetMetaSnoop(ISnoopMetadata newSnoop) {
		ISnoopMetadata old = snoopMeta;
		snoopMeta = newSnoop;
		return old;
	}

	/** Get the intermediate data snoop callback */
	public virtual ISnoopBucket GetBucketSnoop() {
		return snoopBucket;
	}

	/** Set a callback to snoop on buckets (all intermediary data - metadata, containers) during fetches.
	 * Call this before starting the request. */
	public virtual ISnoopBucket SetBucketSnoop(ISnoopBucket newSnoop) {
		ISnoopBucket old = snoopBucket;
		snoopBucket = newSnoop;
		return old;
	}

	private int finalBlocksRequired;
	private int finalBlocksTotal;

	public override void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context) {
		if(finalBlocksRequired != 0 || finalBlocksTotal != 0) return;
		if(logMINOR) Logger.Minor(this, "New format metadata has top data: original size "+size+" (compressed "+compressed+") blocks "+blocksReq+" / "+blocksTotal);
		OnExpectedSize(size, context);
		this.finalBlocksRequired = this.minSuccessBlocks + blocksReq;
		this.finalBlocksTotal = this.totalBlocks + blocksTotal;
		NotifyClients(context);
	}

	public override void OnSplitfileCompatibilityMode(CompatibilityMode min,
	        CompatibilityMode max, byte[] customSplitfileKey,
	        bool dontCompress, bool bottomLayer, bool definitiveAnyway,
	        ClientContext context) {
	    context.GetJobRunner(Persistent()).QueueNormalOrDrop(new PersistentJob(context => {
                ctx.eventProducer.ProduceEvent(new SplitfileCompatibilityModeEvent(min, max, customSplitfileKey, dontCompress, bottomLayer || definitiveAnyway), context);
                return false;
            }));
	}

	public override void OnHashes(HashResult[] hashes, ClientContext context) {
		lock (this) {
			if(this.hashes != null) {
				if(!HashResult.StrictEquals(hashes, this.hashes))
					Logger.Error(this, "Two sets of hashes?!");
				return;
			}
			this.hashes = hashes;
		}
		HashResult[] clientHashes = hashes;
		if(Persistent()) clientHashes = HashResult.Copy(hashes);
		HashResult[] h = clientHashes;
		context.GetJobRunner(Persistent()).QueueNormalOrDrop(new PersistentJob(context => {
                ctx.eventProducer.ProduceEvent(new ExpectedHashesEvent(h), context);
                return false;
            }));
	}

	public virtual void EnterCooldown(IClientGetState state, long wakeupTime, ClientContext context) {
	    lock (this) {
	        if(state != currentState) return;
	    }
		if(wakeupTime == long.MaxValue) {
			// Ignore.
			// FIXME implement when implement clearCooldown().
			// It means everything that can be started has been started.
		} else {
		    // Already off-thread.
			ctx.eventProducer.ProduceEvent(new EnterFiniteCooldownEvent(wakeupTime), context);
		}
	}

	public virtual void ClearCooldown(IClientGetState state) {
		// Ignore for now. FIXME.
	}

	public virtual IBucket GetBlobBucket() {
		return binaryBlobWriter.GetFinalBucket();
	}

    public override byte[] GetClientDetail(ChecksumChecker checker) {
        if(clientCallback is IPersistentClientCallback) {
            return GetClientDetail((IPersistentClientCallback)clientCallback, checker);
        } else
            return new byte[0];
    }

    /** Called for a persistent request after startup.
     * @throws ResumeFailedException */
    protected override void InnerOnResume(ClientContext context) {
        base.InnerOnResume(context);
        if(currentState != null)
            try {
                currentState.OnResume(context);
            } catch (FetchException e) {
                currentState = null;
                Logger.Error(this, "Failed to resume: "+e, e);
                throw new ResumeFailedException(e);
            } catch (Exception e) {
                // Severe serialization problems, lost a class silently etc.
                Logger.Error(this, "Failed to resume: "+e, e);
                throw new ResumeFailedException(e);
            }
        // returnBucket is responsibility of the callback.
        NotifyClients(context);
    }

    protected override IClientBaseCallback GetCallback() {
        return clientCallback;
    }

    /** If the request is simple, e.g. a single, final splitfile fetch, then write enough
     * information to continue the request. Otherwise write a marker indicating that this is not
     * true, and return false. We don't need to write the expected MIME type, hashes etc, as the
     * caller will write them.
     * @throws IOException
     */
    public virtual bool WriteTrivialProgress(DataOutputStream dos) {
        if(!(this.binaryBlobWriter == null && this.snoopBucket == null && this.snoopMeta == null && initialMetadata == null)) {
            dos.WriteBoolean(false);
            return false;
        }
        IClientGetState state = null;
        lock (this) {
            state = currentState;
        }
        if(state == null || !(state is SplitFileFetcher)) {
            dos.WriteBoolean(false);
            return false;
        }
        SplitFileFetcher fetcher = (SplitFileFetcher) state;
        if(fetcher.cb != this) {
            dos.WriteBoolean(false);
            return false;
        }
        return ((SplitFileFetcher)state).WriteTrivialProgress(dos);
    }

    public virtual bool ResumeFromTrivialProgress(DataInputStream dis, ClientContext context) {
        if(dis.ReadBoolean()) {
            try {
                currentState = new SplitFileFetcher(this, dis, context);
                resumedFetcher = true;
                return true;
            } catch (Exception e) when (e is StorageFormatException || e is ResumeFailedException || e is IOException) {
                Logger.Error(this, "Failed to restore from splitfile, restarting: "+e, e);
                return false;
            }
        } else return false;
    }

    public virtual bool ResumedFetcher() {
        return resumedFetcher;
    }

    public override void OnShutdown(ClientContext context) {
        IClientGetState state;
        lock (this) {
            state = currentState;
        }
        if(state != null)
            state.OnShutdown(context);
    }

    public override bool IsCurrentState(IClientGetState state) {
        lock (this) {
            return currentState == state;
        }
    }

    public virtual FileInfo GetCompletionFile() {
        if(returnBucket == null) return null;
        if(!(returnBucket is FileBucket)) return null;
        // Just a plain FileBucket. Not a temporary, not delayed free, etc.
        return new FileInfo(((FileBucket)returnBucket).GetFile());
    }
}
