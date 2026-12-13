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

public partial class ChatForumsToadlet : Toadlet, ILinkEnabledCallback {

	private readonly PluginManager plugins;
	
	protected internal ChatForumsToadlet(IHighLevelSimpleClient client, PluginManager plugins) : base(client) {
		this.plugins = plugins;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("title"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		
		contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
		
		HTMLNode contentBox = ctx.GetPageMaker().GetInfobox("infobox-information", L10n("title"), contentNode, "chat-list", true);

		NodeL10n.GetBase().AddL10nSubstitution(contentBox.AddChild("p"), "ChatForumsToadlet.fsng",
				new string[] { "fsng" },
				new HTMLNode[] { HTMLNode.Link("/USK@t5zaONbYd5DvGNNSokVnDCdrIEytn9U5SSD~pYF0RTE,guWyS9aCMcywU5PFBrKsMiXs7LzwKfQlGSRi17fpffc,AQACAAE/fsng/-56/") });

		
		HTMLNode ul = contentBox.AddChild("ul");
		HTMLNode li = ul.AddChild("li");
		NodeL10n.GetBase().AddL10nSubstitution(li, "ChatForumsToadlet.fms",
		        new string[] { "fms", "fms-help" },
		        new HTMLNode[] { HTMLNode.Link("/USK@0npnMrqZNKRCRoGojZV93UNHCMN-6UU3rRSAmP6jNLE,~BG-edFtdCC1cSH4O3BWdeIYa8Sw5DfyrSV-TKdO5ec,AQACAAE/fms/-137/"),
		                HTMLNode.Link("/SSK@ugb~uuscsidMI-Ze8laZe~o3BUIb3S50i25RIwDH99M,9T20t3xoG-dQfMO94LGOl9AxRTkaz~TykFY-voqaTQI,AQACAAE/FAFS-49/files/fms.htm")});
		li = ul.AddChild("li");
		NodeL10n.GetBase().AddL10nSubstitution(li, "ChatForumsToadlet.sone",
		       new string[] { "sone"},
			       new HTMLNode[] {
				   HTMLNode.Link("/USK@nwa8lHa271k2QvJ8aa0Ov7IHAV-DFOCFgmDt3X6BpCI,DuQSUZiI~agF8c-6tjsFFGuZ8eICrzWCILB60nT8KKo,AQACAAE/sone/-72/")});
		contentBox.AddChild("p", L10n("content2"));
		
		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("ChatForumsToadlet." + @string);
	}

	public override string Path() {
		return "/chat/";
	}

	public virtual bool IsEnabled(IToadletContext ctx) {
		return !plugins.IsPluginLoaded("plugins.Freetalk.Freetalk");
	}

	
}
