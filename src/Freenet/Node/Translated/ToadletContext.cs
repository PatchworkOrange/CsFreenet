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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * Object represents context for a single request. Is used as a token,
 * when the Toadlet wants to e.g. write a reply.
 */
public partial interface IToadletContext {

    /**
     * Write reply headers for generated content (web interface pages) and redirects etc.
     * @param code HTTP code.
     * @param desc HTTP code description.
     * @param mvt Any extra headers. Can be null.
     * @param mimeType The MIME type of the reply.
     * @param length The length of the reply.
     * @param forceDisableJavascript Disable javascript even if it is enabled for the web interface
     * as a whole.
     */
    void SendReplyHeaders(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length) ;
    
    /**
     * Write reply headers for generated content (web interface pages) and redirects etc.
     * @param code HTTP code.
     * @param desc HTTP code description.
     * @param mvt Any extra headers. Can be null.
     * @param mimeType The MIME type of the reply.
     * @param length The length of the reply.
     * @param forceDisableJavascript Disable javascript even if it is enabled for the web interface
     * as a whole.
     */
    void SendReplyHeaders(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length, bool forceDisableJavascript) ;
    
    /**
     * @deprecated
     * Write reply headers for either generated content (web interface pages) or static content.
     * Callers should use either sendReplyHeaders() or sendReplyHeadersStatic()!
     */
    void SendReplyHeaders(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length, JavaDate mTime) ;
    
	/**
	 * Write reply headers with a customised modification time for static content.
	 * @param code HTTP code.
	 * @param desc HTTP code description.
	 * @param mvt Any extra headers. Can be null.
	 * @param mimeType The MIME type of the reply.
	 * @param length The length of the reply.
	 * @param mTime The modification time of the data being sent.
	 */
	void SendReplyHeadersStatic(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length, JavaDate mTime) ;
	
	/**
	 * Write reply headers for content downloaded from Freenet. Progress bars etc are not content 
	 * downloaded from Freenet, so are rendered using sendReplyHeaders(). For content downloaded 
	 * from Freenet we send headers which absolutely forbid Javascript, even if it somehow got 
	 * through the content filter.
	 * @param code HTTP code.
	 * @param desc HTTP code description.
	 * @param mvt Any extra headers. Can be null.
	 * @param mimeType The MIME type of the reply.
	 * @param length The length of the reply.
	 */
	void SendReplyHeadersFProxy(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length) ;

	/**
	 * Write data. Note you must send reply headers first.
	 */
	void WriteData(byte[] data, int offset, int length) ;

	/**
	 * Force a disconnection after handling this request. Used only when a throwable was thrown and we don't know
	 * what the state of the connection is. FIXME we could handle this better by remembering whether headers have
	 * been sent, how long the attached data should be, how much data has been sent etc.
	 */
	void ForceDisconnect();
	
	/**
	 * Convenience method that simply calls {@link #writeData(byte[], int, int)}.
	 * 
	 * @param data
	 *            The data to write
	 * @throws ToadletContextClosedException
	 *             if the context has already been closed
	 * @throws IOException
	 *             if an I/O error occurs
	 */
	void WriteData(byte[] data) ;

	/**
	 * Write data from a bucket. You must send reply headers first.
	 *
	 * @param data The Bucket which contains the data. This function
	 *        assumes ownership of the Bucket, calling free() on it
	 *        when done. If this behavior is undesired, callers can
	 *        wrap their Bucket in a NoFreeBucket.
	 *
	 * @see freenet.support.io.NoFreeBucket
	 */
	void WriteData(IBucket data) ;
	
	/**
	 * Get the page maker object.
	 */
	PageMaker GetPageMaker();
	
	/**
	 * Get the form password required for "dangerous" operations.
	 */
	string GetFormPassword();

	/**
	 * Check a request for the form password, and send an error to the client if the password is
	 * not valid.
	 * @param request The request to check.
	 * @param redirectTo The location to redirect to if the password is not set.
	 * 
	 * @return Whether the request contains a valid form password
	 */
	bool CheckFormPassword(IHTTPRequest request, string redirectTo) ;
	
	/**
	 * Check a request for the form password, and send an error to the client if the password is
	 * not valid.
	 * @param request The request to check.
	 * @return Whether the request contains a valid form password
	 * @throws ToadletContextClosedException
	 * @throws IOException
	 */
	bool CheckFormPassword(IHTTPRequest request) ;

	/** Check a request for the form password. Some Toadlet's will want to e.g. send a confirmation page
	 * using the submitted data if the form password isn't present. 
	 * @throws IOException */
	bool HasFormPassword(IHTTPRequest request) ;
	
	   
    /**
     * Check a context for whether {@link #isAllowedFullAccess()} is true.
     * 
     * If it is false, an error page is sent to the client, and false is returned.
     * You can then abort processing of the request.
     * 
     * @return The return value of {@link #isAllowedFullAccess()}.
     * @throws IOException See {@link Toadlet#sendUnauthorizedPage(ToadletContext)}
     * @throws ToadletContextClosedException See {@link Toadlet#sendUnauthorizedPage(ToadletContext)}
     */
    bool CheckFullAccess(Toadlet toadlet) ;
    
	/**
	 * Get the user alert manager.
	 */
	UserAlertManager GetAlertManager();
	
	/**
	 * Get the bookmark manager.
	 */
	BookmarkManager GetBookmarkManager();

	IBucketFactory GetBucketFactory();
	
	MultiValueTable<string, string> GetHeaders();
	
	/**
	 * Get an existing {@link Cookie} (sent by the client) from the headers.
	 */
	ReceivedCookie GetCookie(JavaURI domain, JavaURI path, string name) ;
	
	/**
	 * Set a {@link Cookie}, it will be sent with the reply headers to the client.
	 */
	void SetCookie(Cookie newCookie);

	/**
	 * Add a form node to an HTMLNode under construction. This will have the correct enctype and 
	 * formPassword set already, so all the caller needs to do is add its specific fields.
	 * @param parentNode The parent HTMLNode.
	 * @param target Where the form should be POSTed to.
	 * @param id HTML name for the form for stylesheet/script access. Will be added as both id and name.
	 * @return The form HTMLNode.
	 */
	HTMLNode AddFormChild(HTMLNode parentNode, string target, string id);

	/** Is this Toadlet allowed full access to the node, including the ability to reconfigure it,
	 * restart it etc? */
	bool IsAllowedFullAccess();
	
	/**
	 * Is the web interface in advanced mode?
	 */
	bool IsAdvancedModeEnabled();

	/**
	 * Return a robots.txt excluding all spiders and other non-browser HTTP clients?
	 */
	bool DoRobots();

	IToadletContainer GetContainer();

	bool DisableProgressPage();
	
	Toadlet ActiveToadlet();
	
	/** Returns the unique id of this request
	 * @return The unique id*/
	public string GetUniqueId();
	
	public JavaURI GetUri();
	
	/** What to do when we find cached data on the global queue but it's already been 
	 * filtered, and we want a filtered copy. */
	REFILTER_POLICY GetReFilterPolicy();
}

