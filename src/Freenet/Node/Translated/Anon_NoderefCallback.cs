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
using IBlockTransmitterCompletion = Freenet.IO.Xfer.BlockTransmitter.IBlockTransmitterCompletion;
using IReceiverAbortHandler = Freenet.IO.Xfer.BlockTransmitter.IReceiverAbortHandler;
using IAllSentCallback = Freenet.IO.Xfer.BulkTransmitter.IAllSentCallback;
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using INoderefCallback = Freenet.Node.OpennetManager.INoderefCallback;
using WaitedTooLongForOpennetNoderefException = Freenet.Node.OpennetManager.WaitedTooLongForOpennetNoderefException;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

public partial class Anon_NoderefCallback : INoderefCallback {
	public Action<byte[]> gotNoderef_;
	public virtual void GotNoderef(byte[] p0) { gotNoderef_.Invoke(p0); }
	public Action timedOut_;
	public virtual void TimedOut() { timedOut_.Invoke(); }
	public Action<bool> acked_;
	public virtual void Acked(bool p0) { acked_.Invoke(p0); }
}
