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

public partial class BookmarkFeedUserAlert : AbstractUserAlert, INodeToNodeMessageUserAlert {
	private readonly WeakReference<PeerNode> peerRef;
	private readonly FreenetURI uri;
	private readonly int fileNumber;
	private readonly string name;
	private readonly string description;
	private readonly bool hasAnActivelink;
	private readonly long composed;
	private readonly long sent;
	private readonly long received;
	private string sourceNodeName;

	public BookmarkFeedUserAlert(DarknetPeerNode sourcePeerNode,
			string name, string description, bool hasAnActivelink, int fileNumber, FreenetURI uri,
			long composed, long sent, long received) : base(true, null, null, null, null, IUserAlert.MINOR, true, null, true, null) {
		this.name = name;
		this.description = description;
		this.uri = uri;
		this.fileNumber = fileNumber;
		this.hasAnActivelink = hasAnActivelink;
		this.composed = composed;
		this.sent = sent;
		this.received = received;
		this.peerRef = sourcePeerNode.GetWeakRef();
		this.sourceNodeName = sourcePeerNode.GetName();
	}

	public override string GetTitle() {
		return L10n("title", "from", sourceNodeName);
	}

	public override string GetText() {
		StringBuilder sb = new StringBuilder();
		sb.Append(L10n("peerName")).Append(" ").Append(name).Append("\n");
		sb.Append(L10n("bookmarkURI")).Append(" ").Append(uri).Append("\n");
		if(description != null && !description.JIsEmpty())
			sb.Append(L10n("bookmarkDescription")).Append(" ").Append(description);
		return sb.ToString();
	}

	public override string GetShortText() {
		return GetTitle();
	}

	public override HTMLNode GetHTMLText() {
		HTMLNode alertNode = new HTMLNode("div");
		alertNode.AddChild("a", "href",
				"/?newbookmark=" + uri + "&desc=" + name + "&hasAnActivelink=" + hasAnActivelink)
				.AddChild(
						"img",
						new string[] { "src", "alt", "title" },
						new string[] { "/static/icon/bookmark-new.png", L10n("addAsABookmark"),
								L10n("addAsABookmark") });
		alertNode.AddChild("a", "href", "/freenet:" + uri.ToString()).AddChild("#", name);
		if (description != null && !description.JIsEmpty()) {
			string[] lines = description.JSplit("\n");
			alertNode.AddChild("br");
			alertNode.AddChild("br");
			alertNode.AddChild("#", L10n("bookmarkDescription"));
			alertNode.AddChild("br");
			for (int i = 0; i < lines.Length; i++) {
				alertNode.AddChild("#", lines[i]);
				if (i != lines.Length - 1)
					alertNode.AddChild("br");
			}
		}
		return alertNode;
	}

	public override string DismissButtonText() {
		return L10n("delete");
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("BookmarkFeedUserAlert." + key);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("BookmarkFeedUserAlert." + key, pattern, value);
	}

	public override void OnDismiss() {
		DarknetPeerNode pn = (DarknetPeerNode) peerRef.Get();
		if(pn != null)
			pn.DeleteExtraPeerDataFile(fileNumber);
	}

	public override BookmarkFeed GetFCPMessage() {
		return new BookmarkFeed(GetTitle(), GetShortText(), GetText(), GetPriorityClass(), GetUpdatedTime(), sourceNodeName, composed, sent, received, name, uri, description, hasAnActivelink);
	}

	public override bool IsValid() {
		DarknetPeerNode pn = (DarknetPeerNode) peerRef.Get();
		if(pn != null)
			sourceNodeName = pn.GetName();
		return true;
	}

}
