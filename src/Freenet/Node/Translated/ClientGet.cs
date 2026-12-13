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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using RequestType = Freenet.Clients.Fcp.RequestIdentifier.RequestType;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A simple client fetch. This can of course fetch arbitrarily large
 * files, including splitfiles, redirects, etc.
 */
public partial class ClientGet : ClientRequest, IClientGetCallback, IClientEventListener, IPersistentClientCallback {
    /** Fetch context. Never passed in: always created new by the ClientGet. Therefore, we
	 * can safely delete it in requestWasRemoved(). */
	private readonly FetchContext fctx;
	private readonly ClientGetter getter;
	private readonly ReturnType returnType;
	private readonly FileInfo targetFile;
	/** Bucket returned when the request was completed, if returnType == RETURN_TYPE_DIRECT. */
	private IBucket returnBucketDirect;
	private readonly bool binaryBlob;
	private readonly string extensionCheck;
	private readonly IBucket initialMetadata;

	// Verbosity bitmasks
	private const int VERBOSITY_SPLITFILE_PROGRESS = 1;
	private const int VERBOSITY_SENT_TO_NETWORK = 2;
	private const int VERBOSITY_COMPATIBILITY_MODE = 4;
	private const int VERBOSITY_EXPECTED_HASHES = 8;
	private const int VERBOSITY_EXPECTED_TYPE = 32;
	private const int VERBOSITY_EXPECTED_SIZE = 64;
	private const int VERBOSITY_ENTER_FINITE_COOLDOWN = 128;

	// Stuff waiting for reconnection
	/** Did the request succeed? Valid if finished. */
	private bool succeeded;
	/** Length of the found data. Will be updated from ClientGetter in onResume() but we persist 
	 * it anyway. */
	private long foundDataLength = -1;
	/** MIME type of the found data. Will be updated from ClientGetter in onResume() but we persist 
     * it anyway. */
	private string foundDataMimeType;
	/** Details of request failure. */
	private GetFailedMessage getFailedMessage;
	/** Last progress message. Not persistent, ClientGetter will update on onResume(). */
	private SimpleProgressMessage progressPending;
	/** Have we received a SendingToNetworkEvent? */
	private bool sentToNetwork;
	/** Current compatibility mode. This is updated over time as the request progresses, and can be
	 * used e.g. to reinsert the file. This is NOT transient, as the ClientGetter does not retain 
	 * this information. */
	private CompatibilityAnalyser compatMode;
	/** Expected hashes of the final data. Will be updated from ClientGetter in onResume() but we 
	 * persist it anyway.  */
	private ExpectedHashes expectedHashes;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientGet));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
    private static IDictionary<short, ReturnType> returnTypeByCode = new JavaHashMap<short, ReturnType>();
    
	public partial class ReturnType : JavaEnum<ReturnType> {
	public static readonly ReturnType DIRECT = new ReturnType(0, "DIRECT", (short)0);
	public static readonly ReturnType NONE = new ReturnType(1, "NONE", (short)1);
	public static readonly ReturnType DISK = new ReturnType(2, "DISK", (short)2);
	public static readonly ReturnType CHUNKED = new ReturnType(3, "CHUNKED", (short)3);

	    
	    internal short code;
	    
	    internal ReturnType(int __ordinal, string __name, short code) : base(__ordinal, __name) {
	        if(returnTypeByCode.ContainsKey(code)) throw new Exception("Duplicate");
	        returnTypeByCode.JPut(code, this);
	        this.code = code;
	    }
	    
	    public static ReturnType GetByCode(short x) {
	        ReturnType u = returnTypeByCode.JGet(x);
	        if(u == null) throw new ArgumentException();
	        return u;
	    }
	    
	}

	/**
	 * Create one for a global-queued request not made by FCP.
	 * @throws IdentifierCollisionException
	 * @throws NotAllowedException
	 * @throws IOException
	 */
	public ClientGet(PersistentRequestClient globalClient, FreenetURI uri, bool dsOnly, bool ignoreDS,
			bool filterData, int maxSplitfileRetries, int maxNonSplitfileRetries,
			long maxOutputLength, ReturnType returnType, bool persistRebootOnly, string identifier, int verbosity,
			short prioClass, FileInfo returnFilename, string charset, bool writeToClientCache, bool realTimeFlag, bool binaryBlob, NodeClientCore core) : base(uri, identifier, verbosity, charset, null, globalClient,
				prioClass,
				(persistRebootOnly ? Persistence.REBOOT : Persistence.FOREVER), realTimeFlag, null, true) {

		fctx = core.GetClientContext().GetDefaultPersistentFetchContext();
		fctx.eventProducer.AddEventListener(this);
		fctx.localRequestOnly = dsOnly;
		fctx.ignoreStore = ignoreDS;
		fctx.maxNonSplitfileRetries = maxNonSplitfileRetries;
		fctx.maxSplitfileBlockRetries = maxSplitfileRetries;
		fctx.filterData = filterData;
		fctx.maxOutputLength = maxOutputLength;
		fctx.maxTempLength = maxOutputLength;
		fctx.canWriteClientCache = writeToClientCache;
		compatMode = new CompatibilityAnalyser();
		// FIXME fctx.ignoreUSKDatehints = ignoreUSKDatehints;
		IBucket ret = null;
		this.returnType = returnType;
		this.binaryBlob = binaryBlob;
		string extensionCheck = null;
		if(returnType == ReturnType.DISK) {
			this.targetFile = returnFilename;
			if(!(core.AllowDownloadTo(returnFilename)))
				throw new NotAllowedException();
			if(targetFile.JExists()) {
			    if(targetFile.Length == 0) {
			        // FIXME get rid
			        // Dirty hack for migration
			        // Ignore zero length file as we probably created it.
			        targetFile.JDelete();
                    Logger.Error(this, "Target file already exists but is zero length, deleting...");
			    }
			    if(targetFile.JExists())
			        throw new IOException("Target filename exists already: "+targetFile);
			}
			ret = new FileBucket(returnFilename, false, true, false, false);
			if(filterData) {
				string name = returnFilename.GetName();
				int idx = name.JLastIndexOf('.');
				if(idx != -1) {
					idx++;
					if(idx != name.Length)
						extensionCheck = name.JSubstring(idx);
				}
			}
		} else if(returnType == ReturnType.NONE) {
			targetFile = null;
			ret = new NullBucket();
		} else {
		    targetFile = null;
		    ret = null; // Let the ClientGetter allocate the Bucket later on.
		}
		this.extensionCheck = extensionCheck;
		this.initialMetadata = null;
		getter = MakeGetter(core, ret);
	}

	public ClientGet(FCPConnectionHandler handler, ClientGetMessage message, 
	        NodeClientCore core) : base(message.uri, message.identifier, message.verbosity, message.charset, handler,
				message.priorityClass, message.persistence, message.realTimeFlag, message.clientToken, message.global) {
		// Create a Fetcher directly in order to get more fine-grained control,
		// since the client may override a few context elements.
		fctx = core.GetClientContext().GetDefaultPersistentFetchContext();
		fctx.eventProducer.AddEventListener(this);
		// ignoreDS
		fctx.localRequestOnly = message.dsOnly;
		fctx.ignoreStore = message.ignoreDS;
		fctx.maxNonSplitfileRetries = message.maxRetries;
		fctx.maxSplitfileBlockRetries = message.maxRetries;
		// FIXME do something with verbosity !!
		// Has already been checked
		fctx.maxOutputLength = message.maxSize;
		fctx.maxTempLength = message.maxTempSize;
		fctx.canWriteClientCache = message.writeToClientCache;
		fctx.filterData = message.filterData;
		fctx.ignoreUSKDatehints = message.ignoreUSKDatehints;
		compatMode = new CompatibilityAnalyser();

		if(message.allowedMIMETypes != null) {
			fctx.allowedMIMETypes = new HashSet<string>();
			foreach (string mime in message.allowedMIMETypes)
				fctx.allowedMIMETypes.JAdd(mime);
		}

		this.returnType = message.returnType;
		this.binaryBlob = message.binaryBlob;
		IBucket ret = null;
		string extensionCheck = null;
		if(returnType == ReturnType.DISK) {
			this.targetFile = message.diskFile;
			if(!core.AllowDownloadTo(targetFile))
				throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "Not allowed to download to "+targetFile, identifier, global);
			else if(!(handler.AllowDDAFrom(targetFile, true)))
				throw new MessageInvalidException(ProtocolErrorMessage.DIRECT_DISK_ACCESS_DENIED, "Not allowed to download to " + targetFile + ". You might need to do a " + TestDDARequestMessage.NAME + " first.", identifier, global);
			ret = new FileBucket(targetFile, false, true, false, false);
			if(fctx.filterData) {
				string name = targetFile.GetName();
				int idx = name.JLastIndexOf('.');
				if(idx != -1) {
					idx++;
					if(idx != name.Length)
						extensionCheck = name.JSubstring(idx);
				}
			}
		} else if(returnType == ReturnType.NONE) {
			targetFile = null;
			ret = new NullBucket();
        } else {
            targetFile = null;
            ret = null; // Let the ClientGetter allocate the Bucket later on.
		}
		this.extensionCheck = extensionCheck;
		initialMetadata = message.GetInitialMetadata();
        try {
            getter = MakeGetter(core, ret);
        } catch (IOException e) {
            Logger.Error(this, "Cannot create bucket for temporary storage: "+e, e);
            // This is *not* a FetchException since we don't register it: it's a protocol error.
            throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR,
                    "Cannot create bucket for temporary storage (out of disk space?): " + e, identifier, global);
        }
	}

    private ClientGetter MakeGetter(IBucket ret) {
        return MakeGetter(null, ret);
    }

    private ClientGetter MakeGetter(NodeClientCore core, IBucket ret) {
        if (binaryBlob && ret == null) {
            ret = core.GetClientContext().GetBucketFactory(persistence == Persistence.FOREVER).MakeBucket(fctx.maxOutputLength);
        }

	    return new ClientGetter(this,
                uri, fctx, priorityClass,
                binaryBlob ? new NullBucket() : ret, binaryBlob ? new BinaryBlobWriter(ret) : null, false, initialMetadata, extensionCheck);
	}
	
	protected internal ClientGet() {
	    // For serialization.
	    fctx = null;
	    getter = null;
	    returnType = null;
	    targetFile = null;
	    binaryBlob = false;
	    extensionCheck = null;
	    initialMetadata = null;
	}

	/**
	 * Must be called just after construction, but within a transaction.
	 * @throws IdentifierCollisionException If the identifier is already in use.
	 */
	internal override void Register(bool noTags) {
		if(client != null)
			; // Assert(this.persistence == client.persistence)
		if(persistence != Persistence.CONNECTION)
			client.Register(this);
			if(persistence != Persistence.CONNECTION && !noTags) {
				FCPMessage msg = PersistentTagMessage();
				client.QueueClientRequestMessage(msg, 0);
			}
	}

	public override void Start(ClientContext context) {
		try {
			lock (this) {
				if(finished) return;
			}
			getter.Start(context);
			if(persistence != Persistence.CONNECTION && !finished) {
				FCPMessage msg = PersistentTagMessage();
				client.QueueClientRequestMessage(msg, 0);
			}
			lock (this) {
				started = true;
			}
			if(client != null) {
				RequestStatusCache cache = client.GetRequestStatusCache();
				if(cache != null) {
					cache.UpdateStarted(identifier, true);
				}
			}
		} catch (FetchException e) {
			lock (this) {
				started = true;
			} // before the failure handler
			OnFailure(e, null);
		} catch (Exception t) {
			lock (this) {
				started = true;
			}
			OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, t), null);
		}
	}

	public override void OnLostConnection(ClientContext context) {
		if(persistence == Persistence.CONNECTION)
			Cancel(context);
		// Otherwise ignore
	}

	public virtual void OnSuccess(FetchResult result, ClientGetter state) {
		Logger.Minor(this, "Succeeded: "+identifier);
		IBucket data = binaryBlob ? state.GetBlobBucket() : result.AsBucket();
		lock (this) {
			if(succeeded) {
				Logger.Error(this, "onSuccess called twice for "+this+" ("+identifier+ ')');
				return; // We might be called twice; ignore it if so.
			}
			started = true;
			if(!binaryBlob)
				this.foundDataMimeType = result.GetMimeType();
			else
				this.foundDataMimeType = BinaryBlob.MIME_TYPE;

			// completionTime is set here rather than in finish() for two reasons:
			// 1. It must be set inside the lock.
			// 2. It must be set before AllData is sent so it is consistent.
            completionTime = Java.CurrentTimeMillis();
			progressPending = null;
			this.foundDataLength = data.Size();
			this.succeeded = true;
			finished = true;
			if(returnType == ReturnType.DIRECT)
			    returnBucketDirect = data;
		}
		TrySendDataFoundOrGetFailed(null, null);
		TrySendAllDataMessage(null, null);
		Finish();
		if(client != null)
			client.NotifySuccess(this);
	}
	
    public virtual void SetSuccessForMigration(ClientContext context, long completionTime, IBucket data) {
        lock (this) {
            succeeded = true;
            started = true;
            finished = true;
            this.completionTime = completionTime;
            if(returnType == ReturnType.NONE) {
                // OK.
            } else if(returnType == ReturnType.DISK) {
                if(!(targetFile.JExists() && targetFile.Length == foundDataLength))
                    throw new ResumeFailedException("Success but target file doesn't exist or isn't valid");
            } else if(returnType == ReturnType.DIRECT) {
                returnBucketDirect = data;
                if(returnBucketDirect.Size() != foundDataLength)
                    throw new ResumeFailedException("Success but temporary data bucket doesn't exist or isn't valid");
            }
        }
    }

	private void TrySendDataFoundOrGetFailed(FCPConnectionOutputHandler handler, string listRequestIdentifier) {
		FCPMessage msg;

		// Don't need to lock. succeeded is only ever set, never unset.
		// and succeeded and getFailedMessage are both atomic.
		if(succeeded) {
			// FIXME: Duplicate of AllDataMessage
			// FIXME: CompletionTime is set on finish() : we need to give it current time here
			msg = new DataFoundMessage(foundDataLength, foundDataMimeType, identifier, global, startupTime, completionTime != 0 ? completionTime : Java.CurrentTimeMillis());
		} else {
			msg = getFailedMessage;
		}

		if(handler == null && persistence == Persistence.CONNECTION)
			handler = origHandler.GetOutputHandler();
		if(handler != null)
			handler.Queue(FCPMessage.WithListRequestIdentifier(msg, listRequestIdentifier));
		else
			client.QueueClientRequestMessage(FCPMessage.WithListRequestIdentifier(msg, listRequestIdentifier), 0);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private AllDataMessage GetAllDataMessage() {
	    if(returnType != ReturnType.DIRECT)
	        return null;
	    AllDataMessage msg = new AllDataMessage(returnBucketDirect, identifier, global, startupTime, 
	            completionTime, foundDataMimeType);
        if(persistence == Persistence.CONNECTION)
            msg.SetFreeOnSent();
        return msg;
	}

	private void TrySendAllDataMessage(FCPConnectionOutputHandler handler, string listRequestIdentifier) {
	    if(persistence == Persistence.CONNECTION) {
	        if(handler == null)
	            handler = origHandler.GetOutputHandler();
	    }
	    if(handler != null) {
	        FCPMessage allData = FCPMessage.WithListRequestIdentifier(GetAllDataMessage(), listRequestIdentifier);
	        if(allData != null)
	            handler.Queue(allData);
	    }
	}

	private void QueueProgressMessageInner(FCPMessage msg, FCPConnectionOutputHandler handler, int verbosityMask) {
	    if(persistence == Persistence.CONNECTION && handler == null)
	        handler = origHandler.GetOutputHandler();
	    if(handler != null)
	        handler.Queue(msg);
	    else
	        client.QueueClientRequestMessage(msg, verbosityMask);
    }

    public override void SendPendingMessages(FCPConnectionOutputHandler handler, string listRequestIdentifier, bool includeData, bool onlyData) {
		if(!onlyData) {
			FCPMessage msg = PersistentTagMessage();
			handler.Queue(FCPMessage.WithListRequestIdentifier(msg, listRequestIdentifier));
			if(progressPending != null) {
				handler.Queue(FCPMessage.WithListRequestIdentifier(progressPending, listRequestIdentifier));
			}
			if(sentToNetwork)
				handler.Queue(FCPMessage.WithListRequestIdentifier(new SendingToNetworkMessage(identifier, global), listRequestIdentifier));
			if(finished)
				TrySendDataFoundOrGetFailed(handler, listRequestIdentifier);
		} else if(returnType != ReturnType.DIRECT) {
		    ProtocolErrorMessage msg = new ProtocolErrorMessage(ProtocolErrorMessage.WRONG_RETURN_TYPE, false, "No AllData", identifier, global);
		    handler.Queue(msg);
		    return;
		}

		if(includeData) {
		    TrySendAllDataMessage(handler, listRequestIdentifier);
		}
		
		CompatibilityMode cmsg;
		ExpectedHashes expectedHashes;
		ExpectedMIME mimeMsg = null;
		ExpectedDataLength lengthMsg = null;
		lock (this) {
		    cmsg = new CompatibilityMode(identifier, global, compatMode);
		    expectedHashes = this.expectedHashes;
		    if(foundDataMimeType != null)
		        mimeMsg = new ExpectedMIME(identifier, global, foundDataMimeType);
		    if(foundDataLength > 0)
		        lengthMsg = new ExpectedDataLength(identifier, global, foundDataLength);
		}
		handler.Queue(FCPMessage.WithListRequestIdentifier(cmsg, listRequestIdentifier));

		if(expectedHashes != null) {
			handler.Queue(FCPMessage.WithListRequestIdentifier(expectedHashes, listRequestIdentifier));
		}

		if (mimeMsg != null) {
			handler.Queue(FCPMessage.WithListRequestIdentifier(mimeMsg, listRequestIdentifier));
		}
		if (lengthMsg != null) {
			handler.Queue(FCPMessage.WithListRequestIdentifier(lengthMsg, listRequestIdentifier));
		}
	}

	private FCPMessage PersistentTagMessage() {
		return new PersistentGet(identifier, uri, verbosity, priorityClass, returnType, persistence, targetFile, clientToken, client.isGlobalQueue, started, fctx.maxNonSplitfileRetries, binaryBlob, fctx.maxOutputLength, IsRealTime());
	}
	
	// FIXME code duplication: ClientGet ClientPut ClientPutDir
	// FIXME maybe move to ClientRequest as final protected?
	private bool IsRealTime() {
		// FIXME: remove debug code
		if (lowLevelClient == null) {
			// This can happen but only due to data corruption - old databases on which various bugs have resulted in it getting deleted, and also possibly failed deletions.
			Logger.Error(this, "lowLevelClient == null", new Exception("error"));
			return false;
		}
		return lowLevelClient.RealTimeFlag();
	}

	public virtual void OnFailure(FetchException e, ClientGetter state) {
		if(finished) return;
		lock (this) {
		    if(e.expectedSize != 0)
		        this.foundDataLength = e.expectedSize;
		    if(e.GetExpectedMimeType() != null)
		        this.foundDataMimeType = e.GetExpectedMimeType();
			succeeded = false;
			getFailedMessage = new GetFailedMessage(e, identifier, global);
			finished = true;
			started = true;
			completionTime = Java.CurrentTimeMillis();
		}
		if(logMINOR)
			Logger.Minor(this, "Caught "+e, e);
		TrySendDataFoundOrGetFailed(null, null);
		// We do not want the data to be removed on failure, because the request
		// may be restarted, and the bucket persists on the getter, even if we get rid of it here.
		//freeData(container);
		Finish();
		if(client != null)
			client.NotifyFailure(this);
	}

	public override void RequestWasRemoved(ClientContext context) {
		// if request is still running, send a GetFailed with code=cancelled
		if( !finished ) {
			lock (this) {
				succeeded = false;
				finished = true;
				FetchException cancelled = new FetchException(FetchExceptionMode.CANCELLED);
				getFailedMessage = new GetFailedMessage(cancelled, identifier, global);
			}
			TrySendDataFoundOrGetFailed(null, null);
		}
		// notify client that request was removed
		FCPMessage msg = new PersistentRequestRemovedMessage(GetIdentifier(), global);
		if(persistence != Persistence.CONNECTION) {
		client.QueueClientRequestMessage(msg, 0);
		}

		FreeData();

		base.RequestWasRemoved(context);
	}

	public virtual void Receive(IClientEvent ce, ClientContext context) {
	    if(logMINOR) Logger.Minor(this, "Receiving "+ce+" on "+this);
	    FCPMessage progress;
		int verbosityMask;
		if(ce is SplitfileProgressEvent) {
			verbosityMask = ClientGet.VERBOSITY_SPLITFILE_PROGRESS;
			lock (this) {
			    progress = progressPending = 
			        new SimpleProgressMessage(identifier, global, (SplitfileProgressEvent)ce);
			}
			if(client != null) {
			    RequestStatusCache cache = client.GetRequestStatusCache();
			    if(cache != null) {
			        cache.UpdateStatus(identifier, (progressPending).GetEvent());
			    }
			}
            if((verbosity & verbosityMask) == 0)
                return;
		} else if(ce is SendingToNetworkEvent) {
			verbosityMask = ClientGet.VERBOSITY_SENT_TO_NETWORK;
			lock (this) {
			    sentToNetwork = true;
			}
			if((verbosity & verbosityMask) == 0)
				return;
			progress = new SendingToNetworkMessage(identifier, global);
		} else if(ce is SplitfileCompatibilityModeEvent) {
		    HandleCompatibilityMode((SplitfileCompatibilityModeEvent)ce, context);
		    return;
		} else if(ce is ExpectedHashesEvent) {
            ExpectedHashesEvent @event = (ExpectedHashesEvent)ce;
		    lock (this) {
		        if(expectedHashes != null) {
		            Logger.Error(this, "Got a new ExpectedHashes", new Exception("debug"));
		            return;
		        } else {
		            progress = this.expectedHashes = new ExpectedHashes(@event, identifier, global);
		        }
		    }
			verbosityMask = ClientGet.VERBOSITY_EXPECTED_HASHES;
			if((verbosity & verbosityMask) == 0)
				return;
		} else if(ce is ExpectedMIMEEvent) {
            ExpectedMIMEEvent @event = (ExpectedMIMEEvent)ce;
		    lock (this) {
		        foundDataMimeType = @event.expectedMIMEType;
		    }
		    if(client != null) {
		        RequestStatusCache cache = client.GetRequestStatusCache();
		        if(cache != null) {
		            cache.UpdateExpectedMIME(identifier, foundDataMimeType);
		        }
		    }
			verbosityMask = VERBOSITY_EXPECTED_TYPE;
            progress = new ExpectedMIME(identifier, global, @event.expectedMIMEType);
			if((verbosity & verbosityMask) == 0)
				return;
		} else if(ce is ExpectedFileSizeEvent) {
            ExpectedFileSizeEvent @event = (ExpectedFileSizeEvent)ce;
		    lock (this) {
		        foundDataLength = @event.expectedSize;
		    }
		    if(client != null) {
		        RequestStatusCache cache = client.GetRequestStatusCache();
		        if(cache != null) {
		            cache.UpdateExpectedDataLength(identifier, foundDataLength);
		        }
		    }
			verbosityMask = VERBOSITY_EXPECTED_SIZE;
			if((verbosity & verbosityMask) == 0)
				return;
			progress = new ExpectedDataLength(identifier, global, @event.expectedSize);
		} else if(ce is EnterFiniteCooldownEvent) {
			verbosityMask = VERBOSITY_ENTER_FINITE_COOLDOWN;
			if((verbosity & verbosityMask) == 0)
				return;
			EnterFiniteCooldownEvent @event = (EnterFiniteCooldownEvent)ce;
			progress = new EnterFiniteCooldown(identifier, global, @event.wakeupTime);
		} else {
		    Logger.Error(this, "Unknown event "+ce);
		    return; // Don't know what to do with event
		}
		QueueProgressMessageInner(progress, null, verbosityMask);
	}
	
	private void HandleCompatibilityMode(SplitfileCompatibilityModeEvent ce, ClientContext context) {
	    if(persistence == Persistence.FOREVER && context.jobRunner.HasLoaded()) {
	        try {
	            context.jobRunner.Queue(new PersistentJob(context => {
	                    InnerHandleCompatibilityMode(ce, context);
	                    return false;
	                }), NativeThread.HIGH_PRIORITY);
	        } catch (PersistenceDisabledException e) {
	            // Not much we can do
	        }
	    } else {
	        InnerHandleCompatibilityMode(ce, context);
	    }
	}

	private void InnerHandleCompatibilityMode(SplitfileCompatibilityModeEvent ce, ClientContext context) {
	    compatMode.Merge(ce.minCompatibilityMode, ce.maxCompatibilityMode, ce.splitfileCryptoKey, ce.dontCompress, ce.bottomLayer);
	    if(client != null) {
	        RequestStatusCache cache = client.GetRequestStatusCache();
	        if(cache != null) {
	            cache.UpdateDetectedCompatModes(identifier, compatMode.GetModes(), compatMode.GetCryptoKey(), compatMode.DontCompress());
	        }
	    }
	    if((verbosity & VERBOSITY_COMPATIBILITY_MODE) != 0)
	        QueueProgressMessageInner(new CompatibilityMode(identifier, global, compatMode), null, VERBOSITY_COMPATIBILITY_MODE);
    }

    protected internal override ClientRequester GetClientRequest() {
		return getter;
	}

	protected internal override void FreeData() {
	    // We don't remove the data if written to a file.
		IBucket data;
		lock (this) {
			data = returnBucketDirect;
			returnBucketDirect = null;
		}
		if(data != null) {
			data.Free();
		}
		if(initialMetadata != null)
		    initialMetadata.Free();
	}

	public override bool HasSucceeded() {
		return succeeded;
	}

	public virtual bool IsDirect() {
		return this.returnType == ReturnType.DIRECT;
	}

	public virtual bool IsToDisk() {
		return this.returnType == ReturnType.DISK;
	}

	public virtual FreenetURI GetURI() {
		return uri;
	}

	public virtual long GetDataSize() {
		if(foundDataLength > 0)
			return foundDataLength;
		return -1;
	}

	public virtual string GetMIMEType() {
		if(foundDataMimeType != null)
			return foundDataMimeType;
		return null;
	}

	public virtual FileInfo GetDestFilename() {
		return targetFile;
	}

	public override double GetSuccessFraction() {
		if(progressPending != null) {
			return progressPending.GetFraction();
		} else
			return -1;
	}

	public override double GetTotalBlocks() {
		if(progressPending != null) {
			return progressPending.GetTotalBlocks();
		} else
			return 1;
	}

	public override double GetMinBlocks() {
		if(progressPending != null) {
			return progressPending.GetMinBlocks();
		} else
			return 1;
	}

	public override double GetFailedBlocks() {
		if(progressPending != null) {
			return progressPending.GetFailedBlocks();
		} else
			return 0;
	}

	public override double GetFatalyFailedBlocks() {
		if(progressPending != null) {
			return progressPending.GetFatalyFailedBlocks();
		} else
			return 0;
	}

	public override double GetFetchedBlocks() {
		if(progressPending != null) {
			return progressPending.GetFetchedBlocks();
		} else
			return 0;
	}
	
	public virtual InsertContext.CompatibilityMode[] GetCompatibilityMode() {
	    return compatMode.GetModes();
	}
	
	public virtual bool GetDontCompress() {
		return compatMode.DontCompress();
	}
	
	public virtual byte[] GetOverriddenSplitfileCryptoKey() {
	    return compatMode.GetCryptoKey();
	}

	public override string GetFailureReason(bool longDescription) {
		if(getFailedMessage == null)
			return null;
		string s = getFailedMessage.GetShortFailedMessage();
		if(longDescription && getFailedMessage.extraDescription != null)
			s += ": "+getFailedMessage.extraDescription;
		return s;
	}
	
	internal virtual GetFailedMessage GetFailureMessage() {
		if(getFailedMessage == null) return null;
		return getFailedMessage;
	}
	
	public virtual FetchExceptionMode GetFailureReasonCode() {
		if(getFailedMessage == null)
			return null;
		return getFailedMessage.code;
		
	}

	public override bool IsTotalFinalized() {
		if(finished && succeeded) return true;
		if(progressPending == null) return false;
		else {
			return progressPending.IsTotalFinalized();
		}
	}

	/**
	 * Returns the {@link Bucket} that contains the downloaded data.
	 *
	 * @return The data in a {@link Bucket}, or <code>null</code> if this
	 *         isn&rsquo;t applicable
	 */
	public virtual IBucket GetBucket() {
	    return MakeBucket(true);
	}
	
	private IBucket MakeBucket(bool readOnly) {
	    if(returnType == ReturnType.DIRECT) {
	        lock (this) {
	            return returnBucketDirect;
	        }
	    } else if(returnType == ReturnType.DISK) {
	        return new FileBucket(targetFile, readOnly, false, false, false);
	    } else {
	        return null;
	    }
	}

	public override bool CanRestart() {
		if(!finished) {
			Logger.Minor(this, "Cannot restart because not finished for "+identifier);
			return false;
		}
		if(succeeded) {
			Logger.Minor(this, "Cannot restart because succeeded for "+identifier);
			return false;
		}
		return getter.CanRestart();
	}

	public override bool Restart(ClientContext context, bool disableFilterData) {
		if(!CanRestart()) return false;
		FreenetURI redirect = null;
		lock (this) {
			finished = false;
			if(persistence == Persistence.FOREVER && getFailedMessage != null) {
				if(getFailedMessage.redirectURI != null) {
					redirect =
						getFailedMessage.redirectURI;
				}
			} else if(getFailedMessage != null)
				redirect = getFailedMessage.redirectURI;
			this.getFailedMessage = null;
			this.progressPending = null;
			compatMode = new CompatibilityAnalyser();
			expectedHashes = null;
			started = false;
			if(disableFilterData)
				fctx.filterData = false;
		}
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.UpdateStarted(identifier, redirect);
			}
		}
		try {
			if(getter.Restart(redirect, fctx.filterData, context)) {
				lock (this) {
					if(redirect != null) {
						this.uri = redirect;
					}
					started = true;
				}
			}
			if(client != null) {
				RequestStatusCache cache = client.GetRequestStatusCache();
				if(cache != null) {
					cache.UpdateStarted(identifier, true);
				}
			}
			return true;
		} catch (FetchException e) {
			OnFailure(e, null);
			return false;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasPermRedirect() {
		return getFailedMessage != null && getFailedMessage.redirectURI != null;
	}

	public virtual bool FilterData() {
		return fctx.filterData;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal override RequestStatus GetStatus() {
		bool totalFinalized = false;
		int total = 0, min = 0, fetched = 0, fatal = 0, failed = 0;
		// See ClientRequester.getLatestSuccess() for why this defaults to current time.
		JavaDate latestSuccess = new JavaDate();
		JavaDate latestFailure = null;
		
		if(progressPending != null) {
			totalFinalized = progressPending.IsTotalFinalized();
			// FIXME why are these doubles???
			total = (int) progressPending.GetTotalBlocks();
			min = (int) progressPending.GetMinBlocks();
			fetched = (int) progressPending.GetFetchedBlocks();
			latestSuccess = progressPending.GetLatestSuccess();
			fatal = (int) progressPending.GetFatalyFailedBlocks();
			failed = (int) progressPending.GetFailedBlocks();
			latestFailure = progressPending.GetLatestFailure();
		}
		if(finished && succeeded) totalFinalized = true;
		FetchExceptionMode failureCode = null;
		string failureReasonShort = null;
		string failureReasonLong = null;
		if(getFailedMessage != null) {
			failureCode = getFailedMessage.code;
			failureReasonShort = getFailedMessage.GetShortFailedMessage();
			failureReasonShort = getFailedMessage.GetLongFailedMessage();
		}
		string mimeType = foundDataMimeType;
		long dataSize = foundDataLength;
		FileInfo target = GetDestFilename();
		if(target != null)
			target = new FileInfo(target.GetPath());
		
		IBucket shadow = (finished && succeeded) ? GetBucket() : null;
		if(shadow != null) {
		    if(dataSize != shadow.Size()) {
		        Logger.Error(this, "Size of downloaded data has changed: "+dataSize+" -> "+shadow.Size()+" on "+shadow);
		        shadow = null;
		    } else {
		        shadow = shadow.CreateShadow();
		    }
		}
		
		bool filterData;
		bool overriddenDataType;
		filterData = fctx.filterData;
		overriddenDataType = fctx.overrideMIME != null || fctx.charset != null;
		
        return new DownloadRequestStatus(
            identifier, persistence, started, finished, succeeded, total, min, fetched,
            latestSuccess, fatal, failed, latestFailure, totalFinalized, priorityClass, failureCode,
            mimeType, dataSize, target, GetCompatibilityMode(),  GetOverriddenSplitfileCryptoKey(),
            GetURI(), failureReasonShort, failureReasonLong, overriddenDataType, shadow, filterData,
            GetDontCompress());
	}

	private static readonly long CLIENT_DETAIL_MAGIC = 0x67145b675d2e22f4L;
	private const int CLIENT_DETAIL_VERSION = 1;

    public override void GetClientDetail(DataOutputStream dos, ChecksumChecker checker) {
        if(persistence != Persistence.FOREVER) return;
        base.GetClientDetail(dos, checker);
        dos.WriteLong(CLIENT_DETAIL_MAGIC);
        dos.WriteInt(CLIENT_DETAIL_VERSION);
        dos.WriteUTF(uri.ToString());
        // Basic details needed for restarting the request.
        dos.WriteShort(returnType.code);
        if(returnType == ReturnType.DISK) {
            dos.WriteUTF(targetFile.ToString());
        }
        dos.WriteBoolean(binaryBlob);
        DataOutputStream innerDOS = 
            new DataOutputStream(checker.ChecksumWriterWithLength(dos, new ArrayBucketFactory()));        
        try {
            fctx.WriteTo(innerDOS);
        } finally {
            innerDOS.Close();
        }
        if(extensionCheck != null) {
            dos.WriteBoolean(true);
            dos.WriteUTF(extensionCheck);
        } else {
            dos.WriteBoolean(false);
        }
        if(initialMetadata != null) {
            dos.WriteBoolean(true);
            initialMetadata.StoreTo(innerDOS);
        } else {
            dos.WriteBoolean(false);
        }
        lock (this) {
            if(finished) {
                dos.WriteBoolean(succeeded);
                WriteTransientProgressFields(dos);
                if(succeeded) {
                    if(returnType == ReturnType.DIRECT) {
                        innerDOS = 
                            new DataOutputStream(checker.ChecksumWriterWithLength(dos, new ArrayBucketFactory()));
                        try {
                            returnBucketDirect.StoreTo(innerDOS);
                        } finally {
                            innerDOS.Close();
                        }
                    }
                } else {
                    innerDOS = 
                        new DataOutputStream(checker.ChecksumWriterWithLength(dos, new ArrayBucketFactory()));
                    try {
                        getFailedMessage.WriteTo(innerDOS);
                    } finally {
                        innerDOS.Close();
                    }
                }
                return;
            }
        }
        // Not finished, or was recently not finished.
        // Don't hold lock while calling getter.
        // If it's just finished we get a race and restart. That's okay.
        innerDOS = 
            new DataOutputStream(checker.ChecksumWriterWithLength(dos, new ArrayBucketFactory()));
        try {
            if(getter.WriteTrivialProgress(innerDOS)) {
                WriteTransientProgressFields(innerDOS);
            }
        } finally {
            innerDOS.Close();
        }
    }
    
    public static ClientRequest RestartFrom(DataInputStream dis, RequestIdentifier reqID, 
            ClientContext context, ChecksumChecker checker) {
        return new ClientGet(dis, reqID, context, checker);
    }
    
    private ClientGet(DataInputStream dis, RequestIdentifier reqID, ClientContext context, ChecksumChecker checker) : base(dis, reqID, context) {
        ClientGetter getter = null;
        long magic = dis.ReadLong();
        if(magic != CLIENT_DETAIL_MAGIC) 
            throw new StorageFormatException("Bad magic for request");
        int version = dis.ReadInt();
        if(version != CLIENT_DETAIL_VERSION)
            throw new StorageFormatException("Bad version "+version);
        string s = dis.ReadUTF();
        try {
            uri = new FreenetURI(s);
        } catch (MalformedURLException e) {
            throw new StorageFormatException("Bad URI");
        }
        short r = dis.ReadShort();
        try {
            returnType = ReturnType.GetByCode(r);
        } catch (ArgumentException e) {
            throw new StorageFormatException("Bad return type "+r);
        }
        if(returnType == ReturnType.DISK) {
            targetFile = new FileInfo(dis.ReadUTF());
        } else {
            targetFile = null;
        }
        binaryBlob = dis.ReadBoolean();
        FetchContext fctx = null;
        try {
            DataInputStream innerDIS =
                new DataInputStream(checker.ChecksumReaderWithLength(dis, context.tempBucketFactory, 65536));
            try {
                fctx = new FetchContext(innerDIS);
            } catch (IOException e) {
                Logger.Error(this, "Unable to read fetch settings, will use default settings: "+e, e);
            } finally {
                innerDIS.Close();
            }
        } catch (ChecksumFailedException e) {
            Logger.Error(this, "Unable to read fetch settings, will use default settings");
        }
        if(fctx == null) {
            fctx = context.GetDefaultPersistentFetchContext();
        }
        this.fctx = fctx;
        fctx.eventProducer.AddEventListener(this);
        if(dis.ReadBoolean())
            extensionCheck = dis.ReadUTF();
        else
            extensionCheck = null;
        if(dis.ReadBoolean()) {
            initialMetadata = BucketTools.RestoreFrom(dis, context.persistentFG, context.persistentFileTracker, context.GetPersistentMasterSecret());
            // No way to recover if we don't have the initialMetadata.
        } else {
            initialMetadata = null;
        }
        if(finished) {
            succeeded = dis.ReadBoolean();
            ReadTransientProgressFields(dis);
            if(succeeded) {
                if(returnType == ReturnType.DIRECT) {
                    try {
                        DataInputStream innerDIS =
                            new DataInputStream(checker.ChecksumReaderWithLength(dis, context.tempBucketFactory, 65536));
                        try {
                            returnBucketDirect = BucketTools.RestoreFrom(innerDIS, context.persistentFG, context.persistentFileTracker, context.GetPersistentMasterSecret());
                        } catch (IOException e) {
                            Logger.Error(this, "Failed to restore completed download-to-temp-space request, restarting instead");
                            returnBucketDirect = null;
                            succeeded = false;
                            finished = false;
                        } finally {
                            innerDIS.Close();
                        }
                    } catch (ChecksumFailedException e) {
                        Logger.Error(this, "Failed to restore completed download-to-temp-space request, restarting instead");
                        returnBucketDirect = null;
                        succeeded = false;
                        finished = false;
                    } catch (StorageFormatException e) {
                        Logger.Error(this, "Failed to restore completed download-to-temp-space request, restarting instead");
                        returnBucketDirect = null;
                        succeeded = false;
                        finished = false;
                    }
                }
            } else {
                try {
                    DataInputStream innerDIS =
                        new DataInputStream(checker.ChecksumReaderWithLength(dis, context.tempBucketFactory, 65536));
                    try {
                        getFailedMessage = new GetFailedMessage(innerDIS, reqID, foundDataLength, foundDataMimeType);
                        started = true;
                    } catch (IOException e) {
                        Logger.Error(this, "Unable to restore reason for failure, restarting request : "+e, e);
                        finished = false;
                        getFailedMessage = null;
                    } finally {
                        innerDIS.Close();
                    }
                } catch (ChecksumFailedException e) {
                    Logger.Error(this, "Unable to restore reason for failure, restarting request");
                    finished = false;
                    getFailedMessage = null;
                }
            }
        } else {
            getter = MakeGetter(MakeBucket(false));
            try {
                DataInputStream innerDIS =
                    new DataInputStream(checker.ChecksumReaderWithLength(dis, context.tempBucketFactory, 65536));
                try {
                    if(getter.ResumeFromTrivialProgress(innerDIS, context)) {
                        ReadTransientProgressFields(innerDIS);
                    }
                } catch (IOException e) {
                    Logger.Error(this, "Unable to restore splitfile, restarting: "+e);
                } finally {
                    innerDIS.Close();
                }
            } catch (ChecksumFailedException e) {
                Logger.Error(this, "Unable to restore splitfile, restarting (checksum failed)");
            }
        }
        if(compatMode == null)
            compatMode = new CompatibilityAnalyser();
        if(getter == null) getter = MakeGetter(MakeBucket(false));
        this.getter = getter;
    }

    private void ReadTransientProgressFields(DataInputStream dis) {
        foundDataLength = dis.ReadLong();
        if(dis.ReadBoolean())
            foundDataMimeType = dis.ReadUTF();
        else
            foundDataMimeType = null;
        compatMode = new CompatibilityAnalyser(dis);
        HashResult[] hashes = HashResult.ReadHashes(dis);
        if(hashes == null || hashes.Length == 0) {
            expectedHashes = null;
        } else {
            expectedHashes = new ExpectedHashes(hashes, identifier, global);
        }
    }
    
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void WriteTransientProgressFields(DataOutputStream dos) {
        dos.WriteLong(foundDataLength);
        if(foundDataMimeType != null) {
            dos.WriteBoolean(true);
            dos.WriteUTF(foundDataMimeType);
        } else {
            dos.WriteBoolean(false);
        }
        compatMode.WriteTo(dos);
        HashResult.Write(expectedHashes == null ? null : expectedHashes.hashes, dos);
    }

    protected internal override void InnerResume(ClientContext context) {
        if(returnBucketDirect != null) returnBucketDirect.OnResume(context);
        if(initialMetadata != null) initialMetadata.OnResume(context);
        // We might already have these if we've just restored.
        if(foundDataLength <= 0)
            this.foundDataLength = getter.ExpectedSize();
        if(foundDataMimeType == null)
            this.foundDataMimeType = getter.ExpectedMIME();
    }

    internal override RequestType GetType() {
        return RequestType.GET;
    }

    public override bool FullyResumed() {
        return getter != null && getter.ResumedFetcher();
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
