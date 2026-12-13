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

/** A pushed element that renders the progress bar when loading a page. */
public partial class ProgressBarElement : BaseUpdateableElement {

	/** The tracker that the Fetcher can be acquired */
	private readonly FProxyFetchTracker		tracker;
	/** The URI of the download this progress bar shows */
	private readonly FreenetURI				key;
	/** The maxSize */
	private readonly long					maxSize;
	/** The FetchListener that gets notified when the download progresses */
	private readonly NotifierFetchListener	fetchListener;
	private readonly FetchContext		fctx;

	public ProgressBarElement(FProxyFetchTracker tracker, FreenetURI key, FetchContext fctx, long maxSize, IToadletContext ctx, bool pushed) : base("div", "class", "progressbar", ctx) {
		this.tracker = tracker;
		this.key = key;
		this.fctx = fctx;
		this.maxSize = maxSize;
		Init(pushed);
		if(!pushed) {
			fetchListener = null;
			return;
		}
		// Creates and registers the FetchListener
		fetchListener = new NotifierFetchListener(((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager(), this);
		tracker.GetFetchInProgress(key, maxSize, fctx).AddListener(fetchListener);
	}

	public override void UpdateState(bool initial) {
		children.Clear();

		FProxyFetchInProgress progress = tracker.GetFetchInProgress(key, maxSize, fctx);
		FProxyFetchWaiter waiter = progress == null ? null : progress.GetWaiter();
		FProxyFetchResult fr = waiter == null ? null : waiter.GetResult();
		if (fr == null) {
			AddChild("div", "No fetcher found");
		} else {
			if (fr.IsFinished() || fr.HasData() || fr.failed != null) {
				// If finished then we just send a FINISHED text. It will reload the page
				SetContent(UpdaterConstants.FINISHED);
			} else {
				int total = fr.requiredBlocks;
				int fetchedPercent = (int) (fr.fetchedBlocks / (double) total * 100);
				int failedPercent = (int) (fr.failedBlocks / (double) total * 100);
				int fatallyFailedPercent = (int) (fr.fatallyFailedBlocks / (double) total * 100);
				HTMLNode progressBar = AddChild("div", "class", "progressbar");
				progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-done", "width: " + fetchedPercent + "%;" });
				
				if (fr.failedBlocks > 0)
					progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-failed", "width: " + failedPercent + "%;" });
				if (fr.fatallyFailedBlocks > 0)
					progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-failed2", "width: " + fatallyFailedPercent + "%;" });
				
				NumberFormat nf = NumberFormat.GetInstance();
				nf.SetMaximumFractionDigits(1);
				string prefix = '('+JavaString.ValueOf(fr.fetchedBlocks) + "/ " + JavaString.ValueOf(total)+"): ";
				if (fr.finalizedBlocks) {
					progressBar.AddChild("div", new string[] { "class", "title" }, new string[] { "progress_fraction_finalized", prefix + NodeL10n.GetBase().GetString("QueueToadlet.progressbarAccurate") }, nf.Format((int) ((fr.fetchedBlocks / (double) total) * 1000) / 10.0) + '%');
				} else {
					string text = nf.Format((int) ((fr.fetchedBlocks / (double) total) * 1000) / 10.0)+ '%';
					text = "" + fr.fetchedBlocks + " ("+text+"??)";
					progressBar.AddChild("div", new string[] { "class", "title" }, new string[] { "progress_fraction_not_finalized", prefix + NodeL10n.GetBase().GetString("QueueToadlet.progressbarNotAccurate") }, text);
				}
			}
		}
		if (waiter != null) {
			progress.Close(waiter);
		}
		if (fr != null) {
			progress.Close(fr);
		}
	}

	public override string GetUpdaterId(string requestId) {
		return GetId(key);
	}

	public static string GetId(FreenetURI uri) {
		return Base64.EncodeStandardUTF8(("progressbar[URI:" + uri.ToString() + "]"));
	}

	public override void Dispose() {
		// Deregisters the FetchListener
		FProxyFetchInProgress progress = tracker.GetFetchInProgress(key, maxSize, fctx);
		if (progress != null) {
			progress.RemoveListener(fetchListener);
		}
	}

	public override string GetUpdaterType() {
		return UpdaterConstants.PROGRESSBAR_UPDATER;
	}

	public override string ToString() {
		return "ProgressBarElement[key:" + key + ",maxSize:" + maxSize + ",updaterId:" + GetUpdaterId(null) + "]";
	}

}
