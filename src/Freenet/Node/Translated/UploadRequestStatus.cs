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
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/** Base class for cached status of uploads */
public abstract partial class UploadRequestStatus : RequestStatus {
	
	private FreenetURI finalURI;
	private readonly FreenetURI targetURI;
	private InsertExceptionMode failureCode;
	private string failureReasonShort;
	private string failureReasonLong;
	
	internal UploadRequestStatus(string identifier, Persistence persistence, bool started, bool finished, 
			bool success, int total, int min, int fetched, JavaDate latestSuccess, int fatal,
			int failed, JavaDate latestFailure, bool totalFinalized, short prio,
			// all of the above are passed to parent
			FreenetURI finalURI, FreenetURI targetURI, InsertExceptionMode failureCode,
			string failureReasonShort, string failureReasonLong) : base(identifier, persistence, started, finished, success, total, min, fetched,
		      latestSuccess, fatal, failed, latestFailure, totalFinalized, prio) {
		this.finalURI = finalURI;
		this.targetURI = targetURI;
		this.failureCode = failureCode;
		this.failureReasonShort = failureReasonShort;
		this.failureReasonLong = failureReasonLong;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetFinished(bool success, FreenetURI finalURI, InsertExceptionMode failureCode, 
			string failureReasonShort, string failureReasonLong) {
		SetFinished(success);
		this.finalURI = finalURI;
		this.failureCode = failureCode;
		this.failureReasonShort = failureReasonShort;
		this.failureReasonLong = failureReasonLong;
	}


	public virtual FreenetURI GetFinalURI() {
		return finalURI;
	}
	
	public virtual FreenetURI GetTargetURI() {
		return targetURI;
	}

	public override FreenetURI GetURI() {
		return finalURI;
	}

	public abstract override long GetDataSize();

	public override string GetFailureReason(bool longDescription) {
		return longDescription ? failureReasonLong : failureReasonShort;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetFinalURI(FreenetURI finalURI2) {
		this.finalURI = finalURI2;
	}
	
	public override string GetPreferredFilename() {
		FreenetURI uri = GetFinalURI();
		if(uri != null && 
				(uri.HasMetaStrings() || uri.GetDocName() != null))
			return uri.GetPreferredFilename();
		uri = GetTargetURI();
		if(uri != null && 
				(uri.HasMetaStrings() || uri.GetDocName() != null))
			return uri.GetPreferredFilename();
		return null;
	}

}
