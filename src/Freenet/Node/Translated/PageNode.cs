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

/** PageNode is a wrapper similar to InfoboxNode for a whole page. Similarly, PageNode.outer is the 
 * HTML for the whole page, PageNode.content is where you add content to the page, and headNode is 
 * the <head> element so you can add headers. The title will already have been added. */
public partial class PageNode : InfoboxNode {

	/** Return the HTMLNode corresponding to the &lt;head&gt; tag, so we can add stuff to it, e.g. 
	 * &lt;meta&gt; tags. */
	public readonly HTMLNode headNode;

	internal PageNode(HTMLNode page, HTMLNode head, HTMLNode content) : base(page, content) {
		this.headNode = head;
	}

	public virtual HTMLNode GetHeadNode() {
		return headNode;
	}

	/**
	 * Adds a custom style sheet to the header of the page.
	 *
	 * @param customStyleSheet
	 *            The URL of the custom style sheet
	 */
	public virtual void AddCustomStyleSheet(string customStyleSheet) {
		AddForwardLink("stylesheet", customStyleSheet, "text/css", "screen");
	}

	/**
	 * Adds a document relationship forward link to the HTML document's HEAD
	 * node.
	 *
	 * @param linkType
	 *            The link type (e.g. "stylesheet" or "shortcut icon")
	 * @param href
	 *            The link
	 */
	public virtual void AddForwardLink(string linkType, string href) {
		AddForwardLink(linkType, href, null, null);
	}

	/**
	 * Adds a document relationship forward link to the HTML document's HEAD
	 * node.
	 *
	 * @param linkType
	 *            The link type (e.g. "stylesheet" or "shortcut icon")
	 * @param href
	 *            The link
	 * @param type
	 *            The type of the referenced data
	 * @param media
	 *            The media for which this link is valid
	 */
	public virtual void AddForwardLink(string linkType, string href, string type, string media) {
		HTMLNode linkNode = headNode.AddChild("link", new string[] { "rel", "href" }, new string[] { linkType, href });
		if (type != null) {
			linkNode.AddAttribute("type", type);
		}
		if (media != null) {
			linkNode.AddAttribute("media", media);
		}
	}

}
