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
using ParsedTag = Freenet.Client.Filter.HTMLFilter.ParsedTag;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Filter;

/** This TagReplcaerCallback adds pushing support for freesites, and replaces their img's to pushed ones */
public partial class PushingTagReplacerCallback : ITagReplacerCallback {

	/** The FProxyFetchTracker */
	private FProxyFetchTracker	tracker;
	/** The maxSize used for fetching */
	private long				maxSize;
	/** The current ToadletContext */
	private IToadletContext		ctx;

	/**
	 * Constructor
	 * 
	 * @param tracker
	 *            - The FProxyFetchTracker
	 * @param maxSize
	 *            - The maxSize used for fetching
	 * @param ctx
	 *            - The current ToadletContext
	 */
	public PushingTagReplacerCallback(FProxyFetchTracker tracker, long maxSize, IToadletContext ctx) {
		this.tracker = tracker;
		this.maxSize = maxSize;
		this.ctx = ctx;
	}

	/**
	 * Returns the javascript code that initializes the l10n on the client side. It must be inserted to the page.
	 * 
	 * @return The javascript code that needs to be inserted in order to l10n work
	 */
	public static string GetClientSideLocalizationScript() {
		StringBuilder l10nBuilder = new StringBuilder("var l10n={\n");
		bool isNamePresentAtLeastOnce=false;
		foreach (string key in NodeL10n.GetBase().GetAllNamesWithPrefix("fproxy.push")) {
			l10nBuilder.Append(key.JSubstring("fproxy.push".Length + 1) + ": \"" + HTMLEncoder.Encode(NodeL10n.GetBase().GetString(key)) + "\",\n");
			isNamePresentAtLeastOnce=true;
		}
		string l10n = isNamePresentAtLeastOnce?l10nBuilder.JSubstring(0, l10nBuilder.Length - 2):l10nBuilder.ToString();
		l10n = l10n.JConcat("\n};");
		return l10n;
	}

	public virtual string ProcessTag(ParsedTag pt, IURIProcessor uriProcessor) {
		// If javascript or pushing is disabled, then it won't need pushing
		if (ctx.GetContainer().IsFProxyJavascriptEnabled() && ctx.GetContainer().IsFProxyWebPushingEnabled()) {
			if (pt.element.JToLowerCase().JCompareTo("img") == 0) {
				// Img's needs to be replaced with pushed ImageElement's
				foreach (string attr in pt.unparsedAttrs) {
					string name = attr.JSubstring(0, attr.JIndexOf('='));
					string value = attr.JSubstring(attr.JIndexOf('=') + 2, attr.Length - 1);
					if (name.JCompareTo("src") == 0) {
						string src;
						try {
							// We need absolute URI
							src = uriProcessor.MakeURIAbsolute(uriProcessor.ProcessURI(value, null, false, false));
						} catch (CommentException ce) {
							return null;
						} catch (URISyntaxException use) {
							return null;
						}
						if (src.JStartsWith("/")) {
							src = src.JSubstring(1);
						}
						try {
							// Create the ImageElement
							return new ImageElement(tracker, new FreenetURI(src), maxSize, ctx, pt, true).Generate();
						} catch (MalformedURLException mue) {
							return null;
						}
					}
				}
			} else if (pt.element.JToLowerCase().JCompareTo("body") == 0 && pt.startSlash==true) {
				// After the <body>, we need to insert the requestId and the l10n script
				return "".JConcat(/*new XmlAlertElement(ctx).generate()*/"".JConcat("<input id=\"requestId\" type=\"hidden\" value=\"" + ctx.GetUniqueId() + "\" name=\"requestId\"/>")).JConcat("<script type=\"text/javascript\" language=\"javascript\">".JConcat(GetClientSideLocalizationScript()).JConcat("</script>")).JConcat("</body>");
			} else if (pt.element.JToLowerCase().JCompareTo("head") == 0) {
				// After the <head>, we need to add GWT support
				return "<head><script type=\"text/javascript\" language=\"javascript\" src=\"/static/freenetjs/freenetjs.nocache.js\"></script><noscript><style> .jsonly {display:none;}</style></noscript><link href=\"/static/reset.css\" rel=\"stylesheet\" type=\"text/css\" />";
			}
		}
		return null;
	}

}
