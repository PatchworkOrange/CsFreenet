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

public class Anon_SendableRequestSender : ISendableRequestSender {
	public Func<NodeClientCore, IRequestScheduler, ClientContext, ChosenBlock, bool> send_;
	public virtual bool Send(NodeClientCore p0, IRequestScheduler p1, ClientContext p2, ChosenBlock p3) { return send_.Invoke(p0, p1, p2, p3); }
	public Func<bool> sendIsBlocking_;
	public virtual bool SendIsBlocking() { return sendIsBlocking_.Invoke(); }
}
