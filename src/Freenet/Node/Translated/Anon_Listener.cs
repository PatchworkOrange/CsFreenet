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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

public partial class Anon_Listener : IListener {
	public Action<Freenet.Node.Probe.ProbeError, byte?, bool> onError_;
	public virtual void OnError(Freenet.Node.Probe.ProbeError p0, byte? p1, bool p2) { onError_.Invoke(p0, p1, p2); }
	public Action onRefused_;
	public virtual void OnRefused() { onRefused_.Invoke(); }
	public Action<float> onOutputBandwidth_;
	public virtual void OnOutputBandwidth(float p0) { onOutputBandwidth_.Invoke(p0); }
	public Action<int> onBuild_;
	public virtual void OnBuild(int p0) { onBuild_.Invoke(p0); }
	public Action<long, byte> onIdentifier_;
	public virtual void OnIdentifier(long p0, byte p1) { onIdentifier_.Invoke(p0, p1); }
	public Action<float[]> onLinkLengths_;
	public virtual void OnLinkLengths(float[] p0) { onLinkLengths_.Invoke(p0); }
	public Action<float> onLocation_;
	public virtual void OnLocation(float p0) { onLocation_.Invoke(p0); }
	public Action<float> onStoreSize_;
	public virtual void OnStoreSize(float p0) { onStoreSize_.Invoke(p0); }
	public Action<float> onUptime_;
	public virtual void OnUptime(float p0) { onUptime_.Invoke(p0); }
	public Action<byte[]> onRejectStats_;
	public virtual void OnRejectStats(byte[] p0) { onRejectStats_.Invoke(p0); }
	public Action<byte, float> onOverallBulkOutputCapacity_;
	public virtual void OnOverallBulkOutputCapacity(byte p0, float p1) { onOverallBulkOutputCapacity_.Invoke(p0, p1); }
}
