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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * API similar to Servlets. Originally the reason for not using servlets was to support
 * continuations, but that hasn't been implemented, and modern servlets do support continuations
 * anyway. Also it was supposed to be simpler, which may not be true any more. Many plugins wrap
 * their own API around this!
 * FIXME consider using servlets.
 *
 * Important API complexity: The methods for handling the actual requests are synthetic:
 *
 * Methods are handled via handleMethodGET/POST/whatever ( URI uri, HTTPRequest request, ToadletContext ctx )
 * Typically this throws IOException and ToadletContextClosedException.
 */
public abstract partial class Toadlet {

	/** Handle a GET request.
	 * Other methods are accessed via handleMethodPOST etc, invoked via reflection. But all toadlets
	 * are expected to support GET.
	 * @param uri The URI being fetched.
	 * @param request The original HTTPRequest, convenient for e.g. fetching ?blah=blah parameters.
	 * @param ctx The request context. Mainly used for sending a reply; this identifies which
	 * request we are replying to. Also gives access to lots of important objects e.g. PageMaker. */
	public abstract void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) ;

	public const string HANDLE_METHOD_PREFIX = "HandleMethod";

	public abstract string Path();

	/**
	 * Primary purpose of this function is being overridden in your Toadlet implementations - for the following purpose:
	 *
	 * When displaying this Toadlet, the web interface should show the menu from which it was selected as opened, and mark the
	 * appropriate entry as selected in the menu. This function may return the Toadlet whose menu shall be opened and whose
	 * entry shall be marked as selected in the menu.
	 *
	 * It is necessary to have this function instead of just marking <code>Toadlet.this</code> as selected:
	 * Some Toadlets won't be added to a menu. They will be only accessible through other Toadlets. For example
	 * a Toadlet for deleting a single download might only be accessible through the Toadlet which shows all downloads.
	 * For still being able to figure out the menu entry through which those so-called invisible Toadlets where accessed,
	 * this function is necessary.
	 *
	 * @param context Can be used to decide the return value, for example to check session cookies using {@link SessionManager}.
     * @return
     *     The result of {@link #showAsToadlet()}, which is <code>this</code> by default.<br>
     *     This behavior is for backwards compatibility with existing code which overrides that
     *     function.<br><br>
     *
     *     Override this function to return something else for invisible Toadlets as explained
     *     above.
	 */
	public virtual Toadlet ShowAsToadlet(IToadletContext context) {
	    return ShowAsToadlet();
	}

	/**
	 * @deprecated Use {@link #showAsToadlet(ToadletContext)} instead. Internally fred will always call that function, which calls this function by default,
	 *             so old code which only overrides this function still works.
	 *             TODO: When removing this deprecated function, change {@link #showAsToadlet(ToadletContext)} to return <code>this</code> by default, as
	 *             already specified in its JavaDoc.
	 * @return <code>this</code>
	 */
	public virtual Toadlet ShowAsToadlet() {
        // DO NOT CHANGE THIS ANYMORE: Otherwise showAsToadlet(ToadletContext) will not follow the
        // contract of its JavaDoc.
        return this;
	}

	/**
	 * Override to return true if the toadlet should handle POSTs that don't have the correct form
	 * password. Otherwise they will be rejected and not passed to the toadlet.
	 */
	public virtual bool AllowPOSTWithoutPassword() {
		return false;
	}

	protected internal Toadlet(IHighLevelSimpleClient client) {
		this.client = client;
	}

	internal IHighLevelSimpleClient client;
	internal IToadletContainer container;

	private string supportedMethodsCache;

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("Toadlet."+key, new string[] { pattern }, new string[] { value });
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("Toadlet."+key);
	}

	/**
	 * Which methods are supported by this Toadlet.
	 * Should return a string containing the methods supported, separated by commas
	 * For example: "GET, PUT" (in which case both 'handleMethodGET()' and 'handleMethodPUT()'
	 * must be implemented).
	 *
	 * IMPORTANT: This will discover inherited methods because of getMethod()
	 * below. If you do not want to expose a method implemented by a parent
	 * class, then *OVERRIDE THIS METHOD*.
	 */
	public virtual string FindSupportedMethods() {
		if (supportedMethodsCache == null) {
			System.Reflection.MethodInfo[] methlist = this.GetType().GetMethods();
			StringBuilder sb = new StringBuilder();
			foreach (System.Reflection.MethodInfo m in methlist) {
				string name = m.Name;
				if (name.JStartsWith(HANDLE_METHOD_PREFIX)) {
					sb.Append(name.JSubstring(HANDLE_METHOD_PREFIX.Length));
					sb.Append(", ");
				}
			}
			if (sb.Length >= 2) {
				// remove last ", "
				sb.JDeleteCharAt(sb.Length-1);
				sb.JDeleteCharAt(sb.Length-1);
			}
			supportedMethodsCache = sb.ToString();
		}
		return supportedMethodsCache;
	}

	/**
	 * Client calls from the above messages to run a Freenet request.
	 * This method may block (or suspend).
	 * @param maxSize Maximum length of returned content.
	 * @param clientContext Client context object. This should be the same for any group of related requests, but different
	 * for any two unrelated requests. Request selection round-robin's over these, within any priority and retry count class,
	 * and above the level of individual block fetches.
	 */
	internal virtual FetchResult Fetch(FreenetURI uri, long maxSize, IRequestClient clientContext, FetchContext fctx) {
		// For now, just run it blocking.
		FetchWaiter fw = new FetchWaiter(clientContext);
		ClientGetter getter = client.Fetch(uri, 1, fw, fctx);
		return fw.WaitForCompletion();

	}
	/**
	 * Returns a default FetchContext
	 * @param maxSize The maximum allowable size of the fetch's result
	 * @return A default FetchContext
	 */
	internal virtual FetchContext GetFetchContext(long maxSize, string schemeHostAndPort) {
		//We want to retrieve a FetchContext we may override
		return client.GetFetchContext(maxSize, schemeHostAndPort);
	}

	internal virtual FreenetURI Insert(InsertBlock insert, string filenameHint, bool getCHKOnly) {
		// For now, just run it blocking.
		insert.desiredURI.CheckInsertURI();
		return client.Insert(insert, getCHKOnly, filenameHint);
	}

	/**
	 * Write an HTTP response, e.g. a page, an image, an error message, with no special headers.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param mimeType The MIME type of the data we are returning.
	 * @param desc The HTTP response description for the code.
	 * @param data The data to write as the response body.
	 * @param offset The offset within data of the first byte to send.
	 * @param length The number of bytes of data to send as the response body.
	 */
	protected internal virtual void WriteReply(IToadletContext ctx, int code, string mimeType, string desc, byte[] data, int offset, int length) {
		ctx.SendReplyHeaders(code, desc, null, mimeType, length);
		ctx.WriteData(data, offset, length);
	}

	/**
	 * Write an HTTP response, e.g. a page, an image, an error message, with no special headers.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param mimeType The MIME type of the data we are returning.
	 * @param desc The HTTP response description for the code.
	 * @param data The Bucket which contains the reply data. This
	 *        function assumes ownership of the Bucket, calling free()
	 *        on it when done. If this behavior is undesired, callers
	 *        can wrap their Bucket in a NoFreeBucket.
	 *
	 * @see freenet.support.io.NoFreeBucket
	 */
	protected internal virtual void WriteReply(IToadletContext ctx, int code, string mimeType, string desc, IBucket data) {
		WriteReply(ctx, code, mimeType, desc, null, data);
	}

	/**
	 * Write an HTTP response, e.g. a page, an image, an error message, possibly with custom
	 * headers, for example, we may want to send a redirect, or a file with a specified filename.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param mimeType The MIME type of the data we are returning.
	 * @param desc The HTTP response description for the code.
	 * @param headers The additional HTTP headers to send.
	 * @param data The Bucket which contains the reply data. This
	 *        function assumes ownership of the Bucket, calling free()
	 *        on it when done. If this behavior is undesired, callers
	 *        can wrap their Bucket in a NoFreeBucket.
	 *
	 * @see freenet.support.io.NoFreeBucket
	 */
	protected internal virtual void WriteReply(IToadletContext context, int code, string mimeType, string desc, MultiValueTable<string, string> headers, IBucket data) {
		context.SendReplyHeaders(code, desc, headers, mimeType, data.Size());
		context.WriteData(data);
	}

	/**
	 * Write a text-based HTTP response, e.g. a page or an error message, with no special headers.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param mimeType The MIME type of the data we are returning.
	 * @param desc The HTTP response description for the code.
	 * @param reply The reply data, as a String (so only use this for text-based replies, e.g.
	 * HTML, plain text etc).
	 */
	protected internal virtual void WriteReply(IToadletContext ctx, int code, string mimeType, string desc, string reply) {
		WriteReply(ctx, code, mimeType, desc, null, reply, false);
	}

	/**
	 * Write an HTTP response as HTML.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param desc The HTTP response description for the code.
	 * @param reply The HTML page, as a String.
	 */
	protected internal virtual void WriteHTMLReply(IToadletContext ctx, int code, string desc, string reply) {
		WriteReply(ctx, code, "text/html; charset=utf-8", desc, null, reply, false);
	}

	/**
	 * Write an HTTP response as plain text.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param desc The HTTP response description for the code.
	 * @param reply The text of the page, as a String.
	 */
	protected internal virtual void WriteTextReply(IToadletContext ctx, int code, string desc, string reply) {
		WriteReply(ctx, code, "text/plain; charset=utf-8", desc, null, reply, true);
	}

    /**
     * Write an HTTP response as HTML, possibly with custom headers, for example, we may want to
     * send a redirect, or a file with a specified filename.
     * @param ctx The specific request to reply to.
     * @param code The HTTP reply code to use.
     * @param desc The HTTP response description for the code.
     * @param headers The additional HTTP headers to send.
     * @param reply The HTML page, as a String.
     */
    protected internal virtual void WriteHTMLReply(IToadletContext ctx, int code, string desc, MultiValueTable<string, string> headers, string reply) {
        WriteHTMLReply(ctx, code, desc, headers, reply, false);
    }

	/**
	 * Write an HTTP response as HTML, possibly with custom headers, for example, we may want to
	 * send a redirect, or a file with a specified filename.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param desc The HTTP response description for the code.
	 * @param headers The additional HTTP headers to send.
	 * @param reply The HTML page, as a String.
	 */
	protected internal virtual void WriteHTMLReply(IToadletContext ctx, int code, string desc, MultiValueTable<string, string> headers, string reply, bool forceDisableJavascript) {
		WriteReply(ctx, code, "text/html; charset=utf-8", desc, headers, reply, forceDisableJavascript);
	}

	/**
	 * Write an HTTP response as plain text, possibly with custom headers, for example, we may want
	 * to send a redirect, or a file with a specified filename.
	 * @param ctx The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param desc The HTTP response description for the code.
	 * @param headers The additional HTTP headers to send.
	 * @param reply The text of the page, as a String.
	 */
	protected internal virtual void WriteTextReply(IToadletContext ctx, int code, string desc, MultiValueTable<string, string> headers, string reply) {
		WriteReply(ctx, code, "text/plain; charset=utf-8", desc, headers, reply, true);
	}

	protected internal virtual void WriteReply(IToadletContext context, int code, string mimeType, string desc, MultiValueTable<string, string> headers, string reply) {
	    WriteReply(context, code, mimeType, desc, headers, reply, false);
	}

	protected internal virtual void WriteReply(IToadletContext context, int code, string mimeType, string desc, MultiValueTable<string, string> headers, string reply, bool forceDisableJavascript) {
	    byte[] buffer = reply.JGetBytesUtf8();
	    WriteReply(context, code, mimeType, desc, headers, buffer, 0, buffer.Length, forceDisableJavascript);
	}

	/**
	 * Write a generated HTTP response, e.g. a page, an image, an error message, possibly with
	 * custom headers, for example, we may want to send a redirect, or a file with a specified
	 * filename. This should not be used for fproxy content i.e. content downloaded from Freenet.
	 * @param context The specific request to reply to.
	 * @param code The HTTP reply code to use.
	 * @param mimeType The MIME type of the data we are returning.
	 * @param desc The HTTP response description for the code.
	 * @param headers The additional HTTP headers to send.
	 * @param data The data to write as the response body.
	 * @param offset The offset within data of the first byte to send.
	 * @param length The number of bytes of data to send as the response body.
	 */
	private void WriteReply(IToadletContext context, int code, string mimeType, string desc, MultiValueTable<string, string> headers, byte[] buffer, int startIndex, int length, bool forceDisableJavascript) {
	    context.SendReplyHeaders(code, desc, headers, mimeType, length, forceDisableJavascript);
		context.WriteData(buffer, startIndex, length);
	}

	/**
	 * Do a permanent redirect (HTTP Status 301).
	 *
	 * This will write rudimentary HTML, but typically browsers will follow
	 * the Location header.
	 * TODO Refactor with writeTemporaryRedirect.
	 * @param ctx
	 * @param msg
	 * @param location
	 * @throws ToadletContextClosedException
	 * @throws IOException
	 */
	internal static void WritePermanentRedirect(IToadletContext ctx, string msg, string location) {
		if(msg == null) msg = "";
		else msg = HTMLEncoder.Encode(msg);
		string redirDoc =
			"<html><head><title>"+msg+"</title></head><body><h1>" +
			L10n("permRedirectWithReason", "reason", msg)+
			"</h1><a href=\""+HTMLEncoder.Encode(location)+"\">"+L10n("clickHere")+"</a></body></html>";
		byte[] buf = redirDoc.JGetBytesUtf8();
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", location);
		ctx.SendReplyHeaders(301, "Moved Permanently", headers, "text/html; charset=UTF-8", buf.Length);
		ctx.WriteData(buf, 0, buf.Length);
	}

	/**
	 * Do a temporary redirect (HTTP Status 302).
	 *
	 * This will write rudimentary HTML, but typically browsers will follow
	 * the Location header.
	 * TODO Refactor with writePermanentRedirect.
	 * @param ctx
	 * @param msg Message to be used in HTML (not visible in general).
	 * @param location New location (URL)
	 * @throws ToadletContextClosedException
	 * @throws IOException
	 */
	protected internal virtual void WriteTemporaryRedirect(IToadletContext ctx, string msg, string location) {
		if(msg == null) msg = "";
		else msg = HTMLEncoder.Encode(msg);
		string redirDoc =
			"<html><head><title>"+msg+"</title></head><body><h1>" +
			L10n("tempRedirectWithReason", "reason", msg)+
			"</h1><a href=\""+HTMLEncoder.Encode(location)+"\">" +
			L10n("clickHere") + "</a></body></html>";
		byte[] buf = redirDoc.JGetBytesUtf8();
		MultiValueTable<string, string> mvt = MultiValueTable.From("Location", location);
		ctx.SendReplyHeaders(302, "Found", mvt, "text/html; charset=UTF-8", buf.Length);
		ctx.WriteData(buf, 0, buf.Length);
	}

	/**
	 * Send a simple error page.
	 */
	protected internal virtual void SendErrorPage(IToadletContext ctx, int code, string desc, string message) {
		SendErrorPage(ctx, code, desc, new HTMLNode("#", message));
	}

	/**
	 * Send a slightly more complex error page.
	 */
	protected internal virtual void SendErrorPage(IToadletContext ctx, int code, string desc, HTMLNode message) {
		PageNode page = ctx.GetPageMaker().GetPageNode(desc, ctx);
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("infobox-error", desc, contentNode, null, true);
		infoboxContent.AddChild(message);
		infoboxContent.AddChild("br");
		infoboxContent.AddChild("a", "href", ".", L10n("returnToPrevPage"));
		infoboxContent.AddChild("br");
		AddHomepageLink(infoboxContent);

		WriteHTMLReply(ctx, code, desc, page.Generate());
	}

	/**
	 * Send an error page from an exception.
	 * @param ctx The context object for this request.
	 * @param desc The title of the error page
	 * @param message The message to be sent to the user. The stack trace will follow.
	 * @param t The Throwable which caused the error.
	 * @throws IOException If there is an error writing the reply.
	 * @throws ToadletContextClosedException If the context has already been closed.
	 */
	protected internal virtual void SendErrorPage(IToadletContext ctx, string desc, string message, Exception t) {
		PageNode page = ctx.GetPageMaker().GetPageNode(desc, ctx);
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("infobox-error", desc, contentNode, null, true);
		infoboxContent.AddChild("#", message);
		infoboxContent.AddChild("br");
		StringWriter sw = new StringWriter();
		PrintWriter pw = new PrintWriter(sw);
		pw.Println(t);
		t.PrintStackTrace(pw);
		pw.Close();
		// FIXME what is the modern (CSS/XHTML) equivalent of <pre>?
		infoboxContent.AddChild("pre", sw.ToString());
		infoboxContent.AddChild("br");
		infoboxContent.AddChild("a", "href", ".", L10n("returnToPrevPage"));
		AddHomepageLink(infoboxContent);

		WriteHTMLReply(ctx, 500, desc, page.Generate());
	}

	/**
	 * @throws IOException See {@link #sendErrorPage(ToadletContext, int, String, String)}
	 * @throws ToadletContextClosedException See {@link #sendErrorPage(ToadletContext, int, String, String)}
	 */
    internal virtual void SendUnauthorizedPage(IToadletContext ctx) {
        SendErrorPage(ctx, 403, NodeL10n.GetBase().GetString("Toadlet.unauthorizedTitle"), NodeL10n.GetBase().GetString("Toadlet.unauthorized"));
    }

	protected internal virtual void WriteInternalError(Exception t, IToadletContext ctx) {
		Logger.Error(this, "Caught "+t, t);
		string msg = "<html><head><title>"+NodeL10n.GetBase().GetString("Toadlet.internalErrorTitle")+
				"</title></head><body><h1>"+NodeL10n.GetBase().GetString("Toadlet.internalErrorPleaseReport")+"</h1><pre>";
		StringWriter sw = new StringWriter();
		PrintWriter pw = new PrintWriter(sw);
		while (t != null) {
			t.PrintStackTrace(pw);
			t = t.GetCause();
		}
		pw.Flush();
		msg = msg + sw.ToString() + "</pre></body></html>";
		WriteHTMLReply(ctx, 500, "Internal Error", msg);
	}

	protected internal static void AddHomepageLink(HTMLNode content) {
		content.AddChild("a", new string[]{"href", "title"}, new string[]{"/", L10n("homepage")}, L10n("returnToNodeHomepage"));
	}

	/**
	 * Get the client impl. DO NOT call the blocking methods on it!!
	 * Just use it for configuration etc.
	 */
	protected internal virtual IHighLevelSimpleClient GetClientImpl() {
		return client;
	}
}
