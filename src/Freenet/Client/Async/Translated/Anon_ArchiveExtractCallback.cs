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

public class Anon_ArchiveExtractCallback : IArchiveExtractCallback {
	public Action<IBucket, ClientContext> gotBucket_;
	public virtual void GotBucket(IBucket p0, ClientContext p1) { gotBucket_.Invoke(p0, p1); }
	public Action<ClientContext> notInArchive_;
	public virtual void NotInArchive(ClientContext p0) { notInArchive_.Invoke(p0); }
	public Action<ArchiveRestartException, ClientContext> onFailed_;
	public virtual void OnFailed(ArchiveRestartException p0, ClientContext p1) { onFailed_.Invoke(p0, p1); }
	public Action<ArchiveFailureException, ClientContext> onFailed_2;
	public virtual void OnFailed(ArchiveFailureException p0, ClientContext p1) { onFailed_2.Invoke(p0, p1); }
}
