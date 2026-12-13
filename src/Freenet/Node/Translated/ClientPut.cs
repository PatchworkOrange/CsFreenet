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
using DocumentType = Freenet.Client.Metadata.DocumentType;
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
public partial class ClientPut : ClientPutBase {
    internal ClientPutter putter;
	private readonly UploadFrom uploadFrom;
	/** Original filename if from disk, otherwise null. Purely for PersistentPut. */
	private readonly FileInfo origFilename;
	/** If uploadFrom==UPLOAD_FROM_REDIRECT, this is the target of the redirect */
	private readonly FreenetURI targetURI;
	private IRandomAccessBucket data;
	private readonly ClientMetadata clientMetadata;
	/** We store the size of inserted data before freeing it */
	private long finishedSize;
	/** Filename if the file has one */
	private readonly string targetFilename;
	/** If true, we are inserting a binary blob: No metadata, no URI is generated. */
	private readonly bool binaryBlob;
	private bool compressing;
	private bool compressed;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientPut));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	/**
	 * Fproxy
	 * Creates a new persistent insert.
	 * @param uri
	 *            The URI to insert data to
	 * @param identifier
	 *            The identifier of the insert
	 * @param verbosity
	 *            The verbosity bitmask
	 * @param charset TODO
	 * @param priorityClass
	 *            The priority for this insert
	 * @param persistence
	 *            The persistence type of this insert
	 * @param clientToken
	 *            The client token of this insert
	 * @param getCHKOnly
	 *            Whether only the resulting CHK is requested
	 * @param dontCompress
	 *            Whether the file should not be compressed
	 * @param maxRetries
	 *            The maximum number of retries
	 * @param uploadFromType
	 *            Where the file is uploaded from
	 * @param origFilename
	 *            The original filename
	 * @param contentType
	 *            The content type of the data
	 * @param data
	 *            The data (may be <code>null</code> if
	 *            <code>uploadFromType</code> is UPLOAD_FROM_REDIRECT)
	 * @param redirectTarget
	 *            The URI to redirect to (if <code>uploadFromType</code> is
	 *            UPLOAD_FROM_REDIRECT)
	 * @param handler
	 *            The FCP connection handler
	 * @param global
	 *            Whether this insert appears on the global queue
	 * 
	 * @throws IdentifierCollisionException
	 * @throws NotAllowedException 
	 * @throws MetadataUnresolvedException 
	 * @throws IOException 
	 * @throws InsertException 
	 */
	public ClientPut(PersistentRequestClient globalClient, FreenetURI uri, string identifier, int verbosity, 
			string charset, short priorityClass, Persistence persistence, string clientToken,
			bool getCHKOnly, bool dontCompress, int maxRetries, UploadFrom uploadFromType, FileInfo origFilename,
			string contentType, IRandomAccessBucket data, FreenetURI redirectTarget, string targetFilename, bool earlyEncode, bool canWriteClientCache, bool forkOnCacheable, int extraInsertsSingleBlock, int extraInsertsSplitfileHeaderBlock, bool realTimeFlag, InsertContext.CompatibilityMode compatMode, byte[] overrideSplitfileKey, bool binaryBlob, NodeClientCore core) : base(uri = CheckEmptySSK(uri, targetFilename, core.GetClientContext()), identifier, verbosity, charset, null, globalClient, priorityClass, persistence, null, true, getCHKOnly, dontCompress, maxRetries, earlyEncode, canWriteClientCache, forkOnCacheable, false, extraInsertsSingleBlock, extraInsertsSplitfileHeaderBlock, realTimeFlag, null, compatMode, false/*XXX ignoreUSKDatehints*/, core) {
		if(uploadFromType == UploadFrom.DISK) {
			if(!core.AllowUploadFrom(origFilename))
				throw new NotAllowedException();
			if(!(origFilename.JExists() && origFilename.CanRead()))
				throw new FileNotFoundException();
		}

		this.binaryBlob = binaryBlob;
		if(binaryBlob) contentType = null;
		this.targetFilename = targetFilename;
		this.uploadFrom = uploadFromType;
		this.origFilename = origFilename;
		// Now go through the fields one at a time
		string mimeType = contentType;
		this.clientToken = clientToken;
		IRandomAccessBucket tempData = data;
		ClientMetadata cm = new ClientMetadata(mimeType);
		bool isMetadata = false;
		if(logMINOR) Logger.Minor(this, "data = "+tempData+", uploadFrom = "+uploadFrom);
		if(uploadFrom == UploadFrom.REDIRECT) {
			this.targetURI = redirectTarget;
			Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, targetURI, cm);
			tempData = m.ToBucket(core.GetClientContext().GetBucketFactory(IsPersistentForever()));
			isMetadata = true;
		} else
			targetURI = null;

		this.data = tempData;
		this.clientMetadata = cm;

		putter = new ClientPutter(this, data, this.uri, cm, 
				ctx, priorityClass, 
				isMetadata, 
				this.uri.GetDocName() == null ? targetFilename : null, binaryBlob, core.GetClientContext(), overrideSplitfileKey, -1);
	}
	
	public ClientPut(FCPConnectionHandler handler, ClientPutMessage message, FCPServer server) : base(CheckEmptySSK(message.uri, message.targetFilename, server.GetCore().GetClientContext()), message.identifier, message.verbosity, null,
				handler, message.priorityClass, message.persistence, message.clientToken,
				message.global, message.getCHKOnly, message.dontCompress, message.localRequestOnly, message.maxRetries, message.earlyEncode, message.canWriteClientCache, message.forkOnCacheable, message.compressorDescriptor, message.extraInsertsSingleBlock, message.extraInsertsSplitfileHeaderBlock, message.realTimeFlag, message.compatibilityMode, message.ignoreUSKDatehints, server) {
		string salt = null;
		byte[] saltedHash = null;
		binaryBlob = message.binaryBlob;
		
		if(message.uploadFromType == UploadFrom.DISK) {
			if(!handler.GetServer().GetCore().AllowUploadFrom(message.origFilename))
				throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "Not allowed to upload from "+message.origFilename, identifier, global);

			if(message.fileHash != null) {
				try {
					salt = handler.connectionIdentifier + '-' + message.identifier + '-';
					saltedHash = Base64.DecodeStandard(message.fileHash);
				} catch (IllegalBase64Exception e) {
					try {
						saltedHash = Base64.Decode(message.fileHash);
					} catch (IllegalBase64Exception e1) {
						throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Can't base64 decode " + ClientPutBase.FILE_HASH, identifier, global);
					}
				}
			} else if(!handler.AllowDDAFrom(message.origFilename, false))
				throw new MessageInvalidException(ProtocolErrorMessage.DIRECT_DISK_ACCESS_DENIED, "Not allowed to upload from "+message.origFilename+". Have you done a testDDA previously ?", identifier, global);		
		}
			
		this.targetFilename = message.targetFilename;
		this.uploadFrom = message.uploadFromType;
		this.origFilename = message.origFilename;
		// Now go through the fields one at a time
		string mimeType = message.contentType;
		if(binaryBlob) {
			if(mimeType != null && !mimeType.JEquals(BinaryBlob.MIME_TYPE)) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "No MIME type allowed when inserting a binary blob", identifier, global);
			}
		}
		if(mimeType == null && origFilename != null) {
			mimeType = DefaultMIMETypes.GuessMIMEType(origFilename.GetName(), true);
		}
		if ((mimeType == null) && (targetFilename != null)) {
			mimeType = DefaultMIMETypes.GuessMIMEType(targetFilename, true);
		}
		if(mimeType != null && mimeType.JIsEmpty()) mimeType = null;
		if(mimeType != null && !DefaultMIMETypes.IsPlausibleMIMEType(mimeType)) {
			throw new MessageInvalidException(ProtocolErrorMessage.BAD_MIME_TYPE, "Bad MIME type in Metadata.ContentType", identifier, global);
		}
		
		clientToken = message.clientToken;
		IRandomAccessBucket tempData = message.GetRandomAccessBucket();
		ClientMetadata cm = new ClientMetadata(mimeType);
		bool isMetadata = false;
		if(logMINOR) Logger.Minor(this, "data = "+tempData+", uploadFrom = "+uploadFrom);
		if(uploadFrom == UploadFrom.REDIRECT) {
			this.targetURI = message.redirectTarget;
			Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, targetURI, cm);
			try {
	            tempData = m.ToBucket(server.GetCore().GetClientContext().GetBucketFactory(IsPersistentForever()));
			} catch (MetadataUnresolvedException e) {
				// Impossible
				Logger.Error(this, "Impossible: "+e, e);
				this.data = null;
				clientMetadata = cm;
				putter = null;
				// This is *not* an InsertException since we don't register it: it's a protocol error.
				throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR, "Impossible: metadata unresolved: "+e, identifier, global);
			}
			isMetadata = true;
		} else
			targetURI = null;
		this.data = tempData;
		this.clientMetadata = cm;
		
		// Check the hash : allow it to be null for backward compatibility and if testDDA is allowed
		if(salt != null) {
			MessageDigest md = SHA256.GetMessageDigest();
			byte[] foundHash;
			md.Update(salt.JGetBytesUtf8());
			Stream @is = null;
			try {
				@is = data.GetInputStream();
				SHA256.Hash(@is, md);
			} catch (IOException e) {
				Logger.Error(this, "Got IOE: " + e.Message, e);
				throw new MessageInvalidException(ProtocolErrorMessage.COULD_NOT_READ_FILE,
						"Unable to access file: " + e, identifier, global);
			} finally {
				Closer.Close(@is);
			}
			foundHash = md.Digest();

			if(logMINOR) Logger.Minor(this, "FileHash result : we found " + Base64.Encode(foundHash) + " and were given " + Base64.Encode(saltedHash) + '.');

			if(!JavaArrays.Equals(saltedHash, foundHash))
				throw new MessageInvalidException(ProtocolErrorMessage.DIRECT_DISK_ACCESS_DENIED, "The hash doesn't match! (salt used : \""+salt+"\")", identifier, global);
		}
		
		if(logMINOR) Logger.Minor(this, "data = "+data+", uploadFrom = "+uploadFrom);
		putter = new ClientPutter(this, data, this.uri, cm, 
				ctx, priorityClass, 
				isMetadata,
				this.uri.GetDocName() == null ? targetFilename : null, binaryBlob, server.GetCore().GetClientContext(), message.overrideSplitfileCryptoKey, message.metadataThreshold);
	}
	
	protected internal ClientPut() {
	    // For serialization.
	    uploadFrom = null;
	    origFilename = null;
	    targetURI = null;
	    clientMetadata = null;
	    finishedSize = 0;
	    targetFilename = null;
	    binaryBlob = false;
	}
	
	internal override void Register(bool noTags) {
		if(persistence != Persistence.CONNECTION)
			client.Register(this);
		if(persistence != Persistence.CONNECTION && !noTags) {
			FCPMessage msg = PersistentTagMessage();
			client.QueueClientRequestMessage(msg, 0);
		}
	}
	
	public override void Start(ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Starting "+this+" : "+identifier);
		lock (this) {
			if(finished) return;
		}
		try {
			putter.Start(false, context);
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
		} catch (InsertException e) {
			lock (this) {
				started = true;
			}
			OnFailure(e, null);
		} catch (Exception t) {
			lock (this) {
				started = true;
			}
			OnFailure(new InsertException(InsertExceptionMode.INTERNAL_ERROR, t, null), null);
		}
	}

	protected internal override void FreeData() {
		IBucket d;
		lock (this) {
			d = data;
			data = null;
			if(d == null) return;
			finishedSize = d.Size();
		}
		d.Free();
	}
	
	protected internal override Freenet.Client.Async.ClientRequester GetClientRequest() {
		return putter;
	}

	protected internal override FCPMessage PersistentTagMessage() {
		if (putter == null)
			Logger.Error(this, "putter == null", new Exception("error"));
		// FIXME end
		return new PersistentPut(identifier, publicURI, uri, verbosity, priorityClass, uploadFrom, targetURI, 
				persistence, origFilename, clientMetadata.GetMIMEType(), client.isGlobalQueue,
				GetDataSize(), clientToken, started, ctx.maxInsertRetries, targetFilename, binaryBlob, this.ctx.GetCompatibilityMode(), this.ctx.dontCompress, this.ctx.compressorDescriptor, IsRealTime(), putter != null ? putter.GetSplitfileCryptoKey() : null);
	}

	private bool IsRealTime() {
		// FIXME: remove debug code
		if (lowLevelClient == null) {
			// This can happen but only due to data corruption - old databases on which various bugs have resulted in it getting deleted, and also possibly failed deletions.
			Logger.Error(this, "lowLevelClient == null", new Exception("error"));
			return false;
		}
		return lowLevelClient.RealTimeFlag();
	}

	protected internal override string GetTypeName() {
		return "PUT";
	}

	public override bool HasSucceeded() {
		return succeeded;
	}

	public virtual FreenetURI GetFinalURI() {
		return generatedURI;
	}

	public virtual bool IsDirect() {
		return uploadFrom == UploadFrom.DIRECT;
	}

	public virtual FileInfo GetOrigFilename() {
		if(uploadFrom != UploadFrom.DISK)
			return null;
		return origFilename;
	}

	public virtual long GetDataSize() {
		if(data == null)
			return finishedSize;
		else {
			return data.Size();
		}
	}

	public virtual string GetMIMEType() {
		return clientMetadata.GetMIMEType();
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
		return putter.CanRestart();
	}

	public override bool Restart(ClientContext context, bool disableFilterData) {
		if(!CanRestart()) return false;
		SetVarsRestart();
		try {
			if(client != null) {
				RequestStatusCache cache = client.GetRequestStatusCache();
				if(cache != null) {
					cache.UpdateStarted(identifier, false);
				}
			}
			if(putter.Restart(context)) {
				lock (this) {
					generatedURI = null;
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
		} catch (InsertException e) {
			OnFailure(e, null);
			return false;
		}
	}
	
	public override void SetVarsRestart() {
		base.SetVarsRestart();
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.UpdateCompressionStatus(identifier, IsCompressing());
			}
		}
	}
	
	public override void RequestWasRemoved(ClientContext context) {
		if(persistence == Persistence.FOREVER) {
			putter = null;
		}
		base.RequestWasRemoved(context);
	}
	
	public partial class COMPRESS_STATE : JavaEnum<COMPRESS_STATE> {
	public static readonly COMPRESS_STATE WAITING = new COMPRESS_STATE(0, "WAITING");
	public static readonly COMPRESS_STATE COMPRESSING = new COMPRESS_STATE(1, "COMPRESSING");
	public static readonly COMPRESS_STATE WORKING = new COMPRESS_STATE(2, "WORKING");

	internal COMPRESS_STATE(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	/** Probably not meaningful for ClientPutDir's */
	public virtual COMPRESS_STATE IsCompressing() {
		if(ctx.dontCompress) return COMPRESS_STATE.WORKING;
		lock (this) {
			if(!compressed) return COMPRESS_STATE.WAITING; // An insert starts at compressing
			// The progress message persists... so we need to know whether we have
			// started compressing *SINCE RESTART*.
			if(compressing) return COMPRESS_STATE.COMPRESSING;
			return COMPRESS_STATE.WORKING;
		}
	}

	protected internal override void OnStartCompressing() {
		lock (this) {
		    if(compressed) return;
			compressing = true;
		}
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.UpdateCompressionStatus(identifier, COMPRESS_STATE.COMPRESSING);
			}
		}
	}

	protected internal override void OnStopCompressing() {
		lock (this) {
		    if(compressed) return; // Race condition possible
			compressing = false;
			compressed = true;
		}
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.UpdateCompressionStatus(identifier, COMPRESS_STATE.WORKING);
			}
		}
	}

	internal override RequestStatus GetStatus() {
		FreenetURI finalURI = GetFinalURI();
		InsertExceptionMode failureCode = null;
		string failureReasonShort = null;
		string failureReasonLong = null;
		if(putFailedMessage != null) {
			failureCode = putFailedMessage.code;
			failureReasonShort = putFailedMessage.GetShortFailedMessage();
			failureReasonShort = putFailedMessage.GetLongFailedMessage();
		}
		string mimeType = null;
		if(persistence == Persistence.FOREVER) {
			mimeType = clientMetadata.GetMIMEType();
		}
		FileInfo fnam = GetOrigFilename();
		if(fnam != null) fnam = new FileInfo(fnam.GetPath());
		
		int total=0, min=0, fetched=0, fatal=0, failed=0;
		// See ClientRequester.getLatestSuccess() for why this defaults to current time.
		JavaDate latestSuccess = new JavaDate();
		JavaDate latestFailure = null;
		bool totalFinalized = false;
		
		if(progressMessage != null) {
			if(progressMessage is SimpleProgressMessage) {
				SimpleProgressMessage msg = (SimpleProgressMessage)progressMessage;
				total = (int) msg.GetTotalBlocks();
				min = (int) msg.GetMinBlocks();
				fetched = (int) msg.GetFetchedBlocks();
				latestSuccess = msg.GetLatestSuccess();
				fatal = (int) msg.GetFatalyFailedBlocks();
				failed = (int) msg.GetFailedBlocks();
				latestFailure = msg.GetLatestFailure();
				totalFinalized = msg.IsTotalFinalized();
			}
		}
		
        return new UploadFileRequestStatus(
            identifier, persistence, started, finished, succeeded, total, min, fetched,
            latestSuccess, fatal, failed, latestFailure, totalFinalized, priorityClass, finalURI,
            uri, failureCode, failureReasonShort, failureReasonLong, GetDataSize(), mimeType,
            fnam, IsCompressing());
	}
	
	protected internal override void InnerResume(ClientContext context) {
	    if(data != null)
	        data.OnResume(context);
	}

    internal override RequestType GetType() {
        return RequestType.PUT;
    }

    public override bool FullyResumed() {
        // FIXME we might need this in future.
        return false;
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
