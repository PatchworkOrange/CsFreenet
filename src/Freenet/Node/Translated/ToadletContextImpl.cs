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
using REFILTER_POLICY = Freenet.Clients.Http.FProxyFetchInProgress.REFILTER_POLICY;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * ToadletContext implementation, including all the icky HTTP parsing etc.
 * An actual ToadletContext object represents a request, after we have parsed the 
 * headers. It provides methods to send replies.
 * @author root
 *
 */
public partial class ToadletContextImpl : IToadletContext {
	
	private static readonly Type[] HANDLE_PARAMETERS = { typeof(JavaURI), typeof(IHTTPRequest), typeof(IToadletContext) };

	/* methods listed here are *not* configurable with
	 * AllowData annotation
	 */
	private const string METHODS_MUST_HAVE_DATA = "POST";
	private const string METHODS_CANNOT_HAVE_DATA = "GET";
	private const string METHODS_RESTRICTED_MODE = "GET POST";
	
	private readonly MultiValueTable<string,string> headers;
	private List<ReceivedCookie> cookies; // Null until the first time the user queries us for a ReceivedCookie.
	private List<Cookie> replyCookies; // Null until the first time the user sets a Cookie.
	private readonly Stream sockOutputStream;
	private readonly PageMaker pagemaker;
	private readonly IBucketFactory bf;
	private readonly IToadletContainer container;
	private readonly UserAlertManager userAlertManager;
	private readonly BookmarkManager bookmarkManager;
	private readonly InetAddress remoteAddr;
	private Exception firstReplySendingException;
	private volatile Toadlet activeToadlet;
	
	/** The unique id of the request*/
	private readonly string uniqueId;
	
	private JavaURI uri;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ToadletContextImpl));
        private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(ToadletContextImpl));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	/** Is the context closed? If so, don't allow any more writes. This is because there
	 * may be later requests.
	 */
	private bool closed;
	private bool shouldDisconnect;
	
	public ToadletContextImpl(System.Net.Sockets.Socket sock, MultiValueTable<string,string> headers, IBucketFactory bf, PageMaker pageMaker, IToadletContainer container, UserAlertManager userAlertManager, BookmarkManager bookmarkManager, JavaURI uri, long uniqueID) {
		this.headers = headers;
		this.cookies = null;
		this.replyCookies = null;
		this.closed = false;
		this.uri=uri;
		sockOutputStream = sock.GetOutputStream();
		remoteAddr = sock.GetInetAddress();
		if(logDEBUG)
			Logger.Debug(this, "Connection from "+remoteAddr);
		this.bf = bf;
		this.pagemaker = pageMaker;
		this.container = container;
		this.userAlertManager = userAlertManager;
		this.bookmarkManager = bookmarkManager;
		//Generate an unique id
		uniqueId=JavaString.ValueOf(JavaMath.Random());
	}
	
	private void Close() {
		closed = true;
	}
	
	private void SendMethodNotAllowed(string method, bool shouldDisconnect) {
		if(closed) throw new ToadletContextClosedException();
		MultiValueTable<string,string> mvt = MultiValueTable.From("Allow", "GET, PUT");
		SendError(sockOutputStream, 405, "Method Not Allowed", L10n("methodNotAllowed"), shouldDisconnect, mvt);
	}
	
	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("ToadletContextImpl."+key);
	}

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("ToadletContextImpl."+key, new string[] { pattern }, new string[] { value });
	}

	/**
	 * Send an error message. Caller provides the HTTP code, reason string, and a message, which
	 * will become the title and the h1'ed contents of the error page. 
	 */
	private static void SendError(Stream os, int code, string httpReason, string message, bool shouldDisconnect, MultiValueTable<string,string> mvt) {
		SendHTMLError(os, code, httpReason, "<html><head><title>"+message+"</title></head><body><h1>"+message+"</h1></body>", shouldDisconnect, mvt);
	}
	
	/**
	 * Send an error message, containing full HTML from a String.
	 * @param os The OutputStream to send the message to.
	 * @param code The HTTP status code.
	 * @param httpReason The HTTP reason string for the HTTP status code. Do not make stuff up,
	 * use the official reason string, or some browsers may break.
	 * @param htmlMessage The HTML string to send.
	 * @param disconnect Whether to disconnect from the client afterwards.
	 * @param mvt Any additional headers.
	 * @throws IOException If we could not send the error message.
	 */
	private static void SendHTMLError(Stream os, int code, string httpReason, string htmlMessage, bool disconnect, MultiValueTable<string,string> mvt) {
		if(mvt == null) mvt = new MultiValueTable<string,string>();
		byte[] messageBytes = htmlMessage.JGetBytesUtf8();
		SendReplyHeaders(os, code, httpReason, mvt, "text/html; charset=UTF-8", messageBytes.Length, null, disconnect, false, false);
		os.Write(messageBytes);
	}
	
	private void SendNoToadletError(bool shouldDisconnect) {
		if(closed) throw new ToadletContextClosedException();
		SendError(sockOutputStream, 404, "Not Found", L10n("noSuchToadlet"), shouldDisconnect, null);
	}
	
	private static void SendURIParseError(Stream os, bool shouldDisconnect, Exception e) {
		StringWriter sw = new StringWriter();
		PrintWriter pw = new PrintWriter(sw);
		e.PrintStackTrace(pw);
		pw.Close();
		string message = "<html><head><title>"+L10n("uriParseErrorTitle")+"</title></head><body><p>"+HTMLEncoder.Encode(e.Message)+"</p><pre>\n"+sw.ToString();
		SendHTMLError(os, 400, "Bad Request", message, shouldDisconnect, null);
	}

	public virtual void SendReplyHeaders(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length) {
	    SendReplyHeaders(code, desc, mvt, mimeType, length, false);
	}
	
	public virtual void SendReplyHeaders(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length, bool forceDisableJavascript) {
	    bool enableJavascript = (!forceDisableJavascript) && container.IsFProxyJavascriptEnabled();
	    SendReplyHeaders(code, desc, mvt, mimeType, length, null, false, false, enableJavascript);
	}

	public virtual void SendReplyHeaders(int code, string desc, MultiValueTable<string,string> mvt, string mimeType, long length, JavaDate mTime) {
	    if(mTime != null)
	        SendReplyHeadersStatic(code, desc, mvt, mimeType, length, mTime);
	    else
	        SendReplyHeaders(code, desc, mvt, mimeType, length);
	}
	
	public virtual void SendReplyHeadersStatic(int replyCode, string replyDescription, MultiValueTable<string,string> mvt, string mimeType, long contentLength, JavaDate mTime) {
	    if(mTime == null) throw new ArgumentException();
	    SendReplyHeaders(replyCode, replyDescription, mvt, mimeType, contentLength, mTime, false, false, false);
	}
	
	public virtual void SendReplyHeadersFProxy(int replyCode, string replyDescription, MultiValueTable<string,string> mvt, string mimeType, long contentLength) {
	    bool enableJavascript;
	    enableJavascript = container.IsFProxyWebPushingEnabled() && container.IsFProxyJavascriptEnabled();
	    SendReplyHeaders(replyCode, replyDescription, mvt, mimeType, contentLength, null, false, true, enableJavascript);
	}
	
	private void SendReplyHeaders(int replyCode, string replyDescription, MultiValueTable<string,string> mvt, string mimeType, long contentLength, JavaDate mTime, bool isOutlinkConfirmationPage, bool allowFrames, bool enableJavascript) {
		if(closed) throw new ToadletContextClosedException();
		if(firstReplySendingException != null) {
			throw new InvalidOperationException("Already sent headers!", firstReplySendingException);
		}
		firstReplySendingException = new Exception();

		if (mvt == null) {
			mvt = new MultiValueTable<string,string>();
		}
		if (replyCookies != null) {
			// We do NOT use "set-cookie2" even though we should according though RFC2965 - Firefox 3.0.14 ignores it for me!
			
			foreach (Cookie cookie in replyCookies) {
				string cookieHeader = cookie.EncodeToHeaderValue();
				mvt.JPut("set-cookie", cookieHeader);
				if(logMINOR)
					Logger.Minor(this, "set-cookie: " + cookieHeader);
			}
		}

		if (container.IsSSL()) {
			string HSTS = SSL.GetHSTSHeader();
			if (!HSTS.JIsEmpty() && !mvt.ContainsKey("strict-transport-security")) {
				// SSL enabled, set strict-transport-security so that the user agent upgrade future requests to SSL.
				mvt.JPut("strict-transport-security", HSTS);
			}
		}
		SendReplyHeaders(sockOutputStream, replyCode, replyDescription, mvt, mimeType, contentLength, mTime, shouldDisconnect, enableJavascript, allowFrames);
	}

	/**
	 * Returns whether one of the {@code sendReplyHeaders} methods has been
	 * called.
	 *
	 * @return {@code true} if reply headers have been sent,
	 *        {@code false} otherwise
	 */
	private bool HasSentReplyHeaders() {
		return firstReplySendingException != null;
	}

	public virtual PageMaker GetPageMaker() {
		return pagemaker;
	}
	
	public virtual string GetFormPassword() {
		return container.GetFormPassword();
	}
	
	public virtual bool CheckFormPassword(IHTTPRequest request)
			{
		return CheckFormPassword(request, "/");
	}
	
	public virtual bool CheckFormPassword(IHTTPRequest request, string redirectTo)
			{
		if (!HasFormPassword(request)) {
			MultiValueTable<string, string> headers = MultiValueTable.From("Location", redirectTo);
			SendReplyHeaders(302, "Found", headers, null, 0);
			return false;
		} else {
			return true;
		}
	}
	
	/**
	 * @see ToadletContext#checkFullAccess(Toadlet)
	 */
	public virtual bool CheckFullAccess(Toadlet toadlet) {
        if(IsAllowedFullAccess()) {
            return true;
        } else {
            toadlet.SendUnauthorizedPage(this);
            return false;
        }
    }
	
	public virtual bool HasFormPassword(IHTTPRequest request) {
		string pass = request.GetPartAsStringFailsafe("formPassword", 32);
		byte[] inputBytes = pass.JGetBytesUtf8();
		byte[] compareBytes = GetFormPassword().JGetBytesUtf8();
		if(!MessageDigest.IsEqual(inputBytes, compareBytes)) {
			if (logMINOR)
				Logger.Minor(this, "Bad formPassword: " + pass);
			return false;
		} else return true;
	}
	
	public virtual UserAlertManager GetAlertManager() {
		return userAlertManager;
	}
	
	public virtual BookmarkManager GetBookmarkManager() {
		return bookmarkManager;
	}
	
	public virtual MultiValueTable<string,string> GetHeaders() {
		return headers;
	}
	
	private void ParseCookies() {
		if(cookies != null)
			return;
		
		int cookieAmount = headers.CountAll("cookie");
		
		if(cookieAmount == 0)
			return;
		
		cookies = new List<ReceivedCookie>(cookieAmount + 1);
		
		foreach (string cookieHeader in headers.IterateAll("cookie")) {
			List<ReceivedCookie> parsedCookies = ReceivedCookie.ParseHeader(cookieHeader);
			cookies.JAddAll(parsedCookies);
		}
	}
	
	public virtual ReceivedCookie GetCookie(JavaURI domain, JavaURI path, string name) {
		ParseCookies();
		
		if(cookies == null) // There are no cookies.
			return null;
		
		name = name.JToLowerCase();
		
		//String stringDomain = domain==null ? null : domain.toString().toLowerCase();
		//String stringPath = path.toString();
		
		// RFC2965: Two cookies are equal if name and domain are equal with case-insensitive comparison and path is equal with case-sensitive comparison.
		//getName() / getDomain() returns lowercase and getPath() returns the original path.
		
		// UNFORTUNATELY firefox will ONLY give us the name and the value of the cookie, so we ignore everything else.
		
		foreach (ReceivedCookie cookie in cookies) {
			try {
			//if(stringDomain != null) {
			//	URI cookieDomain = cookie.getDomain();
			//	
			//	if(cookieDomain==null || !stringDomain.equals(cookieDomain.toString()))
			//		continue;
			//}
			//
			//if(cookie.getPath().toString().equals(stringPath) && cookie.getName().equals(name))
			//	return cookie;
				
				if(cookie.GetName().JEquals(name))
					return cookie;
			}
			catch(Exception e) {
				Logger.Error(this, "Error in cookie", e);
			}
		}
		
		return null;
	}
	
	public virtual void SetCookie(Cookie newCookie) {
		if(replyCookies == null)
			replyCookies = new List<Cookie>(4);
		
		replyCookies.JAdd(newCookie);
	}

	internal static void SendReplyHeaders(
		Stream sockOutputStream,
		int replyCode,
		string replyDescription,
		MultiValueTable<string, string> mvt,
		string mimeType,
		long contentLength,
		JavaDate mTime,
		bool disconnect,
		bool allowScripts,
		bool allowFrames
	) {

		// Construct headers
		if (mvt == null) {
			mvt = new MultiValueTable<string,string>();
		}
		if (mimeType != null) {
			if (mimeType.JEqualsIgnoreCase("text/html")) {
				mvt.JPut("content-type", mimeType + "; charset=UTF-8");
			} else {
				mvt.JPut("content-type", mimeType);
			}
		}
		if (contentLength >= 0) {
			mvt.JPut("content-length", JavaString.ValueOf(contentLength));
		}

		// For privacy reasons, only static content may be cached
		bool allowCaching = mTime != null;

		string expiresTime;
		string cacheControl;
		if (allowCaching) {
			// use an expiry time of 30 day from now, about the frequency of Freenet releases
			// Expires is needed for older browsers
			expiresTime = TimeUtil.MakeHTTPDate(Java.CurrentTimeMillis() + ((long)(30) * 86400000));
			cacheControl = "public, max-age=" + JavaString.ValueOf(3600 * 24 * 30);
		} else {
			expiresTime = "Thu, 01 Jan 1970 00:00:00 GMT";
			// no-cache for Internet Explorer, no-store for Firefox
			cacheControl = "private, max-age=0, must-revalidate, no-cache, no-store, post-check=0, pre-check=0";
			mvt.JPut("pragma", "no-cache");
		}
		mvt.JPut("expires", expiresTime);
		mvt.JPut("cache-control", cacheControl);

		string nowString = TimeUtil.MakeHTTPDate(Java.CurrentTimeMillis());
		string lastModString;
		if (mTime == null) {
			lastModString = nowString;
		} else {
			lastModString = TimeUtil.MakeHTTPDate(mTime.GetTime());
		}

		mvt.JPut("last-modified", lastModString);
		mvt.JPut("date", nowString);
		if (disconnect) {
			mvt.JPut("connection", "close");
		} else {
			mvt.JPut("connection", "keep-alive");
		}
		mvt.JPut("cross-origin-embedder-policy", "require-corp");
		mvt.JPut("cross-origin-opener-policy", "same-origin");
		string contentSecurityPolicy = GenerateCSP(allowScripts, allowFrames);
		mvt.JPut("content-security-policy", contentSecurityPolicy);
		mvt.JPut("x-content-security-policy", contentSecurityPolicy);
		mvt.JPut("x-webkit-csp", contentSecurityPolicy);
		mvt.JPut("x-frame-options", allowFrames ? "SAMEORIGIN" : "DENY");
		StringBuilder buf = new StringBuilder(1024);
		buf.Append("HTTP/1.1 ");
		buf.Append(replyCode);
		buf.Append(' ');
		buf.Append(replyDescription);
		buf.Append("\r\n");
		foreach (KeyValuePair<string, IList<string>> entry in mvt) {
			string key = entry.GetKey();
			IList<string> list = entry.GetValue();
			foreach (string s in list) {
				buf.Append(key);
				buf.Append(": ");
				buf.Append(s);
				buf.Append("\r\n");
			}
		}
		buf.Append("\r\n");
		sockOutputStream.Write(Encoding.ASCII.GetBytes(buf.ToString()));
	}
	
	private static string GenerateCSP(bool allowScripts, bool allowFrames) {
	    StringBuilder sb = new StringBuilder();
	    // allow access to blobs, because these are purely local
	    sb.Append("default-src 'self' blob:; script-src ");
	    // "options inline-script" is old syntax needed for older Firefox's.
	    sb.Append(allowScripts
					? "'self' 'unsafe-inline'; options inline-script"
					: GenerateRestrictedScriptSrc());
	    sb.Append("; frame-src ");
        sb.Append(allowFrames ? "'self'" : "'none'");
        sb.Append("; object-src 'none'");
        // Always send unsafe-inline for CSS. This is safe given it can't use external stuff anyway.
        // It's only strictly needed for fproxy.
        sb.Append("; style-src 'self' 'unsafe-inline'");
        return sb.ToString();
    }

	private static string GenerateRestrictedScriptSrc() {
		// TODO: auto-generate these hashes from the path to the source file
		string[] allowedScriptHashes = new string[] {
				"sha256-RY9OjosvFxocXEmcUqBJ2v1KByDRdUgnGHYSL3Qx/t8=" // freenet/clients/http/staticfiles/js/m3u-player.js
		};
		if (allowedScriptHashes.Length == 0) {
			return "'none'";
		} else {
			StringJoiner stringJoiner = new StringJoiner("' '", "'", "'");
			foreach (string source in allowedScriptHashes) {
				stringJoiner.JAdd(source);
			}
			return stringJoiner.ToString();
		}
	}

	internal static TimeZoneInfo TZ_UTC = TimeZoneInfo.Utc;

	public static JavaDate ParseHTTPDate(string httpDate) {
		var sdf = new JavaDateFormat("EEE, dd MMM yyyy HH:mm:ss 'GMT'", System.Globalization.CultureInfo.GetCultureInfo("en-US")) { TimeZone = TimeZoneInfo.Utc };
		return new JavaDate(sdf.ParseMillis(httpDate));
	}
	
	/**
	 * Handle an incoming connection. Blocking, obviously.
	 */
	public static void Handle(System.Net.Sockets.Socket sock, IToadletContainer container, PageMaker pageMaker, UserAlertManager userAlertManager, BookmarkManager bookmarkManager) {
		try { using (Stream @is = new BufferedInputStream(sock.GetInputStream(), 4096)) using (LineReadingInputStream lis = new LineReadingInputStream(@is)) {
			try {
				HandleInner(sock, @is, lis, container, pageMaker, userAlertManager, bookmarkManager);
			} finally {
				sock.ShutdownOutput();
			}
		} } catch (IOException e) {
			// can only be triggered by the try-block, in which case
			// we can’t even start reading the request.
		}
	}

	private static void HandleInner(System.Net.Sockets.Socket sock, Stream @is, LineReadingInputStream lis, IToadletContainer container, PageMaker pageMaker, UserAlertManager userAlertManager, BookmarkManager bookmarkManager) {
		try {
			while(true) {
				string firstLine = lis.ReadLine(32768, 128, false); // ISO-8859-1 or US-ASCII, _not_ UTF-8
				if (firstLine == null) {
					return;
				} else if (firstLine.JIsEmpty()) {
					continue;
				}
				
				if(logMINOR)
					Logger.Minor(typeof(ToadletContextImpl), "first line: "+firstLine);
				
				string[] split = firstLine.JSplit(" ");
				
				if(split.Length != 3)
					throw new JavaParseException("Could not parse request line (split.length="+split.Length+"): "+firstLine, -1);
				
				if(!split[2].JStartsWith("HTTP/1."))
					throw new JavaParseException("Unrecognized protocol "+split[2], -1);
				
				JavaURI uri;
				try {
					uri = URIPreEncoder.EncodeURI(split[1]).Normalize();
					if(logMINOR) Logger.Minor(typeof(ToadletContextImpl), "URI: "+uri+" path "+uri.GetPath()+" host "+uri.GetHost()+" frag "+uri.GetFragment()+" port "+uri.GetPort()+" query "+uri.GetQuery()+" scheme "+uri.GetScheme());
				} catch (URISyntaxException e) {
					SendURIParseError(sock.GetOutputStream(), true, e);
					return;
				}
				string method = split[0];
				
				MultiValueTable<string,string> headers = new MultiValueTable<string,string>();
				
				while(true) {
					string line = lis.ReadLine(32768, 128, false); // ISO-8859 or US-ASCII, not UTF-8
					if (line == null) {
						return;
					}
					//System.out.println("Length="+line.length()+": "+line);
					if(line.JIsEmpty()) break;
					int index = line.JIndexOf(':');
					if (index < 0) {
						throw new JavaParseException("Missing ':' in request header field", -1);
					}
					string before = line.JSubstring(0, index).JToLowerCase();
					string after = line.JSubstring(index+1);
					after = after.JTrim();
					headers.JPut(before, after);
				}
				
				bool disconnect = ShouldDisconnectAfterHandled(split[2].JEquals("HTTP/1.0"), headers) || !container.EnablePersistentConnections();

				bool allowPost = container.AllowPosts();
				IBucketFactory bf = container.GetBucketFactory();
				
				ToadletContextImpl ctx = new ToadletContextImpl(sock, headers, bf, pageMaker, container, userAlertManager, bookmarkManager, uri, container.GenerateUniqueID());
				ctx.shouldDisconnect = disconnect;
				
				/*
				 * copy the data into a bucket now,
				 * before we go into the redirect loop
				 */
				
				IBucket data;


				string slen = headers.GetFirst("content-length");

				if (METHODS_MUST_HAVE_DATA.JContains(method)) {
					// <method> must have data
					if (slen == null) {
						ctx.shouldDisconnect = true;
						ctx.SendReplyHeaders(400, "Bad Request", null, null, -1);
						return;
					}
				} else if (METHODS_CANNOT_HAVE_DATA.JContains(method)) {
					// <method> can not have data
					if (slen != null) {
						ctx.shouldDisconnect = true;
						ctx.SendReplyHeaders(400, "Bad Request", null, null, -1);
						return;
					}
				}

				if (slen != null) {
					long len;
					try {
						len = JavaNum.ParseInt(slen);
						if(len < 0) throw new FormatException("content-length less than 0");
					} catch (FormatException e) {
						ctx.shouldDisconnect = true;
						ctx.SendReplyHeaders(400, "Bad Request", null, null, -1);
						return;
					}
					if(allowPost && ((!container.PublicGatewayMode()) || ctx.IsAllowedFullAccess())) {
						data = bf.MakeBucket(len);
						BucketTools.CopyFrom(data, @is, len);
					} else {
						FileUtil.SkipFully(@is, len);
						if (method.JEquals("POST")) {
							ctx.SendMethodNotAllowed("POST", true);
						} else {
							SendError(sock.GetOutputStream(), 403, "Forbidden", "Content not allowed in this configuration", true, null);
						}
						ctx.Close();
						return;
					}
				} else {
					// we're not doing to use it, but we have to keep
					// the compiler happy
					data = null;
				}

				if (!container.EnableExtendedMethodHandling()) {
					if (!METHODS_RESTRICTED_MODE.JContains(method)) {
						SendError(sock.GetOutputStream(), 403, "Forbidden", "Method not allowed in this configuration", true, null);
						return;
					}
				}

				// Handle it.
				try {
					bool redirect = true;
					while (redirect) {
						// don't go around the loop unless set explicitly
						redirect = false;
						
						Toadlet t;
						try {
							t = container.FindToadlet(uri);
						} catch (PermanentRedirectException e) {
							Toadlet.WritePermanentRedirect(ctx, "Found elsewhere", e.newuri.ToASCIIString());
							break;
						}
					
						if(t == null) {
							ctx.SendNoToadletError(ctx.shouldDisconnect);
							break;
						}

						// if the Toadlet does not support the method, we don't need to parse the data
						// also due this pre check a 'NoSuchMethodException' should never appear
						if (!(t.FindSupportedMethods().JContains(method))) {
							ctx.SendMethodNotAllowed(method, ctx.shouldDisconnect);
							break;
						}

						HTTPRequestImpl req = new HTTPRequestImpl(uri, data, ctx, method);
						
						// require form password if it's a POST, unless the toadlet requests otherwise
						if (method.JEquals("POST") && !t.AllowPOSTWithoutPassword()) {
							if (!ctx.CheckFormPassword(req, t.Path())) {
								break;
							}
						}
						
						if(ctx.IsAllowedFullAccess()) {
							ctx.GetPageMaker().ParseMode(req, container);
						}
						
						try {
							CallToadletMethod(t, method, uri, req, ctx, data, sock, redirect);

							if (!ctx.HasSentReplyHeaders()) {
								ctx.SendReplyHeaders(204, "No Content", null, null, 0);
							}
						} catch (RedirectException re) {
							uri = re.newuri;
							redirect = true;
						} finally {
							req.FreeParts();
						}
					}
					if(ctx.shouldDisconnect) {
						return;
					}
				} finally {
					if(data != null) data.Free();
				}
			}
			
		} catch (FormatException e) {
			try {
				SendError(sock.GetOutputStream(), 400, "Bad Request", L10n("parseErrorWithError", "error", e.Message), true, null);
			} catch (IOException e1) {
				// Ignore
			}
		} catch (TooLongException e) {
			try {
				SendError(sock.GetOutputStream(), 400, "Bad Request", L10n("headersLineTooLong"), true, null);
			} catch (IOException e1) {
				// Ignore
			}
		} catch (ToadletContextClosedException e) {
			Logger.Error(typeof(ToadletContextImpl), "ToadletContextClosedException while handling connection!");
		} catch (Exception t) {
			Logger.Error(typeof(ToadletContextImpl), "Caught error: "+t+" handling socket", t);
			try {
				string msg = "<html><head><title>"+NodeL10n.GetBase().GetString("Toadlet.internalErrorTitle")+
						"</title></head><body><h1>"+NodeL10n.GetBase().GetString("Toadlet.internalErrorPleaseReport")+"</h1><pre>";
				StringWriter sw = new StringWriter();
				PrintWriter pw = new PrintWriter(sw);
				t.PrintStackTrace(pw);
				pw.Flush();
				msg = msg + sw + "</pre></body></html>";
				byte[] messageBytes = msg.JGetBytesUtf8();
				SendReplyHeaders(sock.GetOutputStream(), 500, "Internal failure", null, "text/html; charset=UTF-8", messageBytes.Length, null, true, false, false);
				sock.GetOutputStream().Write(messageBytes);
			} catch (IOException e1) {
				// ignore and return
			}
		}
	}
	
	private static void CallToadletMethod(Toadlet t, string method, JavaURI uri, HTTPRequestImpl req, 
			ToadletContextImpl ctx, IBucket data, System.Net.Sockets.Socket sock, bool methodIsConfigurable) {
		string methodName = Toadlet.HANDLE_METHOD_PREFIX + method;
		if("GET".JEquals(method)) {
			// Short cut the common case.
			if (data != null) {
				SendError(sock.GetOutputStream(), 400, "Bad Request", "Content not allowed", true, null);
				ctx.Close();
				return;
			}
			ctx.SetActiveToadlet(t);
			t.HandleMethodGET(uri, req, ctx);
			return;
		}
		System.Reflection.MethodInfo m = t.GetType().GetMethod(methodName, HANDLE_PARAMETERS)
			?? throw new MissingMethodException(t.GetType().FullName, methodName);
		if (methodIsConfigurable) {
			var anno = (Freenet.Clients.Http.Annotation.AllowDataAttribute)Attribute.GetCustomAttribute(m, typeof(Freenet.Clients.Http.Annotation.AllowDataAttribute));
			if (anno == null) {
				if (data != null) {
					SendError(sock.GetOutputStream(), 400, "Bad Request", "Content not allowed", true, null);
					ctx.Close();
					return;
				}
			} else if (anno.Value()) {
				if (data == null) {
					SendError(sock.GetOutputStream(), 400, "Bad Request", "Missing Content", true, null);
					ctx.Close();
					return;
				}
			}
		}
		ctx.SetActiveToadlet(t);
		try {
			m.Invoke(t, new object[] {uri, req, ctx});
		} catch (System.Reflection.TargetInvocationException ite) when (ite.InnerException != null) {
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ite.InnerException).Throw();
		}
	}

	private void SetActiveToadlet(Toadlet t) {
		this.activeToadlet = t;
	}
	
	public virtual Toadlet ActiveToadlet() {
		return activeToadlet;
	}

	/**
	 * Should the connection be closed after handling this request?
	 * @param isHTTP10 Did the client specify HTTP/1.0?
	 * @param headers Client headers.
	 * @return True if the connection should be closed.
	 */
	private static bool ShouldDisconnectAfterHandled(bool isHTTP10, MultiValueTable<string,string> headers) {
		string connection = headers.GetFirst("connection");
		if(connection != null) {
			if(connection.JEqualsIgnoreCase("close"))
				return true;
			
			if(connection.JEqualsIgnoreCase("keep-alive"))
				return false;
		}
		if(isHTTP10 == true)
			return true;
		else
			// HTTP 1.1
			return false;
	}
	
	public virtual void WriteData(byte[] data, int offset, int length) {
		if(closed) throw new ToadletContextClosedException();
		sockOutputStream.Write(data, offset, length);
	}
	
	public virtual void WriteData(byte[] data) {
		WriteData(data, 0, data.Length);
	}
	
	/**
	 * @param data The Bucket which contains the reply data. This
	 *        function assumes ownership of the Bucket, calling free()
	 *        on it when done. If this behavior is undesired, callers
	 *        can wrap their Bucket in a NoFreeBucket.
	 *
	 * @see freenet.support.io.NoFreeBucket
	 */
	public virtual void WriteData(IBucket data) {
		if(closed) throw new ToadletContextClosedException();
		BucketTools.CopyTo(data, sockOutputStream, long.MaxValue);
		data.Free();
	}
	
	public virtual IBucketFactory GetBucketFactory() {
		return bf;
	}

	public virtual HTMLNode AddFormChild(HTMLNode parentNode, string target, string name) {
		return container.AddFormChild(parentNode, target, name);
	}

	public virtual bool IsAllowedFullAccess() {
		return container.IsAllowedFullAccess(remoteAddr);
	}
	
	public virtual bool IsAdvancedModeEnabled() {
		return container.IsAdvancedModeEnabled();
	}

	public virtual bool DoRobots() {
		return container.DoRobots();
	}

	public virtual void ForceDisconnect() {
		this.shouldDisconnect = true;
	}

	public virtual IToadletContainer GetContainer() {
		return container;
	}

	public virtual bool DisableProgressPage() {
		return container.DisableProgressPage();
	}
	
	public virtual string GetUniqueId(){
		return uniqueId;
	}
	
	public virtual JavaURI GetUri() {
		return uri;
	}

	public virtual REFILTER_POLICY GetReFilterPolicy() {
		return container.GetReFilterPolicy();
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
