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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client;

/**
 *
 */
public class NullClientCallback : IClientGetCallback, IClientPutCallback {
    private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NullClientCallback));

    
    private readonly IRequestClient cb;

	public NullClientCallback(IRequestClient cb) {
	    this.cb = cb;
    }

    public virtual void OnFailure(FetchException e, ClientGetter state) {
		if (logDEBUG) Logger.Debug(this, "NullClientCallback#onFailure e=" + e + ", state=" + state, e);
	}

	public virtual void OnFailure(InsertException e, BaseClientPutter state) {
		if (logDEBUG) Logger.Debug(this, "NullClientCallback#onFailure e=" + e + ", state=" + state, e);
	}

	public virtual void OnFetchable(BaseClientPutter state) {
		if (logDEBUG) Logger.Debug(this, "NullClientCallback#onFetchable state=" + state);
	}

	public virtual void OnGeneratedURI(FreenetURI uri, BaseClientPutter state) {
		if (logDEBUG) Logger.Debug(this, "NullClientCallback#onGeneratedURI uri=" + uri + ", state=" + state);
	}

	public virtual void OnSuccess(FetchResult result, ClientGetter state) {
		if (logDEBUG) Logger.Debug(this, "NullClientCallback#onSuccess result=" + result + ", state=" + state);
		result.data.Free();
	}

	public virtual void OnSuccess(BaseClientPutter state) {
		if (logDEBUG) Logger.Debug(this, "NullClientCallback#onSuccess state=" + state);
	}

	public virtual void OnGeneratedMetadata(IBucket metadata, BaseClientPutter state) {
		if(logDEBUG) Logger.Debug(this, "NullClientCallback#onGeneratedMetadata state=" + state);
		metadata.Free();
	}

    public virtual void OnResume(ClientContext context) {
        // Do nothing.
    }

    public virtual IRequestClient GetRequestClient() {
        return cb;
    }

}
