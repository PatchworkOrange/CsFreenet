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
public partial class N2NTMToadlet : Toadlet {
	private Freenet.Node.Node node;
	private LocalFileN2NMToadlet browser;
	protected internal N2NTMToadlet(Freenet.Node.Node n, NodeClientCore core,
			IHighLevelSimpleClient client) : base(client) {
		browser = new LocalFileN2NMToadlet(core, client);
		this.node = n;
	}

	public virtual Toadlet GetBrowser() {
		return browser;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
			{

	if(!ctx.CheckFullAccess(this))
	    return;

		if (request.IsParameterSet("peernode_hashcode")) {
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("sendMessage"), ctx);
			HTMLNode contentNode = page.GetContentNode();

			string peernode_name = null;
			string input_hashcode_string = request.GetParam("peernode_hashcode");
			int input_hashcode = -1;
			try {
				input_hashcode = JavaNum.ParseInt(input_hashcode_string);
			} catch (FormatException e) {
				// ignore here, handle below
			}
			if (input_hashcode != -1) {
				DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
				foreach (DarknetPeerNode pn in peerNodes) {
					int peer_hashcode = pn.GetHashCode();
					if (peer_hashcode == input_hashcode) {
						peernode_name = pn.GetName();
						break;
					}
				}
			}
			if (peernode_name == null) {
				contentNode.AddChild(CreatePeerInfobox("infobox-error",
						L10n("peerNotFoundTitle"), L10n("peerNotFoundWithHash",
								"hash", input_hashcode_string)));
				this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			}
			IDictionary<string, string> peers = new JavaHashMap<string, string>();
			peers.JPut(input_hashcode_string, peernode_name);
			CreateN2NTMSendForm(ctx.IsAdvancedModeEnabled(), contentNode, ctx, peers);
			this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;
		}
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", "/friends/");
		ctx.SendReplyHeaders(302, "Found", headers, null, 0);
	}

	private string L10n(string key, string[] pattern, string[] value) {
		return NodeL10n.GetBase().GetString("N2NTMToadlet." + key, pattern, value);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("N2NTMToadlet." + key, new string[] { pattern }, new string[] { value });
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("N2NTMToadlet." + key);
	}

	/*
	 * File size limit is 1 MiB (1024*1024 bytes) or 5% of maximum Java memory, whichever is greater.
	 */
	private static long MaxSize(){
		long memory = NodeStarter.GetMemoryLimitBytes();
		if(memory == long.MaxValue || memory <= 0) return 1024*1024;
		long maxMem = JavaMath.Round(0.05*memory);
		long limit = Math.Max(maxMem, 1024*1024);
		return limit;
	}

	private static HTMLNode CreatePeerInfobox(string infoboxType,
			string header, string message) {
		HTMLNode infobox = new HTMLNode("div", "class", "infobox "+infoboxType);
		infobox.AddChild("div", "class", "infobox-header", header);
		HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
		infoboxContent.AddChild("#", message);
		HTMLNode list = infoboxContent.AddChild("ul");
		Toadlet.AddHomepageLink(list);
		list.AddChild("li").AddChild("a", new string[] { "href", "title" },
			new string[] { "/friends/", L10n("returnToFriends") },
			L10n("friends"));
		return infobox;
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
			{

	if(!ctx.CheckFullAccess(this))
	    return;

		//Browse button clicked. Redirect.
		if(request.IsPartSet("n2nm-browse"))
		{
			try {
				throw new RedirectException(LocalFileN2NMToadlet.PATH);
			} catch (URISyntaxException e) {
				//Should be impossible because the browser is registered with .PATH.
			}
			return;
		}

		if (request.IsPartSet("n2nm-upload") || request.IsPartSet(LocalFileBrowserToadlet.selectFile) || request.IsPartSet("send")) {
			FileInfo filename = null;
			string message = request.GetPartAsStringFailsafe("message", 1024 * 1024);
			message = message.JTrim();
			string messageHead = message.JSubstring(0, Math.Min(message.Length, 1024));
			if (message.Length > 1024 * 128) {
				this.WriteTextReply(ctx, 400, "Bad request", L10n("tooLong"));
				return;
			}
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("processingSend"), ctx);
			HTMLNode contentNode = page.GetContentNode();
			HTMLNode peerTableInfobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			if(request.IsPartSet(LocalFileBrowserToadlet.selectFile)) {
				string fnam = request.GetPartAsStringFailsafe("filename", 1024);
				if(fnam != null && !fnam.JIsEmpty()) {
					filename = new FileInfo(fnam);
					if(!(filename.JExists() && filename.CanRead())) {
						peerTableInfobox.AddChild("#", L10n("noSuchFileOrCannotRead"));
						Toadlet.AddHomepageLink(peerTableInfobox);
						this.WriteHTMLReply(ctx, 400, "OK", page.Generate());
						return;
					}
				}
			}

			HTMLNode peerTable = peerTableInfobox.AddChild("table", "class", "n2ntm-send-statuses");
			HTMLNode peerTableHeaderRow = peerTable.AddChild("tr");
			peerTableHeaderRow.AddChild("th", L10n("peerName"));
			peerTableHeaderRow.AddChild("th", L10n("sendStatus"));
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_" + pn.GetHashCode())) {
					int status;

					if(filename != null) {
						try {
							status = pn.SendFileOffer(filename, messageHead);
						} catch (IOException e) {
							peerTableInfobox.AddChild("#", L10n("noSuchFileOrCannotRead"));
							Toadlet.AddHomepageLink(peerTableInfobox);
							AddUnsentMessageTextInfo(peerTableInfobox, message);
							this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
							return;
						}
					} else if(request.IsPartSet("n2nm-upload")) {
						try{
							IHTTPUploadedFile file = request.GetUploadedFile("n2nm-upload");
							if(!file.GetFilename().JIsEmpty()) {
								long size = request.GetUploadedFile("n2nm-upload").GetData().Size();
								if(size > 0) {
									long limit = MaxSize();
									if(size > limit){
										peerTableInfobox.AddChild("#", L10n("tooLarge", new string[] {"attempt", "limit"},
												new string[] {SizeUtil.FormatSize(size, true), SizeUtil.FormatSize(limit, true)}));
										HTMLNode list = peerTableInfobox.AddChild("ul");
										Toadlet.AddHomepageLink(list);
										list.AddChild("li").AddChild("a", new string[] { "href", "title" },
												new string[] { "/friends/", L10n("returnToFriends") },
												L10n("friends"));
										AddUnsentMessageTextInfo(peerTableInfobox, message);
										this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
										return;
									}
									status = pn.SendFileOffer(request.GetUploadedFile("n2nm-upload"), messageHead);
								}
							}
						} catch (IOException e) {
							peerTableInfobox.AddChild("#", L10n("uploadFailed"));
							Toadlet.AddHomepageLink(peerTableInfobox);
							AddUnsentMessageTextInfo(peerTableInfobox, message);
							this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
							return;
						}
					}
					status = pn.SendTextFeed(message);

					string sendStatusShort;
					string sendStatusLong;
					string sendStatusClass;
					if(status == PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF) {
						sendStatusShort = L10n("delayedTitle");
						sendStatusLong = L10n("delayed");
						sendStatusClass = "n2ntm-send-delayed";
						Logger.Normal(this, "Sent N2NTM to '"
								+ pn.GetName() + "': " + message);
					} else if(status == PeerManager.PEER_NODE_STATUS_CONNECTED) {
						sendStatusShort = L10n("sentTitle");
						sendStatusLong = L10n("sent");
						sendStatusClass = "n2ntm-send-sent";
						Logger.Normal(this, "Sent N2NTM to '"
								+ pn.GetName() + "': " + message);
					} else {
						sendStatusShort = L10n("queuedTitle");
						sendStatusLong = L10n("queued");
						sendStatusClass = "n2ntm-send-queued";
						Logger.Normal(this, "Queued N2NTM to '"
								+ pn.GetName() + "': " + message);
					}
					HTMLNode peerRow = peerTable.AddChild("tr");
					peerRow.AddChild("td", "class", "peer-name").AddChild("#", pn.GetName());
					peerRow.AddChild("td", "class", sendStatusClass)
									.AddChild("span",
									new string[] { "title", "style" },
									new string[] { sendStatusLong,
											"border-bottom: 1px dotted; cursor: help;" },
									sendStatusShort);
				}
			}
			HTMLNode infoboxContent = peerTableInfobox.AddChild("div", "class",
					"n2ntm-message-text");
			infoboxContent.AddChild("#", message);
			HTMLNode list_1 = peerTableInfobox.AddChild("ul");
			Toadlet.AddHomepageLink(list_1);
			list_1.AddChild("li").AddChild("a", new string[] { "href", "title" },
					new string[] { "/friends/", L10n("returnToFriends") },
					L10n("friends"));
			this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;
		}
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", "/friends/");
		ctx.SendReplyHeaders(302, "Found", headers, null, 0);
	}

	public static void AddUnsentMessageTextInfo(HTMLNode node, string message) {
		node.AddChild("p", L10n("unsentMessageText"));
		node.AddChild("p", message);
	}

	public static void CreateN2NTMSendForm(bool advancedMode,
			HTMLNode contentNode, IToadletContext ctx, IDictionary<string, string> peers)
			{
		HTMLNode infobox = contentNode.AddChild("div", new string[] { "class",
				"id" }, new string[] { "infobox", "n2nbox" });
		infobox.AddChild("div", "class", "infobox-header", L10n("sendMessage"));
		HTMLNode messageTargets = infobox.AddChild("div", "class",
				"infobox-content");
		messageTargets.AddChild("p", L10n("composingMessageLabel"));
		HTMLNode messageTargetList = messageTargets.AddChild("ul");
		// Iterate peers
		foreach (string peer_name in peers.Values) {
			messageTargetList.AddChild("li", peer_name);
		}
		HTMLNode infoboxContent = infobox.AddChild("div", "class", "infobox-content");
		HTMLNode messageForm = ctx.AddFormChild(infoboxContent, "/send_n2ntm/", "sendN2NTMForm");
		// Iterate peers
		foreach (string peerNodeHash in peers.Keys) {
			messageForm.AddChild("input", new string[] { "type", "name",
					"value" }, new string[] { "hidden", "node_" + peerNodeHash,
					"1" });
		}
		messageForm.AddChild("textarea", new string[] { "id", "name", "rows",
				"cols" }, new string[] { "n2ntmtext", "message", "8", "74" });
		if(advancedMode){
			messageForm.AddChild("br");
			messageForm.AddChild("#", NodeL10n.GetBase().GetString("N2NTMToadlet.mayAttachFile"));
			if(ctx.IsAllowedFullAccess()) {
				messageForm.AddChild("br");
				messageForm.AddChild("#", NodeL10n.GetBase().GetString("QueueToadlet.insertFileBrowseLabel")+": ");
				messageForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "n2nm-browse", NodeL10n.GetBase().GetString("QueueToadlet.insertFileBrowseButton") + "..." });
				messageForm.AddChild("br");
			}
			messageForm.AddChild("#", NodeL10n.GetBase().GetString("N2NTMToadlet.sizeWarning", "limit", SizeUtil.FormatSize(MaxSize(), true)));
			messageForm.AddChild("br");
			messageForm.AddChild("#", NodeL10n.GetBase().GetString("QueueToadlet.insertFileLabel") + ": ");
			messageForm.AddChild("input", new string[] {"type", "name", "value" }, new string[] { "file", "n2nm-upload", "" });
			messageForm.AddChild("br");
		}
		messageForm.AddChild("input", new string[] { "type", "name", "value" },
				new string[] { "submit", "send", L10n("sendMessageShort") });
	}

	public override string Path() {
		return "/send_n2ntm/";
	}
}
