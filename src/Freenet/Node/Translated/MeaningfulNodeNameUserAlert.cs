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

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class MeaningfulNodeNameUserAlert : AbstractUserAlert {
	private readonly Freenet.Node.Node node;

	public MeaningfulNodeNameUserAlert(Freenet.Node.Node n) : base(true, null, null, null, null, IUserAlert.WARNING, true, NodeL10n.GetBase().GetString("UserAlert.hide"), true, null) {
		this.node = n;
	}
	
	public override string GetTitle() {
		return L10n("noNodeNickTitle");
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("MeaningfulNodeNameUserAlert."+key);
	}

	public override string GetText() {
		return L10n("noNodeNick");
	}
	
	public override string GetShortText() {
		return L10n("noNodeNickShort");
	}

	public override HTMLNode GetHTMLText() {
		SubConfig sc = node.GetConfig().JGet("node");
		Option o = sc.GetOption("name");

		HTMLNode alertNode = new HTMLNode("div");
		HTMLNode textNode = alertNode.AddChild("div");
		textNode.AddChild("#", L10n("noNodeNick"));
		HTMLNode formNode = alertNode.AddChild("form", new string[] { "action", "method" }, new string[] { "/config/"+sc.GetPrefix(), "post" });
		formNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "formPassword", node.GetClientCore().GetFormPassword() });
		formNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "subconfig", sc.GetPrefix() });
		HTMLNode listNode = formNode.AddChild("ul", "class", "config");
		HTMLNode itemNode = listNode.AddChild("li");
		itemNode.AddChild("span", new string[]{ "class", "title", "style" },
				new string[]{ "configshortdesc", NodeL10n.GetBase().GetString("ConfigToadlet.defaultIs", new string[] { "default" }, new string[] { o.GetDefault() }), 
				"cursor: help;" }).AddChild(o.GetShortDescNode());
		itemNode.AddChild("input", new string[] { "type", "class", "alt", "name", "value" }, new string[] { "text", "config", o.GetShortDesc(), "node.name", o.GetValueDisplayString() });
		itemNode.AddChild("span", "class", "configlongdesc").AddChild(o.GetLongDescNode());
		formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", NodeL10n.GetBase().GetString("UserAlert.apply") });
		formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "reset", NodeL10n.GetBase().GetString("UserAlert.reset") });

		return alertNode;
	}

	public override bool IsValid() {
		return node.GetPeers().AnyDarknetPeers();
	}
}
