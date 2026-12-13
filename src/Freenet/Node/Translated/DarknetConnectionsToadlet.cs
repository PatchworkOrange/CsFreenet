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
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
using FRIEND_VISIBILITY = Freenet.Node.DarknetPeerNode.FRIEND_VISIBILITY;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class DarknetConnectionsToadlet : ConnectionsToadlet {
	
	internal DarknetConnectionsToadlet(Freenet.Node.Node n, NodeClientCore core, IHighLevelSimpleClient client) : base(n, core, client) {
	}

	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("DarknetConnectionsToadlet."+@string);
	}
	
	public partial class DarknetComparator : ComparatorByStatus {
	internal DarknetConnectionsToadlet outer;


		internal DarknetComparator(DarknetConnectionsToadlet outer, string sortBy, bool reversed) : base(outer, sortBy, reversed) { this.outer = outer;
		}
	
		protected internal override int CustomCompare(PeerNodeStatus firstNode, PeerNodeStatus secondNode, string sortBy) {
			switch (sortBy) {
				case "name":
					return ((DarknetPeerNodeStatus) firstNode).GetName().CompareToIgnoreCase(((DarknetPeerNodeStatus) secondNode).GetName());
				case "privnote":
					return ((DarknetPeerNodeStatus) firstNode).GetPrivateDarknetCommentNote().CompareToIgnoreCase(((DarknetPeerNodeStatus) secondNode).GetPrivateDarknetCommentNote());
				case "trust":
					return ((DarknetPeerNodeStatus) firstNode).GetTrustLevel().JCompareTo(((DarknetPeerNodeStatus) secondNode).GetTrustLevel());
				case "visibility":
					int ret = ((DarknetPeerNodeStatus) firstNode).GetOurVisibility().JCompareTo(((DarknetPeerNodeStatus) secondNode).GetOurVisibility());
					if (ret != 0) return ret;
					return ((DarknetPeerNodeStatus) firstNode).GetTheirVisibility().JCompareTo(((DarknetPeerNodeStatus) secondNode).GetTheirVisibility());
				default:
					return base.CustomCompare(firstNode, secondNode, sortBy);
			}
		}
		
		/** Default comparison, after taking into account status */
		protected internal override int LastResortCompare(PeerNodeStatus firstNode, PeerNodeStatus secondNode) {
			return ((DarknetPeerNodeStatus)firstNode).GetName().CompareToIgnoreCase(((DarknetPeerNodeStatus)secondNode).GetName());
		}

	}
	
	protected internal override IComparer<PeerNodeStatus> Comparator(string sortBy, bool reversed) {
		return new DarknetComparator(this, sortBy, reversed);
	}
		
	protected internal override bool HasNameColumn() {
		return true;
	}
	
	protected internal override void DrawNameColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus, bool advanced) {
		// name column
		HTMLNode cell = peerRow.AddChild("td", "class", "peer-name");
		cell.AddChild("a", "href", "/send_n2ntm/?peernode_hashcode=" + peerNodeStatus.GetHashCode(), ((DarknetPeerNodeStatus)peerNodeStatus).GetName());
		if(advanced && peerNodeStatus.hasFullNoderef) {
			cell.AddChild("#", " (");
			cell.AddChild("a", "href", Path()+"friend-"+peerNodeStatus.GetHashCode()+".fref", L10n("noderefLink"));
			cell.AddChild("#", ")");
		}
	}
	
	protected internal override bool HasTrustColumn() {
		return true;
	}

	protected internal override void DrawTrustColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus) {
		peerRow.AddChild("td", "class", "peer-trust").AddChild("#", ((DarknetPeerNodeStatus)peerNodeStatus).GetTrustLevel().Name());
	}

	protected internal override bool HasVisibilityColumn() {
		return true;
	}

	protected internal override void DrawVisibilityColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus, bool advancedModeEnabled) {
		string content = ((DarknetPeerNodeStatus)peerNodeStatus).GetOurVisibility().Name();
		if(advancedModeEnabled)
			content += " ("+((DarknetPeerNodeStatus)peerNodeStatus).GetTheirVisibility().Name()+")";
		peerRow.AddChild("td", "class", "peer-trust").AddChild("#", content);
	}

	protected internal override bool HasPrivateNoteColumn() {
		return true;
	}

	protected internal override void DrawPrivateNoteColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus, bool fProxyJavascriptEnabled) {
		// private darknet node comment note column
		DarknetPeerNodeStatus status = (DarknetPeerNodeStatus) peerNodeStatus;
		if(fProxyJavascriptEnabled) {
			peerRow.AddChild("td", "class", "peer-private-darknet-comment-note").AddChild("input", new string[] { "type", "name", "size", "maxlength", "onChange", "value" }, new string[] { "text", "peerPrivateNote_" + peerNodeStatus.GetHashCode(), "16", "250", "peerNoteChange();", status.GetPrivateDarknetCommentNote() });
		} else {
			peerRow.AddChild("td", "class", "peer-private-darknet-comment-note").AddChild("input", new string[] { "type", "name", "size", "maxlength", "value" }, new string[] { "text", "peerPrivateNote_" + peerNodeStatus.GetHashCode(), "16", "250", status.GetPrivateDarknetCommentNote() });
		}
	}

	protected internal override SimpleFieldSet GetNoderef() {
		return node.ExportDarknetPublicFieldSet();
	}

	protected internal override PeerNodeStatus[] GetPeerNodeStatuses(bool noHeavy) {
		return node.GetPeers().GetDarknetPeerNodeStatuses(noHeavy);
	}

	protected internal override string GetPageTitle(string titleCountString) {
		return NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.fullTitle",
				new string[] {"counts"}, new string[] {titleCountString} );
	}
	
	protected internal override bool ShouldDrawNoderefBox(bool advancedModeEnabled) {
		return advancedModeEnabled; // Convenient for advanced users, but normally we will use the "Add a friend" box.
	}

	protected internal override bool ShowPeerActionsBox() {
		return true;
	}

	protected internal override void DrawPeerActionSelectBox(HTMLNode peerForm, bool advancedModeEnabled) {
		peerForm.AddChild("input",
			 new string[] { "type", "name", "value" },
			 new string[] { "submit", "doSendMessageToPeers", L10n("sendConfidentialMessage") });
		peerForm.AddChild("br");

		HTMLNode actionSelect = peerForm.AddChild("select", new string[] { "id", "name" }, new string[] { "action", "action" });
		actionSelect.AddChild("option", "value", "", L10n("selectAction"));
		actionSelect.AddChild("option", "value", "update_notes", L10n("updateChangedPrivnotes"));
		if(advancedModeEnabled) {
			actionSelect.AddChild("option", "value", "enable", L10n("peersEnable"));
			actionSelect.AddChild("option", "value", "disable", L10n("peersDisable"));
			actionSelect.AddChild("option", "value", "set_burst_only", L10n("peersSetBurstOnly"));
			actionSelect.AddChild("option", "value", "clear_burst_only", L10n("peersClearBurstOnly"));
			actionSelect.AddChild("option", "value", "set_listen_only", L10n("peersSetListenOnly"));
			actionSelect.AddChild("option", "value", "clear_listen_only", L10n("peersClearListenOnly"));
			actionSelect.AddChild("option", "value", "set_allow_local", L10n("peersSetAllowLocal"));
			actionSelect.AddChild("option", "value", "clear_allow_local", L10n("peersClearAllowLocal"));
			actionSelect.AddChild("option", "value", "set_ignore_source_port", L10n("peersSetIgnoreSourcePort"));
			actionSelect.AddChild("option", "value", "clear_ignore_source_port", L10n("peersClearIgnoreSourcePort"));
			actionSelect.AddChild("option", "value", "set_dont_route", L10n("peersSetDontRoute"));
			actionSelect.AddChild("option", "value", "clear_dont_route", L10n("peersClearDontRoute"));
		}
		actionSelect.AddChild("option", "value", "", L10n("separator"));
		actionSelect.AddChild("option", "value", "remove", L10n("removePeers"));
		peerForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "doAction", L10n("go") });
		peerForm.AddChild("br");
		peerForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "doChangeTrust", L10n("changeTrustButton") });
		HTMLNode changeTrustLevelSelect = peerForm.AddChild("select", new string[] { "id", "name" }, new string[] { "changeTrust", "changeTrust" });
		foreach (FRIEND_TRUST trust in FRIEND_TRUST.ValuesBackwards()) {
			changeTrustLevelSelect.AddChild("option", "value", trust.Name(), L10n("peerTrust."+trust.Name()));
		}
		peerForm.AddChild("br");
		peerForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "doChangeVisibility", L10n("changeVisibilityButton") });
		HTMLNode changeVisibilitySelect = peerForm.AddChild("select", new string[] { "id", "name" }, new string[] { "changeVisibility", "changeVisibility" });
		foreach (FRIEND_VISIBILITY trust in FRIEND_VISIBILITY.Values()) {
			changeVisibilitySelect.AddChild("option", "value", trust.Name(), L10n("peerVisibility."+trust.Name()));
		}
	}

	protected internal override string GetPeerListTitle() {
		return L10n("myFriends");
	}

	protected internal override bool AcceptRefPosts() {
		return true;
	}

	protected internal override string DefaultRedirectLocation() {
		return "/friends/"; // FIXME
	}

	/**
	 * Implement other post actions than adding nodes.
	 * @throws IOException 
	 * @throws ToadletContextClosedException 
	 * @throws RedirectException 
	 */
	protected internal override void HandleAltPost(JavaURI uri, IHTTPRequest request, IToadletContext ctx, bool logMINOR) {
		if (request.IsPartSet("doSendMessageToPeers")) {
			PageNode page = ctx.GetPageMaker().GetPageNode(L10n("sendMessageTitle"), ctx);
			HTMLNode contentNode = page.GetContentNode();
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			IDictionary<string, string> peers = new JavaHashMap<string, string>();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					string peer_name = pn.GetName();
					string peer_hash = JavaString.ValueOf(pn.GetHashCode());
					if(!peers.ContainsKey(peer_hash)) {
						peers.JPut(peer_hash, peer_name);
					}
				}
			}
			N2NTMToadlet.CreateN2NTMSendForm(ctx.IsAdvancedModeEnabled(), contentNode, ctx, peers);
			WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("update_notes")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("peerPrivateNote_"+pn.GetHashCode())) {
					if(!request.GetPartAsStringFailsafe("peerPrivateNote_"+pn.GetHashCode(),250).JEquals(pn.GetPrivateDarknetCommentNote())) {
						pn.SetPrivateDarknetCommentNote(request.GetPartAsStringFailsafe("peerPrivateNote_"+pn.GetHashCode(),250));
					}
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("enable")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.EnablePeer();
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("disable")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.DisablePeer();
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("set_burst_only")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetBurstOnly(true);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("clear_burst_only")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetBurstOnly(false);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("set_ignore_source_port")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetIgnoreSourcePort(true);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("clear_ignore_source_port")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetIgnoreSourcePort(false);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("clear_dont_route")) {
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetRoutingStatus(true, true);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("set_dont_route")) {
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if(request.IsPartSet("node_" + pn.GetHashCode())) {
					pn.SetRoutingStatus(false, true);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("set_listen_only")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetListenOnly(true);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("clear_listen_only")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetListenOnly(false);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("set_allow_local")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetAllowLocalAddresses(true);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("clear_allow_local")) {
			//int hashcode = Integer.decode(request.getParam("node")).intValue();
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					pn.SetAllowLocalAddresses(false);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("changeTrust") && request.IsPartSet("doChangeTrust")) {
			FRIEND_TRUST trust = FRIEND_TRUST.ValueOf(request.GetPartAsStringFailsafe("changeTrust", 10));
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {	
					pn.SetTrustLevel(trust);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("changeVisibility") && request.IsPartSet("doChangeVisibility")) {
			FRIEND_VISIBILITY trust = FRIEND_VISIBILITY.ValueOf(request.GetPartAsStringFailsafe("changeVisibility", 10));
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {	
					pn.SetVisibility(trust);
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("remove") || (request.IsPartSet("doAction") && request.GetPartAsStringFailsafe("action",25).JEquals("remove"))) {			
			if(logMINOR) Logger.Minor(this, "Remove node");
			
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {	
					if((pn.TimeLastConnectionCompleted() < (Java.CurrentTimeMillis() - 1000*60*60*24*7) /* one week */) ||  (pn.peerNodeStatus == PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED) || request.IsPartSet("forceit")){
						this.node.RemovePeerConnection(pn);
						if(logMINOR) Logger.Minor(this, "Removed node: node_"+pn.GetHashCode());
					}else{
						if(logMINOR) Logger.Minor(this, "Refusing to remove : node_"+pn.GetHashCode()+" (trying to prevent network churn) : let's display the warning message.");
						PageNode page = ctx.GetPageMaker().GetPageNode(L10n("confirmRemoveNodeTitle"), ctx);
						HTMLNode contentNode = page.GetContentNode();
						HTMLNode content =ctx.GetPageMaker().GetInfobox("infobox-warning", L10n("confirmRemoveNodeWarningTitle"), contentNode, "darknet-remove-node", true);
						content.AddChild("p").AddChild("#",
								NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.confirmRemoveNode", new string[] { "name" }, new string[] { pn.GetName() }));
						HTMLNode removeForm = ctx.AddFormChild(content, "/friends/", "removeConfirmForm");
						removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "node_"+pn.GetHashCode(), "remove" });
						removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel") });
						removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "remove", L10n("remove") });
						removeForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "forceit", L10n("forceRemove") });

						WriteHTMLReply(ctx, 200, "OK", page.Generate());
						return; // FIXME: maybe it breaks multi-node removing
					}				
				} else {
					if(logMINOR) Logger.Minor(this, "Part not set: node_"+pn.GetHashCode());
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("acceptTransfer")) {
			// FIXME this is ugly, should probably move both this code and the PeerNode code somewhere.
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					long id = JavaNum.ParseLong(request.GetPartAsStringFailsafe("id", 32)); // FIXME handle NumberFormatException
					pn.AcceptTransfer(id);
					break;
				}
			}
			RedirectHere(ctx);
			return;
		} else if (request.IsPartSet("rejectTransfer")) {
			// FIXME this is ugly, should probably move both this code and the PeerNode code somewhere.
			DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
			foreach (DarknetPeerNode pn in peerNodes) {
				if (request.IsPartSet("node_"+pn.GetHashCode())) {
					long id = JavaNum.ParseLong(request.GetPartAsStringFailsafe("id", 32)); // FIXME handle NumberFormatException
					pn.RejectTransfer(id);
					break;
				}
			}
			RedirectHere(ctx);
			return;
		} else {
			this.HandleMethodGET(uri, new HTTPRequestImpl(uri, "GET"), ctx);
		}
	}

	private void RedirectHere(IToadletContext ctx) {
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", "/friends/");
		ctx.SendReplyHeaders(302, "Found", headers, null, 0);
	}

	protected internal override bool IsOpennet() {
		return false;
	}

	internal override SimpleColumn[] EndColumnHeaders(bool advancedMode) {
		return null;
	}

	public override string Path() {
		return "/friends/";
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		if(TryHandlePeerNoderef(uri, request, ctx)) return;
		base.HandleMethodGET(uri, request, ctx);
	}

	private bool TryHandlePeerNoderef(JavaURI uri, IHTTPRequest request,
			IToadletContext ctx) {
		string path = uri.GetPath();
		if(path.JEndsWith(".fref") && path.JStartsWith(Path()+"friend-")) {
			// Get noderef for a peer
			string input_hashcode_string = path.JSubstring((Path()+"friend-").Length);
			input_hashcode_string = input_hashcode_string.JSubstring(0, input_hashcode_string.Length - ".fref".Length);
			int input_hashcode;
			try {
				input_hashcode = JavaNum.ParseInt(input_hashcode_string);
			} catch (FormatException e) {
				// ignore here, handle below
				return false;
			}
			string peernode_name = null;
			SimpleFieldSet fs = null;
			if (input_hashcode != -1) {
				DarknetPeerNode[] peerNodes = node.GetDarknetConnections();
				foreach (DarknetPeerNode pn in peerNodes) {
					int peer_hashcode = pn.GetHashCode();
					if (peer_hashcode == input_hashcode) {
						peernode_name = pn.GetName();
						fs = pn.GetFullNoderef();
						break;
					}
				}
			}
			
			if(fs == null) return false;
			string filename = FileUtil.SanitizeFileNameWithExtras(peernode_name+".fref", "\" ");
			string content = fs.ToString();
			MultiValueTable<string, string> extraHeaders = MultiValueTable.From(
				// Force download to disk
				"Content-Disposition", "attachment; filename="+filename
			);
			this.WriteReply(ctx, 200, "application/x-freenet-reference", "OK", extraHeaders, content);
			return true;
		} else return false;
	}

	public override void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
			{
		base.HandleMethodPOST(uri, request, ctx);
	}

}
