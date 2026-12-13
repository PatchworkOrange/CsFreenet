using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Filter;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class GenericReadFilterCallback : IFilterCallback, IURIProcessor {
	public static HashSet<string> allowedProtocols;

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		allowedProtocols = new HashSet<string>();
		allowedProtocols.JAdd("http");
		allowedProtocols.JAdd("https");
		allowedProtocols.JAdd("ftp");
		allowedProtocols.JAdd("mailto");
		allowedProtocols.JAdd("nntp");
		allowedProtocols.JAdd("news");
		allowedProtocols.JAdd("snews");
		allowedProtocols.JAdd("about");
		allowedProtocols.JAdd("irc");
		// file:// ?
		return true;

	}

	private JavaURI baseURI;
	private JavaURI strippedBaseURI;
	private readonly IFoundURICallback cb;
	private readonly ITagReplacerCallback trc;

	/** Provider for link filter exceptions. */
	private readonly ILinkFilterExceptionProvider linkFilterExceptionProvider;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(GenericReadFilterCallback));


	private static BaseL10n l10n = NodeL10n.GetBase();

	public GenericReadFilterCallback(JavaURI uri, IFoundURICallback cb,ITagReplacerCallback trc, ILinkFilterExceptionProvider linkFilterExceptionProvider) {
		this.baseURI = uri;
		this.cb = cb;
		this.trc=trc;
		this.linkFilterExceptionProvider = linkFilterExceptionProvider;
		SetStrippedURI(uri.ToString());
	}

	public GenericReadFilterCallback(FreenetURI uri, IFoundURICallback cb,ITagReplacerCallback trc, ILinkFilterExceptionProvider linkFilterExceptionProvider) {
		try {
			this.baseURI = uri.ToRelativeURI();
			SetStrippedURI(baseURI.ToString());
			this.cb = cb;
			this.trc=trc;
			this.linkFilterExceptionProvider = linkFilterExceptionProvider;
		} catch (URISyntaxException e) {
			throw new Exception(e.Message, e);
		}
	}

	private void SetStrippedURI(string u) {
		int idx = u.JLastIndexOf('/');
		if(idx > 0) {
			u = u.JSubstring(0, idx+1);
			try {
				strippedBaseURI = new JavaURI(u);
			} catch (URISyntaxException e) {
				Logger.Error(this, "Can't strip base URI: "+e+" parsing "+u);
				strippedBaseURI = baseURI;
			}
		} else
			strippedBaseURI = baseURI;
	}

	/*@Override*/ public string ProcessURI(string u, string overrideType) {
		return ProcessURI(u, overrideType, false, false);
	}

	// RFC3986
	//  unreserved    = ALPHA / DIGIT / "-" / "." / "_" / "~"
	protected const string UNRESERVED = "[a-zA-Z0-9\\-\\._~]";
	//  pct-encoded   = "%" HEXDIG HEXDIG
	protected const string PCT_ENCODED = "(?:%[0-9A-Fa-f][0-9A-Fa-f])";
	//  sub-delims    = "!" / "$" / "&" / "'" / "(" / ")"
	//                / "*" / "+" / "," / ";" / "="
	protected const string SUB_DELIMS = "[\\!\\$&'\\(\\)\\*\\+,;=]";
	//  pchar         = unreserved / pct-encoded / sub-delims / ":" / "@"
	protected static readonly string PCHAR      = "(?>" + UNRESERVED + "|" + PCT_ENCODED + "|" + SUB_DELIMS + "|[:@])";
	//  fragment      = *( pchar / "/" / "?" )
	protected static readonly string FRAGMENT   = "(?>" + PCHAR + "|\\/|\\?)*";

	private static JavaPattern anchorRegex;
	private static readonly bool __staticInit3 = StaticInit3();
	private static bool StaticInit3() {
	    anchorRegex = JavaPattern.Compile("^#" + FRAGMENT + "$");
		return true;
	}

	/*@Override*/ public string ProcessURI(string u, string overrideType, bool forBaseHref, bool inline) {
		if(anchorRegex.Matcher(u).JMatches()) {
			// Hack for anchors, see #710
			return u;
		}

		bool noRelative = forBaseHref;
		// evil hack, see #2451 and r24565,r24566
		u = u.JReplaceAll(" #", " %23");

		JavaURI uri;
		JavaURI resolved;
		try {
			if(logMINOR) Logger.Minor(this, "Processing "+u);
			uri = URIPreEncoder.EncodeURI(u).Normalize();
			if(logMINOR) Logger.Minor(this, "Processing "+uri);
			if(u.JStartsWith("/") || u.JStartsWith("%2f"))
				// Don't bother with relative URIs if it's obviously absolute.
				// Don't allow encoded /'s, they're just too confusing (here they would get decoded and then coalesced with other slashes).
				noRelative = true;
			if(!noRelative)
				resolved = baseURI.Resolve(uri);
			else
				resolved = uri;
			if(logMINOR) Logger.Minor(this, "Resolved: "+resolved);
		} catch (URISyntaxException e1) {
			if(logMINOR) Logger.Minor(this, "Failed to parse URI: "+e1);
			throw new CommentException(L10n("couldNotParseURIWithError", "error", e1.Message));
		}
		string path = uri.GetPath();

		Freenet.Support.Api.IHTTPRequest req = new Freenet.Clients.Http.HTTPRequestImpl(uri, "GET");
		if (path != null) {
			if (path.JEquals("/") && req.IsParameterSet("newbookmark") && !forBaseHref) {
				return ProcessBookmark(req);
			} else if(path.JStartsWith(Freenet.Clients.Http.StaticToadlet.ROOT_URL)) {
				// @see bug #2297
				return path;
			} else if (linkFilterExceptionProvider != null) {
				if (linkFilterExceptionProvider.IsLinkExcepted(uri)) {
					return path + ((uri.GetQuery() != null) ? ("?" + uri.GetQuery()) : "");
				}
			}
		}

		string reason = L10n("deletedURI");

		// Try as an absolute URI

		JavaURI origURI = uri;

		// Convert localhost uri's to relative internal ones.

		string host = uri.GetHost();
		if(host != null && (host.JEquals("localhost") || host.JEquals("127.0.0.1")) && uri.GetPort() == 8888) {
			try {
				uri = new JavaURI(null, null, null, -1, uri.GetPath(), uri.GetQuery(), uri.GetFragment());
			} catch (URISyntaxException e) {
				Logger.Error(this, "URI "+uri+" looked like localhost but could not parse", e);
				throw new CommentException("URI looked like localhost but could not parse: "+e);
			}
			host = null;
		}

		string rpath = uri.GetPath();
		if(logMINOR) Logger.Minor(this, "Path: \""+path+"\" rpath: \""+rpath+"\"");

		if(host == null) {

			bool isAbsolute = false;

			if(rpath != null) {
				if(logMINOR) Logger.Minor(this, "Resolved URI (rpath absolute): \""+rpath+"\"");

				// Valid FreenetURI?
				try {
					string p = rpath;
					while(p.JStartsWith("/")) {
						p = p.JSubstring(1);
					}
					FreenetURI furi = new FreenetURI(p, true);
					isAbsolute = true;
					if(logMINOR) Logger.Minor(this, "Parsed: "+furi);
					return ProcessURI(furi, uri, overrideType, true, inline);
				} catch (MalformedURLException e) {
					// Not a FreenetURI
					if(logMINOR) Logger.Minor(this, "Malformed URL (a): "+e, e);
					if(e.Message != null) {
						reason = L10n("malformedAbsoluteURL", "error", e.Message);
					} else {
						reason = L10n("couldNotParseAbsoluteFreenetURI");
					}
				}
			}

			if((!isAbsolute) && (!forBaseHref)) {

				// Relative URI

				rpath = resolved.GetPath();
				if(rpath == null) throw new CommentException("No URI");
				if(logMINOR) Logger.Minor(this, "Resolved URI (rpath relative): "+rpath);

				// Valid FreenetURI?
				try {
					string p = rpath;
					while(p.JStartsWith("/")) p = p.JSubstring(1);
					FreenetURI furi = new FreenetURI(p, true);
					if(logMINOR) Logger.Minor(this, "Parsed: "+furi);
					return ProcessURI(furi, uri, overrideType, forBaseHref, inline);
				} catch (MalformedURLException e) {
					if(logMINOR) Logger.Minor(this, "Malformed URL (b): "+e, e);
					if(e.Message != null) {
						reason = L10n("malformedRelativeURL", "error", e.Message);
					} else {
						reason = L10n("couldNotParseRelativeFreenetURI");
					}
				}

			}

		}

		uri = origURI;

		if(forBaseHref)
			throw new CommentException(L10n("bogusBaseHref"));
		if(GenericReadFilterCallback.allowedProtocols.JContains(uri.GetScheme()))
			return Freenet.Clients.Http.ExternalLinkToadlet.Escape(uri.ToString());
		else {
			if(uri.GetScheme() == null) {
				throw new CommentException(reason);
			}
			throw new CommentException(L10n("protocolNotEscaped", "protocol", uri.GetScheme()));
		}
	}

	/*@Override*/ public string ProcessURI(string u, string overrideType, string forceSchemeHostAndPort, bool inline)
			{
		JavaURI uri;
		string filtered;
		try {
			filtered = ProcessURI(MakeURIAbsolute(u), overrideType, true, inline);
			uri = URIPreEncoder.EncodeURI(filtered).Normalize();
		} catch (URISyntaxException e1) {
			if(logMINOR) Logger.Minor(this, "Failed to parse URI: "+e1);
			throw new CommentException(L10n("couldNotParseURIWithError", "error", e1.Message));
		}
		if (uri.GetHost() == null) {
			return forceSchemeHostAndPort + filtered;
		}
		return filtered;
	}

	private string ProcessBookmark(Freenet.Support.Api.IHTTPRequest req) {
		// allow links to the root to add bookmarks
		string bookmark_key = req.GetParam("newbookmark");
		string bookmark_desc = req.GetParam("desc");
		string bookmark_activelink = req.GetParam("hasAnActivelink", "");

		try {
			FreenetURI furi = new FreenetURI(bookmark_key);
			bookmark_key = furi.ToString();
			bookmark_desc = JavaURLEncoder.Encode(bookmark_desc);
		} catch (ArgumentException e) {
			// impossible, UTF-8 is always supported
		} catch (MalformedURLException e) {
			throw new CommentException("Invalid Freenet URI: " + e);
		}

		string url = "/?newbookmark="+bookmark_key+"&desc="+bookmark_desc;
		if (bookmark_activelink.JEquals("true")) {
			url = url + "&hasAnActivelink=true";
		}
		return url;
	}

	/*@Override*/ public string MakeURIAbsolute(string uri) {
		return baseURI.Resolve(URIPreEncoder.EncodeURI(uri).Normalize()).ToASCIIString();
	}

	private static string L10n(string key, string pattern, string value) {
		return l10n.GetString("GenericReadFilterCallback." + key, pattern, value);
	}

	private static string L10n(string key) {
		return l10n.GetString("GenericReadFilterCallback." + key);
	}

	private string FinishProcess(Freenet.Support.Api.IHTTPRequest req, string overrideType, string path, JavaURI u, bool noRelative) {
		string typeOverride = req.GetParam("type", null);
		if(overrideType != null)
			typeOverride = overrideType;

		if(typeOverride != null) {
			string[] split = HTMLFilter.SplitType(typeOverride);
			if(split[1] != null) {
				string charset = split[1];
				if(charset != null) {
					try {
						charset = URLDecoder.Decode(charset, false);
					} catch (URLEncodedFormatException e) {
						charset = null;
					}
				}
				if(charset != null && charset.JIndexOf('&') != -1)
					charset = null;
				if(charset != null && !JavaCharsets.IsSupported(charset))
					charset = null;
				if(charset != null)
					typeOverride = split[0]+"; charset="+charset;
				else
					typeOverride = split[0];
			}
		}

		// REDFLAG any other options we should support?
		// Obviously we don't want to support ?force= !!
		// At the moment, ?type= and ?force= are the only options supported by FProxy anyway.

		try {
			// URI encoding issues: FreenetURI.toString() does URLEncode'ing of critical components.
			// So if we just pass it in to the component-wise constructor, we end up encoding twice,
			// so get %2520 for a space.

			// However, we want to support encoded slashes or @'s in the path, so we don't want to
			// just decode before feeding it to the constructor. It looks like the best option is
			// to construct it ourselves and then re-parse it. This is doing unnecessary work, it
			// would be much easier if we had a component-wise constructor for URI that didn't
			// re-encode, but at least it works...

			StringBuilder sb = new StringBuilder();
			if(strippedBaseURI.GetScheme() != null && !noRelative) {
				sb.Append(strippedBaseURI.GetScheme());
				sb.Append("://");
				sb.Append(strippedBaseURI.GetAuthority());
				// assert(path.JStartsWith("/"));
			}
			sb.Append(path);
			if(typeOverride != null) {
				sb.Append("?type=");
				sb.Append(Freenet.Support.URLEncoder.Encode(typeOverride, "", false, "="));
			}
			if(u.GetFragment() != null) {
				sb.Append('#');
				sb.Append(u.GetRawFragment());
			}

			JavaURI uri = new JavaURI(sb.ToString());

			if(!noRelative)
				uri = strippedBaseURI.Relativize(uri);
			if(logMINOR)
				Logger.Minor(this, "Returning "+uri.ToASCIIString()+" from "+path+" from baseURI="+baseURI+" stripped base uri="+strippedBaseURI.ToString());
			return uri.ToASCIIString();
		} catch (URISyntaxException e) {
			Logger.Error(this, "Could not parse own URI: path="+path+", typeOverride="+typeOverride+", frag="+u.GetFragment()+" : "+e, e);
			string p = path;
			if(typeOverride != null)
				p += "?type="+typeOverride;
			if(u.GetFragment() != null){
				try{
				// FIXME encode it properly
					p += JavaURLEncoder.Encode(u.GetFragment());
				}catch (ArgumentException e1){
					throw new Exception("Impossible: JVM doesn't support UTF-8: " + e, e);
				}
			}
			return p;
		}
	}

	private string ProcessURI(FreenetURI furi, JavaURI uri, string overrideType, bool noRelative, bool inline) {
		// Valid Freenet URI, allow it
		// Now what about the queries?
		Freenet.Support.Api.IHTTPRequest req = new Freenet.Clients.Http.HTTPRequestImpl(uri, "GET");
		if(cb != null) cb.FoundURI(furi);
		if(cb != null) cb.FoundURI(furi, inline);
		return FinishProcess(req, overrideType, '/' + furi.ToString(false, false), uri, noRelative);
	}

	/*@Override*/ public string OnBaseHref(string baseHref) {
		string ret;
		try {
			ret = ProcessURI(baseHref, null, true, false);
		} catch (CommentException e1) {
			Logger.Error(this, "Failed to parse base href: "+baseHref+" -> "+e1.Message);
			ret = null;
		}
		if(ret == null) {
			Logger.Error(this, "onBaseHref() failed: cannot sanitize "+baseHref);
			return null;
		} else {
			try {
				baseURI = new JavaURI(ret);
				SetStrippedURI(ret);
			} catch (URISyntaxException e) {
				throw new Exception(e.Message, e); // Impossible
			}
			return baseURI.ToASCIIString();
		}
	}

	/*@Override*/ public void OnText(string s, string type) {
		if(cb != null)
			cb.OnText(s, type, baseURI);
	}

	internal const string PLUGINS_PREFIX = "/plugins/";

	/**
	 * Process a form.
	 * Current strategy:
	 * - Both POST and GET forms are allowed to /
	 * Anything that is hazardous should be protected through formPassword.
	 * @throws CommentException If the form element could not be parsed and the user should be told.
	 */
	/*@Override*/ public string ProcessForm(string method, string action) {
		if(action == null) return null;
		if(method == null) method = "GET";
		method = method.JToUpperCase();
		if(!(method.JEquals("POST") || method.JEquals("GET")))
			return null; // no irregular form sending methods
		// FIXME what about /downloads/ /friends/ etc?
		// Allow access to Library for searching, form passwords are used for actions such as adding bookmarks
		if(action.JEquals("/library/"))
			return action;
		try {
			JavaURI uri = URIPreEncoder.EncodeURI(action);
			if(uri.GetScheme() != null || uri.GetHost() != null || uri.GetPort() != -1 || uri.GetUserInfo() != null)
				throw new CommentException(L10n("invalidFormURI"));
			string path = uri.GetPath();
			if(path.JStartsWith(PLUGINS_PREFIX)) {
				string after = path.JSubstring(PLUGINS_PREFIX.Length);
				if(after.JContains("../"))
					throw new CommentException(L10n("invalidFormURIAttemptToEscape"));
				if(after.JMatches("[A-Za-z0-9\\.]+"))
					return uri.ToASCIIString();
			}
		} catch (URISyntaxException e) {
			throw new CommentException(L10n("couldNotParseFormURIWithError", "error", e.Message));
		}
		// Otherwise disallow.
		return null;
	}

	/** Processes a tag. It calls the TagReplacerCallback if present.
	 * @param pt - The tag, that needs to be processed
	 * @return The replacement for the tag, or null, if no replacement needed*/
	/*@Override*/ public string ProcessTag(HTMLFilter.ParsedTag pt) {
		if(trc!=null){
			return trc.ProcessTag(pt,this);
		}else{
			return null;
		}
	}

	/*@Override*/ public void OnFinished() {
		if(cb != null)
			cb.OnFinishedPage();
	}

	/**
	 * Sets the {@link BaseL10n l10n provider} to use for translating some
	 * error messages. If this method is not called, {@link NodeL10n}’s
	 * {@link NodeL10n#getBase() l10n provider} is used.
	 * <p>
	 * This method should only be called from tests.
	 *
	 * @param l10n The l10n provider to use
	 */
	internal static void SetBaseL10n(BaseL10n l10n) {
		GenericReadFilterCallback.l10n = l10n;
	}

}
