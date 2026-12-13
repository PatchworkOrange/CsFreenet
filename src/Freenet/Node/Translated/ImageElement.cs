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
using ParsedTag = Freenet.Client.Filter.HTMLFilter.ParsedTag;
using REFILTER_POLICY = Freenet.Clients.Http.FProxyFetchInProgress.REFILTER_POLICY;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Updateableelements;

/** A pushed image, the progress is shown with the ImageCreatorToadlet */
public partial class ImageElement : BaseUpdateableElement {

	private static volatile bool	logMINOR;


	/** The tracker that the Fetcher can be acquired */
	public FProxyFetchTracker		tracker;
	/** The original URI */
	public readonly FreenetURI			origKey;
	/** The URI of the download this progress bar shows */
	public FreenetURI				key;
	/** The maxSize */
	public long						maxSize;
	/** The FetchListener that gets notified when the download progresses */
	private NotifierFetchListener	fetchListener;

	private ParsedTag				originalImg;

	// FIXME get this from global weakFastRandom ???
	private readonly int				randomNumber;

	private bool					wasError		= false;

	public static ImageElement CreateImageElement(FProxyFetchTracker tracker,FreenetURI key,long maxSize,IToadletContext ctx, bool pushed){
		return CreateImageElement(tracker,key,maxSize,ctx,-1,-1, null, pushed);
	}
	
	public static ImageElement CreateImageElement(FProxyFetchTracker tracker,FreenetURI key,long maxSize,IToadletContext ctx,int width,int height, string name, bool pushed){
		IDictionary<string,string> attributes=new JavaHashMap<string, string>();
		attributes.JPut("src", key.ToString());
		if(width!=-1){
			attributes.JPut("width", JavaString.ValueOf(width));
		}
		if(height!=-1){
			attributes.JPut("height", JavaString.ValueOf(height));
		}
		if(name != null) {
			attributes.JPut("alt", name);
			attributes.JPut("title", name);
		}
		return new ImageElement(tracker,key,maxSize,ctx,new ParsedTag("img", attributes), pushed);
	}
	
	public ImageElement(FProxyFetchTracker tracker, FreenetURI key, long maxSize, IToadletContext ctx, ParsedTag originalImg, bool pushed) : base("span", ctx) {
		randomNumber = tracker.MakeRandomElementID();
		long now = Java.CurrentTimeMillis();
		if (logMINOR) {
			Logger.Minor(this, "ImageElement creating for uri:" + key);
		}
		this.originalImg = originalImg;
		this.tracker = tracker;
		this.key = this.origKey = key;
		this.maxSize = maxSize;
		Init(pushed);
		if(!pushed) return;
		// Creates and registers the FetchListener
		fetchListener = new NotifierFetchListener(((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager(), this);
		((SimpleToadletServer) ctx.GetContainer()).GetTicker().QueueTimedJob(new Runnable(() => {
				try {
					FProxyFetchWaiter waiter = this.tracker.MakeFetcher(this.key, this.maxSize, null, REFILTER_POLICY.RE_FILTER);
					this.tracker.GetFetchInProgress(this.key, this.maxSize, null).AddListener(fetchListener);
					this.tracker.GetFetchInProgress(this.key, this.maxSize, null).Close(waiter);
				} catch (FetchException fe) {
					if (fe.newURI != null) {
						try {
							this.key = fe.newURI;
							FProxyFetchWaiter waiter = this.tracker.MakeFetcher(this.key, this.maxSize, null, REFILTER_POLICY.RE_FILTER);
							this.tracker.GetFetchInProgress(this.key, this.maxSize, null).AddListener(fetchListener);
							this.tracker.GetFetchInProgress(this.key, this.maxSize, null).Close(waiter);
						} catch (FetchException fe2) {
							wasError = true;
						}
					}
				}
				fetchListener.OnEvent();
			}), 0);

		if (logMINOR) {
			Logger.Minor(this, "ImageElement creating finished in:" + (Java.CurrentTimeMillis() - now) + " ms");
		}
	}

	public override void Dispose() {
		if (logMINOR) {
			Logger.Minor(this, "Disposing ImageElement");
		}
		FProxyFetchInProgress progress = tracker.GetFetchInProgress(key, maxSize, null);
		if (progress != null) {
			progress.RemoveListener(fetchListener);
			if (logMINOR) {
				Logger.Minor(this, "canCancel():" + progress.CanCancel());
			}
			progress.RequestImmediateCancel();
			if (progress.CanCancel()) {
				tracker.Run();
			}
		}
	}

	public override string GetUpdaterId(string requestId) {
		return GetId(origKey, randomNumber);
	}

	public static string GetId(FreenetURI uri, int randomNumber) {
		return Base64.EncodeStandardUTF8(("image[URI:" + uri.ToString() + ",random:" + randomNumber + "]"));
	}

	public override string GetUpdaterType() {
		return UpdaterConstants.IMAGE_ELEMENT_UPDATER;
	}

	public override void UpdateState(bool initial) {
		if (logMINOR) {
			Logger.Minor(this, "Updating ImageElement for url:" + key + (origKey == key ? (" originally " + origKey) : ""));
		}
		children.Clear();
		HTMLNode whenJsEnabled = new HTMLNode("span", "class", "jsonly ImageElement");
		AddChild(whenJsEnabled);
		// When js disabled
		AddChild("noscript").AddChild(MakeHtmlNodeForParsedTag(originalImg));
		if (initial) {
			if (wasError) {
				whenJsEnabled.AddChild(MakeHtmlNodeForParsedTag(originalImg));
			} else {
				IDictionary<string, string> attr = originalImg.GetAttributesAsMap();
				string sizePart = "";
				if (attr.ContainsKey("width") && attr.ContainsKey("height")) {
					sizePart = "&width=" + attr.JGet("width") + "&height=" + attr.JGet("height");
				}
				attr.JPut("src", "/imagecreator/?text=+"+FProxyToadlet.L10n("imageinitializing")+"+" + sizePart);
				whenJsEnabled.AddChild(MakeHtmlNodeForParsedTag(new ParsedTag(originalImg, attr)));
				whenJsEnabled.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "fetchedBlocks", JavaString.ValueOf(0) });
				whenJsEnabled.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "requiredBlocks", JavaString.ValueOf(1) });

			}
		} else {
			FProxyFetchResult fr = null;
			FProxyFetchWaiter waiter = null;
			try {
				try {
					waiter = tracker.MakeFetcher(key, maxSize, null, REFILTER_POLICY.RE_FILTER);
					fr = waiter.GetResultFast();
				} catch (FetchException fe) {
					whenJsEnabled.AddChild("div", "error");
				}
				if (fr == null) {
					whenJsEnabled.AddChild("div", "No fetcher found");
				} else {

					if (fr.IsFinished() && fr.HasData()) {
						if (logMINOR) {
							Logger.Minor(this, "ImageElement is completed");
						}
						whenJsEnabled.AddChild(MakeHtmlNodeForParsedTag(originalImg));
					} else if (fr.failed != null) {
						if (logMINOR) {
							Logger.Minor(this, "ImageElement is errorous");
						}
						whenJsEnabled.AddChild(MakeHtmlNodeForParsedTag(originalImg));
					} else {
						if (logMINOR) {
							Logger.Minor(this, "ImageElement is still in progress");
						}
						int total = fr.requiredBlocks;
						int fetchedPercent = (int) (fr.fetchedBlocks / (double) total * 100);
						IDictionary<string, string> attr = originalImg.GetAttributesAsMap();
						string sizePart = "";
						if (attr.ContainsKey("width") && attr.ContainsKey("height")) {
							sizePart = "&width=" + attr.JGet("width") + "&height=" + attr.JGet("height");
						}
						attr.JPut("src", "/imagecreator/?text=" + fetchedPercent + "%25" + sizePart);
						whenJsEnabled.AddChild(MakeHtmlNodeForParsedTag(new ParsedTag(originalImg, attr)));
						whenJsEnabled.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "fetchedBlocks", JavaString.ValueOf(fr.fetchedBlocks) });
						whenJsEnabled.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "requiredBlocks", JavaString.ValueOf(fr.requiredBlocks) });
					}
				}
			} finally {
				if (waiter != null) {
					tracker.GetFetchInProgress(key, maxSize, null).Close(waiter);
				}
				if (fr != null) {
					tracker.GetFetchInProgress(key, maxSize, null).Close(fr);
				}
			}
		}
	}

	// FIXME move this to some global utilities class.
	private HTMLNode MakeHtmlNodeForParsedTag(ParsedTag pt) {
		IList<string> attributeNames = new List<string>();
		IList<string> attributeValues = new List<string>();
		foreach (KeyValuePair<string, string> att in pt.GetAttributesAsMap()) {
			attributeNames.JAdd(att.GetKey());
			attributeValues.JAdd(att.GetValue());
		}
		return new HTMLNode(pt.element, attributeNames.ToArray(), attributeValues.ToArray());
	}

	public override string ToString() {
		return "ImageElement[key:" + key + ",maxSize:" + maxSize + ",originalImg:" + originalImg + ",updaterId:" + GetUpdaterId(null) + "]";
	}

}
