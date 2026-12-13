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

namespace Freenet.Client.Async;

public class Anon_ClientGetCallback : IClientGetCallback {
	public Action<FetchResult, ClientGetter> onSuccess_;
	public virtual void OnSuccess(FetchResult p0, ClientGetter p1) { onSuccess_.Invoke(p0, p1); }
	public Action<FetchException, ClientGetter> onFailure_;
	public virtual void OnFailure(FetchException p0, ClientGetter p1) { onFailure_.Invoke(p0, p1); }
	public Action<ClientContext> onResume_;
	public virtual void OnResume(ClientContext p0) { onResume_.Invoke(p0); }
	public Func<IRequestClient> getRequestClient_;
	public virtual IRequestClient GetRequestClient() { return getRequestClient_.Invoke(); }
}
