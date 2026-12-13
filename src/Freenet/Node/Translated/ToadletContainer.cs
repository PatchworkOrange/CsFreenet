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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/** Interface for toadlet containers. Toadlets should register here. */
public partial interface IToadletContainer {
	
	/** Register a Toadlet. All requests whose URL starts with the given
	 * prefix will be passed to this toadlet.
     * @param t the toadlet to register
     * @param menu the menu category to register a navigation link with with. It is
     *        most likely also a l10n key, though that is irrelevant to this method.
     * @param urlPrefix the prefix that the Toadlet will serve; should be a path like
     *        /foo/bar/baz, most likely the string returned by the toadlet's path() method
     * @param atFront If true, this Toadlet will take precedence over any other
     *        previously-registered Toadlet whose urlPrefix also matches. Otherwise,
     *        the other matching Toadlet is used instead.
     * @param fullOnly Whether or not the navigation link is shown when the http client
     *        does not have full security access. Note that passing false does not prevent
     *        the Toadlet from receiving requests under urlPrefix, so Toadlet authors
     *        are advised to check for full access themselves, possibly returning a
     *        403 error code.
	 */
	public void Register(Toadlet t, string menu, string urlPrefix, bool atFront, bool fullAccessOnly);

    /**
     * Registers a Toadlet and optionally adds a navigation link to the menu. All
     * requests whose URL starts with the given prefix will be given to this Toadlet.
     * If either the menu or the name parameter is null, then no navigation link
     * is be registered for the Toadlet and the title, fullOnly, cb, and l10n
     * parameters are ignored.
     *
     * @param t the toadlet to register
     * @param menu the menu category to register a navigation link with with. It is
     *        most likely also a l10n key, though that is irrelevant to this method.
     * @param urlPrefix the prefix that the Toadlet will serve; should be a path like
     *        /foo/bar/baz, most likely the string returned by the toadlet's path() method
     * @param atFront If true, this Toadlet will take precedence over any other
     *        previously-registered Toadlet whose urlPrefix also matches. Otherwise,
     *        the other matching Toadlet is used instead.
     * @param name A l10n key used for the navigation link label.
     * @param title A l10n key used for the navigation link tooltip.
     * @param fullOnly Whether or not the navigation link is shown when the http client
     *        does not have full security access. Note that passing false does not prevent
     *        the Toadlet from receiving requests under urlPrefix, so Toadlet authors
     *        are advised to check for full access themselves, possibly returning a
     *        403 error code.
     * @param cb A LinkEnabledCalback, allowing fine control of when the navigation
     *        link is visible and when it isn't. Passing null means it is always visible.
     */
	public void Register(Toadlet t, string menu, string urlPrefix, bool atFront, string name, string title, bool fullOnly, ILinkEnabledCallback cb);

	/**
	 * Registers a Toadlet and optionally adds a navigation link to the menu. All
	 * requests whose URL starts with the given prefix will be given to this Toadlet.
	 * If either the menu or the name parameter is null, then no navigation link
	 * is be registered for the Toadlet and the title, fullOnly, cb, and l10n
	 * parameters are ignored.
	 *
	 * @param t the toadlet to register
	 * @param menu the menu category to register a navigation link with with. It is
	 *        most likely also a l10n key, though that is irrelevant to this method.
	 * @param urlPrefix the prefix that the Toadlet will serve; should be a path like
	 *        /foo/bar/baz, most likely the string returned by the toadlet's path() method
	 * @param atFront If true, this Toadlet will take precedence over any other
	 *        previously-registered Toadlet whose urlPrefix also matches. Otherwise,
	 *        the other matching Toadlet is used instead.
	 * @param name A l10n key used for the navigation link label.
	 * @param title A l10n key used for the navigation link tooltip.
	 * @param fullOnly Whether or not the navigation link is shown when the http client
	 *        does not have full security access. Note that passing false does not prevent
	 *        the Toadlet from receiving requests under urlPrefix, so Toadlet authors
	 *        are advised to check for full access themselves, possibly returning a
	 *        403 error code.
	 * @param cb A LinkEnabledCalback, allowing fine control of when the navigation
	 *        link is visible and when it isn't. Passing null means it is always visible.
	 * @param l10n A FredPluginL10n instance for translating the name and title parameters.
	 *        May be null.
	 */
	public void Register(Toadlet t, string menu, string urlPrefix, bool atFront, string name, string title, bool fullOnly, ILinkEnabledCallback cb, IFredPluginL10n l10n);
	
	public void Unregister(Toadlet t);
	
	/**
	 * Find a Toadlet by URI.
	 * @throws URISyntaxException 
	 * @throws RedirectException 
	 * @throws PermanentRedirectException 
	 */
	public Toadlet FindToadlet(JavaURI uri) ;
	
	/**
	 * Get the name of the theme to be used by all the Toadlets
	 */
	public THEME GetTheme();
	
	/**
	 * Get the form password
	 */
	public string GetFormPassword();

	/** Is the given IP address allowed full access to the node? */
	public bool IsAllowedFullAccess(InetAddress remoteAddr);

	/** Whether to tell spiders to go away */
	public bool DoRobots();

	public HTMLNode AddFormChild(HTMLNode parentNode, string target, string name);

	public bool EnablePersistentConnections();

	public bool EnableInlinePrefetch();

	public bool EnableExtendedMethodHandling();

	bool EnableCachingForChkAndSskKeys();

	/** Get the BucketFactory */
	public IBucketFactory GetBucketFactory();

	/** Can we deal with POSTs yet? */
	public bool AllowPosts();
	
	/** Was public-gateway mode enabled on startup? (Changing it won't take
	 * effect until restart because of bookmark-related issues). 
	 * If so, users with full access will still be able to configure the 
	 * node etc, but everyone else will not have access to the download 
	 * queue or anything else that might conceivably result in a DoS. */
	public bool PublicGatewayMode();

	public bool EnableActivelinks();
	
	public bool SendAllThemes();
	
	public bool IsFProxyJavascriptEnabled();

	public bool IsFProxyWebPushingEnabled();

	public bool DisableProgressPage();

	public PageMaker GetPageMaker();
	
	public bool IsAdvancedModeEnabled();
	
	public void SetAdvancedMode(bool enabled);
	
	public bool FproxyHasCompletedWizard();

	/** What to do when we find cached data on the global queue but it's already been 
	 * filtered, and we want a filtered copy. */
	public REFILTER_POLICY GetReFilterPolicy();

	public FileInfo GetOverrideFile();

	public string GetURL();

	public string GetURL(string host);

	public bool IsSSL();

	/** Create a unique ID for a ToadletContext */
	public long GenerateUniqueID();

}
