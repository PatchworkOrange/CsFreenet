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
// Node To Node Text Message User Alert
public partial class N2NTMUserAlert : AbstractUserAlert, INodeToNodeMessageUserAlert {
	private readonly WeakReference<PeerNode> peerRef;
	private readonly string messageText;
	private readonly int fileNumber;
	private readonly long composedTime;
	private readonly long sentTime;
	private readonly long receivedTime;
	private readonly long msgid;
	private string sourceNodeName;
	private string sourcePeer;

	public N2NTMUserAlert(DarknetPeerNode sourcePeerNode, string message, int fileNumber, long composedTime,
			long sentTime, long receivedTime, long msgid) : base(true, null, null, null, null, IUserAlert.MINOR, true, null, true, null) {
		this.messageText = message;
		this.fileNumber = fileNumber;
		this.composedTime = composedTime;
		this.sentTime = sentTime;
		this.receivedTime = receivedTime;
		this.peerRef = sourcePeerNode.GetWeakRef();
		this.sourceNodeName = sourcePeerNode.GetName();
		this.sourcePeer = sourcePeerNode.GetPeer().ToString();
		this.msgid = msgid;
	}

	public N2NTMUserAlert(DarknetPeerNode sourcePeerNode, string message, int fileNumber, long composedTime,
			long sentTime, long receivedTime) : this(sourcePeerNode, message, fileNumber, composedTime, sentTime, receivedTime, -1) {
	}

	public override string GetTitle() {
		return L10n("title", new string[] { "number", "peername", "peer" },
				new string[] { JavaString.ValueOf(fileNumber), sourceNodeName, sourcePeer });
	}

	public override string GetText() {
		return L10n("header", new string[] { "from", "composed", "sent", "received" },
				new string[] { sourceNodeName, JavaDateFormat.GetInstance().Format(new JavaDate(composedTime)),
						JavaDateFormat.GetInstance().Format(new JavaDate(sentTime)),
						JavaDateFormat.GetInstance().Format(new JavaDate(receivedTime)) })
				+ ": " + messageText;
	}

	public override string GetShortText() {
		return L10n("headerShort", "from", sourceNodeName);
	}

	public override HTMLNode GetHTMLText() {
		HTMLNode alertNode = new HTMLNode("div");
		alertNode.AddChild("p",
				L10n("header", new string[] { "from", "composed", "sent", "received" },
						new string[] { sourceNodeName, JavaDateFormat.GetInstance().Format(new JavaDate(composedTime)),
								JavaDateFormat.GetInstance().Format(new JavaDate(sentTime)),
								JavaDateFormat.GetInstance().Format(new JavaDate(receivedTime)) }));
		string[] lines = messageText.JSplit("\n");
		for (int i = 0, c = lines.Length; i < c; i++) {
			alertNode.AddChild("#", lines[i]);
			if (i != lines.Length - 1)
				alertNode.AddChild("br");
		}

		DarknetPeerNode pn = (DarknetPeerNode) peerRef.Get();
		if (pn != null)
			alertNode.AddChild("p").AddChild("a", "href", "/send_n2ntm/?peernode_hashcode=" + pn.GetHashCode(),
					L10n("reply"));
		return alertNode;
	}

	public override string DismissButtonText() {
		return L10n("delete");
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("N2NTMUserAlert." + key);
	}

	private string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("N2NTMUserAlert." + key, patterns, values);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("N2NTMUserAlert." + key, pattern, value);
	}

	public override void OnDismiss() {
		DarknetPeerNode pn = (DarknetPeerNode) peerRef.Get();
		if (pn != null)
			pn.DeleteExtraPeerDataFile(fileNumber);
	}

	public override FCPMessage GetFCPMessage() {
		return new TextFeedMessage(GetTitle(), GetShortText(), GetText(), GetPriorityClass(), GetUpdatedTime(),
				sourceNodeName, composedTime, sentTime, receivedTime, messageText);
	}

	public override long GetUpdatedTime() {
		return receivedTime;
	}

	public virtual string GetMessageText() {
		return messageText;
	}

	public virtual int GetFileNumber() {
		return fileNumber;
	}

	public virtual long GetComposedTime() {
		return composedTime;
	}

	public virtual long GetSentTime() {
		return sentTime;
	}

	public virtual long GetMsgid() {
		return msgid;
	}

	public override bool IsValid() {
		DarknetPeerNode pn = (DarknetPeerNode) peerRef.Get();
		if(pn != null) {
			sourceNodeName = pn.GetName();
			sourcePeer = pn.GetPeer().ToString();
		}
		return true;
	}
}
