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

public abstract partial class N2NFeedMessage : FeedMessage {

	protected internal readonly string sourceNodeName;
	protected internal readonly long composed, sent, received;

	public N2NFeedMessage(string header, string shortText, string text, short priorityClass, long updatedTime,
			string sourceNodeName, long composed, long sent, long received) : base(header, shortText, text, priorityClass, updatedTime) {
		this.sourceNodeName = sourceNodeName;
		this.composed = composed;
		this.sent = sent;
		this.received = received;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = base.GetFieldSet();
		fs.PutSingle("SourceNodeName", sourceNodeName);
		if (composed != -1)
			fs.JPut("TimeComposed", composed);
		if (sent != -1)
			fs.JPut("TimeSent", sent);
		if (received != -1)
			fs.JPut("TimeReceived", received);
		return fs;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, GetName()
				+ " goes from server to client not the other way around", null, false);
	}

}
