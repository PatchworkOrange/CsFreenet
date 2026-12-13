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

public partial class OpennetConnectionsToadlet : ConnectionsToadlet, ILinkEnabledCallback {

	protected internal OpennetConnectionsToadlet(Freenet.Node.Node n, NodeClientCore core, IHighLevelSimpleClient client) : base(n, core, client) {
	}

	protected internal override void DrawNameColumn(HTMLNode peerRow,
			PeerNodeStatus peerNodeStatus, bool advanced) {
		// Do nothing - no names on opennet
	}

	protected internal override void DrawPrivateNoteColumn(HTMLNode peerRow,
			PeerNodeStatus peerNodeStatus, bool fProxyJavascriptEnabled) {
		// Do nothing - no private notes either (no such thing as negative trust in cyberspace)
	}

	protected internal override bool HasNameColumn() {
		return false;
	}

	protected internal override bool HasPrivateNoteColumn() {
		return false;
	}

	protected internal override SimpleFieldSet GetNoderef() {
		return node.ExportOpennetPublicFieldSet();
	}

	protected internal override PeerNodeStatus[] GetPeerNodeStatuses(bool noHeavy) {
		return node.GetPeers().GetOpennetPeerNodeStatuses(noHeavy);
	}

	public virtual bool IsEnabled(IToadletContext ctx) {
		return node.IsOpennetEnabled();
	}

	protected internal override string GetPageTitle(string titleCountString) {
		return NodeL10n.GetBase().GetString("OpennetConnectionsToadlet.fullTitle",
				new string[] {"counts"}, new string[] {titleCountString} );
	}

	protected internal override bool ShouldDrawNoderefBox(bool advancedModeEnabled) {
		return advancedModeEnabled;
	}

	protected internal override bool ShowPeerActionsBox() {
		// No per-peer actions supported on opennet - there's no point, they'll only reconnect,
		// possibly as a different identity. And we don't want to be able to send N2NTM spam either.
		return false;
	}

	protected internal override void DrawPeerActionSelectBox(HTMLNode peerForm, bool advancedModeEnabled) {
		// Do nothing, see showPeerActionsBox().
	}

	protected internal override string GetPeerListTitle() {
		return NodeL10n.GetBase().GetString("OpennetConnectionsToadlet.peersListTitle");
	}

	protected internal override bool AcceptRefPosts() {
		return true;
	}

	protected internal override string DefaultRedirectLocation() {
		return "/opennet/";
	}

	protected internal override bool IsOpennet() {
		return true;
	}

	public partial class OpennetComparator : ComparatorByStatus {
	internal OpennetConnectionsToadlet outer;


		internal OpennetComparator(OpennetConnectionsToadlet outer, string sortBy, bool reversed) : base(outer, sortBy, reversed) { this.outer = outer;
		}
	
		protected internal override int CustomCompare(PeerNodeStatus firstNode, PeerNodeStatus secondNode, string sortBy) {
			if(sortBy.JEquals("successTime")) {
				long t1 = ((OpennetPeerNodeStatus)firstNode).timeLastSuccess;
				long t2 = ((OpennetPeerNodeStatus)secondNode).timeLastSuccess;
				if(t1 > t2) return reversed ? 1 : -1;
				else if(t2 > t1) return reversed ? -1 : 1;
			}
			return base.CustomCompare(firstNode, secondNode, sortBy);
		}
	}
	
	protected internal override IComparer<PeerNodeStatus> Comparator(string sortBy, bool reversed) {
		return new OpennetComparator(this, sortBy, reversed);
	}

	internal override SimpleColumn[] EndColumnHeaders(bool advancedMode) {
		if(!advancedMode) return null;
		return new SimpleColumn[] { 
				new SimpleColumn_Anon1(this)};
	}

	public override string Path() {
		return "/strangers/";
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		base.HandleMethodGET(uri, request, ctx);
	}

	public override void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
			{
		base.HandleMethodPOST(uri, request, ctx);
	}
		

	public partial class SimpleColumn_Anon1 : SimpleColumn {
	internal OpennetConnectionsToadlet outer;

		internal SimpleColumn_Anon1(OpennetConnectionsToadlet outer) : base(outer) { this.outer = outer; }


					protected internal override void DrawColumn(HTMLNode peerRow, PeerNodeStatus peerNodeStatus) {
						OpennetPeerNodeStatus status = (OpennetPeerNodeStatus) peerNodeStatus;
						long tLastSuccess = status.timeLastSuccess;
						peerRow.AddChild("td", "class", "peer-last-success", tLastSuccess > 0 ? TimeUtil.FormatTime(Java.CurrentTimeMillis() - tLastSuccess) : "NEVER");
					}
					public override string GetExplanationKey() {
						return "OpennetConnectionsToadlet.successTime";
					}
					public override string GetSortString() {
						return "successTime";
					}
					public override string GetTitleKey() {
						return "OpennetConnectionsToadlet.successTimeTitle";
					}
				
	}
}
