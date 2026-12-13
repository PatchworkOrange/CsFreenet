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

public partial class FeedMessage : MultipleDataCarryingMessage {

	public const string NAME = "Feed";
	//We assume that the header and shortText doesn't contain any newlines
	private string header;
	private string shortText;

	private readonly short priorityClass;
	private readonly long updatedTime;

	public FeedMessage(string header, string shortText, string text, short priorityClass, long updatedTime) {
		this.header = header;
		this.shortText = shortText;
		this.priorityClass = priorityClass;
		this.updatedTime = updatedTime;

		//The text may contain newlines
		IBucket textBucket = new ArrayBucket(text.JGetBytesUtf8());
		buckets.JPut("Text", textBucket);
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = base.GetFieldSet();
		fs.PutSingle("Header", header);
		fs.PutSingle("ShortText", shortText);
		fs.JPut("PriorityClass", priorityClass);
		fs.JPut("UpdatedTime", updatedTime);
		return fs;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, GetName()
				+ " goes from server to client not the other way around", null, false);
	}

	public override string GetName() {
		return NAME;
	}
	
}
