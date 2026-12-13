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
 * Simple Help Toadlet.  Provides an offline means of looking up some basic info, howtos, and FAQ
 * Likely to be superceded someday by an offical Freesite and binary blob included in install package.
 * @author Juiceman
 */
public partial class SimpleHelpToadlet : Toadlet {
	internal SimpleHelpToadlet(IHighLevelSimpleClient client, NodeClientCore c) : base(client) {
		this.core=c;
	}
	
	internal NodeClientCore core;

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {

		
		PageNode page = ctx.GetPageMaker().GetPageNode("Freenet " + NodeL10n.GetBase().GetString("FProxyToadlet.help"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		
		if(ctx.IsAllowedFullAccess())
			contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
		
		// Description infobox
		HTMLNode helpScreenContent1 = ctx.GetPageMaker().GetInfobox("infobox-content", NodeL10n.GetBase().GetString("SimpleHelpToadlet.descriptionTitle"), contentNode, "freenet-description", true);
		helpScreenContent1.AddChild("#", NodeL10n.GetBase().GetString("SimpleHelpToadlet.descriptionText"));
		
		// Definitions infobox
		HTMLNode helpScreenContent2 = ctx.GetPageMaker().GetInfobox("infobox-content", NodeL10n.GetBase().GetString("SimpleHelpToadlet.definitionsTitle"), contentNode, "freenet-definitions", true);
		
		HTMLNode table = helpScreenContent2.AddChild("table", new string[]{"border", "style"}, new string[]{"0", "border: none"});
       
                HTMLNode row = table.AddChild("tr");
                row.AddChild("td", "style", "border: none");
              
		row.AddChild("#", NodeL10n.GetBase().GetString("SimpleHelpToadlet.CHK"));
		row.AddChild("br");
		row.AddChild("#", NodeL10n.GetBase().GetString("SimpleHelpToadlet.SSK"));
		row.AddChild("br");
		row.AddChild("#", NodeL10n.GetBase().GetString("SimpleHelpToadlet.USK"));
		
		// Port forwarding, etc.	
		HTMLNode helpScreenContent3 = ctx.GetPageMaker().GetInfobox("infobox-content", NodeL10n.GetBase().GetString("SimpleHelpToadlet.connectivityTitle"), contentNode, "freenet-connectivity", true);
		helpScreenContent3.AddChild("#", NodeL10n.GetBase().GetString("SimpleHelpToadlet.connectivityText"));
		
		
		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
		
	}

	public override string Path() {
		return "/help/";
	}
	
}
