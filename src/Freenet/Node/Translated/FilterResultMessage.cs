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

/**
 * Carries the result of a content filter test back to the client.
 */
public partial class FilterResultMessage : DataCarryingMessage {
	public const string NAME = "FilterResult";

	private readonly string identifier;
	private readonly string charset;
	private readonly string mimeType;
	private readonly bool unsafeContentType;
	private readonly long dataLength;
	
	public FilterResultMessage(string identifier, string charset, string mimeType, bool unsafeContentType, IBucket bucket) {
		this.identifier = identifier;
		this.charset = charset;
		this.mimeType = mimeType;
		this.unsafeContentType = unsafeContentType;
		if (unsafeContentType) {
			this.dataLength = -1;
		} else {
			this.dataLength = bucket.Size();
			this.bucket = bucket;
		}
	}

	internal override string GetIdentifier() {
		return identifier;
	}

	internal override bool IsGlobal() {
		return false;
	}

	internal override long DataLength() {
		return dataLength;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle(IDENTIFIER, identifier);
		fs.PutOverwrite("Charset", charset);
		fs.PutOverwrite("MimeType", mimeType);
		fs.JPut("UnsafeContentType", unsafeContentType);
		fs.JPut("DataLength", dataLength);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, NAME + " goes from server to client not the other way around", null, false);
	}

}
