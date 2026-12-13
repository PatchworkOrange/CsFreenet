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

/** Represents a box (or a page, see PageNode). This is a bit of HTML for a box. We return the 
 * "outer", which is the HTML for the whole box, so you can render it to HTML, or add it to 
 * another HTMLNode, and we return the "content", which is the inside of the box, where you
 * can add content.
 * @author toad 
 */
public partial class InfoboxNode {

	/** The top of the tree. Use this to add the box to a parent HTMLNode, or if it's a page, to
	 * render the whole page as HTML. */
	public readonly HTMLNode outer;
	/** The inside of the box. Use this to add content inside the box. */
	public readonly HTMLNode content;

	internal InfoboxNode(HTMLNode box, HTMLNode content) {
		this.outer = box;
		this.content = content;
	}

	/**
	 * Calls {@link HTMLNode#generate()} on the
	 * {@link #getOuterNode() outer node} and returns the generated HTML.
	 */
	public virtual string Generate() {
		return outer.Generate();
	}

	public virtual HTMLNode GetOuterNode() {
		return outer;
	}

	public virtual HTMLNode GetContentNode() {
		return content;
	}

}
