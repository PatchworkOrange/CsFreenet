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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class IPUndetectedUserAlert : AbstractUserAlert {
	
	public IPUndetectedUserAlert(Freenet.Node.Node n) : base(true, null, null, null, null, (short) 0, true, NodeL10n.GetBase().GetString("UserAlert.hide"), false, null) {
		this.node = n;
	}
	
	internal Freenet.Node.Node node;
	
	public override string GetTitle() {
		return L10n("unknownAddressTitle");
	}

	public override string GetText() {
		if(node.GetIpDetector().NoDetectPlugins())
			return L10n("noDetectorPlugins");
		if(node.GetIpDetector().IsDetecting())
			return L10n("detecting");
		else
			return L10n("unknownAddress", "port", JavaString.ValueOf(node.GetDarknetPortNumber())) + ' ' + TextPortForwardSuggestion();
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("IPUndetectedUserAlert."+key);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("IPUndetectedUserAlert."+key, pattern, value);
	}

	private string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("IPUndetectedUserAlert."+key, patterns, values);
	}
	
	public override bool IsValid() {
		if(node.IsOpennetEnabled())
			return false;
		if(node.GetPeers().CountConnectiblePeers() >= 5 && (node.GetUptime() < ((long)(1) * 60000) || node.GetIpDetector().IsDetecting()))
			return false;
		return true;
	}

	public override HTMLNode GetHTMLText() {
		HTMLNode textNode = new HTMLNode("div");
		SubConfig sc = node.GetConfig().JGet("node");
		Option o = sc.GetOption("tempIPAddressHint");
		
		NodeL10n.GetBase().AddL10nSubstitution(textNode, "IPUndetectedUserAlert."+(node.GetIpDetector().IsDetecting() ? "detectingWithConfigLink" : "unknownAddressWithConfigLink"),
				new string[] { "link" },
				new HTMLNode[] { HTMLNode.Link("/config/"+sc.GetPrefix()) });
		
		int peers = node.GetPeers().GetDarknetPeers().Length;
		if(peers > 0)
			textNode.AddChild("p", L10n("noIPMaybeFromPeers", "number", JavaString.ValueOf(peers)));
		
		if(node.GetIpDetector().NoDetectPlugins()) {
			HTMLNode p = textNode.AddChild("p");
			NodeL10n.GetBase().AddL10nSubstitution(p, "IPUndetectedUserAlert.loadDetectPlugins", new string[] { "plugins", "config", },
					new HTMLNode[] { HTMLNode.Link("/plugins/"), HTMLNode.Link("/config/node") });
		} else if(!node.GetIpDetector().HasJSTUN() && !node.GetIpDetector().IsDetecting()) {
			HTMLNode p = textNode.AddChild("p");
			NodeL10n.GetBase().AddL10nSubstitution(p, "IPUndetectedUserAlert.loadJSTUN", new string[] { "plugins" },
					new HTMLNode[] { HTMLNode.Link("/plugins/") });
		}
		
		AddPortForwardSuggestion(textNode);
		
		HTMLNode formNode = textNode.AddChild("form", new string[] { "action", "method" }, new string[] { "/config/"+sc.GetPrefix(), "post" });
		formNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "formPassword", node.GetClientCore().GetFormPassword() });
		formNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "subconfig", sc.GetPrefix() });
		HTMLNode listNode = formNode.AddChild("ul", "class", "config");
		HTMLNode itemNode = listNode.AddChild("li");
		itemNode.AddChild("span", "class", "configshortdesc", o.GetLocalisedShortDesc()).AddChild("input", new string[] { "type", "name", "value" }, new string[] { "text", sc.GetPrefix() + ".tempIPAddressHint", o.GetValueDisplayString() });
		itemNode.AddChild("span", "class", "configlongdesc", o.GetLocalisedLongDesc());
		formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "submit", NodeL10n.GetBase().GetString("UserAlert.apply") });
		formNode.AddChild("input", new string[] { "type", "value" }, new string[] { "reset", NodeL10n.GetBase().GetString("UserAlert.reset") });
		
		return textNode;
	}

	private void AddPortForwardSuggestion(HTMLNode textNode) {
		// FIXME we should support any number of ports, UDP or TCP, and pick them up from the node as we do with the forwarding plugin ... that would be a bit of a pain for L10n though ...
		int darknetPort = node.GetDarknetPortNumber();
		int opennetPort = node.GetOpennetFNPPort();
		if(opennetPort <= 0) {
			textNode.AddChild("#", " "+L10n("suggestForwardPort", "port", JavaString.ValueOf(darknetPort)));
		} else {
			textNode.AddChild("#", " "+L10n("suggestForwardTwoPorts", new string[] { "port1", "port2" }, 
					new string[] { JavaString.ValueOf(darknetPort), JavaString.ValueOf(opennetPort) }));
		}
	}

	private string TextPortForwardSuggestion() {
		// FIXME we should support any number of ports, UDP or TCP, and pick them up from the node as we do with the forwarding plugin ... that would be a bit of a pain for L10n though ...
		int darknetPort = node.GetDarknetPortNumber();
		int opennetPort = node.GetOpennetFNPPort();
		if(opennetPort <= 0) {
			return L10n("suggestForwardPort", "port", JavaString.ValueOf(darknetPort));
		} else {
			return " "+L10n("suggestForwardTwoPorts", new string[] { "port1", "port2" }, 
					new string[] { JavaString.ValueOf(darknetPort), JavaString.ValueOf(opennetPort) });
		}
	}

	public override short GetPriorityClass() {
		if(node.GetIpDetector().IsDetecting())
			return IUserAlert.WARNING;
		else
			return IUserAlert.ERROR;
	}

	public override string GetShortText() {
		if(node.GetIpDetector().NoDetectPlugins())
			return L10n("noDetectorPlugins");
		if(node.GetIpDetector().IsDetecting())
			return L10n("detectingShort");
		else
			return L10n("unknownAddressShort");
	}

}
