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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using PHYSICAL_THREAT_LEVEL = Freenet.Node.SecurityLevels.PHYSICAL_THREAT_LEVEL;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class FProxyToadlet : Toadlet, IRequestClient {

	private static byte[] random;
	internal NodeClientCore core;
	internal ClientContext context;
	internal FProxyFetchTracker fetchTracker;

	internal static readonly ISet<string> prefetchAllowedTypes = new HashSet<string>(JavaArrays.AsList(
			"image/png",
			"image/jpeg",
			"image/gif",
			"image/webp",
			"audio/mp3",
			"audio/ogg",
			"video/ogg",
			"application/ogg"
	));

	// ?force= links become invalid after 2 hours.
	private static readonly long FORCE_GRAIN_INTERVAL = ((long)(1) * 3600000);
	/** Maximum size for transparent pass-through. See config passthroughMaxSizeProgress */
	public static long MAX_LENGTH_WITH_PROGRESS = (100*1024*1024) * 11 / 10; // 100MiB plus a bit due to buggy inserts, because our Windows installer is >70 MiB nowadays
	public static long MAX_LENGTH_NO_PROGRESS = (2*1024*1024) * 11 / 10; // 2MiB plus a bit due to buggy inserts

	internal static JavaURI welcome;
	public static readonly short PRIORITY = RequestStarter.INTERACTIVE_PRIORITY_CLASS;
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		try {
			welcome = new JavaURI("/welcome/");
		} catch (URISyntaxException e) {
			throw new Exception("Broken URI constructor: "+e, e);
		}
		return true;
	}

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FProxyToadlet));
	private static readonly bool __staticInit2 = StaticInit2();
	private static bool StaticInit2() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	// FIXME make this configurable (or get rid of prefetch support)
	internal const int MAX_PREFETCH = 50;

	public FProxyToadlet(IHighLevelSimpleClient client, NodeClientCore core, FProxyFetchTracker tracker) : base(client) {
		client.SetMaxLength(MAX_LENGTH_NO_PROGRESS);
		client.SetMaxIntermediateLength(MAX_LENGTH_NO_PROGRESS);
		this.core = core;
		this.context = core.GetClientContext();
		fetchTracker = tracker;
	}

	public override bool AllowPOSTWithoutPassword() {
		return true;
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
		string ks = uri.GetPath();

		if (ks.JEquals("/")||ks.JStartsWith("/servlet/")) {
			try {
	            throw new RedirectException("/welcome/");
			} catch (URISyntaxException e) {
				// HUH!?!
			}
		}
	}

	private void HandleDownload(IToadletContext context, IBucket data, IBucketFactory bucketFactory, string mimeType, string requestedMimeType, string forceString, bool forceDownload, string basePath, FreenetURI key, string extras, string referrer, bool downloadLink, IToadletContext ctx, NodeClientCore core, bool dontFreeData, string maybeCharset) {
		if(logMINOR)
			Logger.Minor(typeof(FProxyToadlet), "handleDownload(data.size="+data.Size()+", mimeType="+mimeType+", requestedMimeType="+requestedMimeType+", forceDownload="+forceDownload+", basePath="+basePath+", key="+key);
		string extrasNoMime = extras; // extras will not include MIME type to start with - REDFLAG maybe it should be an array
		if(requestedMimeType != null) {
			if(mimeType == null || !requestedMimeType.JEquals(mimeType)) {
				if(extras == null) extras = "";
				extras = extras + "&type=" + requestedMimeType;
			}
		}
		long size = data.Size();

		long now = Java.CurrentTimeMillis();
		bool force = false;
		if(forceString != null) {
			if(forceString.JEquals(GetForceValue(key, now)) ||
					forceString.JEquals(GetForceValue(key, now-FORCE_GRAIN_INTERVAL)))
				force = true;
		}

		if((!force) && (!forceDownload)) {
			//Horrible hack needed for GWT as it relies on document.write() which is not supported in xhtml
			if(mimeType.JCompareTo("application/xhtml+xml")==0){
				mimeType="text/html";
			}
			if(IsSniffedAsFeed(data) && !(mimeType.JStartsWith("application/rss+xml"))) {
				PageNode page = context.GetPageMaker().GetPageNode(L10n("dangerousRSSTitle"), context);
				HTMLNode contentNode = page.GetContentNode();

				HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-alert");
				infobox.AddChild("div", "class", "infobox-header", L10n("dangerousRSSSubtitle"));
				HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				infoboxContent.AddChild("#", NodeL10n.GetBase().GetString("FProxyToadlet.dangerousRSS", new string[] { "type" }, new string[] { mimeType }));
				infoboxContent.AddChild("p", L10n("options"));
				HTMLNode optionList = infoboxContent.AddChild("ul");
				HTMLNode option = optionList.AddChild("li");

				NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openPossRSSAsPlainText", new string[] { "link", "bold" },
						new HTMLNode[] {
						HTMLNode.Link(basePath+key.ToString()+"?type=text/plain&force="+GetForceValue(key,now)+extrasNoMime),
						HTMLNode.STRONG
				});
				// 	FIXME: is this safe? See bug #131
				option = optionList.AddChild("li");
				NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openPossRSSForceDisk", new string[] { "link", "bold" },
						new HTMLNode[] {
						HTMLNode.Link(basePath+key.ToString()+"?forcedownload"+extras),
						HTMLNode.STRONG
				});
				bool mimeRSS = mimeType.JStartsWith("application/xml+rss") || mimeType.JStartsWith("text/xml"); /* blergh! */
				if(!(mimeRSS || mimeType.JStartsWith("text/plain"))) {
					option = optionList.AddChild("li");
					NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openRSSForce", new string[] { "link", "bold", "mime" },
							new HTMLNode[] {
							HTMLNode.Link(basePath+key.ToString()+"?force="+GetForceValue(key, now)+extras), HTMLNode.STRONG, HTMLNode.Text(mimeType) });
				}
				option = optionList.AddChild("li");
				NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openRSSAsRSS", new string[] { "link", "bold" },
						new HTMLNode[] {
						HTMLNode.Link(basePath + key.ToString() + "?type=application/xml+rss&force=" + GetForceValue(key, now)+extrasNoMime),
						HTMLNode.STRONG });
				AddDownloadOptions(ctx, optionList, key, mimeType, true, false, core); // FIXME Or false, false? Or true, true? We don't have filter for rss/atom anyway, so it will be useless - only more confusion and clicking for user. When we *will* have one, we can just get rid of this warning page.
				if(referrer != null) {
					option = optionList.AddChild("li");
					NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.backToReferrer", new string[] { "link" },
							new HTMLNode[] { HTMLNode.Link(referrer) });
				}
				option = optionList.AddChild("li");
				NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.backToFProxy", new string[] { "link" },
						new HTMLNode[] { HTMLNode.Link("/") });

				byte[] pageBytes = page.Generate().JGetBytesUtf8();
				context.SendReplyHeaders(200, "OK", new MultiValueTable<string, string>(), "text/html; charset=utf-8", pageBytes.Length);
				context.WriteData(pageBytes);
				return;
			}
		}

		if (forceDownload) {
			MultiValueTable<string, string> headers = new MultiValueTable<string, string>(4);
			headers.JPut("Content-Disposition", "attachment; filename=\"" + key.GetPreferredFilename() + '"');
			headers.JPut("Cache-Control", "private");
			headers.JPut("Content-Transfer-Encoding", "binary");
            headers.JPut("X-Content-Type-Options", "nosniff");
			// really the above should be enough, but ...
			// was application/x-msdownload, but some unix browsers offer to open that in Wine as default!
			// it is important that this type not be understandable, but application/octet-stream doesn't work.
			// see http://onjava.com/pub/a/onjava/excerpt/jebp_3/index3.html
			// Testing on FF3.5.1 shows that application/x-force-download wants to run it in wine,
			// whereas application/force-download wants to save it.
			context.SendReplyHeadersFProxy(200, "OK", headers, "application/force-download", size);
			context.WriteData(data);
		} else {
			// Send the data, intact
			MultiValueTable<string, string> hdr = context.GetHeaders();


			/*
			 * Firefox and its derivatives may use the MIME type implied by the filename extension for
			 * plain text, unless a Content-Encoding is specified.
			 *
			 * See https://developer.mozilla.org/en-US/docs/Mozilla/How_Mozilla_determines_MIME_Types#HTTP
			 */
			MultiValueTable<string, string> retHdr = MultiValueTable.From("Content-Encoding", "identity");

			string rangeStr = hdr.GetFirst("range");
			// was a range request
			if (rangeStr != null) {

				long[] range;
				try {
					range = ParseRange(rangeStr);
				} catch (HTTPRangeException e) {
					ctx.SendReplyHeaders(416, "Requested Range Not Satisfiable", null, null, 0);
					return;
				}
				if (range[1] == -1 || range[1] >= size) {
					range[1] = size - 1;
				}
				Stream @is = null;
				Stream os = null;
				IBucket tmpRange = bucketFactory.MakeBucket(range[1] - range[0]);
				try {
					@is = data.GetInputStream();
					os = tmpRange.GetOutputStream();
					if (range[0] > 0)
						FileUtil.SkipFully(@is, range[0]);
					FileUtil.Copy(@is, os, range[1] - range[0] + 1);
					// FIXME catch IOException here and tell the user there is a problem instead of just closing the connection.
					// Currently there is no way to tell the difference between an IOE caused by the connection to the client and an internal one, we just close the connection in both cases.
					os.Close(); os = null; // If we can't write, we need to throw, so we don't send too little data.
				} finally {
					Closer.Close(@is);
					Closer.Close(os);
				}
				retHdr.JPut("Content-Range", "bytes " + range[0] + "-" + range[1] + "/" + size);
                retHdr.JPut("X-Content-Type-Options", "nosniff");
				context.SendReplyHeadersFProxy(206, "Partial content", retHdr, mimeType, tmpRange.Size());
				context.WriteData(tmpRange);
			} else {
                retHdr.JPut("X-Content-Type-Options", "nosniff");
                if (container.EnableCachingForChkAndSskKeys() && (key.IsCHK() || key.IsSSK())) {
                    context.SendReplyHeadersStatic(200, "OK", retHdr, mimeType, size, new JavaDate());
                } else {
                    context.SendReplyHeadersFProxy(200, "OK", retHdr, mimeType, size);
                }
				context.WriteData(data);
			}
		}
	}

	internal static readonly HTMLNode DOWNLOADS_LINK = QueueToadlet.DOWNLOADS_LINK;

	private static void AddDownloadOptions(IToadletContext ctx, HTMLNode optionList, FreenetURI key, string mimeType,
	        bool disableFiltration, bool dontShowFilter, NodeClientCore core) {
		PHYSICAL_THREAT_LEVEL threatLevel = core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel();
		NETWORK_THREAT_LEVEL netLevel = core.GetNode().GetSecurityLevels().GetNetworkThreatLevel();
		bool filterChecked = !(((threatLevel == PHYSICAL_THREAT_LEVEL.LOW &&
		        netLevel == NETWORK_THREAT_LEVEL.LOW)) || disableFiltration);
		if((filterChecked) && mimeType != null && !mimeType.JEquals("application/octet-stream") &&
                !mimeType.JIsEmpty()) {
			FilterMIMEType type = ContentFilter.GetMIMEType(mimeType);
			if((type == null || (!(type.safeToRead || type.readFilter != null))) &&
				        !(threatLevel == PHYSICAL_THREAT_LEVEL.HIGH ||
				        threatLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM ||
				        netLevel == NETWORK_THREAT_LEVEL.HIGH ||
				        netLevel == NETWORK_THREAT_LEVEL.MAXIMUM))
				filterChecked = false;
		}
		//Display FProxy option to download to disk if the user isn't at maximum physical threat level
		//and hasn't disabled downloading to disk.
		if (threatLevel != PHYSICAL_THREAT_LEVEL.MAXIMUM && !IsDownloadDisabledOrUnsafe(ctx, core)) {
			HTMLNode option = optionList.AddChild("li");
			HTMLNode optionForm = ctx.AddFormChild(option, "/downloads/", "tooBigQueueForm");
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "key", key.ToString() });
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "return-type", "disk" });
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "persistence", "forever" });
			if (mimeType != null && !mimeType.JIsEmpty()) {
				optionForm.AddChild("input",
				        new string[] { "type", "name", "value" },
				        new string[] { "hidden", "type", mimeType });
			}
			optionForm.AddChild("input", new string[] { "type", "name", "value" },
			        new string[] { "submit", "download", L10n("downloadInBackgroundToDiskButton") });
			string downloadLocation = core.GetDownloadsDir().GetAbsolutePath();
			//If the download directory isn't allowed, yet downloading is, at least one directory must
			//have been explicitly defined, so take the first one.
			if (!core.AllowDownloadTo(core.GetDownloadsDir())) {
				downloadLocation = core.GetAllowedDownloadDirs()[0].GetAbsolutePath();
			}
			NodeL10n.GetBase().AddL10nSubstitution(optionForm, "FProxyToadlet.downloadInBackgroundToDisk",
			        new string[] { "dir", "page" },
			        new HTMLNode[] { new HTMLNode("input",
			                new string[] { "type", "name", "value", "maxlength", "size" },
			                new string[] { "text", "path", downloadLocation,
			                        JavaString.ValueOf(QueueToadlet.MAX_FILENAME_LENGTH),
			                        JavaString.ValueOf(downloadLocation.Length)}),
			                DOWNLOADS_LINK });
			optionForm.AddChild("#", " ");
			NodeL10n.GetBase().AddL10nSubstitution(optionForm,
			        "FProxyToadlet.downloadToDiskWarningNotFiltered",
			        new string[] {"bold" }, new HTMLNode[] { HTMLNode.STRONG });
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "submit", "select-location",
				        NodeL10n.GetBase().GetString("QueueToadlet.browseToChange")+"..."} );
			if(!dontShowFilter) {
				HTMLNode filterControl = optionForm.AddChild("div", L10n("filterData"));
				HTMLNode f = filterControl.AddChild("input",
				        new string[] { "type", "name", "value" },
				        new string[] { "checkbox", "filterData", "filterData"});
				if(filterChecked) f.AddAttribute("checked", "checked");
				filterControl.AddChild("div", L10n("filterDataMessage"));
			}
			if (threatLevel == PHYSICAL_THREAT_LEVEL.HIGH) {
				optionForm.AddChild("br");
				NodeL10n.GetBase().AddL10nSubstitution(optionForm,
				        "FProxyToadlet.downloadToDiskSecurityWarning",
				        new string[] {"bold" }, new HTMLNode[] { HTMLNode.STRONG });
				//optionForm.addChild("#", l10n("downloadToDiskSecurityWarning") + " ");
			}
		}

		//Display fetch option if not at low physical security or the user has disabled downloading to disk.
		if (threatLevel != PHYSICAL_THREAT_LEVEL.LOW || IsDownloadDisabledOrUnsafe(ctx, core)) {
			HTMLNode option = optionList.AddChild("li");
			HTMLNode optionForm = ctx.AddFormChild(option, "/downloads/", "tooBigQueueForm");
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "key", key.ToString() });
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "return-type", "direct" });
			optionForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "persistence", "forever" });
			if (mimeType != null && !mimeType.JIsEmpty()) {
				optionForm.AddChild("input",
				        new string[] { "type", "name", "value" },
				        new string[] { "hidden", "type", mimeType });
			}
			optionForm.AddChild("input", new string[] { "type", "name", "value" },
			        new string[] { "submit", "download", L10n("downloadInBackgroundToTempSpaceButton") });
			NodeL10n.GetBase().AddL10nSubstitution(optionForm,
			        "FProxyToadlet.downloadInBackgroundToTempSpace",
			        new string[] { "page", "bold" }, new HTMLNode[] { DOWNLOADS_LINK, HTMLNode.STRONG });
			if(!dontShowFilter) {
				HTMLNode filterControl = optionForm.AddChild("div", L10n("filterData"));
				HTMLNode f = filterControl.AddChild("input",
						new string[] { "type", "name", "value" },
						new string[] { "checkbox", "filterData", "filterData"});
				if(filterChecked) f.AddAttribute("checked", "checked");
				filterControl.AddChild("div", L10n("filterDataMessage"));
			}
		}
	}

	internal static bool IsDownloadDisabledOrUnsafe(IToadletContext ctx, NodeClientCore core) {
		return
			// download is either disabled fully on this node
			core.IsDownloadDisabled()
			// or we're accessing in public gateway mode and do not have full access
			|| (ctx.GetContainer().PublicGatewayMode() && !ctx.IsAllowedFullAccess());
	}

	public static string L10n(string msg) {
		return NodeL10n.GetBase().GetString("FProxyToadlet."+msg);
	}

	/** Does the first 512 bytes of the data contain anything that Firefox might regard as RSS?
	 * This is a horrible evil hack; we shouldn't be doing blacklisting, we should be doing whitelisting.
	 * REDFLAG Expect future security issues!
	 * @throws IOException */
	private static bool IsSniffedAsFeed(IBucket data) {
		DataInputStream @is = null;
		try {
			int sz = (int) Math.Min(data.Size(), 512);
			if(sz == 0)
				return false;
			@is = new DataInputStream(data.GetInputStream());
			byte[] buf = new byte[sz];
			// FIXME Fortunately firefox doesn't detect RSS in UTF16 etc ... yet
			@is.ReadFully(buf);
			return RssSniffer.IsSniffedAsFeed(buf);
		}
		finally {
			Closer.Close(@is);
		}
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest httprequest, IToadletContext ctx)
	{
		InnerHandleMethodGET(uri, httprequest, ctx, 0);
	}

	internal const int MAX_RECURSION = 5;

	private void InnerHandleMethodGET(JavaURI uri, IHTTPRequest httprequest, IToadletContext ctx, int recursion)
			{

		string ks = uri.GetPath();

		MultiValueTable<string,string> headers = ctx.GetHeaders();
		string ua = headers.GetFirst("user-agent");
		string accept = headers.GetFirst("accept");
		if(logMINOR) Logger.Minor(this, "UA = "+ua+" accept = "+accept);
		bool canSendProgress =
			IsBrowser(ua) && !ctx.DisableProgressPage() && (accept == null || accept.JContains("text/html")) && !httprequest.IsParameterSet("forcedownload");

		long defaultMaxSize = canSendProgress ? MAX_LENGTH_WITH_PROGRESS : MAX_LENGTH_NO_PROGRESS;

		// max-retries
		// Less than -1 = use default.
		// 0 = one try only, don't retry
		// 1 = two tries
		// 2 = three tries
		// 3 or more = GO INTO COOLDOWN EVERY 3 TRIES! TAKES *MUCH* LONGER!!! STRONGLY NOT RECOMMENDED!!!
		int maxRetries = httprequest.GetIntParam("max-retries", -2);

		long maxSize;
		long maxSizeDownload;

		bool restricted = (container.PublicGatewayMode() && !ctx.IsAllowedFullAccess());

		bool overrideSize = false;
		maxSize = defaultMaxSize;
		maxSizeDownload = MAX_LENGTH_WITH_PROGRESS;
		if(!restricted) {
			if(httprequest.IsParameterSet("max-size")) {
				maxSize = maxSizeDownload = httprequest.GetLongParam("max-size", defaultMaxSize);
				overrideSize = true;
			}
		}

		if (ks.JEquals("/")) {
			if (httprequest.IsParameterSet("key")) {
				string k = httprequest.GetParam("key");
				FreenetURI newURI;
				try {
					newURI = new FreenetURI(k);
				} catch (MalformedURLException e) {
					Logger.Normal(this, "Invalid key: "+e+" for "+k, e);
					SendErrorPage(ctx, 404, L10n("notFoundTitle"), NodeL10n.GetBase().GetString("FProxyToadlet.invalidKeyWithReason", new string[] { "reason" }, new string[] { e.ToString() }));
					return;
				}

				if(logMINOR) Logger.Minor(this, "Redirecting to FreenetURI: "+newURI);
				string requestedMimeType = httprequest.GetParam("type");
				string location = GetLink(newURI, requestedMimeType, maxSize, httprequest.GetParam("force", null), httprequest.IsParameterSet("forcedownload"), maxRetries, overrideSize);
				WriteTemporaryRedirect(ctx, null, location);
				return;
			}

			/*
			 * Redirect to the welcome page because no key was specified.
			 */
			try {
				throw new RedirectException(new JavaURI(null, null, null, -1, welcome.GetPath(), uri.GetQuery(), uri.GetFragment()));
			} catch (URISyntaxException e) {
				/*
				 * This shouldn't happen because all the inputs to the URI constructor come from getters
				 * of existing URIs.
				 */
				Logger.Error(typeof(FProxyToadlet), "Unexpected syntax error in URI: " + e);
				WriteTemporaryRedirect(ctx, "Internal error. Please check logs and report.", WelcomeToadlet.PATH);
				return;
			}
		}else if(ks.JEquals("/favicon.ico")){
		    try {
                throw new RedirectException(Freenet.Clients.Http.StaticToadlet.ROOT_URL+"favicon.ico");
            } catch (URISyntaxException e) {
                throw new Exception(e.Message, e);
            }
		} else if(ks.JStartsWith("/feed/") || ks.JEquals("/feed")) {
			string schemeHostAndPort = GetSchemeHostAndPort(ctx);
			string atom = ctx.GetAlertManager().GetAtom(schemeHostAndPort);
			byte[] buf = atom.JGetBytesUtf8();
			ctx.SendReplyHeadersFProxy(200, "OK", null, "application/atom+xml", buf.Length);
			ctx.WriteData(buf, 0, buf.Length);
			return;
		}else if(ks.JEquals("/robots.txt") && ctx.DoRobots()){
			this.WriteTextReply(ctx, 200, "Ok", "User-agent: *\nDisallow: /");
			return;
		}else if(ks.JStartsWith("/darknet/") || ks.JEquals("/darknet")) { //TODO (pre-build 1045 url format) remove when obsolete
			WritePermanentRedirect(ctx, "obsoleted", "/friends/");
			return;
		}else if(ks.JStartsWith("/opennet/") || ks.JEquals("/opennet")) { //TODO (pre-build 1045 url format) remove when obsolete
			WritePermanentRedirect(ctx, "obsoleted", "/strangers/");
			return;
		} else if(ks.JStartsWith("/queue/")) {
			WritePermanentRedirect(ctx, "obsoleted", "/downloads/");
			return;
		} else if(ks.JStartsWith("/config/")) {
			WritePermanentRedirect(ctx, "obsoleted", "/config/node");
			return;
		}

		if(ks.JStartsWith("/"))
			ks = ks.JSubstring(1);

		//first check of httprange before get
		// only valid number format is checked here
		string rangeStr = ctx.GetHeaders().GetFirst("range");
		if (rangeStr != null) {
			try {
				ParseRange(rangeStr);
			} catch (HTTPRangeException e) {
				Logger.Normal(this, "Invalid Range Header: "+rangeStr, e);
				ctx.SendReplyHeaders(416, "Requested Range Not Satisfiable", null, null, 0);
				return;
			}
		}

		FreenetURI key;
		try {
			key = new FreenetURI(ks);
		} catch (MalformedURLException e) {
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("invalidKeyTitle"), ctx);
			HTMLNode contentNode = page.GetContentNode();

			HTMLNode errorInfobox = contentNode.AddChild("div", "class", "infobox infobox-error");
			errorInfobox.AddChild("div", "class", "infobox-header", NodeL10n.GetBase().GetString("FProxyToadlet.invalidKeyWithReason", new string[] { "reason" }, new string[] { e.ToString() }));
			HTMLNode errorContent = errorInfobox.AddChild("div", "class", "infobox-content");
			errorContent.AddChild("#", L10n("expectedKeyButGot"));
			errorContent.AddChild("code", ks);
			errorContent.AddChild("br");
			errorContent.AddChild(ctx.GetPageMaker().CreateBackLink(ctx, L10n("goBack")));
			errorContent.AddChild("br");
			AddHomepageLink(errorContent);

			this.WriteHTMLReply(ctx, 400, L10n("invalidKeyTitle"), page.Generate());
			return;
		}

		FetchContext fctx = GetFetchContext(maxSize, GetSchemeHostAndPort(ctx));
		// max-size=-1 => use default
		maxSize = fctx.maxOutputLength;

		//We should run the ContentFilter by default
		string forceString = httprequest.GetParam("force");
		long now = Java.CurrentTimeMillis();
		bool force = false;
		if(forceString != null) {
			if(forceString.JEquals(GetForceValue(key, now)) ||
					forceString.JEquals(GetForceValue(key, now-FORCE_GRAIN_INTERVAL)))
				force = true;
		}
		if(restricted)
			maxRetries = -2;
		if(maxRetries >= -1) {
			fctx.maxNonSplitfileRetries = maxRetries;
			fctx.maxSplitfileBlockRetries = maxRetries;
		}
		if (!force && !httprequest.IsParameterSet("forcedownload")) fctx.filterData = true;
		else if(logMINOR) Logger.Minor(this, "Content filter disabled via request parameter");
		//Load the fetch context with the callbacks needed for web-pushing, if enabled
		if(container.EnableInlinePrefetch()) {
			fctx.prefetchHook = new FoundURICallback_Anon1(this);

		}
		if(container.IsFProxyWebPushingEnabled()) fctx.tagReplacer = new PushingTagReplacerCallback(core.GetFProxy().fetchTracker, defaultMaxSize, ctx);

		string requestedMimeType_1 = httprequest.GetParam("type", null);
		fctx.overrideMIME = requestedMimeType_1;
		string @override = (requestedMimeType_1 == null) ? "" : "?type="+URLEncoder.Encode(requestedMimeType_1,true);
		string maybeCharset = httprequest.IsParameterSet("maybecharset") ? httprequest.GetParam("maybecharset", null) : null;
		fctx.charset = maybeCharset;
		if(@override.JIsEmpty() && maybeCharset != null)
			@override = "?maybecharset="+URLEncoder.Encode(maybeCharset, true);
		// No point passing ?force= across a redirect, since the key will change.
		// However, there is every point in passing ?forcedownload.
		if(httprequest.IsParameterSet("forcedownload")) {
			if(@override.JIsEmpty()) @override = "?forcedownload";
			else @override = @override+"&forcedownload";
		}

		IBucket data = null;
		string mimeType = null;
		string referer = SanitizeReferer(ctx);
		FetchException fe = null;


		FProxyFetchResult fr = null;

		FProxyFetchWaiter fetch = null;
		try {
			fetch = fetchTracker.MakeFetcher(key, maxSize, fctx, ctx.GetReFilterPolicy());
		} catch (FetchException e) {
            fe = e;
		}
		if(fetch != null)
			while(true) {
			fr = fetch.GetResult(!canSendProgress);
			if(fr.HasData()) {

				if(fr.GetFetchCount() > 1 && !fr.HasWaited() && key.IsUSK() && context.uskManager.LookupKnownGood(USK.Create(key)) > key.GetSuggestedEdition()) {
					Logger.Normal(this, "Loading later edition...");
					fetch.progress.RequestImmediateCancel();
					fr = null;
					fetch = null;
					try {
						fetch = fetchTracker.MakeFetcher(key, maxSize, fctx, ctx.GetReFilterPolicy());
					} catch (FetchException e) {
                            fe = e;
					}
					if(fetch == null) break;
					continue;
				}

				if(logMINOR) Logger.Minor(this, "Found data");
				data = new NoFreeBucket(fr.data);
				mimeType = fr.mimeType;
				fetch.Close(); // Not waiting any more, but still locked the results until sent
				break;
			} else if(fr.failed != null) {
				if(logMINOR) Logger.Minor(this, "Request failed");
				fe = fr.failed;
				fetch.Close(); // Not waiting any more, but still locked the results until sent
				break;
			} else if(canSendProgress) {
				if(logMINOR) Logger.Minor(this, "Still in progress");
				// Still in progress
				bool isWebPushingEnabled = false;
				PageNode page = ctx.GetPageMaker().GetPageNode(L10n("fetchingPageTitle"), ctx);
				string location = GetLink(key, requestedMimeType_1, maxSize, httprequest.GetParam("force", null), httprequest.IsParameterSet("forcedownload"), maxRetries, overrideSize);
				HTMLNode headNode=page.GetHeadNode();
                headNode.AddChild("meta", "http-equiv", "Refresh").AddAttribute("content", "2;URL=" + location);
				HTMLNode contentNode = page.GetContentNode();
				HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-information");
				infobox.AddChild("div", "class", "infobox-header", L10n("fetchingPageBox"));
				HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				infoboxContent.AddAttribute("id", "infoContent");
				infoboxContent.AddChild(new ProgressInfoElement(fetchTracker, key, fctx, maxSize, ctx.IsAdvancedModeEnabled(), ctx, isWebPushingEnabled));


				HTMLNode table = infoboxContent.AddChild("table", "border", "0");
				HTMLNode progressCell = table.AddChild("tr").AddChild("td", "class", "request-progress");
				if(fr.totalBlocks <= 0)
					progressCell.AddChild("#", NodeL10n.GetBase().GetString("QueueToadlet.unknown"));
				else {
					progressCell.AddChild(new ProgressBarElement(fetchTracker,key,fctx,maxSize,ctx, isWebPushingEnabled));
				}

				infobox = contentNode.AddChild("div", "class", "infobox infobox-information");
				infobox.AddChild("div", "class", "infobox-header", L10n("fetchingPageOptions"));
				infoboxContent = infobox.AddChild("div", "class", "infobox-content");

				HTMLNode optionList = infoboxContent.AddChild("ul");
				optionList.AddChild("li").AddChild("p", L10n("progressOptionZero"));

				AddDownloadOptions(ctx, optionList, key, mimeType, false, false, core);

				optionList.AddChild("li").AddChild(ctx.GetPageMaker().CreateBackLink(ctx, L10n("goBackToPrev")));
				optionList.AddChild("li").AddChild("a", new string[] { "href", "title" },
						new string[] { "/", NodeL10n.GetBase().GetString("Toadlet.homepage") }, L10n("abortToHomepage"));

				MultiValueTable<string, string> retHeaders = new MultiValueTable<string, string>();
				//retHeaders.put("Refresh", "2; url="+location);
				WriteHTMLReply(ctx, 200, "OK", retHeaders, page.Generate());
				fr.Close();
				fetch.Close();
				return;
			} else if(fr != null)
				fr.Close();
			}

		try {
			if(logMINOR)
				Logger.Minor(this, "FProxy fetching "+key+" ("+maxSize+ ')');
			if(data == null && fe == null) {
				bool needsFetch=true;
				//If we don't have the data, then check if an FProxyFetchInProgress has. It can happen when one FetchInProgress downloaded an image
				//asynchronously, then loads it. This way a FetchInprogress will have the full image, and no need to block.
				FProxyFetchInProgress progress=fetchTracker.GetFetchInProgress(key, maxSize, fctx);
				if(progress!=null){
					FProxyFetchWaiter waiter=null;
					FProxyFetchResult result=null;
					try{
						waiter=progress.GetWaiter();
						result=waiter.GetResult(false);
						if(result.failed==null && result.data!=null){
							mimeType=result.mimeType;
							data=result.data;
							data=ctx.GetBucketFactory().MakeBucket(result.data.Size());
							BucketTools.Copy(result.data, data);
							needsFetch=false;
						}
					}finally{
						if(waiter!=null){
							progress.Close(waiter);
						}
						if(result!=null){
							progress.Close(result);
						}
					}
				}
				if(needsFetch){
					//If we don't have the data, then we need to fetch it and block until it is available
					FetchResult result = Fetch(key, maxSize, new RequestClientBuilder().RealTime().Build(), fctx);

					// Now, is it safe?

					data = result.AsBucket();
					mimeType = result.GetMimeType();
				}
			} else if(fe != null) throw fe;

			HandleDownload(ctx, data, ctx.GetBucketFactory(), mimeType, requestedMimeType_1, forceString, httprequest.IsParameterSet("forcedownload"), "/", key, "&max-size="+maxSizeDownload, referer, true, ctx, core, fr != null, maybeCharset);
		} catch (FetchException e) {
			//Handle exceptions thrown from the ContentFilter
			string msg = e.Message;
			if(logMINOR) {
				Logger.Minor(this, "Failed to fetch "+uri+" : "+e);
			}
			if(e.newURI != null) {
				if(accept != null && (accept.JStartsWith("text/css") || accept.JStartsWith("image/")) && recursion++ < MAX_RECURSION) {
					// If it's an image or a CSS fetch, auto-follow the redirect, up to a limit.
					string link = GetLink(e.newURI, requestedMimeType_1, maxSize, httprequest.GetParam("force", null), httprequest.IsParameterSet("forcedownload"), maxRetries, overrideSize);
					try {
						uri = new JavaURI(link);
						InnerHandleMethodGET(uri, httprequest, ctx, recursion);
						return;
					} catch (URISyntaxException e1) {
						Logger.Error(this, "Caught "+e1+" parsing new link "+link, e1);
					}
				}
				Toadlet.WritePermanentRedirect(ctx, msg,
					GetLink(e.newURI, requestedMimeType_1, maxSize, httprequest.GetParam("force", null), httprequest.IsParameterSet("forcedownload"), maxRetries, overrideSize));
			} else if(e.mode == FetchExceptionMode.TOO_BIG) {
				PageNode page = ctx.GetPageMaker().GetPageNode(L10n("fileInformationTitle"), ctx);
				HTMLNode contentNode = page.GetContentNode();

				HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-information");
				infobox.AddChild("div", "class", "infobox-header", L10n("largeFile"));
				HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				HTMLNode fileInformationList = infoboxContent.AddChild("ul");
				HTMLNode option = fileInformationList.AddChild("li");
				option.AddChild("#", (L10n("filenameLabel") + ' '));
				option.AddChild("a", "href", '/' + key.ToString(), GetFilename(key, e.GetExpectedMimeType()));

				string mime = WriteSizeAndMIME(fileInformationList, e);

				infobox = contentNode.AddChild("div", "class", "infobox infobox-information");
				infobox.AddChild("div", "class", "infobox-header", L10n("explanationTitle"));
				infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				infoboxContent.AddChild("#", L10n("largeFileExplanationAndOptions"));
				HTMLNode optionList = infoboxContent.AddChild("ul");
				//HTMLNode optionTable = infoboxContent.addChild("table", "border", "0");
				if(!restricted) {
					option = optionList.AddChild("li");
					HTMLNode optionForm = option.AddChild("form", new string[] { "action", "method" }, new string[] {'/' + key.ToString(), "get" });
					optionForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "max-size", JavaString.ValueOf(e.expectedSize == -1 ? long.MaxValue : e.expectedSize*2) });
					if (requestedMimeType_1 != null)
						optionForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "type", requestedMimeType_1 });
					if(maxRetries >= -1)
						optionForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "max-retries", JavaString.ValueOf(maxRetries) });
					optionForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "fetch", L10n("fetchLargeFileAnywayAndDisplayButton") });
					optionForm.AddChild("#", " - " + L10n("fetchLargeFileAnywayAndDisplay"));
					AddDownloadOptions(ctx, optionList, key, mime, false, false, core);
				}


				//optionTable.addChild("tr").addChild("td", "colspan", "2").addChild("a", new String[] { "href", "title" }, new String[] { "/", NodeL10n.getBase().getString("Toadlet.homepage") }, l10n("abortToHomepage"));
				optionList.AddChild("li").AddChild("a", new string[] { "href", "title" }, new string[] { "/", NodeL10n.GetBase().GetString("Toadlet.homepage") }, L10n("abortToHomepage"));

				//option = optionTable.addChild("tr").addChild("td", "colspan", "2");
				optionList.AddChild("li").AddChild(ctx.GetPageMaker().CreateBackLink(ctx, L10n("goBackToPrev")));

				WriteHTMLReply(ctx, 200, "OK", page.Generate());
			} else {
				PageNode page = ctx.GetPageMaker().GetPageNode(e.GetShortMessage(), ctx);
				HTMLNode contentNode = page.GetContentNode();

				HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-error");
				infobox.AddChild("div", "class", "infobox-header", L10n("errorWithReason", "error", e.GetShortMessage()));
				HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				HTMLNode fileInformationList = infoboxContent.AddChild("ul");
				HTMLNode option = fileInformationList.AddChild("li");
				option.AddChild("#", (L10n("filenameLabel") + ' '));
				option.AddChild("a", "href", '/' + key.ToString(), GetFilename(key, e.GetExpectedMimeType()));

				string mime = WriteSizeAndMIME(fileInformationList, e);
				infobox = contentNode.AddChild("div", "class", "infobox infobox-error");
				infobox.AddChild("div", "class", "infobox-header", L10n("explanationTitle"));
				UnsafeContentTypeException filterException = null;
				if(e.GetCause() != null && e.GetCause() is UnsafeContentTypeException) {
					filterException = (UnsafeContentTypeException)e.GetCause();
				}
				infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				if(filterException == null)
					infoboxContent.AddChild("p", L10n("unableToRetrieve"));
				else
					infoboxContent.AddChild("p", L10n("unableToSafelyDisplay"));
				if(e.IsFatal() && filterException == null)
					infoboxContent.AddChild("p", L10n("errorIsFatal"));
				infoboxContent.AddChild("p", msg);
				if(filterException != null) {
					if(filterException.Details() != null) {
						HTMLNode detailList = infoboxContent.AddChild("ul");
						foreach (string detail in filterException.Details()) {
							detailList.AddChild("li", detail);
						}
					}
				}
				if(e.errorCodes != null) {
					infoboxContent.AddChild("p").AddChild("pre").AddChild("#", e.errorCodes.ToVerboseString());
				}

				infobox = contentNode.AddChild("div", "class", "infobox infobox-error");
				infobox.AddChild("div", "class", "infobox-header", L10n("options"));
				infoboxContent = infobox.AddChild("div", "class", "infobox-content");

				HTMLNode optionList = infoboxContent.AddChild("ul");

				PluginInfoWrapper keyUtil;
				if((e.mode == FetchExceptionMode.NOT_IN_ARCHIVE || e.mode == FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS)) {
					// first look for the newest version
					if ((keyUtil = core.GetNode().GetPluginManager().GetPluginInfo("plugins.KeyUtils.KeyUtilsPlugin")) != null) {
						option = optionList.AddChild("li");
						if (keyUtil.GetPluginLongVersion() < 5010)
							NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openWithKeyExplorer", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/KeyUtils/?automf=true&key=" + key.ToString()) });
						else {
							NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openWithKeyExplorer", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/KeyUtils/?key=" + key.ToString()) });
							option = optionList.AddChild("li");
							NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openWithSiteExplorer", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/KeyUtils/Site?key=" + key.ToString()) });
						}
					} else if ((keyUtil = core.GetNode().GetPluginManager().GetPluginInfo("plugins.KeyExplorer.KeyExplorer")) != null) {
						option = optionList.AddChild("li");
						if (keyUtil.GetPluginLongVersion() > 4999)
							NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openWithKeyExplorer", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/KeyExplorer/?automf=true&key=" + key.ToString())});
						else
							NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openWithKeyExplorer", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/plugins/plugins.KeyExplorer.KeyExplorer/?key=" + key.ToString())});
					}
				}
				if(filterException != null) {
					if((mime.JEquals("application/x-freenet-index")) && (core.GetNode().GetPluginManager().IsPluginLoaded("plugins.ThawIndexBrowser.ThawIndexBrowser"))) {
						option = optionList.AddChild("li");
						NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openAsThawIndex", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/plugins/plugins.ThawIndexBrowser.ThawIndexBrowser/?key=" + key.ToString())});
					}
					option = optionList.AddChild("li");
					// FIXME: is this safe? See bug #131
                    string expectedCharset = (e.GetExpectedMimeType() != null) ? MediaType.GetCharsetRobust(e.GetExpectedMimeType()) : null;
					MediaType textMediaType = new MediaType("text/plain")
						.SetParameter("charset", expectedCharset != null ? expectedCharset : "utf-8");
					NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openAsText", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link(GetLink(key, textMediaType.ToString(), maxSize, null, false, maxRetries, overrideSize)) });
					option = optionList.AddChild("li");
					NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openForceDisk", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link(GetLink(key, mime, maxSize, null, true, maxRetries, overrideSize)) });
					if(!(mime.JEquals("application/octet-stream") || mime.JEquals("application/x-msdownload") || !DefaultMIMETypes.IsPlausibleMIMEType(mime))) {
						option = optionList.AddChild("li");
						NodeL10n.GetBase().AddL10nSubstitution(option, "FProxyToadlet.openForce", new string[] { "link", "mime" }, new HTMLNode[] { HTMLNode.Link(GetLink(key, mime, maxSize, GetForceValue(key, now), false, maxRetries, overrideSize)), HTMLNode.Text(HTMLEncoder.Encode(mime))});
					}
				}

				if((!e.IsFatal() || filterException != null) && (ctx.IsAllowedFullAccess() || !container.PublicGatewayMode())) {
					AddDownloadOptions(ctx, optionList, key, mimeType, filterException != null, filterException != null, core);
					if(filterException == null)
						optionList.AddChild("li").
							AddChild("a", "href", GetLink(key, requestedMimeType_1, maxSize, httprequest.GetParam("force", null),
									httprequest.IsParameterSet("forcedownload"), maxRetries, overrideSize)).AddChild("#", L10n("retryNow"));
				}

				optionList.AddChild("li").AddChild("a", new string[] { "href", "title" }, new string[] { "/", NodeL10n.GetBase().
						GetString("Toadlet.homepage") }, L10n("abortToHomepage"));

				optionList.AddChild("li").AddChild(ctx.GetPageMaker().CreateBackLink(ctx, L10n("goBackToPrev")));
				this.WriteHTMLReply(ctx, (e.mode == FetchExceptionMode.NOT_IN_ARCHIVE) ? 404 : 500 /* close enough - FIXME probably should depend on status code */,
						"Internal Error", page.Generate());
			}
		} catch (JavaSocketException e) {
			// Probably irrelevant
			if(e.Message.JEquals("Broken pipe")) {
				if(logMINOR)
					Logger.Minor(this, "Caught "+e+" while handling GET", e);
			} else {
				Logger.Normal(this, "Caught "+e);
			}
			throw e;
		} catch (Exception t) {
			WriteInternalError(t, ctx);
		} finally {
			if(fr == null && data != null) data.Free();
			if(fr != null) fr.Close();
		}
	}

	private string GetSchemeHostAndPort(IToadletContext ctx) {
		// retrieve config from froxy
		SubConfig fProxyConfig = core.GetNode().GetConfig().JGet("fproxy");

		Option fProxyPort = fProxyConfig.GetOption("port");
		Option fProxyBindTo = fProxyConfig.GetOption("bindTo");

		// get uri host and headers
		MultiValueTable<string, string> headers = ctx.GetHeaders();
		// TODO: parse the Forwarded header, too. Skipped here to reduce the scope.
		string uriScheme = ctx.GetUri().GetScheme();
		string uriHost = ctx.GetUri().GetHost();

		return UriFilterProxyHeaderParser.Parse(fProxyPort, fProxyBindTo, uriScheme, uriHost, headers).ToString();
	}

	private bool IsBrowser(string ua) {
		if(ua == null) return false;
		return (ua.JContains("Mozilla/") || ua.JContains("Opera/"));
	}

	private static string WriteSizeAndMIME(HTMLNode fileInformationList, FetchException e) {
		bool finalized = e.FinalizedSize();
		long size = e.expectedSize;
		string mime = e.GetExpectedMimeType();
		WriteSizeAndMIME(fileInformationList, size, mime, finalized);
		return mime;
	}

	private static void WriteSizeAndMIME(HTMLNode fileInformationList, long size, string mime, bool finalized) {
		if(size > 0) {
			if (finalized) {
				fileInformationList.AddChild("li", (L10n("sizeLabel") + ' ') + SizeUtil.FormatSize(size));
			} else {
				fileInformationList.AddChild("li", (L10n("sizeLabel") + ' ')+ SizeUtil.FormatSize(size) + L10n("mayChange"));
			}
		} else {
			fileInformationList.AddChild("li", L10n("sizeUnknown"));
		}
		if(mime != null) {
			fileInformationList.AddChild("li", NodeL10n.GetBase().GetString("FProxyToadlet."+(finalized ? "mimeType" : "expectedMimeType"), new string[] { "mime" }, new string[] { mime }));
		} else {
			fileInformationList.AddChild("li", L10n("unknownMIMEType"));
		}
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("FProxyToadlet."+key, new string[] { pattern }, new string[] { value });
	}

	public static string L10n(string key, string[] pattern, string[] value) {
		return NodeL10n.GetBase().GetString("FProxyToadlet."+key, pattern, value);
	}

	private string GetLink(FreenetURI uri, string requestedMimeType, long maxSize, string force,
			bool forceDownload, int maxRetries, bool appendMaxSize) {
		StringBuilder sb = new StringBuilder();
		sb.Append("/");
		sb.Append(uri.ToASCIIString());
		char c = '?';
		if(requestedMimeType != null && !requestedMimeType.JIsEmpty()) {
			sb.Append(c).Append("type=").Append(URLEncoder.Encode(requestedMimeType,false)); c = '&';
		}
		if(maxSize > 0 && appendMaxSize) {
			sb.Append(c).Append("max-size=").Append(maxSize); c = '&';
		}
		if(force != null) {
			sb.Append(c).Append("force=").Append(force); c = '&';
		}
		if(forceDownload) {
			sb.Append(c).Append("forcedownload=true"); c = '&';
		}
		if(maxRetries >= -1) {
			sb.Append(c).Append("max-retries=").Append(maxRetries); c = '&';
		}
		return sb.ToString();
	}

	private string SanitizeReferer(IToadletContext ctx) {
		// FIXME we do something similar in the GenericFilterCallback thingy?
		string referer = ctx.GetHeaders().GetFirst("referer");
		if(referer != null) {
			try {
				JavaURI refererURI = new JavaURI(URIPreEncoder.Encode(referer));
				string path = refererURI.GetPath();
				while(path.JStartsWith("/")) path = path.JSubstring(1);
				if(path.JIsEmpty()) return "/";
				FreenetURI furi = new FreenetURI(path);
				IHTTPRequest req = new HTTPRequestImpl(refererURI, "GET");
				string type = req.GetParam("type");
				referer = "/" + furi.ToString();
				if(type != null && !type.JIsEmpty())
					referer += "?type=" + type;
			} catch (MalformedURLException e) {
				referer = "/";
				Logger.Normal(this, "Caught MalformedURLException on the referer : "+e.Message);
			} catch (Exception t) {
				Logger.Error(this, "Caught handling referrer: "+t+" for "+referer, t);
				referer = null;
			}
		}
		return referer;
	}

	private static string GetForceValue(FreenetURI key, long time) {
		ByteArrayOutputStream bos = new ByteArrayOutputStream();

		try{
			bos.Write(random);
			bos.Write(key.ToString().JGetBytesUtf8());
			bos.Write(JavaString.ValueOf(time / FORCE_GRAIN_INTERVAL).JGetBytesUtf8());
		} catch (IOException e) {
			throw new Exception(e.Message, e);
		}

		string f = HexUtil.BytesToHex(SHA256.Digest(bos.ToByteArray()));
		return f;
	}

	public static void MaybeCreateFProxyEtc(NodeClientCore core, Freenet.Node.Node node, Freenet.Config.Config config,
	        SimpleToadletServer server) {

		// FIXME how to change these on the fly when the interface language is changed?

		IHighLevelSimpleClient client = core.MakeClient(RequestStarter.INTERACTIVE_PRIORITY_CLASS, true, true);

		random = new byte[32];
		core.GetRandom().NextBytes(random);

		FProxyFetchTracker fetchTracker = new FProxyFetchTracker(core.GetClientContext(), client.GetFetchContext(),
				new RequestClientBuilder().RealTime().Build());


		FProxyToadlet fproxy = new FProxyToadlet(client, core, fetchTracker);
		core.SetFProxy(fproxy);

		server.RegisterMenu("/",
		        "FProxyToadlet.categoryBrowsing", "FProxyToadlet.categoryTitleBrowsing", null);
		server.RegisterMenu("/downloads/",
		        "FProxyToadlet.categoryQueue", "FProxyToadlet.categoryTitleQueue", null);
		server.RegisterMenu("/friends/",
		        "FProxyToadlet.categoryFriends", "FProxyToadlet.categoryTitleFriends", null);
		server.RegisterMenu("/chat/",
		        "FProxyToadlet.categoryChat", "FProxyToadlet.categoryTitleChat", null);
		server.RegisterMenu("/alerts/",
		        "FProxyToadlet.categoryStatus", "FProxyToadlet.categoryTitleStatus", null);
		server.RegisterMenu("/seclevels/",
		        "FProxyToadlet.categoryConfig", "FProxyToadlet.categoryTitleConfig", null);

		server.Register(fproxy, "FProxyToadlet.categoryBrowsing", "/", false, "FProxyToadlet.welcomeTitle",
		        "FProxyToadlet.welcome", false, null);

		DecodeToadlet decodeKeywordURL = new DecodeToadlet(client, core);
		server.Register(decodeKeywordURL, null, "/decode/", true, false);

		InsertFreesiteToadlet siteinsert = new InsertFreesiteToadlet(client);
		server.Register(siteinsert, "FProxyToadlet.categoryBrowsing", "/insertsite/", true,
		        "FProxyToadlet.insertFreesiteTitle", "FProxyToadlet.insertFreesite", false, null);

		UserAlertsToadlet alerts = new UserAlertsToadlet(client);
		server.Register(alerts, "FProxyToadlet.categoryStatus", "/alerts/", true, "FProxyToadlet.alertsTitle",
		        "FProxyToadlet.alerts", true, null);

		QueueToadlet downloadToadlet = new QueueToadlet(core, core.GetFCPServer(), client, false);
		server.Register(downloadToadlet, "FProxyToadlet.categoryQueue", "/downloads/", true,
		        "FProxyToadlet.downloadsTitle", "FProxyToadlet.downloads", false, downloadToadlet);
		LocalDownloadDirectoryToadlet localDownloadDirectoryToadlet =
		        new LocalDownloadDirectoryToadlet(core, client, "/downloads/");
		server.Register(localDownloadDirectoryToadlet, null, localDownloadDirectoryToadlet.Path(), true, false);
		QueueToadlet uploadToadlet = new QueueToadlet(core, core.GetFCPServer(), client, true);
		server.Register(uploadToadlet, "FProxyToadlet.categoryQueue", "/uploads/", true,
		         "FProxyToadlet.uploadsTitle", "FProxyToadlet.uploads", false, uploadToadlet);

		FileInsertWizardToadlet fiw = new FileInsertWizardToadlet(client, core);
		server.Register(fiw, "FProxyToadlet.categoryQueue", FileInsertWizardToadlet.PATH, true,
		        "FProxyToadlet.uploadFileWizardTitle", "FProxyToadlet.uploadFileWizard", false, fiw);
		uploadToadlet.SetFIW(fiw);

		LocalFileInsertToadlet localFileInsertToadlet = new LocalFileInsertToadlet(core, client);
		server.Register(localFileInsertToadlet, null, LocalFileInsertToadlet.PATH, true, false);

		ContentFilterToadlet contentFilterToadlet = new ContentFilterToadlet(client, core);
		server.Register(contentFilterToadlet, "FProxyToadlet.categoryQueue", ContentFilterToadlet.PATH, true,
		        "FProxyToadlet.filterFileTitle", "FProxyToadlet.filterFile", false, contentFilterToadlet);

		LocalFileFilterToadlet localFileFilterToadlet = new LocalFileFilterToadlet(core, client);
		server.Register(localFileFilterToadlet, null, LocalFileFilterToadlet.PATH, true, false);

		SymlinkerToadlet symlinkToadlet = new SymlinkerToadlet(client, node);
		server.Register(symlinkToadlet, null, "/sl/", true, false);

		SecurityLevelsToadlet seclevels = new SecurityLevelsToadlet(client, node, core);
		server.Register(seclevels, "FProxyToadlet.categoryConfig", "/seclevels/", true,
		        "FProxyToadlet.seclevelsTitle", "FProxyToadlet.seclevels", true, null);

		if(node.GetPluginManager().IsEnabled()) {
		    PproxyToadlet pproxy = new PproxyToadlet(client, node);
		    server.Register(pproxy, "FProxyToadlet.categoryConfig", "/plugins/", true, "FProxyToadlet.pluginsTitle",
		            "FProxyToadlet.plugins", true, null);
		}

		SubConfig[] sc = config.GetConfigs();
		JavaArrays.Sort(sc);

		foreach (SubConfig cfg in sc) {
			string prefix = cfg.GetPrefix();
			if(prefix.JEquals("security-levels") || prefix.JEquals("pluginmanager")) continue;
			LocalDirectoryConfigToadlet localDirectoryConfigToadlet =
			        new LocalDirectoryConfigToadlet(core, client, "/config/"+prefix);
			ConfigToadlet configtoadlet = new ConfigToadlet(localDirectoryConfigToadlet.Path(), client,
			        config, cfg, node, core);
			server.Register(configtoadlet, "FProxyToadlet.categoryConfig", "/config/"+prefix, true,
			        "ConfigToadlet."+prefix, "ConfigToadlet.title."+prefix, true, configtoadlet);
			server.Register(localDirectoryConfigToadlet, null, localDirectoryConfigToadlet.Path(), true,
			        false);
		}

		WelcomeToadlet welcometoadlet = new WelcomeToadlet(client, node);
		server.Register(welcometoadlet, null, "/welcome/", true, false);

		ExternalLinkToadlet externalLinkToadlet = new ExternalLinkToadlet(client, node);
		server.Register(externalLinkToadlet, null, Freenet.Clients.Http.ExternalLinkToadlet.PATH, true, false);

		DarknetConnectionsToadlet friendsToadlet = new DarknetConnectionsToadlet(node, core, client);
		server.Register(friendsToadlet, "FProxyToadlet.categoryFriends", "/friends/", true,
		        "FProxyToadlet.friendsTitle", "FProxyToadlet.friends", true, null);

		DarknetAddRefToadlet addRefToadlet = new DarknetAddRefToadlet(node, client, friendsToadlet);
		server.Register(addRefToadlet, "FProxyToadlet.categoryFriends", "/addfriend/", true,
		        "FProxyToadlet.addFriendTitle", "FProxyToadlet.addFriend", true, null);

		OpennetConnectionsToadlet opennetToadlet = new OpennetConnectionsToadlet(node, core, client);
		server.Register(opennetToadlet, "FProxyToadlet.categoryStatus", "/strangers/", true,
		        "FProxyToadlet.opennetTitle", "FProxyToadlet.opennet", true, opennetToadlet);

		ChatForumsToadlet chatForumsToadlet = new ChatForumsToadlet(client, node.GetPluginManager());
		server.Register(chatForumsToadlet, "FProxyToadlet.categoryChat", "/chat/", true,
		        "FProxyToadlet.chatForumsTitle", "FProxyToadlet.chatForums", true, chatForumsToadlet);

		N2NTMToadlet n2ntmToadlet = new N2NTMToadlet(node, core, client);
		server.Register(n2ntmToadlet, null, "/send_n2ntm/", true, true);
		LocalFileN2NMToadlet localFileN2NMToadlet = new LocalFileN2NMToadlet(core, client);
		server.Register(localFileN2NMToadlet, null, LocalFileN2NMToadlet.PATH, true, false);

		BookmarkEditorToadlet bookmarkEditorToadlet = new BookmarkEditorToadlet(client, core);
		server.Register(bookmarkEditorToadlet, null, "/bookmarkEditor/", true, false);

		BrowserTestToadlet browserTestToadlet = new BrowserTestToadlet(client);
		server.Register(browserTestToadlet, null, "/test/", true, false);

		StatisticsToadlet statisticsToadlet = new StatisticsToadlet(node, core, client);
		server.Register(statisticsToadlet, "FProxyToadlet.categoryStatus", "/stats/", true,
		        "FProxyToadlet.statsTitle", "FProxyToadlet.stats", true, null);

		DiagnosticToadlet diagnosticToadlet = new DiagnosticToadlet(node, core, core.GetFCPServer(), client);
		server.Register(diagnosticToadlet, "FProxyToadlet.categoryStatus", "/diagnostic/", true,
		        "FProxyToadlet.diagnosticTitle", "FProxyToadlet.diagnostic", true, null);

		ConnectivityToadlet connectivityToadlet = new ConnectivityToadlet(client, node);
		server.Register(connectivityToadlet, "FProxyToadlet.categoryStatus", "/connectivity/", true,
		        "ConnectivityToadlet.connectivityTitle", "ConnectivityToadlet.connectivity", true, null);

		TranslationToadlet translationToadlet = new TranslationToadlet(client, core);
		server.Register(translationToadlet, "FProxyToadlet.categoryConfig", TranslationToadlet.TOADLET_URL,
		        true, "TranslationToadlet.title", "TranslationToadlet.titleLong", true, null);

		FirstTimeWizardToadlet firstTimeWizardToadlet = new FirstTimeWizardToadlet(client, node, core);
		server.Register(firstTimeWizardToadlet, null, FirstTimeWizardToadlet.TOADLET_URL, true, false);

		FirstTimeWizardNewToadlet firstTimeWizardNewToadlet = new FirstTimeWizardNewToadlet(client, core, config);
		server.Register(firstTimeWizardNewToadlet, null, FirstTimeWizardNewToadlet.TOADLET_URL, true, false);

		SimpleHelpToadlet simpleHelpToadlet = new SimpleHelpToadlet(client, core);
		server.Register(simpleHelpToadlet, null, "/help/", true, false);

		PushDataToadlet pushDataToadlet = new PushDataToadlet(client);
		server.Register(pushDataToadlet, null, pushDataToadlet.Path(), true, false);

		PushNotificationToadlet pushNotificationToadlet = new PushNotificationToadlet(client);
		server.Register(pushNotificationToadlet, null, pushNotificationToadlet.Path(), true, false);

		PushKeepaliveToadlet pushKeepaliveToadlet = new PushKeepaliveToadlet(client);
		server.Register(pushKeepaliveToadlet, null, pushKeepaliveToadlet.Path(), true, false);

		PushFailoverToadlet pushFailoverToadlet = new PushFailoverToadlet(client);
		server.Register(pushFailoverToadlet, null, pushFailoverToadlet.Path(), true, false);

		PushTesterToadlet pushTesterToadlet = new PushTesterToadlet(client);
		server.Register(pushTesterToadlet, null, pushTesterToadlet.Path(), true, false);

		PushLeavingToadlet pushLeavingToadlet = new PushLeavingToadlet(client);
		server.Register(pushLeavingToadlet, null, pushLeavingToadlet.Path(), true, false);

		ImageCreatorToadlet imageCreatorToadlet = new ImageCreatorToadlet(client);
		server.Register(imageCreatorToadlet, null, imageCreatorToadlet.Path(), true, false);

		LogWritebackToadlet logWritebackToadlet = new LogWritebackToadlet(client);
		server.Register(logWritebackToadlet, null, logWritebackToadlet.Path(), true, false);

		DismissAlertToadlet dismissAlertToadlet = new DismissAlertToadlet(client);
		server.Register(dismissAlertToadlet, null, dismissAlertToadlet.Path(), true, false);
	}

	/**
	 * Get expected filename for a file.
	 * @param uri The original URI.
	 * @param expectedMimeType The expected MIME type.
	 */
	private static string GetFilename(FreenetURI uri, string expectedMimeType) {
		return DefaultMIMETypes.ForceExtension(uri.GetPreferredFilename(), expectedMimeType);
	}

	private static long[] ParseRange(string hdrrange) {

		long[] result = new long[2];
		try {
			string[] units = hdrrange.JSplit("=", 2);
			// FIXME are MBytes and co valid? if so, we need to adjust the values and
			// return always bytes
			if (!"bytes".JEquals(units[0])) {
				throw new HTTPRangeException("Unknown unit, only 'bytes' supportet yet");
			}
			string[] range = units[1].JSplit("-", 2);
			result[0] = JavaNum.ParseLong(range[0]);
			if (result[0] < 0)
				throw new HTTPRangeException("Negative 'from' value");
			if (!range[1].JTrim().JIsEmpty()) {
				result[1] = JavaNum.ParseLong(range[1]);
				if (result[1] <= result[0])
					throw new HTTPRangeException("'from' value must be less then 'to' value");
			} else {
				result[1] = -1;
			}
		} catch (Exception nfe) when (nfe is FormatException || nfe is ArgumentOutOfRangeException) {
			throw new HTTPRangeException(nfe);
		}
		return result;
	}

	public virtual bool Persistent() {
		return false;
	}

	public override string Path() {
		return "/";
	}

	public virtual bool RealTimeFlag() {
		return true;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class FoundURICallback_Anon1 : IFoundURICallback {
	internal FProxyToadlet outer;

		internal FoundURICallback_Anon1(FProxyToadlet outer) { this.outer = outer; }


				internal IList<FreenetURI> uris = new List<FreenetURI>();

				public virtual void FoundURI(FreenetURI uri) {
					// Ignore
				}

				public virtual void FoundURI(FreenetURI uri, bool inline) {
					if(!inline) return;
					if(logMINOR) Logger.Minor(this, "Prefetching "+uri);
					lock (this) {
						if(uris.Size() < MAX_PREFETCH)
							// FIXME Maybe we should do this randomly, but since it's a DoS protection (in an obscure feature), if so we should do it in constant space!
							uris.JAdd(uri);
					}
				}

				public virtual void OnText(string text, string type, JavaURI baseURI) {
					// Ignore
				}

				public virtual void OnFinishedPage() {
					outer.core.GetNode().GetExecutor().Execute(new Runnable(() => {
							foreach (FreenetURI uri in uris) {
								outer.client.Prefetch(uri, ((long)(60) * 1000), 512*1024, prefetchAllowedTypes);
							}
						}));
				}

			
	}
}
