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

public partial class BookmarkFeed : N2NFeedMessage {

	public const string NAME = "BookmarkFeed";
	private readonly string name;
	private readonly FreenetURI URI;
	private readonly bool hasAnActivelink;

	public BookmarkFeed(string header, string shortText, string text, short priorityClass, long updatedTime,
			string sourceNodeName, long composed, long sent, long received,
			string name, FreenetURI URI, string description, bool hasAnActivelink) : base(header, shortText, text, priorityClass, updatedTime, sourceNodeName, composed, sent, received) {
		this.name = name;
		this.URI = URI;
		this.hasAnActivelink = hasAnActivelink;
		IBucket descriptionBucket;
		if (description != null) {
			descriptionBucket = new ArrayBucket(description.JGetBytesUtf8());
		} else {
			descriptionBucket = new NullBucket();
		}
		buckets.JPut("Description", descriptionBucket);

	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = base.GetFieldSet();
		fs.PutSingle("Name", name);
		fs.PutSingle("URI", URI.ToString());
		fs.JPut("HasAnActivelink", hasAnActivelink);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

}
