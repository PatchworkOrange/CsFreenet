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
using RequestType = Freenet.Clients.Fcp.RequestIdentifier.RequestType;
using ManifestElement = Freenet.Support.Api.ManifestElement;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class ClientPutDir : ClientPutBase {
    private IDictionary<string, object> manifestElements;
	private ManifestPutter putter;
	private readonly string defaultName;
	private readonly long totalSize;
	private readonly int numberOfFiles;
	private readonly bool wasDiskPut;
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientPutDir));
	private readonly byte[] overrideSplitfileCryptoKey;
	
	private static readonly bool __staticInit1 = StaticInit1();
	
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	
	}

	public ClientPutDir(FCPConnectionHandler handler, ClientPutDirMessage message, 
			IDictionary<string, object> manifestElements, bool wasDiskPut, FCPServer server) : base(CheckEmptySSK(message.uri, message.targetFilename != null ? message.targetFilename : "site", server.GetCore().GetClientContext()), message.identifier, message.verbosity, null,
				handler, message.priorityClass, message.persistence, message.clientToken,
				message.global, message.getCHKOnly, message.dontCompress, message.localRequestOnly, message.maxRetries, message.earlyEncode, message.canWriteClientCache, message.forkOnCacheable, message.compressorDescriptor, message.extraInsertsSingleBlock, message.extraInsertsSplitfileHeaderBlock, message.realTimeFlag, message.compatibilityMode, message.ignoreUSKDatehints, server) {
		this.wasDiskPut = wasDiskPut;
		this.overrideSplitfileCryptoKey = message.overrideSplitfileCryptoKey;
		
		// objectOnNew is called once, objectOnUpdate is never called, yet manifestElements get blanked anyway!
		
		this.manifestElements = new JavaHashMap<string,object>();
		this.manifestElements.PutAll(manifestElements);
		
//		this.manifestElements = manifestElements;
		
//		this.manifestElements = new HashMap<String, Object>();
//		this.manifestElements.putAll(manifestElements);
		this.defaultName = message.defaultName;
		MakePutter(server.GetCore().GetClientContext());
		if(putter != null) {
			numberOfFiles = putter.CountFiles();
			totalSize = putter.TotalSize();
		} else {
			numberOfFiles = -1;
			totalSize = -1;
		}
		if(logMINOR) Logger.Minor(this, "Putting dir "+identifier+" : "+priorityClass);
	}

	/**
	 * Fproxy
	*	Puts a disk dir
	 * @throws TooManyFilesInsertException 
	 * @throws InsertException 
	*/
	public ClientPutDir(PersistentRequestClient client, FreenetURI uri, string identifier, int verbosity, short priorityClass, Persistence persistence, string clientToken, bool getCHKOnly, bool dontCompress, int maxRetries, FileInfo dir, string defaultName, bool allowUnreadableFiles, bool includeHiddenFiles, bool global, bool earlyEncode, bool canWriteClientCache, bool forkOnCacheable, int extraInsertsSingleBlock, int extraInsertsSplitfileHeaderBlock, bool realTimeFlag, byte[] overrideSplitfileCryptoKey, NodeClientCore core) : base(CheckEmptySSK(uri, "site", core.GetClientContext()), identifier, verbosity , null, null, client, priorityClass, persistence, clientToken, global, getCHKOnly, dontCompress, maxRetries, earlyEncode, canWriteClientCache, forkOnCacheable, false, extraInsertsSingleBlock, extraInsertsSplitfileHeaderBlock, realTimeFlag, null, InsertContext.CompatibilityMode.COMPAT_DEFAULT, false/*XXX ignoreUSKDatehints*/, core) {
		wasDiskPut = true;
		this.overrideSplitfileCryptoKey = overrideSplitfileCryptoKey;
		this.manifestElements = MakeDiskDirManifest(dir, "", allowUnreadableFiles, includeHiddenFiles);
		this.defaultName = defaultName;
		MakePutter(core.GetClientContext());
		if(putter != null) {
			numberOfFiles = putter.CountFiles();
			totalSize = putter.TotalSize();
		} else {
			numberOfFiles = -1;
			totalSize = -1;
		}
		if(logMINOR) Logger.Minor(this, "Putting dir "+identifier+" : "+priorityClass);
	}

	public ClientPutDir(PersistentRequestClient client, FreenetURI uri, string identifier, int verbosity, short priorityClass, Persistence persistence, string clientToken, bool getCHKOnly, bool dontCompress, int maxRetries, IDictionary<string, object> elements, string defaultName, bool global, bool earlyEncode, bool canWriteClientCache, bool forkOnCacheable, int extraInsertsSingleBlock, int extraInsertsSplitfileHeaderBlock, bool realTimeFlag, byte[] overrideSplitfileCryptoKey, NodeClientCore core) : base(CheckEmptySSK(uri, "site", core.GetClientContext()), identifier, verbosity , null, null, client, priorityClass, persistence, clientToken, global, getCHKOnly, dontCompress, maxRetries, earlyEncode, canWriteClientCache, forkOnCacheable, false, extraInsertsSingleBlock, extraInsertsSplitfileHeaderBlock, realTimeFlag, null, InsertContext.CompatibilityMode.COMPAT_DEFAULT, false/*XXX ignoreUSKDatehints*/, core) {
		wasDiskPut = false;
		this.overrideSplitfileCryptoKey = overrideSplitfileCryptoKey;
		this.manifestElements = elements;
		this.defaultName = defaultName;
		MakePutter(core.GetClientContext());
		if(putter != null) {
			numberOfFiles = putter.CountFiles();
			totalSize = putter.TotalSize();
		} else {
			numberOfFiles = -1;
			totalSize = -1;
		}
		if(logMINOR) Logger.Minor(this, "Putting data from custom buckets "+identifier+" : "+priorityClass);
	}
	
	protected internal ClientPutDir() {
	    // For serialization.
	    defaultName = null;
	    totalSize = 0;
	    numberOfFiles = 0;
	    wasDiskPut = false;
	    overrideSplitfileCryptoKey = null;
	}

	internal override void Register(bool noTags) {
		if(persistence != Persistence.CONNECTION)
			client.Register(this);
		if(persistence != Persistence.CONNECTION && !noTags) {
			FCPMessage msg = PersistentTagMessage();
			client.QueueClientRequestMessage(msg, 0);
		}
	}
	
	private IDictionary<string, object> MakeDiskDirManifest(FileInfo dir, string prefix, bool allowUnreadableFiles, bool includeHiddenFiles) {

		IDictionary<string, object> map = new JavaHashMap<string, object>();
		FileInfo[] files = dir.ListFiles();
		
		if(files == null)
			throw new ArgumentException("No such directory");

		foreach (FileInfo f in files) {
			
    		if(f.IsHidden() && !includeHiddenFiles) continue;

			if (f.JExists() && f.CanRead()) {
				if(f.IsFile()) {
					FileBucket bucket = new FileBucket(f, true, false, false, false);
					if(logMINOR)
						Logger.Minor(this, "Add file : " + f.GetAbsolutePath());
					
					map.JPut(f.GetName(), new ManifestElement(f.GetName(), prefix + f.GetName(), bucket, DefaultMIMETypes.GuessMIMEType(f.GetName(), true), f.Length));
				} else if(f.IsDirectory()) {
					if(logMINOR)
						Logger.Minor(this, "Add dir : " + f.GetAbsolutePath());
					
					map.JPut(f.GetName(), MakeDiskDirManifest(f, prefix + f.GetName() + "/", allowUnreadableFiles, includeHiddenFiles));
				} else {
					if(!allowUnreadableFiles)
						throw new FileNotFoundException("Not a file and not a directory : " + f);
				}
			} else if (!allowUnreadableFiles)
				throw new FileNotFoundException("The file does not exist or is unreadable : " + f);
			
		}

		return map;
	}
	
	private void MakePutter(ClientContext context) {
	    putter = new DefaultManifestPutter(this,
	            manifestElements, priorityClass, uri, defaultName, ctx,
	            persistence == Persistence.FOREVER, overrideSplitfileCryptoKey, context);
	}

	public override void Start(ClientContext context) {
		if(finished) return;
		if(started) return;
		try {
			if(putter != null)
				putter.Start(context);

			started = true;
			if(client != null) {
				RequestStatusCache cache = client.GetRequestStatusCache();
				if(cache != null) {
					cache.UpdateStarted(identifier, true);
				}
			}
			if(logMINOR) Logger.Minor(this, "Started "+putter+" for "+this+" persistence="+persistence);
			if(persistence != Persistence.CONNECTION && !finished) {
				FCPMessage msg = PersistentTagMessage();
				client.QueueClientRequestMessage(msg, 0);
			}
		} catch (InsertException e) {
			started = true;
			OnFailure(e, null);
		}
	}
	
	public override void OnLostConnection(ClientContext context) {
		if(persistence == Persistence.CONNECTION)
			Cancel(context);
		// otherwise ignore
	}
	
	protected internal override void FreeData() {
		if(logMINOR) Logger.Minor(this, "freeData() on "+this+" persistence type = "+persistence);
		lock (this) {
			if(manifestElements == null) {
				if(logMINOR)
					Logger.Minor(this, "manifestElements = "+manifestElements, new Exception("error"));
				return;
			}
		}
		if(logMINOR) Logger.Minor(this, "freeData() more on "+this+" persistence type = "+persistence);
		// We have to commit everything, so activating everything here doesn't cost us much memory...?
		FreeData(manifestElements);
		manifestElements = null;
	}
	
	private void FreeData(IDictionary<string, object> manifestElements) {
		if(logMINOR) Logger.Minor(this, "freeData() inner on "+this+" persistence type = "+persistence+" size = "+manifestElements.Size());
		foreach (object o in manifestElements.Values) {
			if(o is IDictionary<string, object>) {
				FreeData((IDictionary<string, object>) o);
			} else {
				ManifestElement e = (ManifestElement) o;
				if(logMINOR) Logger.Minor(this, "Freeing "+e);
				e.FreeData();
			}
		}
	}

	protected internal override ClientRequester GetClientRequest() {
		return putter;
	}

	protected internal override FCPMessage PersistentTagMessage() {
		// FIXME: remove debug code
		if (lowLevelClient == null)
			Logger.Error(this, "lowLevelClient == null", new Exception("error"));
		if (putter == null)
			Logger.Error(this, "putter == null", new Exception("error"));
		// FIXME end
		return new PersistentPutDir(identifier, publicURI, uri, verbosity, priorityClass,
				persistence, global, defaultName, manifestElements, clientToken, started, ctx.maxInsertRetries, ctx.dontCompress, ctx.compressorDescriptor, wasDiskPut, IsRealTime(), putter != null ? putter.GetSplitfileCryptoKey() : null, this.ctx.GetCompatibilityMode());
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
		return "PUTDIR";
	}

	public override bool HasSucceeded() {
		return succeeded;
	}

	public virtual FreenetURI GetFinalURI() {
		return generatedURI;
	}

	public virtual int GetNumberOfFiles() {
		return numberOfFiles;
	}

	public virtual long GetTotalDataSize() {
		return totalSize;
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
		return true;
	}

	public override bool Restart(ClientContext context, bool disableFilterData) {
		if(!CanRestart()) return false;
		SetVarsRestart();
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.UpdateStarted(identifier, false);
			}
		}
		try {
			MakePutter(context);
		} catch (TooManyFilesInsertException e) {
			this.OnFailure(new InsertException(e), null);
		}
		Start(context);
		return true;
	}

	public virtual void OnFailure(FetchException e, ClientGetter state) {}

	public virtual void OnSuccess(FetchResult result, ClientGetter state) {}
	
	public override void OnSuccess(BaseClientPutter state) {
		base.OnSuccess(state);
	}
	
	public override void OnFailure(InsertException e, BaseClientPutter state) {
		base.OnFailure(e, state);
	}

	public override void RequestWasRemoved(ClientContext context) {
		if(persistence == Persistence.FOREVER) {
			putter = null;
		}
		base.RequestWasRemoved(context);
	}

	protected internal override void OnStartCompressing() {
		// Ignore
	}

	protected internal override void OnStopCompressing() {
		// Ignore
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
		
		return new UploadDirRequestStatus(
		    identifier, persistence, started, finished, succeeded, total, min, fetched,
		    latestSuccess, fatal, failed, latestFailure, totalFinalized, priorityClass, finalURI,
		    uri, failureCode, failureReasonShort, failureReasonLong, totalSize, numberOfFiles);
	}
	
	protected internal override void InnerResume(ClientContext context) {
	    ContainerInserter.ResumeMetadata(manifestElements, context);
	}

    internal override RequestType GetType() {
        return RequestType.PUTDIR;
    }

    public override bool FullyResumed() {
        return false;
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			
			public override void ShouldUpdate() {
			}
		
	}
}
