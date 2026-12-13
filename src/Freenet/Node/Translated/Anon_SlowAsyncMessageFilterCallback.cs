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
using static Freenet.Compat.TimeUnit;
using IBlockReceiverCompletion = Freenet.IO.Xfer.BlockReceiver.IBlockReceiverCompletion;
using IBlockReceiverTimeoutHandler = Freenet.IO.Xfer.BlockReceiver.IBlockReceiverTimeoutHandler;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

public partial class Anon_SlowAsyncMessageFilterCallback : ISlowAsyncMessageFilterCallback {
	public Action<Message> onMatched_;
	public virtual void OnMatched(Message p0) { onMatched_.Invoke(p0); }
	public Func<bool> shouldTimeout_;
	public virtual bool ShouldTimeout() { return shouldTimeout_.Invoke(); }
	public Action onTimeout_;
	public virtual void OnTimeout() { onTimeout_.Invoke(); }
	public Action<IPeerContext> onDisconnect_;
	public virtual void OnDisconnect(IPeerContext p0) { onDisconnect_.Invoke(p0); }
	public Action<IPeerContext> onRestarted_;
	public virtual void OnRestarted(IPeerContext p0) { onRestarted_.Invoke(p0); }
	public Func<int> getPriority_;
	public virtual int GetPriority() { return getPriority_.Invoke(); }
}
