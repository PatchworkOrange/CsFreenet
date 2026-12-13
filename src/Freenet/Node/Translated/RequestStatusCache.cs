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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using COMPRESS_STATE = Freenet.Clients.Fcp.ClientPut.COMPRESS_STATE;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/** Per-PersistentRequestClient cache of status of requests. */
public partial class RequestStatusCache {
	
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestStatusCache));


	private readonly List<RequestStatus> downloads;
	private readonly List<RequestStatus> uploads;
	private readonly IDictionary<string, RequestStatus> requestsByIdentifier;
	private readonly MultiValueTable<FreenetURI, DownloadRequestStatus> downloadsByURI;
	private readonly MultiValueTable<FreenetURI, RequestStatus> uploadsByFinalURI;
	
	internal RequestStatusCache() {
		downloads = new List<RequestStatus>();
		uploads = new List<RequestStatus>();
		requestsByIdentifier = new JavaHashMap<string, RequestStatus>();
		downloadsByURI = new MultiValueTable<FreenetURI, DownloadRequestStatus>();
		uploadsByFinalURI = new MultiValueTable<FreenetURI, RequestStatus>();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void AddDownload(DownloadRequestStatus status) {
		RequestStatus old = 
			requestsByIdentifier.JPut(status.GetIdentifier(), status);
		if(logMINOR) Logger.Minor(this, "Starting download "+status.GetIdentifier());
		if(old == status) return;
		if(old != null)
		    downloads.JRemove(old);
		downloads.JAdd(status);
		downloadsByURI.JPut(status.GetURI(), status);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void AddUpload(UploadRequestStatus status) {
		RequestStatus old = 
			requestsByIdentifier.JPut(status.GetIdentifier(), status);
		if(old == status) return;
		if(logMINOR) Logger.Minor(this, "Starting upload "+status.GetIdentifier());
		if(old != null)
		    uploads.JRemove(old);
		uploads.JAdd(status);
		FreenetURI uri = status.GetURI();
		if(uri != null)
			uploadsByFinalURI.JPut(uri, status);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void FinishedDownload(string identifier, bool success, long dataSize, 
			string mimeType, FetchExceptionMode failureCode, string failureReasonLong, string failureReasonShort, IBucket dataShadow, bool filtered) {
		DownloadRequestStatus status = (DownloadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.SetFinished(success, dataSize, mimeType, failureCode, failureReasonLong,
				failureReasonShort, dataShadow, filtered);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void GotFinalURI(string identifier, FreenetURI finalURI) {
		UploadRequestStatus status = (UploadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		if(status.GetFinalURI() == null)
			// No final URI set yet, put into the index.
			uploadsByFinalURI.JPut(finalURI, status);
		status.SetFinalURI(finalURI);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void FinishedUpload(string identifier, bool success,  
			FreenetURI finalURI, InsertExceptionMode failureCode, string failureReasonShort, 
			string failureReasonLong) {
		UploadRequestStatus status = (UploadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		if(status.GetFinalURI() == null && finalURI != null)
			// No final URI set yet, put into the index.
			uploadsByFinalURI.JPut(finalURI, status);
		status.SetFinished(success, finalURI, failureCode, failureReasonShort, failureReasonLong);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateStatus(string identifier, SplitfileProgressEvent @event) {
		RequestStatus status = requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.UpdateStatus(@event);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateDetectedCompatModes(string identifier, InsertContext.CompatibilityMode[] compatModes, byte[] splitfileKey, bool dontCompress) {
		DownloadRequestStatus status = (DownloadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.UpdateDetectedCompatModes(compatModes, dontCompress);
		status.UpdateDetectedSplitfileKey(splitfileKey);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void RemoveByIdentifier(string identifier) {
		RequestStatus status = requestsByIdentifier.JRemove(identifier);
		if(status == null) return;
		if(status is DownloadRequestStatus) {
			downloads.JRemove(status);
			FreenetURI uri = status.GetURI();
			; // Assert(uri != null)
			downloadsByURI.RemoveElement(uri, (DownloadRequestStatus) status);
		} else if(status is UploadRequestStatus) {
			uploads.JRemove(status);
			FreenetURI uri = ((UploadRequestStatus) status).GetFinalURI();
			if(uri != null)
				uploadsByFinalURI.RemoveElement(uri, status);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void Clear() {
		downloads.Clear();
		uploads.Clear();
		requestsByIdentifier.Clear();
		downloadsByURI.Clear();
		uploadsByFinalURI.Clear();
	}

	public virtual void UpdateCompressionStatus(string identifier,
			COMPRESS_STATE compressing) {
		UploadFileRequestStatus status = (UploadFileRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.UpdateCompressionStatus(compressing);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddTo(IList<RequestStatus> status) {
		// FIXME is it better to just synchronize on the RequestStatusCache when
		// rendering the downloads page, and when updating? Ugly though ...
		foreach (RequestStatus req in requestsByIdentifier.Values)
			status.JAdd(req.Clone());
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateExpectedMIME(string identifier, string foundDataMimeType) {
		DownloadRequestStatus status = (DownloadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.UpdateExpectedMIME(foundDataMimeType);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateExpectedDataLength(string identifier, long expectedDataLength) {
		DownloadRequestStatus status = (DownloadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.UpdateExpectedDataLength(expectedDataLength);
	}

	public virtual void SetPriority(string identifier, short newPriorityClass) {
		RequestStatus status = requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.SetPriority(newPriorityClass);
	}
	
	/** Restart a request. Caller should call ,false first, at which point we setStarted,
	 * and ,true when it has actually started (a race condition means we don't setStarted
	 * at that point since it's possible the success/failure callback might happen first). */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateStarted(string identifier, bool started) {
		RequestStatus status = requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		
		if(!started)
			// Caller should call with false first, so we only need to unset finished when setting started=false.
			status.Restart(false);
		else
			// Already restarted, just set started = true.
			status.SetStarted(started);
	}
	
	/** Restart a download. Caller should call ,false first, at which point we setStarted,
	 * and ,true when it has actually started (a race condition means we don't setStarted
	 * at that point since it's possible the success/failure callback might happen first).
	 * @param redirect If non-null, the request followed a redirect. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateStarted(string identifier, FreenetURI redirect) {
		DownloadRequestStatus status = (DownloadRequestStatus) requestsByIdentifier.JGet(identifier);
		if(status == null) return; // Can happen during cancel etc.
		status.Restart(false);
		if(redirect != null) {
			downloadsByURI.JRemove(status.GetURI());
			status.Redirect(redirect);
			downloadsByURI.JPut(redirect, status);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual CacheFetchResult GetShadowBucket(FreenetURI key, bool noFilter) {
		foreach (DownloadRequestStatus download in downloadsByURI.GetAllAsList(key)) {
			IBucket data = download.GetDataShadow();
			if (data == null) {
				continue;
			}
			if (data.Size() == 0) {
				continue;
			}
			if (noFilter && download.filterData) {
				continue;
			}
			// FIXME it probably *is* worth the effort to allow this when it is overridden on the fetcher, since the user changed the type???
			if (download.overriddenDataType) {
				continue;
			}
			return new CacheFetchResult(
				new ClientMetadata(download.GetMIMEType()),
				new NoFreeBucket(data),
				download.filterData
			);
		}
		return null;
	}

}
