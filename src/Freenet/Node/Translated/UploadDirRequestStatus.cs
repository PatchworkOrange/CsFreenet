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

public partial class UploadDirRequestStatus : UploadRequestStatus {
	
	public UploadDirRequestStatus(string identifier, Persistence persistence, bool started,
	        bool finished, bool success, int total, int min, int fetched, JavaDate latestSuccess,
	        int fatal, int failed, JavaDate latestFailure, bool totalFinalized, short prio,
			FreenetURI finalURI, FreenetURI targetURI, InsertExceptionMode failureCode,
			string failureReasonShort, string failureReasonLong,
	        // all of the above are passed to parent
			long size, int files) : base(identifier, persistence, started, finished, success, total, min, fetched,
		      latestSuccess, fatal, failed, latestFailure, totalFinalized, prio, finalURI, 
			  targetURI, failureCode, failureReasonShort, failureReasonLong) {
		this.totalDataSize = size;
		this.totalFiles = files;
	}
	
	private readonly long totalDataSize;
	private readonly int totalFiles;

	public virtual long GetTotalDataSize() {
		return totalDataSize;
	}

	public virtual int GetNumberOfFiles() {
		return totalFiles;
	}

	public override long GetDataSize() {
		return totalDataSize;
	}

}
