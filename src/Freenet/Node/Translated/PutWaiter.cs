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

namespace Freenet.Client;

/** Provides a blocking wrapper for an insert. Used for simple blocking APIs such as HighLevelSimpleClient. */
public partial class PutWaiter : IClientPutCallback {

	private bool finished;
	private bool succeeded;
	private FreenetURI uri;
	private InsertException error;
	internal IRequestClient client;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PutWaiter));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public PutWaiter(IRequestClient client) {
	    this.client = client;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnSuccess(BaseClientPutter state) {
		succeeded = true;
		finished = true;
		Monitor.PulseAll(this);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnFailure(InsertException e, BaseClientPutter state) {
		error = e;
		finished = true;
		Monitor.PulseAll(this);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnGeneratedURI(FreenetURI uri, BaseClientPutter state) {
		if(logMINOR)
			Logger.Minor(this, "URI: "+uri);
		if(this.uri == null)
			this.uri = uri;
		if(uri.JEquals(this.uri)) return;
		Logger.Error(this, "URI already set: "+this.uri+" but new URI: "+uri, new Exception("error"));
	}

	/** Waits for the insert to finish, returns the URI generated, throws if it failed. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FreenetURI WaitForCompletion() {
		while(!finished) {
			try {
				Monitor.Wait(this);
			} catch (ThreadInterruptedException e) {
				// Ignore
			}
		}
		if(error != null) {
			error.uri = uri;
			throw error;
		}
		if(succeeded) return uri;
		Logger.Error(this, "Did not succeed but no error");
		throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, "Did not succeed but no error", uri);
	}

	public virtual void OnFetchable(BaseClientPutter state) {
		// Ignore
	}

	public virtual void OnGeneratedMetadata(IBucket metadata, BaseClientPutter state) {
		Logger.Error(this, "onGeneratedMetadata() on PutWaiter from "+state, new Exception("error"));
		metadata.Free();
	}

    public virtual void OnResume(ClientContext context) {
        throw new NotSupportedException(); // Not persistent.
    }

    public virtual IRequestClient GetRequestClient() {
        return client;
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
