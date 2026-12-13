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

/**
 * Decode URL Toadlet. Accessible from <code>http://.../decode/</code>.
 * 
 * Allow for Firefox about:config option keyword.URL to work properly.
 */
public partial class DecodeToadlet : Toadlet {
	internal DecodeToadlet(IHighLevelSimpleClient client, NodeClientCore c) : base(client) {
		this.core=c;
	}
	
	internal NodeClientCore core;
	
	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
	    
		PageNode page = ctx.GetPageMaker().GetPageNode("Redirect to Decoded link", ctx);
		HTMLNode contentNode = page.GetContentNode();
		
		if(ctx.IsAllowedFullAccess())
			contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
		
		string requestPath = request.GetPath().JSubstring(Path().Length);

		//Without this it'll try to look in the current directory which will be /decode and won't work.
		string keyToFetch = "/" + requestPath;

		// This is for when a browser can't handle 301s, should very rarely (never?) be seen.
		ctx.GetPageMaker().GetInfobox("infobox-warning", "Decode Link", contentNode, "decode-not-redirected", true).
		    AddChild("a", "href", keyToFetch, "Click Here to be re-directed");

		this.WriteHTMLReply(ctx, 301, "Moved Permanently\nLocation: "+ keyToFetch, page.Generate());
	}

	public override string Path() {
		return "/decode/";
	}

}
