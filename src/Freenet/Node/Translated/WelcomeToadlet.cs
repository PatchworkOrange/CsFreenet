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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using RenderParameters = Freenet.Clients.Http.PageMaker.RenderParameters;
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class WelcomeToadlet : Toadlet {

    /** Suffix {@link #path()} with "#" + BOOKMARKS_ANCHOR to deep link to the bookmark list */
    public const string BOOKMARKS_ANCHOR = "bookmarks";

    internal Freenet.Node.Node node;

    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(WelcomeToadlet));
    private static readonly bool __staticInit1 = StaticInit1();
    private static bool StaticInit1() {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
    	return true;
    }

    internal WelcomeToadlet(IHighLevelSimpleClient client, Freenet.Node.Node node) : base(client) {
        this.node = node;
    }
    
    internal virtual void RedirectToRoot(IToadletContext ctx) {
        MultiValueTable<string, string> headers = MultiValueTable.From("Location", "/");
        ctx.SendReplyHeaders(302, "Found", headers, null, 0);
    }

    private void AddCategoryToList(BookmarkCategory cat, HTMLNode list, bool noActiveLinks, IToadletContext ctx) {
		if(ctx.GetPageMaker().GetTheme().forceActivelinks) {
			noActiveLinks = false;
		}

        IList<BookmarkItem> items = cat.GetItems();
        if (!items.JIsEmpty()) {
            // FIXME CSS noborder ...
            HTMLNode table = list.AddChild("li").AddChild("table", new string[]{"border", "style"}, new string[]{"0", "border: none"});
            for (int i = 0; i < items.Size(); i++) {
                BookmarkItem item = items.JGet(i);
                HTMLNode row = table.AddChild("tr");
                HTMLNode cell = row.AddChild("td", "style", "border: none;");
                if (item.HasAnActivelink() && !noActiveLinks) {
                    string initialKey = item.GetKey();
                    string key = '/' + initialKey + (initialKey.JEndsWith("/") ? "" : "/") + "activelink.png";
                    cell.AddChild("div", "style", "height: 36px; width: 108px;").AddChild("a", "href", '/' + item.GetKey()).AddChild("img", new string[]{"src", "alt", "style", "title"},
                            new string[]{ key, "activelink", "height: 36px; width: 108px", item.GetDescription()});
                } else {
                    cell.AddChild("#", " ");
                }
                cell = row.AddChild("td", "style", "border: none");
                
                bool updated = item.HasUpdated(); // We use it twice so copy for thread safety
                string linkClass = updated ? "bookmark-title-updated" : "bookmark-title";
                cell.AddChild(
                    "a",
                    new string[]{"href", "title", "class"},
                    new string[]{'/' + item.GetKey(), item.GetDescription(), linkClass},
                    item.GetVisibleName());
                
                string explain = item.GetShortDescription();
                if(explain != null && !explain.JIsEmpty()) {
                	cell.AddChild("#", " (");
                	cell.AddChild("#", explain);
                	cell.AddChild("#", ")");
                }

                if (updated) {
                    cell = row.AddChild("td", "style", "border: none");
                    cell.AddChild(node.GetClientCore().GetAlerts().RenderDismissButton(
                        item.GetUserAlert(), Path() + "#" + BOOKMARKS_ANCHOR));
                }
            }
        }

        IList<BookmarkCategory> cats = cat.GetSubCategories();
        for (int i = 0; i < cats.Size(); i++) {
            list.AddChild("li", "class", "cat", cats.JGet(i).GetVisibleName());
            AddCategoryToList(cats.JGet(i), list.AddChild("li").AddChild("ul"), noActiveLinks, ctx);
        }
    }
    
    public override bool AllowPOSTWithoutPassword() {
    	// We need to show some confirmation pages.
    	return true;
    }

    public virtual bool ShowSearchBox() {
        // Only show it if Library is loaded.
        return (node.GetPluginManager() != null &&
                node.GetPluginManager().IsPluginLoaded("plugins.Library.Main"));
    }
    
    public virtual bool ShowSearchBoxLoading() {
        // Only show it if Library is loaded.
        return (node.GetPluginManager() == null ||
                (!node.GetPluginManager().IsPluginLoaded("plugins.Library.Main") &&
                 node.GetPluginManager().IsPluginLoadedOrLoadingOrWantLoad("Library")));
    }

    public virtual void AddSearchBox(HTMLNode contentNode) {
        // This function still contains legacy cruft because we might
        // need that again when Library becomes usable again.
        HTMLNode searchBox = contentNode.AddChild("div", "class", "infobox infobox-normal");
        searchBox.AddAttribute("id", "search-freenet");
        searchBox.AddChild("div", "class", "infobox-header").AddChild("span", "class", "search-title-label", NodeL10n.GetBase().GetString("WelcomeToadlet.searchBoxLabel"));
        HTMLNode searchBoxContent = searchBox.AddChild("div", "class", "infobox-content");
        // Search form
        if (ShowSearchBox()) {
            // FIXME: Remove this once we have a non-broken index.
            searchBoxContent.AddChild("span", "class", "search-warning-text", L10n("searchBoxWarningSlow"));
            HTMLNode searchForm = container.AddFormChild(searchBoxContent, "/library/", "searchform");
            searchForm.AddChild("input", new string[] { "type", "size", "name" }, new string[] { "text", "80", "search" });
            searchForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "find", L10n("searchFreenet") });
            // Search must be in a new window so that the user is able to browse the bookmarks.
            searchForm.AddAttribute("target", "_blank");
        } else if (ShowSearchBoxLoading()) {
            // Warn that search plugin is not loaded.
            HTMLNode textSpan = searchBoxContent.AddChild("span", "class", "search-not-availible-warning");
            NodeL10n.GetBase().AddL10nSubstitution(textSpan, "WelcomeToadlet.searchPluginLoading", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/plugins/") });
        } else {
            // Warn that search plugin is not loaded.
            HTMLNode textSpan = searchBoxContent.AddChild("span", "class", "search-not-availible-warning");
            NodeL10n.GetBase().AddL10nSubstitution(textSpan, "WelcomeToadlet.searchPluginNotLoaded", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/plugins/") });
        }
    }

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

        if (!request.GetPartAsStringFailsafe("updateconfirm", 32).JIsEmpty()) {
        	if(!ctx.CheckFormPassword(request)) return;
            // false for no navigation bars, because that would be very silly
            PageNode page = ctx.GetPageMaker().GetPageNode(L10n("updatingTitle"), ctx);
            HTMLNode contentNode = page.GetContentNode();
            HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-information", L10n("updatingTitle"), contentNode, null, true);
            content.AddChild("p").AddChild("#", L10n("updating"));
            content.AddChild("p").AddChild("#", L10n("thanks"));
            WriteHTMLReply(ctx, 200, "OK", page.Generate());
            Logger.Normal(this, "Node is updating/restarting");
            node.GetNodeUpdater().Arm();
        } else if (!request.GetPartAsStringFailsafe("update", 32).JIsEmpty()) {
        	PageNode page = ctx.GetPageMaker().GetPageNode(L10n("nodeUpdateConfirmTitle"), ctx);
            HTMLNode contentNode = page.GetContentNode();
            HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-query", L10n("nodeUpdateConfirmTitle"), contentNode, "update-node-confirm", true);
            content.AddChild("p").AddChild("#", L10n("nodeUpdateConfirm"));
            HTMLNode updateForm = ctx.AddFormChild(content, "/", "updateConfirmForm");
            updateForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel")});
            updateForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "updateconfirm", L10n("update")});
            WriteHTMLReply(ctx, 200, "OK", page.Generate());
	} else if (request.IsPartSet("getThreadDump")) {
    	if(!ctx.CheckFormPassword(request)) return;
            PageNode page = ctx.GetPageMaker().GetPageNode(L10n("threadDumpTitle"), ctx);
            HTMLNode contentNode = page.GetContentNode();
            if (node.IsUsingWrapper()) {
            	ctx.GetPageMaker().GetInfobox("#", L10n("threadDumpSubTitle"), contentNode, "thread-dump-generation", true).
            		AddChild("#", L10n("threadDumpWithFilename", "filename", WrapperManager.GetProperties().GetProperty("wrapper.logfile")));
                Console.WriteLine("Thread Dump:");
                WrapperManager.RequestThreadDump();
            } else {
            	ctx.GetPageMaker().GetInfobox("infobox-error", L10n("threadDumpSubTitle"), contentNode, "thread-dump-generation", true).
            		AddChild("#", L10n("threadDumpNotUsingWrapper"));
            }
            this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
        } else if (request.IsPartSet("disable")) {
        	if(!ctx.CheckFormPassword(request)) return;
	    int validAlertsRemaining = 0;
            IUserAlert[] alerts = ctx.GetAlertManager().GetAlerts();
            foreach (IUserAlert alert in alerts) {
                if (request.GetIntPart("disable", -1) == alert.GetHashCode()) {
                    // Won't be dismissed if it's not allowed anyway
                    if (alert.UserCanDismiss() && alert.ShouldUnregisterOnDismiss()) {
                        alert.OnDismiss();
                        Logger.Normal(this, "Unregistering the userAlert " + alert.GetHashCode());
                        ctx.GetAlertManager().Unregister(alert);
                    } else {
                        Logger.Normal(this, "Disabling the userAlert " + alert.GetHashCode());
                        alert.IsValid(false);
                    }
                } else if(alert.IsValid()) {
					validAlertsRemaining++;
				}
            }
            WritePermanentRedirect(ctx, L10n("disabledAlert"), (validAlertsRemaining > 0 ? "/alerts/" : "/"));
            return;
        } else if (request.IsPartSet("key") && request.IsPartSet("filename")) {
        	if(!ctx.CheckFormPassword(request)) return;
        	// FIXME do we still use this? where?
        	// FIXME If we support it from freesites we need a confirmation page with the formPassword.
            FreenetURI key = new FreenetURI(request.GetPartAsStringFailsafe("key", short.MaxValue));
            string type = request.GetPartAsStringFailsafe("content-type", 128);
            if (type == null) {
                type = "text/plain";
            }
            ClientMetadata contentType = new ClientMetadata(type);

            IRandomAccessBucket bucket = request.GetPart("filename");

            PageNode page = ctx.GetPageMaker().GetPageNode(L10n("insertedTitle"), ctx);
            HTMLNode contentNode = page.GetContentNode();
            HTMLNode content;
            string filenameHint = null;
            if (key.GetKeyType().JEquals("CHK")) {
                string[] metas = key.GetAllMetaStrings();
                if ((metas != null) && (metas.Length > 1)) {
                    filenameHint = metas[0];
                }
            }
            InsertBlock block = new InsertBlock(bucket, contentType, key);
            try {
                key = this.Insert(block, filenameHint, false);
                content = ctx.GetPageMaker().GetInfobox("infobox-success", L10n("insertSucceededTitle"), contentNode, "successful-insert", false);
                string u = key.ToString();
                NodeL10n.GetBase().AddL10nSubstitution(content, "WelcomeToadlet.keyInsertedSuccessfullyWithKeyAndName",
                        new string[]{"link", "name"},
                        new HTMLNode[] { HTMLNode.Link("/"+u), HTMLNode.Text(u) });
            } catch (InsertException e) {
            	content = ctx.GetPageMaker().GetInfobox("infobox-error", L10n("insertFailedTitle"), contentNode, "failed-insert", false);
                content.AddChild("#", L10n("insertFailedWithMessage", "message", e.Message));
                content.AddChild("br");
                if (e.uri != null) {
                    content.AddChild("#", L10n("uriWouldHaveBeen", "uri", e.uri.ToString()));
                }
                InsertExceptionMode mode = e.GetMode();
                if ((mode == InsertExceptionMode.FATAL_ERRORS_IN_BLOCKS) || (mode == InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS)) {
                    content.AddChild("br"); /* TODO */
                    content.AddChild("#", L10n("splitfileErrorLabel"));
                    content.AddChild("pre", e.errorCodes.ToVerboseString());
                }
            }

            content.AddChild("br");
            AddHomepageLink(content);

            WriteHTMLReply(ctx, 200, "OK", page.Generate());
            request.FreeParts();
            bucket.Free();
            return;
        } else if (request.IsPartSet("key")) {
            if(!ctx.CheckFormPassword(request)) return;
            string key;
            try {
              key = URLDecoder.Decode(new FreenetURI(request.GetPartAsStringFailsafe("key", short.MaxValue)).ToURI("/").ToString(), false);
            } catch (Exception e) {
              SendErrorPage(ctx, L10n("invalidURI"), L10n("invalidURILong"), e);
              return;
            }
            WriteTemporaryRedirect(ctx, "OK", key);
            return;
        } else if (request.IsPartSet("exit")) {
        	PageNode page = ctx.GetPageMaker().GetPageNode(L10n("shutdownConfirmTitle"), ctx);
            HTMLNode contentNode = page.GetContentNode();
            HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-query", L10n("shutdownConfirmTitle"), contentNode, "shutdown-confirm", true);
            content.AddChild("p").AddChild("#", L10n("shutdownConfirm"));
            HTMLNode shutdownForm = ctx.AddFormChild(content.AddChild("p"), "/", "confirmShutdownForm");
            shutdownForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel")});
            shutdownForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "shutdownconfirm", L10n("shutdown")});
            WriteHTMLReply(ctx, 200, "OK", page.Generate());
            return;
        } else if (request.IsPartSet("shutdownconfirm")) {
        	if(!ctx.CheckFormPassword(request)) return;
            MultiValueTable<string, string> headers = MultiValueTable.From(
                "Location",
                "/?terminated&formPassword=" + ctx.GetFormPassword()
            );
            ctx.SendReplyHeaders(302, "Found", headers, null, 0);
            node.GetTicker().QueueTimedJob(new Runnable(() => {
                            node.Exit("Shutdown from fproxy");
                        }), 1);
            return;
        } else if (request.IsPartSet("restart")) {
        	PageNode page = ctx.GetPageMaker().GetPageNode(L10n("restartConfirmTitle"), ctx);
            HTMLNode contentNode = page.GetContentNode();
            HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-query", L10n("restartConfirmTitle"), contentNode, "restart-confirm", true);
            content.AddChild("p").AddChild("#", L10n("restartConfirm"));
            HTMLNode restartForm = ctx.AddFormChild(content.AddChild("p"), "/", "confirmRestartForm");
            restartForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel")});
            restartForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "restartconfirm", L10n("restart")});
            WriteHTMLReply(ctx, 200, "OK", page.Generate());
            return;
        } else if (request.IsPartSet("restartconfirm")) {
        	if(!ctx.CheckFormPassword(request)) return;
            MultiValueTable<string, string> headers = MultiValueTable.From(
                "Location",
                "/?restarted&formPassword=" + ctx.GetFormPassword()
            );
            ctx.SendReplyHeaders(302, "Found", headers, null, 0);
            node.GetTicker().QueueTimedJob(new Runnable(() => {
                            node.GetNodeStarter().Restart();
                        }), 1);
            return;
        } else if(request.IsPartSet("dismiss-events")) {
        	if(!ctx.CheckFormPassword(request)) return;
        	string alertsToDump = request.GetPartAsStringFailsafe("events", int.MaxValue);
        	string[] alertAnchors = alertsToDump.JSplit(",");
        	HashSet<string> toDump = new HashSet<string>();
        	foreach (string alertAnchor in alertAnchors) toDump.JAdd(alertAnchor);
        	ctx.GetAlertManager().DumpEvents(toDump);
        	RedirectToRoot(ctx);
        } else if (request.IsPartSet("upgradeConnectionSpeed")) {
            if (!ctx.CheckFormPassword(request)) {
                return;
            }

            UpgradeConnectionSpeedUserAlert upgradeConnectionSpeedAlert = null;
            foreach (IUserAlert alert in node.GetClientCore().GetAlerts().GetAlerts()) {
                if (alert is UpgradeConnectionSpeedUserAlert) {
                    upgradeConnectionSpeedAlert = (UpgradeConnectionSpeedUserAlert) alert;
                    break;
                }
            }

            string errorMessage = null;
            try {
                int outputBandwidthLimit = Fields.ParseInt(request.GetPartAsStringFailsafe("outputBandwidthLimit", sbyte.MaxValue));
                BandwidthManager.CheckOutputBandwidthLimit(outputBandwidthLimit);
            } catch (FormatException e) {
                errorMessage = NodeL10n.GetBase().GetString("UpgradeConnectionSpeedUserAlert.InvalidValue", "type", "upload");
            } catch (InvalidConfigValueException e) {
                errorMessage = e.Message;
            }
            try {
                int inputBandwidthLimit = Fields.ParseInt(request.GetPartAsStringFailsafe("inputBandwidthLimit", sbyte.MaxValue));
                BandwidthManager.CheckInputBandwidthLimit(inputBandwidthLimit);
            } catch (FormatException e) {
                if (errorMessage == null) {
                    errorMessage = NodeL10n.GetBase().GetString("UpgradeConnectionSpeedUserAlert.InvalidValue", "type", "download");
                } else {
                    errorMessage += " " + NodeL10n.GetBase().GetString("UpgradeConnectionSpeedUserAlert.InvalidValue", "type", "download");
                }
            } catch (InvalidConfigValueException e) {
                if (errorMessage == null) {
                    errorMessage = e.Message;
                } else {
                    errorMessage += " " + e.Message;
                }
            }

            if (errorMessage == null) {
                try {
                    node.GetConfig().JGet("node").JSet("inputBandwidthLimit", request.GetPartAsStringFailsafe("inputBandwidthLimit", sbyte.MaxValue));
                    node.GetConfig().JGet("node").JSet("outputBandwidthLimit", request.GetPartAsStringFailsafe("outputBandwidthLimit", sbyte.MaxValue));

                    if (upgradeConnectionSpeedAlert != null) {
                        upgradeConnectionSpeedAlert.SetUpgraded(true);
                    }
                } catch (InvalidConfigValueException e) {
                    if (upgradeConnectionSpeedAlert != null) {
                        upgradeConnectionSpeedAlert.SetError(e.Message);
                    }
                } catch (NodeNeedRestartException ignored) {
                }
            } else {
                if (upgradeConnectionSpeedAlert != null) {
                    upgradeConnectionSpeedAlert.SetError(errorMessage);
                }
            }

            RedirectToRoot(ctx);
        } else {
            RedirectToRoot(ctx);
        }
    }

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if (ctx.IsAllowedFullAccess()) {

            if (request.IsParameterSet("latestlog")) {
                FileInfo logs = new FileInfo(node.GetConfig().JGet("logger").GetString("dirname") + JavaFile.separator + "freenet-latest.log");
                string text = ReadLogTail(logs, 100000);
                this.WriteTextReply(ctx, 200, "OK", text);
                return;
            } else if (request.IsParameterSet("terminated")) {
                if ((!request.IsParameterSet("formPassword")) || !request.GetParam("formPassword").JEquals(ctx.GetFormPassword())) {
                    RedirectToRoot(ctx);
                    return;
                }
                // Tell the user that the node is shutting down
                PageNode page = ctx.GetPageMaker().GetPageNode("Node Shutdown", ctx, new RenderParameters().RenderNavigationLinks(false));
                HTMLNode contentNode = page.GetContentNode();
                ctx.GetPageMaker().GetInfobox("infobox-information", L10n("shutdownDone"), contentNode, "shutdown-progressing", true).
                	AddChild("#", L10n("thanks"));

                WelcomeToadlet.MaybeDisplayWrapperLogfile(ctx, contentNode);

                this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
                return;
            } else if (request.IsParameterSet("restarted")) {
                if ((!request.IsParameterSet("formPassword")) || !request.GetParam("formPassword").JEquals(ctx.GetFormPassword())) {
                    RedirectToRoot(ctx);
                    return;
                }
                SendRestartingPage(ctx);
                return;
            } else if (!request.GetParam("newbookmark").JIsEmpty()) {
            	PageNode page = ctx.GetPageMaker().GetPageNode(L10n("confirmAddBookmarkTitle"), ctx);
                HTMLNode contentNode = page.GetContentNode();
                HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("#", L10n("confirmAddBookmarkSubTitle"), contentNode, "add-bookmark-confirm", true);
                HTMLNode addForm = ctx.AddFormChild(infoboxContent, "/bookmarkEditor/", "editBookmarkForm");
                addForm.AddChild("#", L10n("confirmAddBookmarkWithKey", "key", request.GetParam("newbookmark")));
                addForm.AddChild("br");
                string key = request.GetParam("newbookmark");
                addForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "key", key});
                if(request.IsParameterSet("hasAnActivelink")) {
                	addForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden","hasAnActivelink",request.GetParam("hasAnActivelink")});
                }
				addForm.AddChild("label", "for", "name", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.nameLabel") + ' ');
                addForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"text", "name", request.GetParam("desc")});
                addForm.AddChild("br");
                addForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "bookmark", "/"});
                addForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "action", "addItem"});
                addForm.AddChild("label", "for", "descB", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.descLabel") + ' ');
                addForm.AddChild("br");
                addForm.AddChild("textarea", new string[]{"id", "name", "row", "cols"}, new string[]{"descB", "descB", "3", "70"});
                if(node.GetDarknetConnections().Length > 0) {
                	addForm.AddChild("br");
                	addForm.AddChild("br");
                	if (node.IsFProxyJavascriptEnabled()) {
                		addForm.AddChild("script", new string[] {"type", "src"}, new string[] {"text/javascript",  "/static/js/checkall.js"});
                	}
                	
                	HTMLNode peerTable = addForm.AddChild("table", "class", "darknet_connections");
                	if (node.IsFProxyJavascriptEnabled()) {
                		HTMLNode headerRow = peerTable.AddChild("tr");
                		headerRow.AddChild("th").AddChild("input", new string[] { "type", "onclick" }, new string[] { "checkbox", "checkAll(this, 'darknet_connections')" });
                		headerRow.AddChild("th", NodeL10n.GetBase().GetString("QueueToadlet.recommendToFriends"));
                	} else {
                		peerTable.AddChild("tr").AddChild("th", "colspan", "2", NodeL10n.GetBase().GetString("QueueToadlet.recommendToFriends"));
                	}
                	foreach (DarknetPeerNode peer in node.GetDarknetConnections()) {
                		HTMLNode peerRow = peerTable.AddChild("tr", "class", "darknet_connections_normal");
                		peerRow.AddChild("td", "class", "peer-marker").AddChild("input", new string[] { "type", "name" }, new string[] { "checkbox", "node_" + peer.GetHashCode() });
                		peerRow.AddChild("td", "class", "peer-name").AddChild("#", peer.GetName());
                	}

                	addForm.AddChild("label", "for", "descB", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.publicDescLabel") + ' '));
                	addForm.AddChild("br");
                	addForm.AddChild("textarea", new string[]{"id", "name", "row", "cols"}, new string[]{"descB", "publicDescB", "3", "70"}, "");
                }
                addForm.AddChild("br");

                addForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "addbookmark", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addBookmark")});

                this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
                return;
        } else if (uri.GetQuery() != null && uri.GetQuery().JStartsWith("_CHECKED_HTTP_=")) {
		//Redirect requests for escaped URLs using the old destination to ExternalLinkToadlet.
		base.WriteTemporaryRedirect(ctx, "Depreciated", Freenet.Clients.Http.ExternalLinkToadlet.PATH+'?'+uri.GetQuery());
		return;
        }
        }

        PageNode page_1 = ctx.GetPageMaker().GetPageNode(L10n("homepageFullTitle"), ctx);
        HTMLNode contentNode_1 = page_1.GetContentNode();

        string useragent = ctx.GetHeaders().GetFirst("user-agent");

        if (useragent != null) {
            useragent = useragent.JToLowerCase();
            if (useragent.JContains("msie") && !useragent.JContains("opera")) {
            	ctx.GetPageMaker().GetInfobox("infobox-alert", L10n("ieWarningTitle"), contentNode_1, "internet-explorer-used", true).
                	AddChild("#", L10n("ieWarning"));
            }
        }

        // Alerts
        if (ctx.IsAllowedFullAccess()) {
			contentNode_1.AddChild(ctx.GetAlertManager().CreateSummary());
        }
		
        if (node.GetConfig().JGet("fproxy").GetBoolean("fetchKeyBoxAboveBookmarks")) {
            this.PutFetchKeyBox(ctx, contentNode_1);
        }
        
        // Bookmarks
        HTMLNode bookmarkBox = contentNode_1.AddChild("div", "class", "infobox infobox-normal bookmarks-box");
        HTMLNode bookmarkBoxHeader = bookmarkBox.AddChild("div", "class", "infobox-header");
        bookmarkBoxHeader.AddChild("a", new string[]{"class", "title"}, new string[]{"bookmarks-header-text", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.myBookmarksExplanation")}, NodeL10n.GetBase().GetString("BookmarkEditorToadlet.myBookmarksTitle"));
        if (ctx.IsAllowedFullAccess()) {
            bookmarkBoxHeader.AddChild("span", "class", "edit-bracket", "[");
            bookmarkBoxHeader.AddChild("span", "id", "bookmarkedit").AddChild("a", new string[]{"href", "class"}, new string[]{"/bookmarkEditor/", "interfacelink"}, NodeL10n.GetBase().GetString("BookmarkEditorToadlet.edit"));
            bookmarkBoxHeader.AddChild("span", "class", "edit-bracket", "]");
        }

        HTMLNode bookmarkBoxContent = bookmarkBox.AddChild("div", "class", "infobox-content");
        
        
        HTMLNode bookmarksList = bookmarkBoxContent.AddChild("ul", "id", BOOKMARKS_ANCHOR);
		if (ctx.IsAllowedFullAccess() || !ctx.GetContainer().PublicGatewayMode()) {
			AddCategoryToList(BookmarkManager.MAIN_CATEGORY, bookmarksList, (!container.EnableActivelinks()) || (useragent != null && useragent.JContains("khtml") && !useragent.JContains("chrome")), ctx);
		}
		else {
			AddCategoryToList(BookmarkManager.DEFAULT_CATEGORY, bookmarksList, (!container.EnableActivelinks()) || (useragent != null && useragent.JContains("khtml") && !useragent.JContains("chrome")), ctx);
		}

        // Search Box
        if (ShowSearchBox()) {
            AddSearchBox(contentNode_1);
        }

        // Fetch key box if the theme wants it below the bookmarks.
        if (!node.GetConfig().JGet("fproxy").GetBoolean("fetchKeyBoxAboveBookmarks")) {
            this.PutFetchKeyBox(ctx, contentNode_1);
        }

        // Version info and Quit Form
        HTMLNode versionContent = ctx.GetPageMaker().GetInfobox("infobox-information", L10n("versionHeader"), contentNode_1, "freenet-version", true);
        versionContent.AddChild("span", "class", "freenet-full-version",
                NodeL10n.GetBase().GetString("WelcomeToadlet.version", new string[]{"fullVersion", "build", "rev"},
                new string[]{Version.PublicVersion(), JavaString.ValueOf(Version.BuildNumber()), Version.CvsRevision()}));
        versionContent.AddChild("br");
        versionContent.AddChild("span", "class", "freenet-ext-version",
        		NodeL10n.GetBase().GetString("WelcomeToadlet.extVersion", new string[]{"build", "rev"},
        				new string[]{JavaString.ValueOf(NodeStarter.extBuildNumber), NodeStarter.extRevisionNumber}));
        versionContent.AddChild("br");
        if (ctx.IsAllowedFullAccess()) {
        	HTMLNode shutdownForm = ctx.AddFormChild(versionContent, ".", "shutdownForm");
            shutdownForm.AddChild("input", new string[]{"type", "name"}, new string[]{"hidden", "exit"});
            
            shutdownForm.AddChild("input", new string[]{"type", "value"}, new string[]{"submit", L10n("shutdownNode")});
            if (node.IsUsingWrapper()) {
                HTMLNode restartForm = ctx.AddFormChild(versionContent, ".", "restartForm");
                restartForm.AddChild("input", new string[]{"type", "name"}, new string[]{"hidden", "restart"});
                restartForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "restart2", L10n("restartNode")});
                // add autostart info for Linux (where there’s no tray *and* there is a defined way for autostart).
                if (FileUtil.detectedOS == FileUtil.OperatingSystem.Linux) {
                    restartForm.AddChild("p", L10n("disableAutostartLinuxInfo"));
                }
            }
        }

        this.WriteHTMLReply(ctx, 200, "OK", page_1.Generate());
    }

	private void PutFetchKeyBox(IToadletContext ctx, HTMLNode contentNode) {
		// Fetch-a-key box
		HTMLNode fetchKeyContent = ctx.GetPageMaker().GetInfobox("infobox-normal", L10n("fetchKeyLabel"), contentNode, "fetch-key", true);
		fetchKeyContent.AddAttribute("id", "keyfetchbox");
                HTMLNode fetchKeyForm = fetchKeyContent.AddChild("form", new string[]{ "method" }, new string[]{ "POST" }).AddChild("div");
                fetchKeyForm.AddChild("span", "class", "fetch-key-label", L10n("keyRequestLabel") + ' ');
                fetchKeyForm.AddChild("input", new string[]{ "type", "size", "name" }, new string[]{ "text", "80", "key" });
                fetchKeyForm.AddChild("input", new string[]{ "type", "name", "value" }, new string[]{ "hidden", "formPassword", ctx.GetFormPassword() });
                fetchKeyForm.AddChild("input", new string[]{ "type", "value" }, new string[]{ "submit", L10n("fetch") });
	}

    private void SendRestartingPage(IToadletContext ctx) {
        WriteHTMLReply(ctx, 200, "OK", SendRestartingPageInner(ctx).Generate());
	}
    
    internal static HTMLNode SendRestartingPageInner(IToadletContext ctx) {
        // Tell the user that the node is restarting
        PageNode page = ctx.GetPageMaker().GetPageNode("Node Restart", ctx, new RenderParameters().RenderNavigationLinks(false));
        HTMLNode pageNode = page.GetOuterNode();
        HTMLNode headNode = page.GetHeadNode();
        headNode.AddChild("meta", new string[]{"http-equiv", "content"}, new string[]{"refresh", "20; url="});
        HTMLNode contentNode = page.GetContentNode();
        ctx.GetPageMaker().GetInfobox("infobox-information", L10n("restartingTitle"), contentNode, "shutdown-progressing", true).
        	AddChild("#", L10n("restarting"));
        Logger.Normal(typeof(WelcomeToadlet), "Node is restarting");
        return pageNode;
    }

    private static string L10n(string key) {
        return NodeL10n.GetBase().GetString("WelcomeToadlet." + key);
    }

    private static string L10n(string key, string pattern, string value) {
        return NodeL10n.GetBase().GetString("WelcomeToadlet." + key, new string[]{pattern}, new string[]{value});
    }

    public static void MaybeDisplayWrapperLogfile(IToadletContext ctx, HTMLNode contentNode) {
        FileInfo logs = new FileInfo("wrapper.log");
        long logSize = logs.Length;
        if(logs.JExists() && logs.IsFile() && logs.CanRead() && (logSize > 0)) {
            HTMLNode logInfoboxContent = ctx.GetPageMaker().GetInfobox("infobox-info", "Current status", contentNode, "start-progress", true);
            LineReadingInputStream logreader = null;
            try {
                logreader = FileUtil.GetLogTailReader(logs, 2000);
            	string line;
            	while ((line = logreader.ReadLine(100000, 200, true)) != null) {
            	    logInfoboxContent.AddChild("#", line);
            	    logInfoboxContent.AddChild("br");
            	}
            } catch(IOException e) {}
            finally {
                Closer.Close(logreader);
            }
        }
    }

    /**
     * Reads and returns the content of <code>logfile</code>. At most <code>byteLimit</code>
     * bytes will be read. If <code>byteLimit</code> is less than the size of <code>logfile</code>,
     * the first part of the file will be skipped. If this leaves a partial line at the beginning
     * of the content to return, that partial line will also be skipped.
     * @param logfile The file to read
     * @param byteLimit The maximum number of bytes to read
     * @return The trailing portion of the file
     * @throws IOException if an I/O error occurs
     */
    private static string ReadLogTail(FileInfo logfile, long byteLimit) {
        LineReadingInputStream stream = null;
        try {
            stream = FileUtil.GetLogTailReader(logfile, byteLimit);
            return FileUtil.ReadUTF(stream).ToString();
        } finally {
            Closer.Close(stream);
        }
    }

	public const string PATH = "/";

	public override string Path() {
		// So it matches "Browse Freenet" on the menu
		return PATH;
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }


            public override void ShouldUpdate() {
            }
        
	}
}
