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
using OfficialPluginDescription = Freenet.Pluginmanager.OfficialPlugins.OfficialPluginDescription;
using PluginProgress = Freenet.Pluginmanager.PluginManager.PluginProgress;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class PproxyToadlet : Toadlet {
	private const int MAX_PLUGIN_NAME_LENGTH = 1024;
	/** Maximum time to wait for a threaded plugin to exit */
	private static readonly long MAX_THREADED_UNLOAD_WAIT_TIME = ((long)(60) * 1000);
	private readonly Freenet.Node.Node node;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PproxyToadlet));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public PproxyToadlet(IHighLevelSimpleClient client, Freenet.Node.Node node) : base(client) {
		this.node = node;
	}
	
	public override bool AllowPOSTWithoutPassword() {
		return true;
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	{

		MultiValueTable<string, string> headers = new MultiValueTable<string, string>();

        if(!ctx.CheckFullAccess(this))
            return;

		string path=request.GetPath();

		// remove leading / and plugins/ from path
		if(path.JStartsWith("/")) path = path.JSubstring(1);
		if(path.JStartsWith("plugins/")) path = path.JSubstring("plugins/".Length);

		if(logMINOR) Logger.Minor(this, "Pproxy received POST on "+path);

		PluginManager pm = node.GetPluginManager();

		if(!path.JIsEmpty())
		{
			// Plugins handle their own formPassword checking.
			try
			{
				string plugin = null;
				// split path into plugin class name and 'daa' path for plugin
				int to = path.JIndexOf('/');
				if(to == -1)
				{
					plugin = path;
				}
				else
				{
					plugin = path.JSubstring(0, to);
				}

				WriteHTMLReply(ctx, 200, "OK", pm.HandleHTTPPost(plugin, request));
			}
			catch (RedirectPluginHTTPException e) {
				WriteTemporaryRedirect(ctx, e.message, e.newLocation);
			}
			catch (NotFoundPluginHTTPException e) {
				SendErrorPage(ctx, NotFoundPluginHTTPException.code, e.message, e.location);
			}
			catch (AccessDeniedPluginHTTPException e) {
				SendErrorPage(ctx, AccessDeniedPluginHTTPException.code, e.message, e.location);
			}
			catch (DownloadPluginHTTPException e) {
				// FIXME: maybe it ought to be defined like sendErrorPage : in toadlets

				MultiValueTable<string, string> head = MultiValueTable.From(
					"Content-Disposition",
					"attachment; filename=\"" + e.filename + '"'
				);
				ctx.SendReplyHeaders(DownloadPluginHTTPException.CODE, "Found", head, e.mimeType, e.data.Length);
				ctx.WriteData(e.data);
			}
			catch(PluginHTTPException e)
			{
				SendErrorPage(ctx, PluginHTTPException.code, e.message, e.location);
			}
			catch(Exception t)
			{
				WriteInternalError(t, ctx);
			}
		}
		else
		{
			if(!ctx.CheckFormPassword(request)) return;
			
			PageMaker pageMaker = ctx.GetPageMaker();
			
			if (request.IsPartSet("submit-official")) {
				string pluginName = request.GetPartAsStringFailsafe("plugin-name", 40);

				node.GetExecutor().Execute(new Runnable(() => {
						pm.StartPluginOfficial(pluginName, true);
					}));
				
				headers.JPut("Location", ".");
				ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				return;
			}
			if (request.IsPartSet("submit-other")) {
				string pluginName = request.GetPartAsStringFailsafe("plugin-url", 200);
				bool fileonly = "on".JEqualsIgnoreCase(request.GetPartAsStringFailsafe("fileonly", 20));
				
				node.GetExecutor().Execute(new Runnable(() => {
						if (fileonly) 
							pm.StartPluginFile(pluginName, true);
						else
							pm.StartPluginURL(pluginName, true);
					}));

				headers.JPut("Location", ".");
				ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				return;
			}
			if (request.IsPartSet("submit-freenet")) {
				string pluginName = request.GetPartAsStringFailsafe("plugin-uri", 300);
				
				node.GetExecutor().Execute(new Runnable(() => {
						pm.StartPluginFreenet(pluginName, true);
					}));

				headers.JPut("Location", ".");
				ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				return;
			}
			if (request.IsPartSet("cancel")){
				headers.JPut("Location", "/plugins/");
				ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				return;
			}
			if (!request.GetPartAsStringFailsafe("unloadconfirm", MAX_PLUGIN_NAME_LENGTH).JIsEmpty()) {
				string pluginThreadName = request.GetPartAsStringFailsafe("unloadconfirm", MAX_PLUGIN_NAME_LENGTH);
				string pluginSpecification = GetPluginSpecification(pm, pluginThreadName);
				pm.KillPlugin(pluginThreadName, MAX_THREADED_UNLOAD_WAIT_TIME, false);
				if (request.IsPartSet("purge")) {
					pm.RemoveCachedCopy(pluginSpecification);
				}
				PageNode page = pageMaker.GetPageNode(L10n("plugins"), ctx);
				HTMLNode contentNode = page.GetContentNode();
				HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-success");
				infobox.AddChild("div", "class", "infobox-header", L10n("pluginUnloaded"));
				HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				infoboxContent.AddChild("#", L10n("pluginUnloadedWithName", "name", pluginThreadName));
				infoboxContent.AddChild("br");
                                infoboxContent.AddChild("#", L10n("pluginFilesWarning"));
                                infoboxContent.AddChild("br");
                                infoboxContent.AddChild("br");
				infoboxContent.AddChild("a", "href", "/plugins/", L10n("returnToPluginPage"));
				WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			}if (!request.GetPartAsStringFailsafe("unload", MAX_PLUGIN_NAME_LENGTH).JIsEmpty()) {
				PageNode page = pageMaker.GetPageNode(L10n("plugins"), ctx);
				HTMLNode contentNode = page.GetContentNode();
				HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-query");
				infobox.AddChild("div", "class", "infobox-header", L10n("unloadPluginTitle"));
				HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
				infoboxContent.AddChild("#", L10n("unloadPluginWithName", "name", request.GetPartAsStringFailsafe("unload", MAX_PLUGIN_NAME_LENGTH)));
				HTMLNode unloadForm = 
					ctx.AddFormChild(infoboxContent, "/plugins/", "unloadPluginConfirmForm");
				unloadForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "unloadconfirm", request.GetPartAsStringFailsafe("unload", MAX_PLUGIN_NAME_LENGTH) });
				HTMLNode tempNode = unloadForm.AddChild("p");
				tempNode.AddChild("input", new string[] { "type", "name" }, new string[] { "checkbox", "purge" });
				tempNode.AddChild("#", L10n("unloadPurge"));
				tempNode = unloadForm.AddChild("p");
				tempNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "confirm", L10n("unload") });
				tempNode.AddChild("#", " ");
				tempNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel") });
				WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			} else if (!request.GetPartAsStringFailsafe("reload", MAX_PLUGIN_NAME_LENGTH).JIsEmpty()) {
				PageNode page = pageMaker.GetPageNode(L10n("plugins"), ctx);
				HTMLNode contentNode = page.GetContentNode();
				HTMLNode reloadContent = pageMaker.GetInfobox("infobox infobox-query", L10n("reloadPluginTitle"), contentNode, "plugin-reload", true);
				reloadContent.AddChild("p", L10n("reloadExplanation"));
				reloadContent.AddChild("p", L10n("reloadWarning"));
				HTMLNode reloadForm = ctx.AddFormChild(reloadContent, "/plugins/", "reloadPluginConfirmForm");
				string pluginIdentifier = request.GetPartAsStringFailsafe("reload", MAX_PLUGIN_NAME_LENGTH);
				reloadForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "reloadconfirm", pluginIdentifier });
				if (!PluginWasLoadedFromLocalDisk(pm, pluginIdentifier)) {
					HTMLNode tempNode = reloadForm.AddChild("p");
					tempNode.AddChild("input", new string[] { "type", "name" }, new string[] { "checkbox", "purge" });
					tempNode.AddChild("#", L10n("reloadPurgeWarning"));
				}
				HTMLNode tempNode_1 = reloadForm.AddChild("p");
				tempNode_1.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "confirm", L10n("reload") });
				tempNode_1.AddChild("#", " ");
				tempNode_1.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel") });
				
				WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			} else if (!request.GetPartAsStringFailsafe("update", MAX_PLUGIN_NAME_LENGTH).JIsEmpty()) {
				// Deploy the plugin update
				string pluginFilename = request.GetPartAsStringFailsafe("update", MAX_PLUGIN_NAME_LENGTH);

				if (!pm.IsPluginLoaded(pluginFilename)) {
					SendErrorPage(ctx, 404, L10n("pluginNotFoundUpdatingTitle"), 
							L10n("pluginNotFoundUpdating", "name", pluginFilename));
				} else {
					node.GetNodeUpdater().DeployPluginWhenReady(pluginFilename);

					headers.JPut("Location", ".");
					ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				}
				return;
				
			}else if (!request.GetPartAsStringFailsafe("reloadconfirm", MAX_PLUGIN_NAME_LENGTH).JIsEmpty()) {
				bool purge = request.IsPartSet("purge");
				string pluginThreadName = request.GetPartAsStringFailsafe("reloadconfirm", MAX_PLUGIN_NAME_LENGTH);
				string fn = GetPluginSpecification(pm, pluginThreadName);

				if (fn == null) {
					SendErrorPage(ctx, 404, L10n("pluginNotFoundReloadTitle"), 
							L10n("pluginNotFoundReload"));
				} else {
					pm.KillPlugin(pluginThreadName, MAX_THREADED_UNLOAD_WAIT_TIME, true);
					if (purge) {
						pm.RemoveCachedCopy(fn);
					}
					node.GetExecutor().Execute(new Runnable(() => {
							// FIXME
							pm.StartPluginAuto(fn, true);
						}));

					headers.JPut("Location", ".");
					ctx.SendReplyHeaders(302, "Found", headers, null, 0);
				}
				return;
			}else {
				// Ignore
				headers.JPut("Location", ".");
				ctx.SendReplyHeaders(302, "Found", headers, null, 0);
			}

		}

	}

	private bool PluginWasLoadedFromLocalDisk(PluginManager pluginManager, string pluginIdentifier) {
		foreach (PluginInfoWrapper pluginInfoWrapper in pluginManager.GetPlugins()) {
			if (pluginInfoWrapper.GetThreadName().JEquals(pluginIdentifier)) {
				FileInfo pluginFile = new FileInfo(pluginInfoWrapper.GetFilename());
				if (pluginFile.JExists() && pluginFile.IsFile()) {
					return true;
				}
			}
		}
		return false;
	}

	/**
	 * Searches all plugins for the plugin with the given thread name and
	 * returns the plugin specification used to load the plugin.
	 * 
	 * @param pluginManager
	 *            The plugin manager
	 * @param pluginThreadName
	 *            The thread name of the plugin
	 * @return The plugin specification of the plugin, or <code>null</code> if
	 *         no plugin was found
	 */
	private string GetPluginSpecification(PluginManager pluginManager, string pluginThreadName) {
		foreach (PluginInfoWrapper pi in pluginManager.GetPlugins()) {
			if (pi.GetThreadName().JEquals(pluginThreadName)) {
				return pi.GetFilename();
			}
		}
		return null;
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("PproxyToadlet."+key, new string[] { pattern }, new string[] { value });
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("PproxyToadlet."+key);
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	{

		//String basepath = "/plugins/";
		string path = request.GetPath();

		// remove leading / and plugins/ from path
		if(path.JStartsWith("/")) path = path.JSubstring(1);
		if(path.JStartsWith("plugins/")) path = path.JSubstring("plugins/".Length);

		PluginManager pm = node.GetPluginManager();

		if(logMINOR)
			Logger.Minor(this, "Pproxy fetching "+path);
		try {
			if (path.JIsEmpty()) {
		        if(!ctx.CheckFullAccess(this))
		            return;

				IRemovableIterator<PluginProgress> loadingPlugins = pm.GetStartingPlugins().Iterator();

				PageNode page = ctx.GetPageMaker().GetPageNode(L10n("plugins"), ctx);
				bool advancedModeEnabled = ctx.IsAdvancedModeEnabled();
				if (loadingPlugins.HasNext()) {
					/* okay, add a refresh. */
					page.GetHeadNode().AddChild("meta", new string[] { "http-equiv", "content" }, new string[] { "refresh", "10; url=" });
				}
				HTMLNode contentNode = page.GetContentNode();

				contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

				/* find which plugins have already been loaded. */
				IList<OfficialPluginDescription> availablePlugins = pm.FindAvailablePlugins();
				foreach (PluginInfoWrapper pluginInfoWrapper in pm.GetPlugins()) {
					string pluginName = pluginInfoWrapper.GetPluginClassName();
					string shortPluginName = pluginName.JSubstring(pluginName.JLastIndexOf('.') + 1);

					/* FIXME: Workaround the "Freemail" plugin show duplicate problem
					 * The "Freemail" plugin is show on "Aviliable Plugin" even
					 * if it is loaded. However fixing the plugin itself may break
					 * running it as standalone application. */
					if (shortPluginName.JEquals("FreemailPlugin")) shortPluginName = "Freemail"; // DOH!

					availablePlugins.JRemove(pm.IsOfficialPlugin(shortPluginName));
				}
				while (loadingPlugins.HasNext()) {
					PluginProgress pluginProgress = loadingPlugins.Next();
					string pluginName = pluginProgress.GetName();
					availablePlugins.JRemove(pm.IsOfficialPlugin(pluginName));
				}

				/* sort available plugins into groups. */
				JavaTreeMap<string, IList<OfficialPluginDescription>> groupedAvailablePlugins = new JavaTreeMap<string, IList<OfficialPluginDescription>>();
				foreach (OfficialPluginDescription pluginDescription in availablePlugins) {
					if (!advancedModeEnabled && (pluginDescription.advanced || pluginDescription.experimental || pluginDescription.deprecated)) {
						continue;
					}
					string translatedGroup = L10n("pluginGroup." + pluginDescription.group);
					if (!groupedAvailablePlugins.ContainsKey(translatedGroup)) {
						groupedAvailablePlugins.JPut(translatedGroup, new List<OfficialPluginDescription>());
					}
					groupedAvailablePlugins.JGet(translatedGroup).JAdd(pluginDescription);
				}
				foreach (IList<OfficialPluginDescription> pluginDescriptions in groupedAvailablePlugins.Values) {
					JavaArrays.SortList(pluginDescriptions, new Comparator_Anon1(this));
				}

				ShowStartingPlugins(pm, contentNode);
				ShowPluginList(ctx, pm, contentNode, advancedModeEnabled);
				ShowOfficialPluginLoader(ctx, contentNode, groupedAvailablePlugins, pm, advancedModeEnabled);
				ShowUnofficialPluginLoader(ctx, contentNode);
				ShowFreenetPluginLoader(ctx, contentNode);

				WriteHTMLReply(ctx, 200, "OK", page.Generate());
			} else {
				// split path into plugin class name and 'data' path for plugin
				int to = path.JIndexOf('/');
				string plugin;
				if (to == -1) {
					plugin = path;
				} else {
					plugin = path.JSubstring(0, to);
				}

				// Plugin may need to know where it was accessed from, so it can e.g. produce relative URLs.
				//writeReply(ctx, 200, "text/html", "OK", mkPage("plugin", pm.handleHTTPGet(plugin, data)));
				WriteHTMLReply(ctx, 200, "OK", pm.HandleHTTPGet(plugin, request));				
			}

			//FetchResult result = fetch(key);
			//writeReply(ctx, 200, result.getMimeType(), "OK", result.asBucket());
		} catch (RedirectPluginHTTPException e) {
			WriteTemporaryRedirect(ctx, e.message, e.newLocation);
		} catch (NotFoundPluginHTTPException e) {
			SendErrorPage(ctx, NotFoundPluginHTTPException.code, e.message, e.location);
		} catch (AccessDeniedPluginHTTPException e) {
			SendErrorPage(ctx, AccessDeniedPluginHTTPException.code, e.message, e.location);
		} catch (DownloadPluginHTTPException e) {
			// FIXME: maybe it ought to be defined like sendErrorPage : in toadlets

			MultiValueTable<string, string> head = MultiValueTable.From(
				"Content-Disposition",
				"attachment; filename=\"" + e.filename + '"'
			);
			ctx.SendReplyHeaders(DownloadPluginHTTPException.CODE, "Found", head, e.mimeType, e.data.Length);
			ctx.WriteData(e.data);
		} catch(PluginHTTPException e) {
			SendErrorPage(ctx, PluginHTTPException.code, e.message, e.location);
		} catch (JavaSocketException e) {
			ctx.ForceDisconnect();
		} catch (Exception t) {
			ctx.ForceDisconnect();
			Logger.Error(this, "Caught: "+t, t);
			WriteInternalError(t, ctx);
		}
	}

	/**
	 * Shows a list of all currently loading plugins.
	 * 
	 * @param pluginManager
	 *            The plugin manager
	 * @param contentNode
	 *            The node to add content to
	 */
	private void ShowStartingPlugins(PluginManager pluginManager, HTMLNode contentNode) {
		ISet<PluginProgress> startingPlugins = pluginManager.GetStartingPlugins();
		if (!startingPlugins.JIsEmpty()) {
			HTMLNode startingPluginsBox = contentNode.AddChild("div", "class", "infobox infobox-normal");
			startingPluginsBox.AddChild("div", "class", "infobox-header", L10n("startingPluginsTitle"));
			HTMLNode startingPluginsContent = startingPluginsBox.AddChild("div", "class", "infobox-content");
			HTMLNode startingPluginsTable = startingPluginsContent.AddChild("table");
			HTMLNode startingPluginsHeader = startingPluginsTable.AddChild("tr");
			startingPluginsHeader.AddChild("th", L10n("startingPluginName"));
			startingPluginsHeader.AddChild("th", L10n("startingPluginStatus"));
			startingPluginsHeader.AddChild("th", L10n("startingPluginTime"));
			IRemovableIterator<PluginProgress> startingPluginsIterator = startingPlugins.Iterator();
			while (startingPluginsIterator.HasNext()) {
				PluginProgress pluginProgress = startingPluginsIterator.Next();
				HTMLNode startingPluginsRow = startingPluginsTable.AddChild("tr");
				startingPluginsRow.AddChild("td", pluginProgress.GetLocalisedPluginName());
				startingPluginsRow.AddChild(pluginProgress.ToLocalisedHTML());
				startingPluginsRow.AddChild("td", "aligh", "right", TimeUtil.FormatTime(pluginProgress.GetTime()));
			}
		}
	}

	private void ShowPluginList(IToadletContext ctx, PluginManager pm, HTMLNode contentNode, bool advancedMode) {
		HTMLNode infobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		infobox.AddChild("div", "class", "infobox-header", NodeL10n.GetBase().GetString("PluginToadlet.pluginListTitle"));
		HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
		if (pm.GetPlugins().JIsEmpty()) {
			infoboxContent.AddChild("div", L10n("noPlugins"));
		} else {
			HTMLNode pluginTable = infoboxContent.AddChild("table", "class", "plugins");
			HTMLNode headerRow = pluginTable.AddChild("tr");
			headerRow.AddChild("th", L10n("pluginFilename"));
			if(advancedMode)
				headerRow.AddChild("th", L10n("classNameTitle"));
			headerRow.AddChild("th", L10n("versionTitle"));
			if(advancedMode) {
				headerRow.AddChild("th", L10n("internalIDTitle"));
				headerRow.AddChild("th", L10n("startedAtTitle"));
			}
			headerRow.AddChild("th");
			headerRow.AddChild("th");
			headerRow.AddChild("th");
			IRemovableIterator<PluginInfoWrapper> it = pm.GetPlugins().Iterator();
			while (it.HasNext()) {
				PluginInfoWrapper pi = it.Next();
				HTMLNode pluginRow = pluginTable.AddChild("tr");
				pluginRow.AddChild("td", pi.GetLocalisedPluginName());
				if(advancedMode)
					pluginRow.AddChild("td", pi.GetPluginClassName());
				long ver = pi.GetPluginLongVersion();
				if(ver != -1)
					pluginRow.AddChild("td", pi.GetPluginVersion()+" ("+ver+")");
				else
					pluginRow.AddChild("td", pi.GetPluginVersion());
				if(advancedMode) {
					pluginRow.AddChild("td", pi.GetThreadName());
					pluginRow.AddChild("td", new JavaDate(pi.GetStarted()).ToString());
				}
				if (pi.IsStopping()) {
					pluginRow.AddChild("td", L10n("pluginStopping"));
					/* add two empty cells. */
					pluginRow.AddChild("td");
					pluginRow.AddChild("td");
				} else {
					if (pi.IsPproxyPlugin()) {
						HTMLNode visitForm = pluginRow.AddChild("td").AddChild("form", new string[] { "method", "action", "target", "rel" }, new string[] { "get", pi.GetPluginClassName(), "_blank", "noreferrer noopener" });
						visitForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "formPassword", ctx.GetFormPassword() });
						visitForm.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", NodeL10n.GetBase().GetString("PluginToadlet.visit") });
					} else
						pluginRow.AddChild("td");
					HTMLNode unloadForm = ctx.AddFormChild(pluginRow.AddChild("td"), ".", "unloadPluginForm");
					unloadForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "unload", pi.GetThreadName() });
					unloadForm.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", L10n("unload") });
					HTMLNode reloadForm = ctx.AddFormChild(pluginRow.AddChild("td"), ".", "reloadPluginForm");
					reloadForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "reload", pi.GetThreadName() });
					reloadForm.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", L10n("reload") });
				}
			}
		}
	}
	
	private void ShowOfficialPluginLoader(IToadletContext toadletContext, HTMLNode contentNode, IDictionary<string, IList<OfficialPluginDescription>> availablePlugins, PluginManager pm, bool advancedModeEnabled) {
		/* box for "official" plugins. */
		HTMLNode addOfficialPluginBox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		addOfficialPluginBox.AddChild("div", "class", "infobox-header", L10n("loadOfficialPlugin"));
		HTMLNode addOfficialPluginContent = addOfficialPluginBox.AddChild("div", "class", "infobox-content");
		HTMLNode addOfficialForm = toadletContext.AddFormChild(addOfficialPluginContent, ".", "addOfficialPluginForm");
		
		HTMLNode p = addOfficialForm.AddChild("p");
		p.AddChild("#", L10n("loadOfficialPluginText"));
		
		foreach (KeyValuePair<string, IList<OfficialPluginDescription>> groupPlugins in availablePlugins) {
			IList<OfficialPluginDescription> notLoadedPlugins = groupPlugins.GetValue().Stream()
					.Filter(plugin => !pm.IsPluginLoaded(plugin.name))
					.Filter(plugin => !plugin.unsupported)
					.Collect(Collectors.ToList());
			if (notLoadedPlugins.JIsEmpty()) {
				continue;
			}
			AddPluginGroupForLoading(advancedModeEnabled, groupPlugins, addOfficialForm, notLoadedPlugins);
		}
		addOfficialForm.AddChild("p").AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "submit-official", L10n("Load") });
	}

	private void AddPluginGroupForLoading(bool advancedModeEnabled, KeyValuePair<string, IList<OfficialPluginDescription>> groupPlugins, HTMLNode addOfficialForm, IList<OfficialPluginDescription> notLoadedPlugins) {
		HTMLNode pluginGroupNode = addOfficialForm.AddChild("div", "class", "plugin-group");
		pluginGroupNode.AddChild("div", "class", "plugin-group-title", L10n("pluginGroupTitle", "pluginGroup", groupPlugins.GetKey()));
		foreach (OfficialPluginDescription pluginDescription in notLoadedPlugins) {
			HTMLNode pluginNode = pluginGroupNode.AddChild("div", "class", "plugin");
			HTMLNode option = pluginNode.AddChild("input",
					new string[] { "type", "name", "value", "id" },
					new string[] { "radio", "plugin-name", pluginDescription.name, "radioPlugin" + pluginDescription.name });
			option.AddChild("label",
					new string[] { "for" },
					new string[] { "radioPlugin" + pluginDescription.name }
			).AddChild("i", pluginDescription.GetLocalisedPluginName());
			if (pluginDescription.deprecated)
				option.AddChild("b", " (" + L10n("loadLabelDeprecated") + ")");
			if (pluginDescription.experimental)
				option.AddChild("b", " (" + L10n("loadLabelExperimental") + ")");
			if (advancedModeEnabled && pluginDescription.minimumVersion >= 0) {
				option.AddChild("#", " (" + L10n("pluginVersion") + " " + pluginDescription.recommendedVersion + ")");
			}
			option.AddChild("#", " - " + pluginDescription.GetLocalisedPluginDescription());
		}
	}

	private void ShowUnofficialPluginLoader(IToadletContext toadletContext, HTMLNode contentNode) {
		/* box for unofficial plugins. */
		HTMLNode addOtherPluginBox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		addOtherPluginBox.AddChild("div", "class", "infobox-header", L10n("loadOtherPlugin"));
		HTMLNode addOtherPluginContent = addOtherPluginBox.AddChild("div", "class", "infobox-content");
		HTMLNode addOtherForm = toadletContext.AddFormChild(addOtherPluginContent, ".", "addOtherPluginForm");
		addOtherForm.AddChild("div", L10n("loadOtherPluginText"));
		addOtherForm.AddChild("#", (L10n("loadOtherURLLabel") + ": "));
		addOtherForm.AddChild("input", new string[] { "type", "name", "size" }, new string[] { "text", "plugin-url", "80" });
		addOtherForm.AddChild("#", " ");
		addOtherForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "submit-other", L10n("Load") });
		addOtherForm.AddChild("br");
		addOtherForm.AddChild("input",
			new string[] { "type", "name", "checked", "id" },
			new string[] { "checkbox", "fileonly", "checked", "fileonly" });
		addOtherForm.AddChild("label",
			new string[] { "for" },
			new string[] { "fileonly" },
			" " + L10n("fileonly"));
	}
	
	private void ShowFreenetPluginLoader(IToadletContext toadletContext, HTMLNode contentNode) {
		/* box for freenet plugins. */
		HTMLNode addFreenetPluginBox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		addFreenetPluginBox.AddChild("div", "class", "infobox-header", L10n("loadFreenetPlugin"));
		HTMLNode addFreenetPluginContent = addFreenetPluginBox.AddChild("div", "class", "infobox-content");
		HTMLNode addFreenetForm = toadletContext.AddFormChild(addFreenetPluginContent, ".", "addFreenetPluginForm");
		addFreenetForm.AddChild("div", L10n("loadFreenetPluginText"));
		addFreenetForm.AddChild("#", (L10n("loadFreenetURLLabel") + ": "));
		addFreenetForm.AddChild("input", new string[] { "type", "name", "size" }, new string[] { "text", "plugin-uri", "80" });
		addFreenetForm.AddChild("#", " ");
		addFreenetForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "submit-freenet", L10n("Load") });
	}

	public override string Path() {
		return PATH;
	}
	
	public const string PATH = "/plugins/";


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Comparator_Anon1 : IComparer<OfficialPluginDescription> {
	internal PproxyToadlet outer;

		internal Comparator_Anon1(PproxyToadlet outer) : base() { this.outer = outer; }

						/**
						 * {@inheritDoc}
						 */
						public virtual int Compare(OfficialPluginDescription o1, OfficialPluginDescription o2) {
							return o1.name.JCompareTo(o2.name);
						}
					
	}
}
