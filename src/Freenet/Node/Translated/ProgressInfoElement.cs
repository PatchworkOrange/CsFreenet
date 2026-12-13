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

namespace Freenet.Clients.Http.Updateableelements;

/** This pushed element renders the information box when a page is downloading on the progress page. */
public partial class ProgressInfoElement : BaseUpdateableElement {

	private FProxyFetchTracker		tracker;
	private readonly FreenetURI		key;
	private readonly FetchContext		fctx;
	private long					maxSize;
	private NotifierFetchListener	fetchListener;
	/** It displays more info on advanced mode */
	private bool					isAdvancedMode;

	public ProgressInfoElement(FProxyFetchTracker tracker, FreenetURI key, FetchContext fctx, long maxSize, bool isAdvancedMode, IToadletContext ctx, bool pushed) : base("span", ctx) {
		this.tracker = tracker;
		this.key = key;
		this.fctx = fctx;
		this.maxSize = maxSize;
		this.isAdvancedMode = isAdvancedMode;
		Init(pushed);
		if(!pushed) return;
		fetchListener = new NotifierFetchListener(((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager(), this);
		tracker.GetFetchInProgress(key, maxSize, fctx).AddListener(fetchListener);
	}

	public override void UpdateState(bool initial) {
		children.Clear();

		FProxyFetchWaiter waiter = tracker.MakeWaiterForFetchInProgress(key, maxSize, fctx);
		FProxyFetchResult fr = waiter == null ? null : waiter.GetResult();
		if (fr == null) {
			AddChild("div", "No fetcher found");
			return;
		}
		
		AddChild("#", FProxyToadlet.L10n("filenameLabel")+ " ");
		AddChild("a", "href", "/"+key.ToString(false, false), key.GetPreferredFilename());
		if(fr.mimeType != null) AddChild("br", FProxyToadlet.L10n("contentTypeLabel")+" "+fr.mimeType);
		if(fr.size > 0) AddChild("br", "Size: "+SizeUtil.FormatSize(fr.size));
		if(isAdvancedMode) {
			AddChild("br", FProxyToadlet.L10n("blocksDetail", 
					new string[] { "fetched", "required", "total", "failed", "fatallyfailed" },
					new string[] { JavaString.ValueOf(fr.fetchedBlocks), JavaString.ValueOf(fr.requiredBlocks), JavaString.ValueOf(fr.totalBlocks), JavaString.ValueOf(fr.failedBlocks), JavaString.ValueOf(fr.fatallyFailedBlocks) }));
		}
		long elapsed = Java.CurrentTimeMillis() - fr.timeStarted;
		AddChild("br");
		AddChild(new SecondCounterNode(elapsed, true, FProxyToadlet.L10n("timeElapsedLabel") + " "));
		long eta = fr.eta - elapsed;
		if (eta > 0) {
			AddChild("br");
			AddChild(new SecondCounterNode(eta, false, "ETA: "));
		}
		if (ctx.GetContainer().IsFProxyJavascriptEnabled()) {
			HTMLNode lastRefreshNode = new HTMLNode("span", "class", "jsonly");
			lastRefreshNode.AddChild("br");
			lastRefreshNode.AddChild(new SecondCounterNode(0, true, FProxyToadlet.L10n("lastRefresh")));
			AddChild(lastRefreshNode);
		}
		if(fr.goneToNetwork)
			AddChild("p", FProxyToadlet.L10n("progressDownloading"));
		else
			AddChild("p", FProxyToadlet.L10n("progressCheckingStore"));
		if(!fr.finalizedBlocks)
			AddChild("p", FProxyToadlet.L10n("progressNotFinalized"));

		if (waiter != null) {
			tracker.GetFetchInProgress(key, maxSize, fctx).Close(waiter);
		}
		if (fr != null) {
			tracker.GetFetchInProgress(key, maxSize, fctx).Close(fr);
		}
	}

	public override string GetUpdaterId(string requestId) {
		return GetId(key);
	}

	public static string GetId(FreenetURI uri) {
		return Base64.EncodeStandardUTF8(("progressinfo[URI:" + uri.ToString() + "]"));
	}

	public override void Dispose() {
		FProxyFetchInProgress progress = tracker.GetFetchInProgress(key, maxSize, fctx);
		if (progress != null) {
			progress.RemoveListener(fetchListener);
		}
	}

	public override string GetUpdaterType() {
		return UpdaterConstants.REPLACER_UPDATER;
	}

	public override string ToString() {
		return "ProgressInfoElement[key:" + key + ",maxSize:" + maxSize + ",updaterId:" + GetUpdaterId(null) + "]";
	}

}
