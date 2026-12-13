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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/**
 * Base class for ClientPut and ClientPutDir.
 * Any code which can be shared between the two goes here.
 */
public abstract partial class ClientPutBase : ClientRequest, IClientPutCallback, IClientEventListener {
    /** Created new for each ClientPutBase, so we have to delete it in requestWasRemoved() */
	internal InsertContext ctx;

	// Verbosity bitmasks
	private const int VERBOSITY_SPLITFILE_PROGRESS = 1;
	
	private const int VERBOSITY_EXPECTED_HASHES = 8; // same as ClientGet
	private const int VERBOSITY_PUT_FETCHABLE = 256;
	private const int VERBOSITY_COMPRESSION_START_END = 512;

	// Stuff waiting for reconnection
	/** Has the request succeeded? */
	protected internal bool succeeded;
	/** If the request failed, how did it fail? PutFailedMessage is the most
	 * convenient way to store this (InsertException has a stack trace!).
	 */
	protected internal PutFailedMessage putFailedMessage;
	/** URI generated for the insert. */
	protected internal FreenetURI generatedURI;
	// This could be a SimpleProgress, or it could be started/finished compression.
	// Not that important, so not saved on persistence.
	// Probably saving it would conflict with later changes (full persistence at
	// ClientPutter level).
	protected internal FCPMessage progressMessage;
	
	protected internal readonly FreenetURI publicURI;
	
	/** Metadata returned instead of URI */
	private IBucket generatedMetadata;

	public const string SALT = "Salt";
	public const string FILE_HASH = "FileHash";

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientPutBase));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	private static IDictionary<int, UploadFrom> uploadFromByCode = new JavaHashMap<int, UploadFrom>();
	
	public partial class UploadFrom : JavaEnum<UploadFrom> {
	public static readonly UploadFrom DIRECT = new UploadFrom(0, "DIRECT", 0);
	public static readonly UploadFrom DISK = new UploadFrom(1, "DISK", 1);
	public static readonly UploadFrom REDIRECT = new UploadFrom(2, "REDIRECT", 2);

	    
	    internal int code;
	    
	    internal UploadFrom(int __ordinal, string __name, int code) : base(__ordinal, __name) {
	        if(uploadFromByCode.ContainsKey(code)) throw new Exception("Duplicate");
	        uploadFromByCode.JPut(code, this);
	        this.code = code;
	    }
	    
	    public static UploadFrom GetByCode(int x) {
	        UploadFrom u = uploadFromByCode.JGet(x);
	        if(u == null) throw new ArgumentException();
	        return u;
	    }
	    
	}
	
	public ClientPutBase(FreenetURI uri, string identifier, int verbosity, string charset, 
			FCPConnectionHandler handler, short priorityClass, Persistence persistence, string clientToken, bool global,
			bool getCHKOnly, bool dontCompress, bool localRequestOnly, int maxRetries, bool earlyEncode, bool canWriteClientCache, bool forkOnCacheable, string compressorDescriptor, int extraInsertsSingleBlock, int extraInsertsSplitfileHeader, bool realTimeFlag, InsertContext.CompatibilityMode compatibilityMode, bool ignoreUSKDatehints, FCPServer server) : base(uri, identifier, verbosity, charset, handler, priorityClass, persistence, realTimeFlag, clientToken, global) {
		ctx = server.GetCore().GetClientContext().GetDefaultPersistentInsertContext();
        ctx.getCHKOnly = getCHKOnly;
		ctx.dontCompress = dontCompress;
		ctx.eventProducer.AddEventListener(this);
		ctx.maxInsertRetries = maxRetries;
		ctx.canWriteClientCache = canWriteClientCache;
		ctx.compressorDescriptor = compressorDescriptor;
		ctx.forkOnCacheable = forkOnCacheable;
		ctx.extraInsertsSingleBlock = extraInsertsSingleBlock;
		ctx.extraInsertsSplitfileHeaderBlock = extraInsertsSplitfileHeader;
		ctx.SetCompatibilityMode(compatibilityMode);
		ctx.localRequestOnly = localRequestOnly;
		ctx.earlyEncode = earlyEncode;
		ctx.ignoreUSKDatehints = ignoreUSKDatehints;
		publicURI = this.uri.DeriveRequestURIFromInsertURI();
	}
	
	protected internal ClientPutBase() {
	    // For serialization.
	    ctx = null;
	    publicURI = null;
	}

	internal static FreenetURI CheckEmptySSK(FreenetURI uri, string filename, ClientContext context) {
		if("SSK".JEquals(uri.GetKeyType()) && uri.GetDocName() == null && uri.GetRoutingKey() == null) {
			if(filename == null || filename.JIsEmpty()) filename = "key";
			// SSK@ = use a random SSK.
	    	InsertableClientSSK key = InsertableClientSSK.CreateRandom(context.random, "");
	    	return key.GetInsertURI().SetDocName(filename);
		} else {
			return uri;
		}
	}

	public ClientPutBase(FreenetURI uri, string identifier, int verbosity, string charset,
			FCPConnectionHandler handler, PersistentRequestClient client, short priorityClass, Persistence persistence, string clientToken,
			bool global, bool getCHKOnly, bool dontCompress, int maxRetries, bool earlyEncode, bool canWriteClientCache, bool forkOnCacheable, bool localRequestOnly, int extraInsertsSingleBlock, int extraInsertsSplitfileHeader, bool realTimeFlag, string compressorDescriptor, InsertContext.CompatibilityMode compatMode, bool ignoreUSKDatehints, NodeClientCore core) : base(uri, identifier, verbosity, charset, handler, client, priorityClass, persistence, realTimeFlag, clientToken, global) {
		ctx = core.GetClientContext().GetDefaultPersistentInsertContext();
        ctx.getCHKOnly = getCHKOnly;
		ctx.dontCompress = dontCompress;
		ctx.eventProducer.AddEventListener(this);
		ctx.maxInsertRetries = maxRetries;
		ctx.canWriteClientCache = canWriteClientCache;
		ctx.compressorDescriptor = compressorDescriptor;
		ctx.forkOnCacheable = forkOnCacheable;
		ctx.extraInsertsSingleBlock = extraInsertsSingleBlock;
		ctx.extraInsertsSplitfileHeaderBlock = extraInsertsSplitfileHeader;
		ctx.localRequestOnly = localRequestOnly;
		ctx.SetCompatibilityMode(compatMode);
		ctx.ignoreUSKDatehints = ignoreUSKDatehints;
		ctx.earlyEncode = earlyEncode;
		publicURI = this.uri.DeriveRequestURIFromInsertURI();
	}

	public override void OnLostConnection(ClientContext context) {
		if(persistence == Persistence.CONNECTION)
			Cancel(context);
		// otherwise ignore
	}

	public virtual void OnSuccess(BaseClientPutter state) {
		lock (this) {
			// Including this helps with certain bugs...
			//progressMessage = null;
		    started = true; // FIXME remove, used by resuming
			succeeded = true;
			finished = true;
			completionTime = Java.CurrentTimeMillis();
			if(generatedURI == null)
				Logger.Error(this, "No generated URI in onSuccess() for "+this+" from "+state);
		}
    if (persistence == Persistence.CONNECTION) {
      FreeData();
    }
		Finish();
		TrySendFinalMessage(null, null);
		if(client != null)
			client.NotifySuccess(this);
	}

	public virtual void OnFailure(InsertException e, BaseClientPutter state) {
		if(finished) return;
		lock (this) {
		    started = true; // FIXME remove, used by resuming
			finished = true;
			completionTime = Java.CurrentTimeMillis();
			putFailedMessage = new PutFailedMessage(e, identifier, global);
		}
    if (persistence == Persistence.CONNECTION) {
      FreeData();
    }
		Finish();
		TrySendFinalMessage(null, null);
		if(client != null)
			client.NotifyFailure(this);
	}

	public virtual void OnGeneratedURI(FreenetURI uri, BaseClientPutter state) {
		lock (this) {
			if(generatedURI != null) {
				if(!uri.JEquals(generatedURI))
					Logger.Error(this, "onGeneratedURI("+uri+ ',' +state+") but already set generatedURI to "+generatedURI);
				else
					if(logMINOR) Logger.Minor(this, "onGeneratedURI() twice with same value: "+generatedURI+" -> "+uri);
			} else {
				generatedURI = uri;
			}
		}
		TrySendGeneratedURIMessage(null, null);
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.GotFinalURI(identifier, uri);
			}
		}
	}
	
	public virtual FreenetURI GetGeneratedURI() {
		return generatedURI;
	}
	
	public virtual void OnGeneratedMetadata(IBucket metadata, BaseClientPutter state) {
		bool delete = false;
		lock (this) {
			if(generatedURI != null)
				Logger.Error(this, "Got generated metadata but already have URI on "+this+" from "+state);
			if(generatedMetadata != null) {
				Logger.Error(this, "Already got generated metadata from "+state+" on "+this);
				delete = true;
			} else {
				generatedMetadata = metadata;
			}
		}
		if(delete) {
			metadata.Free();
		} else {
			TrySendGeneratedMetadataMessage(metadata, null, null);
		}
	}
	
	public override void RequestWasRemoved(ClientContext context) {
		// if request is still running, send a PutFailed with code=cancelled
		if( !finished ) {
			lock (this) {
				finished = true;
				InsertException cancelled = new InsertException(InsertExceptionMode.CANCELLED);
				putFailedMessage = new PutFailedMessage(cancelled, identifier, global);
			}
			TrySendFinalMessage(null, null);
		}
		// notify client that request was removed
		FCPMessage msg = new PersistentRequestRemovedMessage(GetIdentifier(), global);
		if(persistence == Persistence.CONNECTION)
			origHandler.Send(msg);
		else
		client.QueueClientRequestMessage(msg, 0);

		FreeData();
		IBucket meta;
		lock (this) {
			meta = generatedMetadata;
			generatedMetadata = null;
		}
		// FIXME combine the synchronized blocks, null out even if non-persistent.
		if(meta != null) {
			meta.Free();
		}
		if(persistence == Persistence.FOREVER) {
			lock (this) {
				putFailedMessage = null;
				generatedURI = null;
				progressMessage = null;
			}
		}
		base.RequestWasRemoved(context);
	}

	public virtual void Receive(IClientEvent ce, ClientContext context) {
		if(finished) return;
		if(logMINOR) Logger.Minor(this, "Receiving event "+ce+" on "+this);
		if(ce is SplitfileProgressEvent) {
			if((verbosity & VERBOSITY_SPLITFILE_PROGRESS) == VERBOSITY_SPLITFILE_PROGRESS) {
				SimpleProgressMessage progress = 
					new SimpleProgressMessage(identifier, global, (SplitfileProgressEvent)ce);
				TrySendProgressMessage(progress, VERBOSITY_SPLITFILE_PROGRESS, null, context);
			}
			if(client != null) {
				RequestStatusCache cache = client.GetRequestStatusCache();
				if(cache != null) {
					cache.UpdateStatus(identifier, (SplitfileProgressEvent)ce);
				}
			}
		} else if(ce is StartedCompressionEvent) {
			if((verbosity & VERBOSITY_COMPRESSION_START_END) == VERBOSITY_COMPRESSION_START_END) {
				StartedCompressionMessage msg =
					new StartedCompressionMessage(identifier, global, ((StartedCompressionEvent)ce).codec);
				TrySendProgressMessage(msg, VERBOSITY_COMPRESSION_START_END, null, context);
				OnStartCompressing();
			}
		} else if(ce is FinishedCompressionEvent) {
			if((verbosity & VERBOSITY_COMPRESSION_START_END) == VERBOSITY_COMPRESSION_START_END) {
				FinishedCompressionMessage msg = 
					new FinishedCompressionMessage(identifier, global, (FinishedCompressionEvent)ce);
				TrySendProgressMessage(msg, VERBOSITY_COMPRESSION_START_END, null, context);
				OnStopCompressing();
			}
		} else if(ce is ExpectedHashesEvent) {
			if((verbosity & VERBOSITY_EXPECTED_HASHES) == VERBOSITY_EXPECTED_HASHES) {
				ExpectedHashes msg =
					new ExpectedHashes((ExpectedHashesEvent)ce, identifier, global);
				TrySendProgressMessage(msg, VERBOSITY_EXPECTED_HASHES, null, context);
				//FIXME: onHashesComputed();
			}
		}
	}

	protected internal abstract void OnStopCompressing();

	protected internal abstract void OnStartCompressing();

	public virtual void OnFetchable(BaseClientPutter putter) {
		if(finished) return;
		if((verbosity & VERBOSITY_PUT_FETCHABLE) == VERBOSITY_PUT_FETCHABLE) {
			FreenetURI temp;
			lock (this) {
				temp = generatedURI;
			}
			PutFetchableMessage msg =
				new PutFetchableMessage(identifier, global, temp);
			TrySendProgressMessage(msg, VERBOSITY_PUT_FETCHABLE, null, null);
		}
	}

	private void TrySendFinalMessage(FCPConnectionOutputHandler handler, string listRequestIdentifier) {

		FCPMessage msg;
		lock (this) {
			if(succeeded) {
				msg = new PutSuccessfulMessage(identifier, global, generatedURI, startupTime, completionTime);
			} else {
				msg = putFailedMessage;
			}
		}

		if(msg == null) {
			Logger.Error(this, "Trying to send null message on "+this, new Exception("error"));
		} else {
			if(persistence == Persistence.CONNECTION && handler == null)
				handler = origHandler.GetOutputHandler();
			if(handler != null)
				handler.Queue(FCPMessage.WithListRequestIdentifier(msg, listRequestIdentifier));
			else
				client.QueueClientRequestMessage(FCPMessage.WithListRequestIdentifier(msg, listRequestIdentifier), 0);
		}
	}

	private void TrySendGeneratedURIMessage(FCPConnectionOutputHandler handler, string listRequestIdentifier) {
		FCPMessage msg;
		lock (this) {
			msg = new URIGeneratedMessage(generatedURI, identifier, IsGlobalQueue());
		}
		if(persistence == Persistence.CONNECTION && handler == null)
			handler = origHandler.GetOutputHandler();
		if(handler != null)
			handler.Queue(FCPMessage.WithListRequestIdentifier(msg, listRequestIdentifier));
		else
			client.QueueClientRequestMessage(msg, 0);
	}

	/**
	 * @param metadata Activated by caller.
	 * @param handler
	 * @param listRequestIdentifier
	 */
	private void TrySendGeneratedMetadataMessage(IBucket metadata, FCPConnectionOutputHandler handler, string listRequestIdentifier) {
		FCPMessage msg = FCPMessage.WithListRequestIdentifier(new GeneratedMetadataMessage(identifier, global, metadata), listRequestIdentifier);
		if(persistence == Persistence.CONNECTION && handler == null)
			handler = origHandler.GetOutputHandler();
		if(handler != null)
			handler.Queue(msg);
		else
			client.QueueClientRequestMessage(msg, 0);
	}

	/**
	 * @param msg
	 * @param verbosity
	 * @param handler
	 * @param container Either container or context is required for a persistent request.
	 * @param context Can be null if container is not null.
	 */
	private void TrySendProgressMessage(FCPMessage msg, int verbosity, FCPConnectionOutputHandler handler, ClientContext context) {
	    lock (this) {
	        if(persistence != Persistence.CONNECTION)
	            progressMessage = msg;
	    }
		if(persistence == Persistence.CONNECTION && handler == null)
			handler = origHandler.GetOutputHandler();
		if(handler != null)
			handler.Queue(msg);
		else
			client.QueueClientRequestMessage(msg, verbosity);
	}

	protected internal abstract FCPMessage PersistentTagMessage();

	public override void SendPendingMessages(FCPConnectionOutputHandler handler, string listRequestIdentifier, bool includeData, bool onlyData) {
		FCPMessage msg = FCPMessage.WithListRequestIdentifier(PersistentTagMessage(), listRequestIdentifier);
		handler.Queue(msg);

		bool generated = false;
		bool fin = false;
		IBucket meta;
		lock (this) {
			generated = generatedURI != null;
			msg = FCPMessage.WithListRequestIdentifier(progressMessage, listRequestIdentifier);
			fin = finished;
			meta = generatedMetadata;
		}
		if(generated)
			TrySendGeneratedURIMessage(handler, listRequestIdentifier);
		if(meta != null)
			TrySendGeneratedMetadataMessage(meta, handler, listRequestIdentifier);
		if(msg != null)
			handler.Queue(msg);
		if(fin)
			TrySendFinalMessage(handler, listRequestIdentifier);
	}

	protected internal abstract string GetTypeName();

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override double GetSuccessFraction() {
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage)
				return ((SimpleProgressMessage)progressMessage).GetFraction();
			else return 0;
		} else
			return -1;
	}


	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override double GetTotalBlocks() {
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage)
				return ((SimpleProgressMessage)progressMessage).GetTotalBlocks();
			else return 0;
		} else
			return -1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override double GetMinBlocks() {
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage)
				return ((SimpleProgressMessage)progressMessage).GetMinBlocks();
			else return 0;
		} else
			return -1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override double GetFailedBlocks() {
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage)
				return ((SimpleProgressMessage)progressMessage).GetFailedBlocks();
			else return 0;
		} else
			return -1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override double GetFatalyFailedBlocks() {
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage)
				return ((SimpleProgressMessage)progressMessage).GetFatalyFailedBlocks();
			else return 0;
		} else
			return -1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override double GetFetchedBlocks() {
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage)
				return ((SimpleProgressMessage)progressMessage).GetFetchedBlocks();
			else return 0;
		} else
			return -1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsTotalFinalized() {
		if(!(progressMessage is SimpleProgressMessage)) return false;
		else {
			return ((SimpleProgressMessage)progressMessage).IsTotalFinalized();
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override string GetFailureReason(bool longDescription) {
		if(putFailedMessage == null)
			return null;
		string s = putFailedMessage.shortCodeDescription;
		if(longDescription && putFailedMessage.extraDescription != null)
			s += ": "+putFailedMessage.extraDescription;
		return s;
	}

	public virtual PutFailedMessage GetFailureMessage() {
		if(putFailedMessage == null)
			return null;
		return putFailedMessage;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetVarsRestart() {
	    finished = false;
	    this.putFailedMessage = null;
	    this.progressMessage = null;
	    started = false;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
