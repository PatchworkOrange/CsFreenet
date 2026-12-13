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

namespace Freenet.Clients.Http;

/** Simple class to output standard heads and tail for web interface pages. 
*/
public partial class PageMaker {
	
	public partial class THEME : JavaEnum<THEME> {
	public static readonly THEME BOXED = new THEME(0, "BOXED", "boxed", "Boxed (Top menu)", "", false, false);
	public static readonly THEME BOXED_CLASSIC = new THEME(1, "BOXED_CLASSIC", "boxed-classic", "Boxed (Classic menu)", "", false, false);
	public static readonly THEME BOXED_DROPDOWN = new THEME(2, "BOXED_DROPDOWN", "boxed-dropdown", "Boxed (Dropdown menu)", "", false, false);
	public static readonly THEME BOXED_DYNAMIC = new THEME(3, "BOXED_DYNAMIC", "boxed-classic", "Boxed (Dynamic menu)", "", false, false);
	public static readonly THEME BOXED_STATIC = new THEME(4, "BOXED_STATIC", "boxed-static", "Boxed (Static menu)", "", false, false);
	public static readonly THEME CLEAN = new THEME(5, "CLEAN", "clean", "Clean", "Mr. Proper", false, false);
	public static readonly THEME CLEAN_CLASSIC = new THEME(6, "CLEAN_CLASSIC", "clean-classic", "Clean (Classic menu)", "Clean theme with a classic menu.", false, false);
	public static readonly THEME CLEAN_DROPDOWN = new THEME(7, "CLEAN_DROPDOWN", "clean-dropdown", "Clean (Dropdown menu)", "Clean theme with a dropdown menu.", false, false);
	public static readonly THEME CLEAN_STATIC = new THEME(8, "CLEAN_STATIC", "clean-static", "Clean (Static menu)", "Clean theme with a static menu.", false, false);
	public static readonly THEME CLEAN_TOP = new THEME(9, "CLEAN_TOP", "clean-top", "Clean (Top menu)", "Clean theme with a static top menu.", false, false);
	public static readonly THEME GRAYANDBLUE = new THEME(10, "GRAYANDBLUE", "grayandblue", "Gray And Blue (Classic menu)", "", false, false);
	public static readonly THEME GRAYANDBLUE_DYNAMIC = new THEME(11, "GRAYANDBLUE_DYNAMIC", "grayandblue-dynamic", "Gray And Blue (Dynamic menu)", "", false, false);
	public static readonly THEME GRAYANDBLUE_DROPDOWN = new THEME(12, "GRAYANDBLUE_DROPDOWN", "grayandblue-dropdown", "Gray And Blue (Dropdown menu)", "", false, false);
	public static readonly THEME GRAYANDBLUE_STATIC = new THEME(13, "GRAYANDBLUE_STATIC", "grayandblue-static", "Gray And Blue (Static menu)", "", false, false);
	public static readonly THEME GRAYANDBLUE_TOP = new THEME(14, "GRAYANDBLUE_TOP", "grayandblue-top", "Gray And Blue (Top menu)", "", false, false);
	public static readonly THEME SKY = new THEME(15, "SKY", "sky", "Sky (Top menu)", "", false, false);
	public static readonly THEME SKY_CLASSIC = new THEME(16, "SKY_CLASSIC", "sky-classic", "Sky (Classic menu)", "", false, false);
	public static readonly THEME SKY_DROPDOWN = new THEME(17, "SKY_DROPDOWN", "sky-dropdown", "Sky (Dropdown menu)", "", false, false);
	public static readonly THEME SKY_DYNAMIC = new THEME(18, "SKY_DYNAMIC", "sky-dynamic", "Sky (Dynamic menu)", "", false, false);
	public static readonly THEME SKY_STATIC = new THEME(19, "SKY_STATIC", "sky-static", "Sky (Static menu)", "", false, false);
	public static readonly THEME SKY_DARK_STATIC = new THEME(20, "SKY_DARK_STATIC", "sky-dark-static", "Sky Dark (Static menu)", "", false, false);
	public static readonly THEME MINIMALBLUE = new THEME(21, "MINIMALBLUE", "minimalblue", "Minimal Blue", "A minimalistic theme in blue", false, false);
	public static readonly THEME MINIMALISTIC = new THEME(22, "MINIMALISTIC", "minimalist", "Minimalistic", "A very minimalistic theme based on Google's designs", true, true);
	public static readonly THEME RABBIT_HOLE = new THEME(23, "RABBIT_HOLE", "rabbit-hole", "Into the Rabbit Hole", "Simple and clean theme", false, false);
	public static readonly THEME WINTERFACEY = new THEME(24, "WINTERFACEY", "winterfacey", "Winterfacey", "2016th-theme, based on Winterface (Bootstrap)", true, false);


		
		public static readonly string[] possibleValues = {
			BOXED.code,
			BOXED_CLASSIC.code,
			BOXED_DROPDOWN.code,
			BOXED_DYNAMIC.code,
			BOXED_STATIC.code,
			CLEAN.code,
			CLEAN_CLASSIC.code,
			CLEAN_DROPDOWN.code,
			CLEAN_STATIC.code,
			CLEAN_TOP.code,
			GRAYANDBLUE.code,
			GRAYANDBLUE_DYNAMIC.code,
			GRAYANDBLUE_DROPDOWN.code,
			GRAYANDBLUE_STATIC.code,
			GRAYANDBLUE_TOP.code,
			SKY.code,
			SKY_CLASSIC.code,
			SKY_DROPDOWN.code,
			SKY_DYNAMIC.code,
			SKY_STATIC.code,
			SKY_DARK_STATIC.code,
			MINIMALBLUE.code,
			MINIMALISTIC.code,
			RABBIT_HOLE.code,
			WINTERFACEY.code
		};
		
		public readonly string code;  // the internal name
		public readonly string name;  // the name in "human form"
		public readonly string description; // description
		/**
		 * If true, the activelinks will appear on the welcome page, whether
		 * the user has enabled them or not.
		 */
		public readonly bool forceActivelinks;
		/**
		 * If true, the "Fetch a key" infobox will appear above the bookmarks
		 * infobox on the welcome page.
		 */
		public readonly bool fetchKeyBoxAboveBookmarks;
		
		internal THEME(int __ordinal, string __name, string code, string name, string description) : this(__ordinal, __name, code, name, description, false, false) {
		}

		internal THEME(int __ordinal, string __name, string code, string name, string description, bool forceActivelinks, bool fetchKeyBoxAboveBookmarks) : base(__ordinal, __name) {
			this.code = code;
			this.name = name;
			this.description = description;
			this.forceActivelinks = forceActivelinks;
			this.fetchKeyBoxAboveBookmarks = fetchKeyBoxAboveBookmarks;
		}

		public static THEME ThemeFromName(string cssName) {
			foreach (THEME t in THEME.Values()) {
				if(t.code.JEqualsIgnoreCase(cssName) ||
				   t.name.JEqualsIgnoreCase(cssName))
				{
					return t;
				}
			}
			return GetDefault();
		}

		public static THEME GetDefault() {
			return THEME.WINTERFACEY;
		}
	}	
	
	public const int MODE_SIMPLE = 1;
	public const int MODE_ADVANCED = 2;

	/** Parameter for simple/advanced mode switch. */
	private const string MODE_SWITCH_PARAMETER = "fproxyAdvancedMode";

	private THEME theme;
	private string @override;
	private readonly Freenet.Node.Node node;
	
	private IList<SubMenu> menuList = new List<SubMenu>();
	private IDictionary<string, SubMenu> subMenus = new JavaHashMap<string, SubMenu>();
	
	public partial class SubMenu {
		
		/** Name of the submenu */
		internal readonly string navigationLinkText;
		/** Link if the user clicks on the submenu itself */
		internal readonly string defaultNavigationLink;
		/** Tooltip */
		internal readonly string defaultNavigationLinkTitle;
		
		internal readonly IFredPluginL10n plugin;
		
		internal readonly IList<string> navigationLinkTexts = new List<string>();
		internal readonly IList<string> navigationLinkTextsNonFull = new List<string>();
		internal readonly IDictionary<string, string> navigationLinkTitles = new JavaHashMap<string, string>();
		internal readonly IDictionary<string, string> navigationLinks = new JavaHashMap<string, string>();
		internal readonly IDictionary<string, ILinkEnabledCallback>  navigationLinkCallbacks = new JavaHashMap<string, ILinkEnabledCallback>();
		internal readonly IDictionary<string, IFredPluginL10n> navigationLinkL10n = new JavaHashMap<string, IFredPluginL10n>();
		
		public SubMenu(string link, string name, string title, IFredPluginL10n plugin) {
			this.navigationLinkText = name;
			this.defaultNavigationLink = link;
			this.defaultNavigationLinkTitle = title;
			this.plugin = plugin;
		}

		public virtual void AddNavigationLink(string path, string name, string title, bool fullOnly, ILinkEnabledCallback cb, IFredPluginL10n l10n) {
			navigationLinkTexts.JAdd(name);
			if(!fullOnly)
				navigationLinkTextsNonFull.JAdd(name);
			navigationLinkTitles.JPut(name, title);
			navigationLinks.JPut(name, path);
			if(cb != null)
				navigationLinkCallbacks.JPut(name, cb);
			if (l10n != null)
				navigationLinkL10n.JPut(name, l10n);
		}

		/** Remove a link from this sub-menu. */
		public virtual void RemoveNavigationLink(string name) {
			navigationLinkTexts.JRemove(name);
			navigationLinkTextsNonFull.JRemove(name);
			navigationLinkTitles.JRemove(name);
			navigationLinks.JRemove(name);
			navigationLinkL10n.JRemove(name); //Should this be here? If so, why not remove from navigationLinkCallbacks too
		}

	}
	
	protected internal PageMaker(THEME t, Freenet.Node.Node n) {
		SetTheme(t);
		this.node = n;
	}
	
	internal virtual void SetOverride(string pointTo) {
		this.@override = pointTo;
	}
	
	public virtual void SetTheme(THEME theme2) {
		if (theme2 == null) {
			this.theme = THEME.GetDefault();
		} else {
			URL themeurl = GetType().GetResource("staticfiles/themes/" + theme2.code + "/theme.css");
			if (themeurl == null)
				this.theme = THEME.GetDefault();
			else
				this.theme = theme2;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddNavigationCategory(string link, string name, string title, IFredPluginL10n plugin) {
		SubMenu menu = new SubMenu(link, name, title, plugin);
		subMenus.JPut(name, menu);
		menuList.JAdd(menu);
	}
	
	/**
	 * Add a navigation category to the menu at a given offset.
	 * @param menuOffset The position of the link in FProxy's menu. 0 = left.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddNavigationCategory(string link, string name, string title, IFredPluginL10n plugin, int menuOffset) {
		SubMenu menu = new SubMenu(link, name, title, plugin);
		subMenus.JPut(name, menu);
		menuList.JAdd(menuOffset, menu);
	}
	

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoveNavigationCategory(string name) {
		SubMenu menu = subMenus.JRemove(name);
		if (menu == null) {
			Logger.Error(this, "can't remove navigation category, name="+name);
			return;
		}	
		menuList.JRemove(menu);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddNavigationLink(string menutext, string path, string name, string title, bool fullOnly, ILinkEnabledCallback cb, IFredPluginL10n l10n) {
		SubMenu menu = subMenus.JGet(menutext);
		if(menu == null)
			throw new NullReferenceException("there is no menu named "+menutext);
		menu.AddNavigationLink(path, name, title, fullOnly, cb, l10n);
	}

	/** Remove a navigation link from a sub-menu. Applies globally, do not use this to customise 
	 * menus when sending one page! */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoveNavigationLink(string menutext, string name) {
		SubMenu menu = subMenus.JGet(menutext);
		// The menu may have already been removed.
		if(menu != null)
		    menu.RemoveNavigationLink(name);
	}
	
	public virtual HTMLNode CreateBackLink(IToadletContext toadletContext, string name) {
		string referer = toadletContext.GetHeaders().GetFirst("referer");
		if (referer != null) {
			return new HTMLNode("a", new string[] { "href", "title" }, new string[] { referer, name }, name);
		}
		return new HTMLNode("a", new string[] { "href", "title" }, new string[] { "javascript:back()", name }, name);
	}

	/**
	 * Generates an FProxy template page suitable for adding content to.
	 *
	 * @param title
	 *            Title of the page.
	 * @param ctx
	 *            ToadletContext to use to render the page.
	 * @return A template PageNode.
	 */
	public virtual PageNode GetPageNode(string title, IToadletContext ctx) {
		return GetPageNode(title, true, ctx);
	}

	/**
	 * Generates an FProxy template page with optional navigation bar suitable
	 * for adding content to.
	 *
	 * @param title
	 *            Title of the page.
	 * @param renderNavigationLinks
	 *            Whether to render navigation links.
	 * @param ctx
	 *            ToadletContext to use to render the page.
	 * @return A template PageNode.
	 * @deprecated Use
	 *             {@link #getPageNode(String, ToadletContext, RenderParameters)}
	 *             instead
	 */
	public virtual PageNode GetPageNode(string title, bool renderNavigationLinks, IToadletContext ctx) {
		return GetPageNode(title, renderNavigationLinks, true, ctx);
	}

	/**
	 * Generates an FProxy template page with optional navigation bar and status
	 * information suitable for adding content to.
	 *
	 * @param title
	 *            Title of the page.
	 * @param renderNavigationLinks
	 *            Whether to render navigation links.
	 * @param renderStatus
	 *            Whether to render the status display.
	 * @param ctx
	 *            ToadletContext to use to render the page.
	 * @return A template PageNode.
	 * @deprecated Use
	 *             {@link #getPageNode(String, ToadletContext, RenderParameters)}
	 *             instead
	 */
	public virtual PageNode GetPageNode(string title, bool renderNavigationLinks, bool renderStatus, IToadletContext ctx) {
		return GetPageNode(title, ctx, new RenderParameters().RenderNavigationLinks(renderNavigationLinks).RenderStatus(renderStatus).RenderModeSwitch(true));
	}

	/**
	 * Generates an FProxy template page suitable for adding content to.
	 *
	 * @param title
	 *            Title of the page.
	 * @param ctx
	 *            ToadletContext to use to render the page. Can be null, e.g. if the HTML is not 
	 *            being generated as part of a toadlet request, for example if it's using the old
	 *            FredPluginHTTP interface.
	 * @param renderParameters
	 *            Parameters for inclusion or omission of certain page elements
	 * @return A template PageNode.
	 */
	public virtual PageNode GetPageNode(string title, IToadletContext ctx, RenderParameters renderParameters) {
		bool fullAccess = ctx == null ? false : ctx.IsAllowedFullAccess();
		HTMLNode pageNode = new HTMLNode.HTMLDoctype("html", "-//W3C//DTD XHTML 1.1//EN");
		HTMLNode htmlNode = pageNode.AddChild("html", "xml:lang", NodeL10n.GetBase().GetSelectedLanguage().isoCode);
		HTMLNode headNode = htmlNode.AddChild("head");
		headNode.AddChild("meta", new string[] { "http-equiv", "content" }, new string[] { "Content-Type", "text/html; charset=utf-8" });
		headNode.AddChild("title", title + " - Freenet");
		//To make something only rendered when javascript is on, then add the jsonly class to it
		headNode.AddChild("noscript").AddChild("style"," .jsonly {display:none;}");
		if(@override != null)
			headNode.AddChild(GetOverrideContent());
		else 
			headNode.AddChild("link", new string[] { "rel", "href", "type", "title" }, new string[] { "stylesheet", "/static/themes/" + theme.code + "/theme.css", "text/css", theme.code });
		
		bool sendAllThemes =  ctx != null && ctx.GetContainer().SendAllThemes();
		
		if(sendAllThemes) {
			foreach (THEME t in THEME.Values()) {
				string themeName = t.code;
				headNode.AddChild("link", new string[] { "rel", "href", "type", "media", "title" }, new string[] { "alternate stylesheet", "/static/themes/" + themeName + "/theme.css", "text/css", "screen", themeName });
			}
		}

		if (ctx != null && ctx.GetContainer().IsFProxyJavascriptEnabled()) {
			URL themeJsUrl = GetType().GetResource("staticfiles/themes/" + theme.code + "/script.js");
			if (themeJsUrl != null) {
				headNode.AddChild("script",
						new string[]{"type", "language", "src"},
						new string[]{"text/javascript", "javascript", "/static/themes/" + theme.code + "/script.js"});
			}
		}

		bool webPushingEnabled = 
			ctx != null && ctx.GetContainer().IsFProxyJavascriptEnabled() && ctx.GetContainer().IsFProxyWebPushingEnabled();
		
		// Add the generated javascript, if it and pushing is enabled
		if (webPushingEnabled) headNode.AddChild("script", new string[] { "type", "language", "src" }, new string[] {
				"text/javascript", "javascript", "/static/freenetjs/freenetjs.nocache.js" });
		
		Toadlet t_1;
		if (ctx != null) {
			t_1 = ctx.ActiveToadlet();
			t_1 = t_1.ShowAsToadlet(ctx);
		} else
			t_1 = null;
		string activePath = "";
		if(t_1 != null) activePath = t_1.Path();
		HTMLNode bodyNode = htmlNode.AddChild("body",
		        new string[] { "class", "id" },
		        new string[] { "fproxy-page", FilterCSSIdentifier("page-"+activePath) });
		//Add a hidden input that has the request's id
		if(webPushingEnabled)
			bodyNode.AddChild("input",new string[]{"type","name","value","id"},new string[]{"hidden","requestId",ctx.GetUniqueId(),"requestId"});
		
		// Add the client-side localization only when pushing is enabled
		if (webPushingEnabled) {
			bodyNode.AddChild("script", new string[] { "type", "language" }, new string[] { "text/javascript", "javascript" }).AddChild("%", PushingTagReplacerCallback.GetClientSideLocalizationScript());
		}
		
		HTMLNode pageDiv = bodyNode.AddChild("div", "id", "page");
		HTMLNode topBarDiv = pageDiv.AddChild("div", "id", "topbar");

		if (renderParameters.IsRenderStatus() && fullAccess) {
			HTMLNode statusBarDiv = pageDiv.AddChild("div", "id", "statusbar-container").AddChild("div", "id", "statusbar");

			 if (node != null && node.GetClientCore() != null) {
				 HTMLNode alerts = ctx.GetAlertManager().CreateSummary(true);
				 if (alerts != null) {
					 statusBarDiv.AddChild(alerts).AddAttribute("id", "statusbar-alerts");
					 statusBarDiv.AddChild("div", "class", "separator", "\u00a0");
				 }
			 }


			statusBarDiv.AddChild("div", "id", "statusbar-language").AddChild("a", "href", "/config/node#l10n", NodeL10n.GetBase().GetSelectedLanguage().fullName);

			if (node.GetClientCore() != null && ctx != null && renderParameters.IsRenderModeSwitch()) {
				bool isAdvancedMode = ctx.IsAdvancedModeEnabled();
				string uri = ctx.GetUri().GetQuery();
				IDictionary<string, IList<string>> parameters = HTTPRequestImpl.ParseUriParameters(uri, true);
				IList<string> newModeSwitchValues = new List<string>();
				newModeSwitchValues.JAdd(JavaString.ValueOf(isAdvancedMode ? MODE_SIMPLE : MODE_ADVANCED));
				/* overwrite any previously existing parameter value. */
				parameters.JPut(MODE_SWITCH_PARAMETER, newModeSwitchValues);

				statusBarDiv.AddChild("div", "class", "separator", "\u00a0");
				HTMLNode switchMode = statusBarDiv.AddChild("div", "id", "statusbar-switchmode");
				switchMode.AddAttribute("class", isAdvancedMode ? "simple" : "advanced");
				switchMode.AddChild("a", "href", "?" + HTTPRequestImpl.CreateQueryString(parameters, false), isAdvancedMode ? NodeL10n.GetBase().GetString("StatusBar.switchToSimpleMode") : NodeL10n.GetBase().GetString("StatusBar.switchToAdvancedMode"));
			}

			if (node != null && node.GetClientCore() != null) {
				statusBarDiv.AddChild("div", "class", "separator", "\u00a0");
				HTMLNode secLevels = statusBarDiv.AddChild("div", "id", "statusbar-seclevels", NodeL10n.GetBase().GetString("SecurityLevels.statusBarPrefix"));

				HTMLNode network = secLevels.AddChild("a", "href", "/seclevels/", SecurityLevels.LocalisedName(node.GetSecurityLevels().GetNetworkThreatLevel()) + "\u00a0");
				network.AddAttribute("title", NodeL10n.GetBase().GetString("SecurityLevels.networkThreatLevelShort"));
				network.AddAttribute("class", node.GetSecurityLevels().GetNetworkThreatLevel().ToString().JToLowerCase());

				HTMLNode physical = secLevels.AddChild("a", "href", "/seclevels/", SecurityLevels.LocalisedName(node.GetSecurityLevels().GetPhysicalThreatLevel()));
				physical.AddAttribute("title", NodeL10n.GetBase().GetString("SecurityLevels.physicalThreatLevelShort"));
				physical.AddAttribute("class", node.GetSecurityLevels().GetPhysicalThreatLevel().ToString().JToLowerCase());

				statusBarDiv.AddChild("div", "class", "separator", "\u00a0");

				int connectedPeers = node.GetPeers().CountConnectedPeers();
				int darknetTotal = 0;
				foreach (DarknetPeerNode n in node.GetPeers().GetDarknetPeers()) {
					if(n == null) continue;
					if(n.IsDisabled()) continue;
					darknetTotal++;
				}
				int connectedDarknetPeers = node.GetPeers().CountConnectedDarknetPeers();
				int totalPeers = (node.GetOpennet() == null) ? (darknetTotal > 0 ? darknetTotal : int.MaxValue) : node.GetOpennet().GetNumberOfConnectedPeersToAimIncludingDarknet();
				double connectedRatio = ((double)connectedPeers) / (double)totalPeers;
				string additionalClass;

				// If we use Opennet, we color the bar by the ratio of connected nodes
				if(connectedPeers > connectedDarknetPeers) {
					if (connectedRatio < 0.3D || connectedPeers < 3) {
						additionalClass = "very-few-peers";
					} else if (connectedRatio < 0.5D) {
						additionalClass = "few-peers";
					} else if (connectedRatio < 0.75D) {
						additionalClass = "avg-peers";
					} else {
						additionalClass = "full-peers";
					}
				} else {
					// If we are darknet only, we color by absolute connected peers
					if (connectedDarknetPeers < 3) {
						additionalClass = "very-few-peers";
					} else if (connectedDarknetPeers < 5) {
						additionalClass = "few-peers";
					} else if (connectedDarknetPeers < 10) {
						additionalClass = "avg-peers";
					} else {
						additionalClass = "full-peers";
					}
				}

				HTMLNode progressBar = statusBarDiv.AddChild("div", "class", "progressbar");
				progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-done progressbar-peers " + additionalClass, "width: " +
						Math.Min(100,Math.Floor(100*connectedRatio)) + "%;" });

				progressBar.AddChild("div", new string[] { "class", "title" }, new string[] { "progress_fraction_finalized", NodeL10n.GetBase().GetString("StatusBar.connectedPeers", new string[]{"X", "Y"},
						new string[]{JavaString.ValueOf(node.GetPeers().CountConnectedDarknetPeers()), JavaString.ValueOf(node.GetPeers().CountConnectedOpennetPeers())}) },
						JavaString.ValueOf(connectedPeers) + ((totalPeers != int.MaxValue) ? " / " + JavaString.ValueOf(totalPeers) : ""));
			}
		}

		topBarDiv.AddChild("h1", title);
		if (renderParameters.IsRenderNavigationLinks()) {
			SubMenu selected = null;
			// Render the full menu.
			HTMLNode navbarDiv = pageDiv.AddChild("div", "id", "navbar");
			HTMLNode navbarUl = navbarDiv.AddChild("ul", "id", "navlist");
			lock (this) {
				foreach (SubMenu menu in menuList) {
					HTMLNode subnavlist = new HTMLNode("ul");
					bool isSelected = false;
					bool nonEmpty = false;
					foreach (string navigationLink__ in fullAccess ? menu.navigationLinkTexts : menu.navigationLinkTextsNonFull) { string navigationLink = navigationLink__;
						ILinkEnabledCallback cb = menu.navigationLinkCallbacks.JGet(navigationLink);
						if(cb != null && !cb.IsEnabled(ctx)) continue;
						nonEmpty = true;
						string navigationTitle = menu.navigationLinkTitles.JGet(navigationLink);
						string navigationPath = menu.navigationLinks.JGet(navigationLink);
						HTMLNode sublistItem;
						if(activePath.JEquals(navigationPath)) {
							sublistItem = subnavlist.AddChild("li", "class", "submenuitem-selected");
							isSelected = true;
						} else {
							sublistItem = subnavlist.AddChild("li", "class", "submenuitem-not-selected");
						}
						
						IFredPluginL10n l10n = menu.navigationLinkL10n.JGet(navigationLink);
						if(l10n == null) l10n = menu.plugin;
						if(l10n != null) {
							// From a plugin. Include the plugin name in the id.
							sublistItem.AddAttribute("id", GetPluginL10nCSSIdentifier(l10n, navigationTitle));

							if(navigationTitle != null) {
								string newNavigationTitle = l10n.GetString(navigationTitle);
								if(newNavigationTitle == null) {
									Logger.Error(this, "Plugin '"+l10n+"' did return null in getString(key)!");
								} else {
									navigationTitle = newNavigationTitle;
								}
							}
							if(navigationLink != null) {
								string newNavigationLink = l10n.GetString(navigationLink);
								if(newNavigationLink == null) {
									Logger.Error(this, "Plugin '"+l10n+"' did return null in getString(key)!");
								} else {
									navigationLink = newNavigationLink;
								}
							}
						} else {
							// Not from a plugin. Add the localization key as id.
							sublistItem.AddAttribute("id", FilterCSSIdentifier(navigationTitle));

							if(navigationTitle != null) navigationTitle = NodeL10n.GetBase().GetString(navigationTitle);
							if(navigationLink != null) navigationLink = NodeL10n.GetBase().GetString(navigationLink);
						}
						if(navigationTitle != null)
							sublistItem.AddChild("a", new string[] { "href", "title" }, new string[] { navigationPath, navigationTitle }, navigationLink);
						else
							sublistItem.AddChild("a", "href", navigationPath, navigationLink);
					}
					if(nonEmpty) {
						HTMLNode listItem;
						if(isSelected) {
							selected = menu;
							subnavlist.AddAttribute("class", "subnavlist-selected");
							listItem = new HTMLNode("li", "class", "navlist-selected");
						} else {
							subnavlist.AddAttribute("class", "subnavlist");
							listItem = new HTMLNode("li", "class", "navlist-not-selected");
						}
						string menuItemTitle = menu.defaultNavigationLinkTitle;
						string text = menu.navigationLinkText;
						if(menu.plugin == null) {
							// Not from a plugin. Add the localization key as id.
							listItem.AddAttribute("id", FilterCSSIdentifier(menuItemTitle));

							menuItemTitle = NodeL10n.GetBase().GetString(menuItemTitle);
							text = NodeL10n.GetBase().GetString(text);
						} else {
							/*
							 * From a plugin. Include the plugin name in the id.
							 *
							 * Note that a plugin could misbehave and fail to register its
							 * menu with proper localization keys.
							 */
							listItem.AddAttribute("id", GetPluginL10nCSSIdentifier(menu.plugin, text));

							string newTitle = menu.plugin.GetString(menuItemTitle);
							if(newTitle == null) {
								Logger.Error(this, "Plugin '"+menu.plugin+"' did return null in getString(key)!");
							} else {
								menuItemTitle = newTitle;
							}
							string newText = menu.plugin.GetString(text);
							if(newText == null) {
								Logger.Error(this, "Plugin '"+menu.plugin+"' did return null in getString(key)!");
							} else {
								text = newText;
							}
						}
						
						listItem.AddChild("a", new string[] { "href", "title" }, new string[] { menu.defaultNavigationLink, menuItemTitle }, text);
						listItem.AddChild(subnavlist);
						navbarUl.AddChild(listItem);
					}
				}
			}
			// Some themes want the selected submenu separately.
			if(selected != null) {
				HTMLNode div = new HTMLNode("div", "id", "selected-subnavbar");
				HTMLNode subnavlist = div.AddChild("ul", "id", "selected-subnavbar-list");
				bool nonEmpty = false;
				foreach (string navigationLink__ in fullAccess ? selected.navigationLinkTexts : selected.navigationLinkTextsNonFull) { string navigationLink = navigationLink__;
					ILinkEnabledCallback cb = selected.navigationLinkCallbacks.JGet(navigationLink);
					if(cb != null && !cb.IsEnabled(ctx)) continue;
					nonEmpty = true;
					string navigationTitle = selected.navigationLinkTitles.JGet(navigationLink);
					string navigationPath = selected.navigationLinks.JGet(navigationLink);
					HTMLNode sublistItem;
					if(activePath.JEquals(navigationPath)) {
						sublistItem = subnavlist.AddChild("li", "class", "submenuitem-selected");
					} else {
						sublistItem = subnavlist.AddChild("li", "class", "submenuitem-not-selected");
					}
					
					IFredPluginL10n l10n = selected.navigationLinkL10n.JGet(navigationLink);
					if (l10n == null) l10n = selected.plugin;
					if(l10n != null) {
						if(navigationTitle != null) navigationTitle = l10n.GetString(navigationTitle);
						if(navigationLink != null) navigationLink = l10n.GetString(navigationLink);
					} else {
						if(navigationTitle != null) navigationTitle = NodeL10n.GetBase().GetString(navigationTitle);
						if(navigationLink != null) navigationLink = NodeL10n.GetBase().GetString(navigationLink);
					}
					if(navigationTitle != null)
						sublistItem.AddChild("a", new string[] { "href", "title" }, new string[] { navigationPath, navigationTitle }, navigationLink);
					else
						sublistItem.AddChild("a", "href", navigationPath, navigationLink);
				}
				if(nonEmpty)
					pageDiv.AddChild(div);
			}
		}
		HTMLNode contentDiv = pageDiv.AddChild("div", "id", "content");
		return new PageNode(pageNode, headNode, contentDiv);
	}

	/**
	 * Create a CSS identifier incorporating both a class name and a localization key.
	 * @param plugin plugin localization instance (used for class name)
	 * @param key localization key
	 * @return valid CSS identifier.
	 */
	// TODO: Less-stupid name.
	public static string GetPluginL10nCSSIdentifier(IFredPluginL10n plugin, string key) {
		return FilterCSSIdentifier(plugin.GetType().GetName()+'-'+key);
	}

	/**
	 * Filters a given string so that it will be a valid CSS identifier. It replaces all characters that are not
	 * a dash, underscore, or alphanumeric with an underscore. If the first character is a dash and the second
	 * character is not a letter or underscore, replaces the second character with an underscore. This filter is
	 * overly strict as it does not allow non-ASCII characters or escapes. If the given string is below two
	 * characters in length, it appends underscores until it is not.
	 * @param input string to filter
	 * @return a filtered string guaranteed to be a syntactically valid CSS identifier.
	 * @link http://www.w3.org/TR/CSS21/syndata.html#tokenization
	 * @link http://www.w3.org/TR/CSS21/grammar.html#scanner
	 * @link http://stackoverflow.com/questions/448981/
	 */
	public static string FilterCSSIdentifier(string input) {
		while (input.Length < 2) input = input.JConcat("_");

		return input.JReplaceFirst("^-[^_a-zA-Z]", "-_").JReplaceAll("[^-_a-zA-Z0-9]", "_");
	}

	public virtual THEME GetTheme() {
		return this.theme;
	}

	public virtual InfoboxNode GetInfobox(string header) {
		return GetInfobox(header, null, false);
	}

	public virtual InfoboxNode GetInfobox(HTMLNode header) {
		return GetInfobox(header, null, false);
	}

	public virtual InfoboxNode GetInfobox(string category, string header) {
		return GetInfobox(category, header, null, false);
	}

	public virtual HTMLNode GetInfobox(string category, string header, HTMLNode parent) {
		return GetInfobox(category, header, parent, null, false);
	}

	public virtual InfoboxNode GetInfobox(string category, HTMLNode header) {
		return GetInfobox(category, header, null, false);
	}

	public virtual InfoboxNode GetInfobox(string header, string title, bool isUnique) {
		if (header == null) throw new NullReferenceException();
		return GetInfobox(new HTMLNode("#", header), title, isUnique);
	}
	
	public virtual InfoboxNode GetInfobox(HTMLNode header, string title, bool isUnique) {
		if (header == null) throw new NullReferenceException();
		return GetInfobox(null, header, title, isUnique);
	}

	public virtual InfoboxNode GetInfobox(string category, string header, string title, bool isUnique) {
		if (header == null) throw new NullReferenceException();
		return GetInfobox(category, new HTMLNode("#", header), title, isUnique);
	}

	/** Create an infobox, attach it to the given parent, and return the content node. */
	public virtual HTMLNode GetInfobox(string category, string header, HTMLNode parent, string title, bool isUnique) {
		InfoboxNode node = GetInfobox(category, header, title, isUnique);
		parent.AddChild(node.GetOuterNode());
		return node.GetContentNode();
	}

	/**
	 * Returns an infobox with the given style and header.
	 * 
	 * @param category
	 *            The CSS styles, separated by a space (' ')
	 * @param header
	 *            The header HTML node
	 * @return The infobox
	 */
	public virtual InfoboxNode GetInfobox(string category, HTMLNode header, string title, bool isUnique) {
		if (header == null) throw new NullReferenceException();

		StringBuilder classes = new StringBuilder("infobox");
		if(category != null) {
			classes.Append(" ");
			classes.Append(category);
		}
		if(title != null && !isUnique) {
			classes.Append(" ");
			classes.Append(title);
		}

		HTMLNode infobox = new HTMLNode("div", "class", classes.ToString());

		if(title != null && isUnique) {
			infobox.AddAttribute("id", title);
		}

		infobox.AddChild("div", "class", "infobox-header").AddChild(header);
		return new InfoboxNode(infobox, infobox.AddChild("div", "class", "infobox-content"));
	}
	
	private HTMLNode GetOverrideContent() {
		return new HTMLNode("link", new string[] { "rel", "href", "type", "media", "title" }, new string[] { "stylesheet", @override, "text/css", "screen", "custom" });
	}

	public virtual bool AdvancedMode(IHTTPRequest req, IToadletContainer container) {
		return ParseMode(req, container) >= MODE_ADVANCED;
	}

	/** Call this before getPageNode(), so the menus reflect the advanced mode setting. */
	public virtual int ParseMode(IHTTPRequest req, IToadletContainer container) {
		int mode = container.IsAdvancedModeEnabled() ? MODE_ADVANCED : MODE_SIMPLE;

		if(req.IsParameterSet(MODE_SWITCH_PARAMETER)) {
			mode = req.GetIntParam(MODE_SWITCH_PARAMETER, mode);
			if(mode == MODE_ADVANCED)
				container.SetAdvancedMode(true);
			else
				container.SetAdvancedMode(false);
		}
		
		return mode;
	}
	
	/**
	 * Bundles parameters that are used to create the page node. The default for
	 * the render parameters is to include all optional render tasks. Individual
	 * tasks may be enabled or disabled by calling the appropriate methods which
	 * returns a new {@link RenderParameters} object as {@link RenderParameters}
	 * are immutable.
	 *
	 * @see PageMaker#getPageNode(String, ToadletContext, RenderParameters)
	 * @author <a href="mailto:bombe@pterodactylus.net">David ?Bombe? Roden</a>
	 */
	public partial class RenderParameters {

		/** Whether to include navigation links in the page. */
		internal readonly bool renderNavigationLinks;

		/** Whether to include the status bar in the page. */
		internal readonly bool renderStatus;

		/** Whether to include the mode switch in the page. */
		internal readonly bool renderModeSwitch;

		/**
		 * Creates default render parameters that include all elements.
		 */
		public RenderParameters() : this(true, true, true) {
		}

		/**
		 * Creates render parameters.
		 *
		 * @param renderNavigationLinks
		 *            {@code true} to include navigation links in the page
		 * @param renderStatus
		 *            {@code true} to include the status bar in the page
		 * @param renderModeSwitch
		 *            {@code true} to include the mode switch in the status bar
		 */
		internal RenderParameters(bool renderNavigationLinks, bool renderStatus, bool renderModeSwitch) {
			this.renderNavigationLinks = renderNavigationLinks;
			this.renderStatus = renderStatus;
			this.renderModeSwitch = renderModeSwitch;
		}

		//
		// ACCESSORS
		//

		/**
		 * Returns whether the navigation links should be included in the page.
		 *
		 * @return {@code true} if the navigation links should be included in
		 *         the page, {@code false} otherwise
		 */
		public virtual bool IsRenderNavigationLinks() {
			return renderNavigationLinks;
		}

		/**
		 * Returns a new {@link RenderParameters} object that renders the
		 * navigation links according to the given parameter.
		 *
		 * @param renderNavigationLinks
		 *            {@code true} to render the navigation links, {@code false}
		 *            otherwise
		 * @return A new {@link RenderParameters} object
		 */
		public virtual RenderParameters RenderNavigationLinks(bool renderNavigationLinks) {
			return new RenderParameters(renderNavigationLinks, renderStatus, renderModeSwitch);
		}

		/**
		 * Returns whether the status bar should be included in the page.
		 *
		 * @return {@code true} if the status bar should be included in the
		 *         page, {@code false} otherwise
		 */
		public virtual bool IsRenderStatus() {
			return renderStatus;
		}

		/**
		 * Returns a new {@link RenderParameters} object that renders the status
		 * bar according to the given parameter.
		 *
		 * @param renderStatus
		 *            {@code true} to render the status bar, {@code false}
		 *            otherwise
		 * @return A new {@link RenderParameters} object
		 */
		public virtual RenderParameters RenderStatus(bool renderStatus) {
			return new RenderParameters(renderNavigationLinks, renderStatus, renderModeSwitch);
		}

		/**
		 * Returns whether the mode switch should be included in the page.
		 *
		 * @return {@code true} if the mode switch should be included in the
		 *         page, {@code false} otherwise
		 */
		public virtual bool IsRenderModeSwitch() {
			return renderModeSwitch;
		}

		/**
		 * Returns a new {@link RenderParameters} object that renders the mode
		 * switch according to the given parameter.
		 *
		 * @param renderModeSwitch
		 *            {@code true} to render the mode switch, {@code false}
		 *            otherwise
		 * @return A new {@link RenderParameters} object
		 */
		public virtual RenderParameters RenderModeSwitch(bool renderModeSwitch) {
			return new RenderParameters(renderNavigationLinks, renderStatus, renderModeSwitch);
		}

	}

}
