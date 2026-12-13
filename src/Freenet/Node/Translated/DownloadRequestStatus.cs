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
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/** Cached status of a download of a file i.e. a ClientGet */
public partial class DownloadRequestStatus : RequestStatus {
	
	private FetchExceptionMode failureCode;
	private string failureReasonShort;
	private string failureReasonLong;
	// These can be guesses
	private string mimeType;
	private long dataSize;
	// Null = to temp space
	private readonly FileInfo destFilename;
	private Freenet.Client.InsertContext.CompatibilityMode[] detectedCompatModes;
	private byte[] detectedSplitfileKey;
	private FreenetURI uri;
	internal bool filterData;
	internal IBucket dataShadow;
	public readonly bool overriddenDataType;
	private bool detectedDontCompress;
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetFinished(bool success, long dataSize, string mimeType, 
	        FetchExceptionMode failureCode, string failureReasonLong, string failureReasonShort, IBucket dataShadow, bool filtered) {
		SetFinished(success);
		if(mimeType == null && (failureCode == FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME || failureCode == FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME)) {
			Logger.Error(this, "MIME type is null but failure code is "+FetchException.GetMessage(failureCode)+" for "+GetIdentifier()+" : "+uri, new Exception("error"));
		}
		this.dataSize = dataSize;
		this.mimeType = mimeType;
		this.failureCode = failureCode;
		this.failureReasonLong = failureReasonLong;
		this.failureReasonShort = failureReasonShort;
		this.dataShadow = dataShadow;
		this.filterData = filtered;
	}
	
	internal DownloadRequestStatus(string identifier, Persistence persistence, bool started, bool finished, 
			bool success, int total, int min, int fetched, JavaDate latestSuccess, int fatal,
			int failed, JavaDate latestFailure, bool totalFinalized, short prio,
			// all above these passed to parent
			FetchExceptionMode failureCode, string mime, long size, FileInfo dest,
			Freenet.Client.InsertContext.CompatibilityMode[] compat, byte[] splitfileKey, FreenetURI uri, string failureReasonShort, string failureReasonLong, bool overriddenDataType, IBucket dataShadow, bool filterData, bool dontCompress) : base(identifier, persistence, started, finished, success, total, min, fetched,
		      latestSuccess, fatal, failed, latestFailure, totalFinalized, prio) {
		if(mime == null && (failureCode == FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME || failureCode == FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME)) {
			Logger.Error(this, "MIME type is null but failure code is "+FetchException.GetMessage(failureCode)+" for "+identifier+" : "+uri, new Exception("error"));
		}
		this.overriddenDataType = overriddenDataType;
		this.failureCode = failureCode;
		this.mimeType = mime;
		this.dataSize = size;
		this.destFilename = dest;
		this.detectedCompatModes = compat;
		this.detectedSplitfileKey = splitfileKey;
		this.uri = uri;
		this.failureReasonShort = failureReasonShort;
		this.failureReasonLong = failureReasonLong;
		this.dataShadow = dataShadow;
		this.filterData = filterData;
		this.detectedDontCompress = dontCompress;
	}
	
	public virtual bool ToTempSpace() {
		return destFilename == null;
	}

	public virtual FetchExceptionMode GetFailureCode() {
		return failureCode;
	}

	public virtual string GetMIMEType() {
		return mimeType;
	}

	public override long GetDataSize() {
		return dataSize;
	}

	public virtual FileInfo GetDestFilename() {
		return destFilename;
	}

	public virtual Freenet.Client.InsertContext.CompatibilityMode[] GetCompatibilityMode() {
		return detectedCompatModes;
	}

	public virtual byte[] GetOverriddenSplitfileCryptoKey() {
		return detectedSplitfileKey;
	}

	public override FreenetURI GetURI() {
		return uri;
	}

	public override string GetFailureReason(bool longDescription) {
		if(longDescription)
			return failureReasonLong;
		else
			return failureReasonShort;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateDetectedCompatModes(
			InsertContext.CompatibilityMode[] compatModes, bool dontCompress) {
		this.detectedCompatModes = compatModes;
		this.detectedDontCompress = dontCompress;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateDetectedSplitfileKey(byte[] splitfileKey) {
		this.detectedSplitfileKey = splitfileKey;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateExpectedMIME(string foundDataMimeType) {
		this.mimeType = foundDataMimeType;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateExpectedDataLength(long dataLength) {
		this.dataSize = dataLength;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IBucket GetDataShadow() {
		return dataShadow;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void Redirect(FreenetURI redirect) {
		this.uri = redirect;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool DetectedDontCompress() {
		return detectedDontCompress;
	}

	public override string GetPreferredFilename() {
		if(destFilename != null)
			return destFilename.GetName();
		if(uri != null && 
				(uri.HasMetaStrings() || uri.GetDocName() != null))
			return uri.GetPreferredFilename();
		return null;
	}

}
