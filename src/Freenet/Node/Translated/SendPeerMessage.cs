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

namespace Freenet.Clients.Fcp;

public abstract partial class SendPeerMessage : DataCarryingMessage {

	protected internal readonly string identifier;
	protected internal readonly string nodeIdentifier;
	private readonly long dataLength;

	public SendPeerMessage(SimpleFieldSet fs) {
		identifier = fs.JGet("Identifier");
		nodeIdentifier = fs.JGet("NodeIdentifier");
		string dataLengthString = fs.JGet("DataLength");
		if(dataLengthString != null)
			try {
				//May throw NumberFormatException
				dataLength = JavaNum.ParseLong(dataLengthString, 10);
				if(dataLength < 0)
					throw new Exception();
			} catch (Exception e) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid DataLength field", identifier, false);
			}
		else
			dataLength = -1;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("Identifier", identifier);
		fs.PutSingle("NodeIdentifier", nodeIdentifier);
		if(dataLength >= 0)
			fs.JPut("DataLength", dataLength);
		return fs;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		PeerNode pn = node.GetPeerNode(nodeIdentifier);
		if (pn == null) {
			FCPMessage msg = new UnknownNodeIdentifierMessage(nodeIdentifier, identifier);
			handler.Send(msg);
		} else if (!(pn is DarknetPeerNode)) {
			throw new MessageInvalidException(ProtocolErrorMessage.DARKNET_ONLY,
					GetName() + " only available for darknet peers", identifier, false);
		} else {
			int nodeStatus = HandleFeed(((DarknetPeerNode) pn));
			handler.Send(new SentPeerMessage(identifier, nodeStatus));
		}
	}

	protected internal abstract int HandleFeed(DarknetPeerNode pn) ;

	internal override string GetIdentifier() {
		return null;
	}

	internal override bool IsGlobal() {
		return false;
	}

	internal override long DataLength() {
		return dataLength;
	}
	
}
