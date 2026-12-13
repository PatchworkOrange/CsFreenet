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
using REFILTER_POLICY = Freenet.Clients.Http.FProxyFetchInProgress.REFILTER_POLICY;
using THEME = Freenet.Clients.Http.PageMaker.THEME;
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using PHYSICAL_THREAT_LEVEL = Freenet.Node.SecurityLevels.PHYSICAL_THREAT_LEVEL;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/** 
 * The Toadlet (HTTP) Server
 * 
 * Provide a HTTP server for FProxy
 */
public partial class SimpleToadletServer : IToadletContainer, IRunnable, ILinkFilterExceptionProvider {
	/** List of urlPrefix / Toadlet */ 
	private readonly JavaLinkedList<ToadletElement> toadlets;
	public partial class ToadletElement {
		public ToadletElement(Toadlet t2, string urlPrefix, string menu, string name) {
			t = t2;
			prefix = urlPrefix;
			this.menu = menu;
			this.name = name;
		}
		internal Toadlet t;
		internal string prefix;
		internal string menu;
		internal string name;
	}

	// Socket / Binding
	private readonly int port;
	private string bindTo;
	private string allowedHosts;
	private NetworkInterface networkInterface;
	private bool ssl;
	public const int DEFAULT_FPROXY_PORT = 8888;
	
	// ACL
	private readonly AllowedHosts allowedFullAccess;
	private bool publicGatewayMode;
	private readonly bool wasPublicGatewayMode;
	
	// Theme 
	private THEME cssTheme;
	private FileInfo cssOverride;
	private bool sendAllThemes;
	private bool advancedModeEnabled;
	private readonly PageMaker pageMaker;
	private bool fetchKeyBoxAboveBookmarks;
	
	// Control
	private JavaThread myThread;
	private readonly IExecutor executor;
	private readonly JavaRandom random;
	private IBucketFactory bf;
	private volatile NodeClientCore core;
	
	// HTTP Option
	private bool doRobots;
	private bool enablePersistentConnections;
	private bool enableInlinePrefetch;
	private bool enableActivelinks;
	private bool enableExtendedMethodHandling;
	private bool enableCachingForChkAndSskKeys;
	
	// Something does not really belongs to here
	internal volatile static bool isPanicButtonToBeShown;				// move to QueueToadlet ?
	internal volatile static bool noConfirmPanic;
	public BookmarkManager bookmarkManager;				// move to WelcomeToadlet / BookmarkEditorToadlet ?
	private volatile bool fProxyJavascriptEnabled;	// ugh?
	private volatile bool fProxyWebPushingEnabled;	// ugh?
	private volatile bool fproxyHasCompletedWizard;	// hmmm..
	private volatile bool disableProgressPage;
	private int maxFproxyConnections;
	
	private int fproxyConnections;
	
	private bool finishedStartup;

	/**
	 * The PushDataManager handles all the pushing tasks
	 * @deprecated Use {@link #getPushDataManager()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public PushDataManager pushDataManager;

	/** The IntervalPusherManager handles interval pushing*/
	public IntervalPusherManager intervalPushManager;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SimpleToadletServer));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	// Config Callbacks
	public partial class FProxySSLCallback : BooleanCallback  {
	internal SimpleToadletServer outer;
	internal FProxySSLCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override bool Get() {
			return outer.ssl;
		}
		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
			if(!SSL.Available()) {
				throw new InvalidConfigValueException("Enable SSL support before use ssl with Fproxy");
			}
			outer.ssl = val;
			throw new InvalidConfigValueException("Cannot change SSL on the fly, please restart freenet");
		}
		public override bool IsReadOnly() {
			return true;
		}
		public bool JGet() => Get();
}
	
	public partial class FProxyPassthruMaxSizeNoProgress : LongCallback {
		public override long Get() {
			return FProxyToadlet.MAX_LENGTH_NO_PROGRESS;
		}
		
		public override void Set(long val) {
			if (Get().JEquals(val))
				return;
			FProxyToadlet.MAX_LENGTH_NO_PROGRESS = val;
		}
		public long JGet() => Get();
}

	public partial class FProxyPassthruMaxSizeProgress : LongCallback {
		public override long Get() {
			return FProxyToadlet.MAX_LENGTH_WITH_PROGRESS;
		}
		
		public override void Set(long val) {
			if (Get().JEquals(val))
				return;
			FProxyToadlet.MAX_LENGTH_WITH_PROGRESS = val;
		}
		public long JGet() => Get();
}

	public partial class FProxyPortCallback : IntCallback  {
	internal SimpleToadletServer outer;
	internal FProxyPortCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override int Get() {
			return outer.port;
		}
		
		public override void Set(int newPort) {
			if(outer.port != newPort) {
				throw new NodeNeedRestartException("Port cannot change on the fly");
			}
		}
		public int JGet() => Get();
}
	
	public partial class FProxyBindtoCallback : StringCallback  {
	internal SimpleToadletServer outer;
	internal FProxyBindtoCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override string Get() {
			return outer.bindTo;
		}
		
		public override void Set(string bindTo) {
			string oldValue = Get();
			if(!bindTo.JEquals(oldValue)) {
				string[] failedAddresses = outer.networkInterface.SetBindTo(bindTo, false);
				if(failedAddresses == null) {
					outer.bindTo = bindTo;
				} else {
					// This is an advanced option for reasons of reducing clutter,
					// but it is expected to be used by regular users, not devs.
					// So we translate the error messages.
					outer.networkInterface.SetBindTo(oldValue, false);
					throw new InvalidConfigValueException(L10n("couldNotChangeBindTo", "failedInterfaces", JavaArrays.ToString(failedAddresses)));
				}
			}
		}
		public string JGet() => Get();
}
	public partial class FProxyAllowedHostsCallback : StringCallback  {
	internal SimpleToadletServer outer;
	internal FProxyAllowedHostsCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override string Get() {
			return outer.networkInterface.GetAllowedHosts();
		}
		
		public override void Set(string allowedHosts) {
			if (!allowedHosts.JEquals(Get())) {
				try {
				outer.networkInterface.SetAllowedHosts(allowedHosts);
				} catch(ArgumentException e) {
					throw new InvalidConfigValueException(e);
				}
			}
		}
		public string JGet() => Get();
}
	public partial class FProxyCSSNameCallback : StringCallback, IEnumerableOptionCallback {
	internal SimpleToadletServer outer;
	internal FProxyCSSNameCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override string Get() {
			return outer.cssTheme.code;
		}
		
		public override void Set(string CSSName) {
			if((CSSName.JIndexOf(':') != -1) || (CSSName.JIndexOf('/') != -1))
				throw new InvalidConfigValueException(L10n("illegalCSSName"));
			outer.cssTheme = THEME.ThemeFromName(CSSName);
			outer.pageMaker.SetTheme(outer.cssTheme);
			NodeClientCore core = outer.core;
			if (core.GetNode().GetPluginManager() != null)
				core.GetNode().GetPluginManager().SetFProxyTheme(outer.cssTheme);
			outer.fetchKeyBoxAboveBookmarks = outer.cssTheme.fetchKeyBoxAboveBookmarks;
		}

		public virtual string[] GetPossibleValues() {
			return THEME.possibleValues;
		}
		public string JGet() => Get();
}
	public partial class FProxyCSSOverrideCallback : StringCallback  {
	internal SimpleToadletServer outer;
	internal FProxyCSSOverrideCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override string Get() {
			return (outer.cssOverride == null ? "" : outer.cssOverride.ToString());
		}

		public override void Set(string val) {
			NodeClientCore core = outer.core;
			if(core == null) return;
			if(val.JEquals(Get()) || val.JIsEmpty())
				outer.cssOverride = null;
			else {
				FileInfo tmp = new FileInfo(val.JTrim());
				if(!core.AllowUploadFrom(tmp))
					throw new InvalidConfigValueException(L10n("cssOverrideNotInUploads", "filename", tmp.ToString()));
				else if(!tmp.CanRead() || !tmp.IsFile())
					throw new InvalidConfigValueException(L10n("cssOverrideCantRead", "filename", tmp.ToString()));
				FileInfo parent = tmp.GetParentFile();
				// Basic sanity check.
				// Prevents user from specifying root dir.
				// They can still shoot themselves in the foot, but only when developing themes/using custom themes.
				// Because of the .. check above, any malicious thing cannot break out of the dir anyway.
				if(parent.GetParentFile() == null)
					throw new InvalidConfigValueException(L10n("cssOverrideCantUseRootDir", "filename", parent.ToString()));
				outer.cssOverride = tmp;
			}
			if(outer.cssOverride == null)
				outer.pageMaker.SetOverride(null);
			else {
				outer.pageMaker.SetOverride(Freenet.Clients.Http.StaticToadlet.OVERRIDE_URL + outer.cssOverride.GetName());
			}
			
		}
		public string JGet() => Get();
}
	public partial class FProxyEnabledCallback : BooleanCallback  {
	internal SimpleToadletServer outer;
	internal FProxyEnabledCallback(SimpleToadletServer outer) { this.outer = outer; }

		public override bool Get() {
			lock (outer) {
				return outer.myThread != null;
			}
		}
		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
			lock (outer) {
				if(val) {
					// Start it
					outer.myThread = new JavaThread(outer, "SimpleToadletServer");
				} else {
					outer.myThread.Interrupt();
					outer.myThread = null;
					Monitor.PulseAll(outer);
					return;
				}
			}
			outer.CreateFproxy();
			outer.myThread.SetDaemon(true);
			outer.myThread.Start();
		}
		public bool JGet() => Get();
}
	public partial class FProxyAdvancedModeEnabledCallback : BooleanCallback  {
		internal readonly SimpleToadletServer ts;
		
		internal FProxyAdvancedModeEnabledCallback(SimpleToadletServer ts){
			this.ts = ts;
		}
		
		public override bool Get() {
			return ts.IsAdvancedModeEnabled();
		}
		
		public override void Set(bool val) {
			ts.SetAdvancedMode(val);
		}
		public bool JGet() => Get();
}
	public partial class FProxyJavascriptEnabledCallback : BooleanCallback  {
		
		internal readonly SimpleToadletServer ts;
		
		internal FProxyJavascriptEnabledCallback(SimpleToadletServer ts){
			this.ts = ts;
		}
		
		public override bool Get() {
			return ts.IsFProxyJavascriptEnabled();
		}
		
		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
				ts.EnableFProxyJavascript(val);
		}
		public bool JGet() => Get();
}
	
	public partial class FProxyWebPushingEnabledCallback : BooleanCallback{
		
		internal readonly SimpleToadletServer ts;
		
		internal FProxyWebPushingEnabledCallback(SimpleToadletServer ts){
			this.ts=ts;
		}
		
		public override bool Get() {
			return ts.IsFProxyWebPushingEnabled();
		}
		
		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
				ts.EnableFProxyWebPushing(val);
		}
		public bool JGet() => Get();
}
	
	private bool haveCalledFProxy;
	
	// FIXME factor this out to a global helper class somehow?
	
	public partial class ReFilterCallback : StringCallback, IEnumerableOptionCallback {
	internal SimpleToadletServer outer;
	internal ReFilterCallback(SimpleToadletServer outer) { this.outer = outer; }


		public virtual string[] GetPossibleValues() {
			REFILTER_POLICY[] possible = REFILTER_POLICY.Values();
			string[] ret = new string[possible.Length];
			for(int i=0;i<possible.Length;i++)
				ret[i] = possible[i].Name();
			return ret;
		}

		public override string Get() {
			return outer.refilterPolicy.Name();
		}

		public override void Set(string val) {
			outer.refilterPolicy = REFILTER_POLICY.ValueOf(val);
		}
		
		public string JGet() => Get();
}

	public virtual void CreateFproxy() {
		NodeClientCore core = this.core;
		Freenet.Node.Node node = core.GetNode();
		lock (this) {
			if(haveCalledFProxy) return;
			haveCalledFProxy = true;
		}
		
		pushDataManager=new PushDataManager(GetTicker());
		intervalPushManager=new IntervalPusherManager(GetTicker(), pushDataManager);
		bookmarkManager = new BookmarkManager(core, PublicGatewayMode());
		try {
			FProxyToadlet.MaybeCreateFProxyEtc(core, node, node.GetConfig(), this);
		} catch (IOException e) {
			Logger.Error(this, "Could not start fproxy: "+e, e);
			Console.Error.WriteLine("Could not start fproxy:");
			e.PrintStackTrace();
		}
	}
	

	
	public virtual void SetCore(NodeClientCore core) {
		this.core = core;
	}
	
	/**
	 * Create a SimpleToadletServer, using the settings from the SubConfig (the fproxy.*
	 * config).
	 */
	public SimpleToadletServer(SubConfig fproxyConfig, IBucketFactory bucketFactory, IExecutor executor, Freenet.Node.Node node) { this.ssl = false; this.haveCalledFProxy = false;

		this.executor = executor;
		this.core = null; // setCore() will be called later. 
		this.random = new JavaRandom();
		
		int configItemOrder = 0;
		
		fproxyConfig.Register("enabled", true, configItemOrder++, true, true, "SimpleToadletServer.enabled", "SimpleToadletServer.enabledLong",
				new FProxyEnabledCallback(this));
		
		bool enabled = fproxyConfig.GetBoolean("enabled");
		
		fproxyConfig.Register("ssl", false, configItemOrder++, true, true, "SimpleToadletServer.ssl", "SimpleToadletServer.sslLong",
				new FProxySSLCallback(this));
		fproxyConfig.Register("port", DEFAULT_FPROXY_PORT, configItemOrder++, true, true, "SimpleToadletServer.port", "SimpleToadletServer.portLong",
				new FProxyPortCallback(this), false);
		fproxyConfig.Register("bindTo", NetworkInterface.DEFAULT_BIND_TO, configItemOrder++, true, true, "SimpleToadletServer.bindTo", "SimpleToadletServer.bindToLong",
				new FProxyBindtoCallback(this));
		fproxyConfig.Register("css", PageMaker.THEME.GetDefault().code, configItemOrder++, false, false, "SimpleToadletServer.cssName", "SimpleToadletServer.cssNameLong",
				new FProxyCSSNameCallback(this));
		fproxyConfig.Register("CSSOverride", "", configItemOrder++, true, false, "SimpleToadletServer.cssOverride", "SimpleToadletServer.cssOverrideLong",
				new FProxyCSSOverrideCallback(this));
		fproxyConfig.Register("sendAllThemes", false, configItemOrder++, true, false, "SimpleToadletServer.sendAllThemes", "SimpleToadletServer.sendAllThemesLong",
				new BooleanCallback_Anon1(this));
		sendAllThemes = fproxyConfig.GetBoolean("sendAllThemes");
		
		fproxyConfig.Register("advancedModeEnabled", false, configItemOrder++, true, false, "SimpleToadletServer.advancedMode", "SimpleToadletServer.advancedModeLong",
				new FProxyAdvancedModeEnabledCallback(this));

		fproxyConfig.Register("enableExtendedMethodHandling", false, configItemOrder++, true, false, "SimpleToadletServer.enableExtendedMethodHandling", "SimpleToadletServer.enableExtendedMethodHandlingLong",
				new BooleanCallback_Anon2(this));
		fproxyConfig.Register("javascriptEnabled", true, configItemOrder++, true, false, "SimpleToadletServer.enableJS", "SimpleToadletServer.enableJSLong",
				new FProxyJavascriptEnabledCallback(this));
		fproxyConfig.Register("webPushingEnabled", false, configItemOrder++, true, false, "SimpleToadletServer.enableWP", "SimpleToadletServer.enableWPLong", new FProxyWebPushingEnabledCallback(this));
		fproxyConfig.Register("hasCompletedWizard", false, configItemOrder++, true, false, "SimpleToadletServer.hasCompletedWizard", "SimpleToadletServer.hasCompletedWizardLong",
				new BooleanCallback_Anon3(this));
		fproxyConfig.Register("disableProgressPage", false, configItemOrder++, true, false, "SimpleToadletServer.disableProgressPage", "SimpleToadletServer.disableProgressPageLong",
				new BooleanCallback_Anon4(this));
		fproxyHasCompletedWizard = fproxyConfig.GetBoolean("hasCompletedWizard");
		fProxyJavascriptEnabled = fproxyConfig.GetBoolean("javascriptEnabled");
		fProxyWebPushingEnabled = fproxyConfig.GetBoolean("webPushingEnabled");
		disableProgressPage = fproxyConfig.GetBoolean("disableProgressPage");
		enableExtendedMethodHandling = fproxyConfig.GetBoolean("enableExtendedMethodHandling");

		fproxyConfig.Register("showPanicButton", false, configItemOrder++, true, true, "SimpleToadletServer.panicButton", "SimpleToadletServer.panicButtonLong",
				new BooleanCallback_Anon5(this));
		
		fproxyConfig.Register("noConfirmPanic", false, configItemOrder++, true, true, "SimpleToadletServer.noConfirmPanic", "SimpleToadletServer.noConfirmPanicLong",
				new BooleanCallback_Anon6(this));
		
		fproxyConfig.Register("publicGatewayMode", false, configItemOrder++, true, true, "SimpleToadletServer.publicGatewayMode", "SimpleToadletServer.publicGatewayModeLong", new BooleanCallback_Anon7(this));
		wasPublicGatewayMode = publicGatewayMode = fproxyConfig.GetBoolean("publicGatewayMode");
		
		// This is OFF BY DEFAULT because for example firefox has a limit of 2 persistent 
		// connections per server, but 8 non-persistent connections per server. We need 8 conns
		// more than we need the efficiency gain of reusing connections - especially on first
		// install.
		
		fproxyConfig.Register("enablePersistentConnections", false, configItemOrder++, true, false, "SimpleToadletServer.enablePersistentConnections", "SimpleToadletServer.enablePersistentConnectionsLong",
				new BooleanCallback_Anon8(this));
		enablePersistentConnections = fproxyConfig.GetBoolean("enablePersistentConnections");
		
		// Off by default.
		// I had hoped it would yield a significant performance boost to bootstrap performance
		// on browsers with low numbers of simultaneous connections. Unfortunately the bottleneck
		// appears to be that the node does very few local requests compared to external requests
		// (for anonymity's sake).
		
		fproxyConfig.Register("enableInlinePrefetch", false, configItemOrder++, true, false, "SimpleToadletServer.enableInlinePrefetch", "SimpleToadletServer.enableInlinePrefetchLong",
				new BooleanCallback_Anon9(this));
		enableInlinePrefetch = fproxyConfig.GetBoolean("enableInlinePrefetch");
		
		fproxyConfig.Register("enableActivelinks", false, configItemOrder++, false, false, "SimpleToadletServer.enableActivelinks", "SimpleToadletServer.enableActivelinksLong", new BooleanCallback_Anon10(this));
		enableActivelinks = fproxyConfig.GetBoolean("enableActivelinks");
		
		fproxyConfig.Register("passthroughMaxSize", FProxyToadlet.MAX_LENGTH_NO_PROGRESS, configItemOrder++, true, false, "SimpleToadletServer.passthroughMaxSize", "SimpleToadletServer.passthroughMaxSizeLong", new FProxyPassthruMaxSizeNoProgress(), true);
		FProxyToadlet.MAX_LENGTH_NO_PROGRESS = fproxyConfig.GetLong("passthroughMaxSize");
		fproxyConfig.Register("passthroughMaxSizeProgress", FProxyToadlet.MAX_LENGTH_WITH_PROGRESS, configItemOrder++, true, false, "SimpleToadletServer.passthroughMaxSizeProgress", "SimpleToadletServer.passthroughMaxSizeProgressLong", new FProxyPassthruMaxSizeProgress(), true);
		FProxyToadlet.MAX_LENGTH_WITH_PROGRESS = fproxyConfig.GetLong("passthroughMaxSizeProgress");
		Console.WriteLine("Set fproxy max length to "+FProxyToadlet.MAX_LENGTH_NO_PROGRESS+" and max length with progress to "+FProxyToadlet.MAX_LENGTH_WITH_PROGRESS+" = "+fproxyConfig.GetLong("passthroughMaxSizeProgress"));

		fproxyConfig.Register("enableCachingForChkAndSskKeys", false, configItemOrder++, true, true, "SimpleToadletServer.enableCachingForChkAndSskKeys", "SimpleToadletServer.enableCachingForChkAndSskKeysLong", new BooleanCallback_Anon11(this));
		enableCachingForChkAndSskKeys = fproxyConfig.GetBoolean("enableCachingForChkAndSskKeys");
		fproxyConfig.Register("allowedHosts", "127.0.0.1,0:0:0:0:0:0:0:1", configItemOrder++, true, true, "SimpleToadletServer.allowedHosts", "SimpleToadletServer.allowedHostsLong",
				new FProxyAllowedHostsCallback(this));
		fproxyConfig.Register("allowedHostsFullAccess", "127.0.0.1,0:0:0:0:0:0:0:1", configItemOrder++, true, true, "SimpleToadletServer.allowedFullAccess", 
				"SimpleToadletServer.allowedFullAccessLong",
				new StringCallback_Anon1(this));
		allowedFullAccess = new AllowedHosts(fproxyConfig.GetString("allowedHostsFullAccess"));
		fproxyConfig.Register("doRobots", false, configItemOrder++, true, false, "SimpleToadletServer.doRobots", "SimpleToadletServer.doRobotsLong",
				new BooleanCallback_Anon12(this));
		doRobots = fproxyConfig.GetBoolean("doRobots");
		
		// We may not know what the overall thread limit is yet so just set it to 100.
		fproxyConfig.Register("maxFproxyConnections", 100, configItemOrder++, true, false, "SimpleToadletServer.maxFproxyConnections", "SimpleToadletServer.maxFproxyConnectionsLong",
				new IntCallback_Anon1(this), false);
		maxFproxyConnections = fproxyConfig.GetInt("maxFproxyConnections");
		
		fproxyConfig.Register("metaRefreshSamePageInterval", 1, configItemOrder++, true, false, "SimpleToadletServer.metaRefreshSamePageInterval", "SimpleToadletServer.metaRefreshSamePageIntervalLong",
				new IntCallback_Anon2(this), false);
		HTMLFilter.metaRefreshSamePageMinInterval = Math.Max((int)-1, fproxyConfig.GetInt("metaRefreshSamePageInterval"));
		
		fproxyConfig.Register("metaRefreshRedirectInterval", 1, configItemOrder++, true, false, "SimpleToadletServer.metaRefreshRedirectInterval", "SimpleToadletServer.metaRefreshRedirectIntervalLong",
				new IntCallback_Anon3(this), false);
		HTMLFilter.metaRefreshRedirectMinInterval = Math.Max((int)-1, fproxyConfig.GetInt("metaRefreshRedirectInterval"));

		fproxyConfig.Register("embedM3uPlayerInFreesites", true, configItemOrder++, true, false, "SimpleToadletServer.embedM3uPlayerInFreesites", "SimpleToadletServer.embedM3uPlayerInFreesitesLong",
				new BooleanCallback_Anon13(this));
		HTMLFilter.embedM3uPlayer = fproxyConfig.GetBoolean("embedM3uPlayerInFreesites");

		fproxyConfig.Register("refilterPolicy", "RE_FILTER",
				configItemOrder++, true, false, "SimpleToadletServer.refilterPolicy", "SimpleToadletServer.refilterPolicyLong", new ReFilterCallback(this));
		
		this.refilterPolicy = REFILTER_POLICY.ValueOf(fproxyConfig.GetString("refilterPolicy"));
		
		// Network seclevel not physical seclevel because bad filtering can cause network level anonymity breaches.
		SimpleToadletServer.isPanicButtonToBeShown = fproxyConfig.GetBoolean("showPanicButton");
		SimpleToadletServer.noConfirmPanic = fproxyConfig.GetBoolean("noConfirmPanic");
		
		this.bf = bucketFactory;
		port = fproxyConfig.GetInt("port");
		bindTo = fproxyConfig.GetString("bindTo");
		string cssName = fproxyConfig.GetString("css");
		if((cssName.JIndexOf(':') != -1) || (cssName.JIndexOf('/') != -1))
			throw new InvalidConfigValueException("CSS name must not contain slashes or colons!");
		cssTheme = THEME.ThemeFromName(cssName);
		pageMaker = new PageMaker(cssTheme, node);
	
		if(!fproxyConfig.GetOption("CSSOverride").IsDefault()) {
			cssOverride = new FileInfo(fproxyConfig.GetString("CSSOverride"));
			pageMaker.SetOverride(Freenet.Clients.Http.StaticToadlet.OVERRIDE_URL + cssOverride.GetName());
		} else {
			cssOverride = null;
			pageMaker.SetOverride(null);
		}

		fproxyConfig.Register("fetchKeyBoxAboveBookmarks", cssTheme.fetchKeyBoxAboveBookmarks, configItemOrder++,
				false, false, "SimpleToadletServer.fetchKeyBoxAboveBookmarks",
				"SimpleToadletServer.fetchKeyBoxAboveBookmarksLong", new BooleanCallback_Anon14(this));
		fetchKeyBoxAboveBookmarks = fproxyConfig.GetBoolean("fetchKeyBoxAboveBookmarks");
		
		this.advancedModeEnabled = fproxyConfig.GetBoolean("advancedModeEnabled");
		toadlets = new JavaLinkedList<ToadletElement>();

		if(SSL.Available()) {
			ssl = fproxyConfig.GetBoolean("ssl");
		}
		
		this.allowedHosts=fproxyConfig.GetString("allowedHosts");

		if(!enabled) {
			Logger.Normal(this, "Not starting FProxy as it's disabled");
			Console.WriteLine("Not starting FProxy as it's disabled");
		} else {
			MaybeGetNetworkInterface();
			myThread = new JavaThread(this, "SimpleToadletServer");
			myThread.SetDaemon(true);
		}
		
		// Register static toadlet and startup toadlet
		
		StaticToadlet statictoadlet = new StaticToadlet();
		Register(statictoadlet, null, "/static/", false, false);

		
		// "Freenet is starting up..." page, to be removed at #removeStartupToadlet()
		startupToadlet = new StartupToadlet(statictoadlet);
		Register(startupToadlet, null, "/", false, false);
	}
	
	public StartupToadlet startupToadlet;
	
	public virtual void RemoveStartupToadlet() {
		// setCore() must have been called first. It is in fact called much earlier on.
		lock (this) {
			Unregister(startupToadlet);
			// Ready to be GCed
			startupToadlet = null;
			// Not in the navbar.
		}
	}
	
	private void MaybeGetNetworkInterface() {
		if (this.networkInterface!=null) return;
		if(ssl) {
			this.networkInterface = SSLNetworkInterface.Create(port, this.bindTo, allowedHosts, executor, true);
		} else {
			this.networkInterface = NetworkInterface.Create(port, this.bindTo, allowedHosts, executor, true);
		}
	}		

	public virtual bool DoRobots() {
		return doRobots;
	}
	
	public virtual bool PublicGatewayMode() {
		return wasPublicGatewayMode;
	}
	
	public virtual void Start() {
		if(myThread != null) try {
			MaybeGetNetworkInterface();
			myThread.Start();
			Logger.Normal(this, "Starting FProxy on "+bindTo+ ':' +port);
			Console.WriteLine("Starting FProxy on "+bindTo+ ':' +port);
		} catch (IOException e) {
			Logger.Error(this, "Could not bind network port for FProxy?", e);
		}
	}
	
	public virtual void FinishStart() {
		core.GetNode().GetSecurityLevels().AddNetworkThreatLevelListener(new SecurityLevelListener_Anon1(this));
		core.GetNode().GetSecurityLevels().AddPhysicalThreatLevelListener(new SecurityLevelListener_Anon2(this));
		lock (this) {
			finishedStartup = true;
		}
	}
	
	public virtual void Register(Toadlet t, string menu, string urlPrefix, bool atFront, bool fullOnly) {
		Register(t, menu, urlPrefix, atFront, null, null, fullOnly, null, null);
	}
	
	public virtual void Register(Toadlet t, string menu, string urlPrefix, bool atFront, string name, string title, bool fullOnly, ILinkEnabledCallback cb) {
		Register(t, menu, urlPrefix, atFront, name, title, fullOnly, cb, null);
	}
	
	public virtual void Register(Toadlet t, string menu, string urlPrefix, bool atFront, string name, string title, bool fullOnly, ILinkEnabledCallback cb, IFredPluginL10n l10n) {
		ToadletElement te = new ToadletElement(t, urlPrefix, menu, name);
		lock (toadlets) {
			if(atFront) toadlets.AddFirst(te);
			else toadlets.AddLast(te);
			t.container = this;
		}
		if (menu != null && name != null) {
			pageMaker.AddNavigationLink(menu, urlPrefix, name, title, fullOnly, cb, l10n);
		}
	}
	
	public virtual void RegisterMenu(string link, string name, string title, IFredPluginL10n plugin) {
		pageMaker.AddNavigationCategory(link, name, title, plugin);
	}

	public virtual void Unregister(Toadlet t) {
		ToadletElement e = null;
		lock (toadlets) {
			for(IRemovableIterator<ToadletElement> i=toadlets.Iterator();i.HasNext();) {
				e = i.Next();
				if(e.t == t) {
					i.Remove();
					break;
				}
			}
		}
		if(e != null && e.t == t) {
			if(e.menu != null && e.name != null) {
				pageMaker.RemoveNavigationLink(e.menu, e.name);
			}
		}
	}
	
	public virtual StartupToadlet GetStartupToadlet() {
		return startupToadlet;
	}
	
	public virtual bool FproxyHasCompletedWizard() {
		return fproxyHasCompletedWizard;
	}
	
	public virtual Toadlet FindToadlet(JavaURI uri) {
		string path = uri.GetPath();

		// Show the wizard until dismissed by the user (See bug #2624)
		NodeClientCore core = this.core;
		if(core != null && core.GetNode() != null && !fproxyHasCompletedWizard) {
			//If the user has not completed the wizard, only allow access to the wizard and static
			//resources. Anything else redirects to the first page of the wizard.
			if (!(path.JStartsWith(FirstTimeWizardToadlet.TOADLET_URL) ||
			      path.JStartsWith(FirstTimeWizardNewToadlet.TOADLET_URL) ||
			      path.JStartsWith(Freenet.Clients.Http.StaticToadlet.ROOT_URL) ||
			      path.JStartsWith(Freenet.Clients.Http.ExternalLinkToadlet.PATH) ||
			      path.JEquals("/favicon.ico"))) {
				try {
					throw new PermanentRedirectException(new JavaURI(null, null, null, -1, FirstTimeWizardToadlet.TOADLET_URL, uri.GetQuery(), null));
				} catch(URISyntaxException e) { throw new Exception(e.Message, e); }
			}
		}

		lock (toadlets) {
			foreach (ToadletElement te in toadlets) {
				if(path.JStartsWith(te.prefix))
					return te.t;
				if(!te.prefix.JIsEmpty() && te.prefix.JCharAt(te.prefix.Length-1) == '/') {
					if(path.JEquals(te.prefix.JSubstring(0, te.prefix.Length-1))) {
						JavaURI newURI;
						try {
							newURI = new JavaURI(te.prefix);
						} catch (URISyntaxException e) {
							throw new Exception(e.Message, e);
						}
						throw new PermanentRedirectException(newURI);
					}
				}
			}
		}
		return null;
	}

	public virtual void Run() {
		bool finishedStartup = false;
		while(true) {
			lock (this) {
				while(fproxyConnections > maxFproxyConnections) {
					try {
						Monitor.Wait(this);
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
				if((!finishedStartup) && this.finishedStartup)
					finishedStartup = true;
				if(myThread == null) return;
			}
			System.Net.Sockets.Socket conn = networkInterface.Accept();
			if (WrapperManager.HasShutdownHookBeenTriggered())
				return;
            if(conn == null)
                continue; // timeout
            if(logMINOR)
                Logger.Minor(this, "Accepted connection");
            SocketHandler sh = new SocketHandler(this, conn, finishedStartup);
            sh.Start();
		}
	}
	
	public partial class SocketHandler : IPrioRunnable {
	internal SimpleToadletServer outer;


		internal System.Net.Sockets.Socket sock;
		internal bool finishedStartup;
		
		public SocketHandler(SimpleToadletServer outer, System.Net.Sockets.Socket conn, bool finishedStartup) { this.outer = outer;
			this.sock = conn;
			this.finishedStartup = finishedStartup;
		}

		internal virtual void Start() {
			if(finishedStartup)
				outer.executor.Execute(this, "HTTP socket handler@"+GetHashCode());
			else
				new JavaThread(this).Start();
            lock (outer) {
            	outer.fproxyConnections++;
            }
		}
		
		public virtual void Run() {
			if(logMINOR) Logger.Minor(this, "Handling connection");
			try {
				Freenet.Clients.Http.ToadletContextImpl.Handle(sock, outer, outer.pageMaker, outer.GetUserAlertManager(), outer.bookmarkManager);
			} catch (Exception t) {
				Console.Error.WriteLine("Caught in SimpleToadletServer: "+t);
				t.PrintStackTrace();
				Logger.Error(this, "Caught in SimpleToadletServer: "+t, t);
			} finally {
	            lock (outer) {
	            	outer.fproxyConnections--;
	            	Monitor.PulseAll(outer);
	            }
			}
			if(logMINOR) Logger.Minor(this, "Handled connection");
		}

		public virtual int GetPriority() {
			return NativeThread.HIGH_PRIORITY-1;
		}

	}

	public virtual THEME GetTheme() {
		return this.cssTheme;
	}

	public virtual UserAlertManager GetUserAlertManager() {
		NodeClientCore core = this.core;
		if(core == null) return null;
		return core.GetAlerts();
	}

	public virtual void SetCSSName(THEME theme) {
		this.cssTheme = theme;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool SendAllThemes() {
		return this.sendAllThemes;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsAdvancedModeEnabled() {
		return this.advancedModeEnabled;
	}
	
	public virtual void SetAdvancedMode(bool enabled) {
		lock (this) {
			if(advancedModeEnabled == enabled) return;
			advancedModeEnabled = enabled;
		}
		core.GetNode().GetConfig().Store();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsFProxyJavascriptEnabled() {
		return this.fProxyJavascriptEnabled;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void EnableFProxyJavascript(bool b){
		fProxyJavascriptEnabled = b;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsFProxyWebPushingEnabled() {
		return this.fProxyWebPushingEnabled;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void EnableFProxyWebPushing(bool b){
		fProxyWebPushingEnabled = b;
	}

	public virtual string GetFormPassword() {
		if(core == null) return "";
		return core.GetFormPassword();
	}

	public virtual bool IsAllowedFullAccess(InetAddress remoteAddr) {
		return this.allowedFullAccess.Allowed(remoteAddr);
	}
	
	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("SimpleToadletServer."+key, pattern, value);
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("SimpleToadletServer."+key);
	}

	public virtual HTMLNode AddFormChild(HTMLNode parentNode, string target, string id) {
		HTMLNode formNode =
			parentNode.AddChild("div")
			.AddChild("form", new string[] { "action", "method", "enctype", "id",  "accept-charset" }, 
					new string[] { target, "post", "multipart/form-data", id, "utf-8"} );
		formNode.AddChild("input", new string[] { "type", "name", "value" }, 
				new string[] { "hidden", "formPassword", GetFormPassword() });
		
		return formNode;
	}

	public virtual void SetBucketFactory(IBucketFactory tempBucketFactory) {
		this.bf = tempBucketFactory;
	}

	public virtual bool IsEnabled() {
		return myThread != null;
	}

	public virtual BookmarkManager GetBookmarks() {
		return bookmarkManager;
	}

	public virtual FreenetURI[] GetBookmarkURIs() {
		if(bookmarkManager == null) return new FreenetURI[0];
		return bookmarkManager.GetBookmarkURIs();
	}

	public virtual bool EnablePersistentConnections() {
		return enablePersistentConnections;
	}

	public virtual bool EnableInlinePrefetch() {
		return enableInlinePrefetch;
	}

	public virtual bool EnableExtendedMethodHandling() {
		return enableExtendedMethodHandling;
	}

	public virtual bool EnableCachingForChkAndSskKeys() {
		return enableCachingForChkAndSskKeys;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool AllowPosts() {
		return !(bf is ArrayBucketFactory);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IBucketFactory GetBucketFactory() {
		return bf;
	}
	


	public virtual bool EnableActivelinks() {
		return enableActivelinks;
	}



	public virtual bool DisableProgressPage() {
		return disableProgressPage;
	}



	public virtual PageMaker GetPageMaker() {
		return pageMaker;
	}
	
	public virtual ITicker GetTicker(){
		return core.GetNode().GetTicker();
	}
	
	public virtual NodeClientCore GetCore(){
		return core;
	}
	
	private REFILTER_POLICY refilterPolicy;

	public virtual REFILTER_POLICY GetReFilterPolicy() {
		return refilterPolicy;
	}

	public virtual FileInfo GetOverrideFile() {
		return cssOverride;
	}

	public virtual string GetURL() {
		return GetURL(null);
	}

	public virtual string GetURL(string host) {
		StringBuilder sb = new StringBuilder();
		if(ssl)
			sb.Append("https");
		else
			sb.Append("http");
		sb.Append("://");
		if(host == null)
			host = "127.0.0.1";
		sb.Append(host);
		sb.Append(":");
		sb.Append(this.port);
		sb.Append("/");
		return sb.ToString();
	}

	public virtual bool IsSSL() {
		return ssl;
	}

	//
	// LINKFILTEREXCEPTIONPROVIDER METHODS
	//

	/**
	 * {@inheritDoc}
	 */
	public virtual bool IsLinkExcepted(JavaURI link) {
		Toadlet toadlet = null;
		try {
			toadlet = FindToadlet(link);
		} catch (PermanentRedirectException pre1) {
			/* ignore. */
		}
		if (toadlet is ILinkFilterExceptedToadlet) {
			return ((ILinkFilterExceptedToadlet) toadlet).IsLinkExcepted(link);
		}
		return false;
	}



	public virtual long GenerateUniqueID() {
		// FIXME increment a counter?
		return random.NextLong();
	}

	public virtual PushDataManager GetPushDataManager() {
		return pushDataManager;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon1(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override bool Get() {
						return outer.sendAllThemes;
					}

					public override void Set(bool val) {
						outer.sendAllThemes = val;
					}
				
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon2 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon2(SimpleToadletServer outer) : base() { this.outer = outer; }

					public override bool Get() {
						return outer.enableExtendedMethodHandling;
					}

					public override void Set(bool val) {
						if(Get().JEquals(val)) return;
						outer.enableExtendedMethodHandling = val;
					}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon3 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon3(SimpleToadletServer outer) : base() { this.outer = outer; }

					public override bool Get() {
						return outer.fproxyHasCompletedWizard;
					}

					public override void Set(bool val) {
						if(Get().JEquals(val)) return;
						outer.fproxyHasCompletedWizard = val;
					}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon4 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon4(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override bool Get() {
						return outer.disableProgressPage;
					}

					public override void Set(bool val) {
						outer.disableProgressPage = val;
					}
			
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon5 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon5(SimpleToadletServer outer) : base() { this.outer = outer; }

				public override bool Get() {
					return SimpleToadletServer.isPanicButtonToBeShown;
				}
			
				public override void Set(bool value) {
					if(value == SimpleToadletServer.isPanicButtonToBeShown) return;
					else	SimpleToadletServer.isPanicButtonToBeShown = value;
				}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon6 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon6(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override bool Get() {
						return SimpleToadletServer.noConfirmPanic;
					}

					public override void Set(bool val) {
						if(val == SimpleToadletServer.noConfirmPanic) return;
						else SimpleToadletServer.noConfirmPanic = val;
					}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon7 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon7(SimpleToadletServer outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.publicGatewayMode;
			}

			public override void Set(bool val) {
				if(outer.publicGatewayMode == val) return;
				outer.publicGatewayMode = val;
				throw new NodeNeedRestartException(L10n("publicGatewayModeNeedsRestart"));
			}
			
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon8 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon8(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override bool Get() {
						lock (outer) {
							return outer.enablePersistentConnections;
						}
					}

					public override void Set(bool val) {
						lock (outer) {
							outer.enablePersistentConnections = val;
						}
					}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon9 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon9(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override bool Get() {
						lock (outer) {
							return outer.enableInlinePrefetch;
						}
					}

					public override void Set(bool val) {
						lock (outer) {
							outer.enableInlinePrefetch = val;
						}
					}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon10 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon10(SimpleToadletServer outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.enableActivelinks;
			}

			public override void Set(bool val) {
				outer.enableActivelinks = val;
			}
			
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon11 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon11(SimpleToadletServer outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.enableCachingForChkAndSskKeys;
			}

			public override void Set(bool value) {
				outer.enableCachingForChkAndSskKeys = value;
			}
		
		public bool JGet() => Get();
}

	public partial class StringCallback_Anon1 : StringCallback {
	internal SimpleToadletServer outer;

		internal StringCallback_Anon1(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override string Get() {
						return outer.allowedFullAccess.GetAllowedHosts();
					}

					public override void Set(string val) {
						try {
						outer.allowedFullAccess.SetAllowedHosts(val);
						} catch(ArgumentException e) {
							throw new InvalidConfigValueException(e);
						}
					}
			
		
		public string JGet() => Get();
}

	public partial class BooleanCallback_Anon12 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon12(SimpleToadletServer outer) : base() { this.outer = outer; }

					public override bool Get() {
						return outer.doRobots;
					}
					public override void Set(bool val) {
						outer.doRobots = val;
					}
		
		public bool JGet() => Get();
}

	public partial class IntCallback_Anon1 : IntCallback {
	internal SimpleToadletServer outer;

		internal IntCallback_Anon1(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override int Get() {
						lock (outer) {
							return outer.maxFproxyConnections;
						}
					}

					public override void Set(int val) {
						lock (outer) {
							outer.maxFproxyConnections = val;
							Monitor.PulseAll(outer);
						}
					}
			
		
		public int JGet() => Get();
}

	public partial class IntCallback_Anon2 : IntCallback {
	internal SimpleToadletServer outer;

		internal IntCallback_Anon2(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override int Get() {
						return HTMLFilter.metaRefreshSamePageMinInterval;
					}

					public override void Set(int val)
							{
						if(val < -1) throw new InvalidConfigValueException("-1 = disabled, 0+ = set a minimum interval"); // FIXME l10n
						HTMLFilter.metaRefreshSamePageMinInterval = val;
					}
		
		public int JGet() => Get();
}

	public partial class IntCallback_Anon3 : IntCallback {
	internal SimpleToadletServer outer;

		internal IntCallback_Anon3(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override int Get() {
						return HTMLFilter.metaRefreshRedirectMinInterval;
					}

					public override void Set(int val)
							{
						if(val < -1) throw new InvalidConfigValueException("-1 = disabled, 0+ = set a minimum interval"); // FIXME l10n
						HTMLFilter.metaRefreshRedirectMinInterval = val;
					}
		
		public int JGet() => Get();
}

	public partial class BooleanCallback_Anon13 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon13(SimpleToadletServer outer) : base() { this.outer = outer; }


					public override bool Get() {
						return HTMLFilter.embedM3uPlayer;
					}

					public override void Set(bool val) {
						HTMLFilter.embedM3uPlayer = val;
					}
				
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon14 : BooleanCallback {
	internal SimpleToadletServer outer;

		internal BooleanCallback_Anon14(SimpleToadletServer outer) : base() { this.outer = outer; }

					public override bool Get() {
						return outer.fetchKeyBoxAboveBookmarks;
					}

					public override void Set(bool val) {
						if(Get().JEquals(val)) return;
						outer.fetchKeyBoxAboveBookmarks = val;
					}
				
		public bool JGet() => Get();
}

	public partial class SecurityLevelListener_Anon1 : ISecurityLevelListener<NETWORK_THREAT_LEVEL> {
	internal SimpleToadletServer outer;

		internal SecurityLevelListener_Anon1(SimpleToadletServer outer) { this.outer = outer; }


			public virtual void OnChange(NETWORK_THREAT_LEVEL oldLevel,
					NETWORK_THREAT_LEVEL newLevel) {
				// At LOW, we do ACCEPT_OLD.
				// Otherwise we do RE_FILTER.
				// But we don't change it unless it changes from LOW to not LOW.
				if(newLevel == NETWORK_THREAT_LEVEL.LOW && newLevel != oldLevel) {
					outer.refilterPolicy = REFILTER_POLICY.ACCEPT_OLD;
				} else if(oldLevel == NETWORK_THREAT_LEVEL.LOW && newLevel != oldLevel) {
					outer.refilterPolicy = REFILTER_POLICY.RE_FILTER;
				}
			}
			
		
	}

	public partial class SecurityLevelListener_Anon2 : ISecurityLevelListener<PHYSICAL_THREAT_LEVEL> {
	internal SimpleToadletServer outer;

		internal SecurityLevelListener_Anon2(SimpleToadletServer outer) { this.outer = outer; }


			public virtual void OnChange(PHYSICAL_THREAT_LEVEL oldLevel, PHYSICAL_THREAT_LEVEL newLevel) {
				if(newLevel != oldLevel && newLevel == PHYSICAL_THREAT_LEVEL.LOW) {
					isPanicButtonToBeShown = false;
				} else if(newLevel != oldLevel) {
					isPanicButtonToBeShown = true;
				}
			}
			
		
	}
}
