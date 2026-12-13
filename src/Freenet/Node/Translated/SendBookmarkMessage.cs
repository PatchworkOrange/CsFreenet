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

public partial class SendBookmarkMessage : SendPeerMessage {

	public const string NAME = "SendBookmark";
	private readonly FreenetURI uri;
	private readonly string name;
	private readonly bool hasAnAnActiveLink;

	public SendBookmarkMessage(SimpleFieldSet fs) : base(fs) {
		try {
			name = fs.JGet("Name");
			if (name == null)
				throw new MessageInvalidException(
						ProtocolErrorMessage.MISSING_FIELD, "No name",
						identifier, false);
			uri = new FreenetURI(fs.JGet("URI"));
			hasAnAnActiveLink = fs.GetBoolean("HasAnActivelink", false);
		} catch (MalformedURLException e) {
			throw new MessageInvalidException(
					ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, e
							.Message, identifier, false);
		}
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = base.GetFieldSet();
		fs.PutSingle("Name", name);
		fs.PutSingle("URI", uri.ToString());
		fs.JPut("HasAnActivelink", hasAnAnActiveLink);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

	protected internal override int HandleFeed(DarknetPeerNode pn) {
		try {
			if(DataLength() > 0) {
				byte[] description = BucketTools.ToByteArray(bucket);
				return pn.SendBookmarkFeed(uri, name, Encoding.UTF8.GetString(description), hasAnAnActiveLink);
			}
			else
				return pn.SendBookmarkFeed(uri, name, null, hasAnAnActiveLink);
		} catch (IOException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "", null, false);
		}
	}

}
