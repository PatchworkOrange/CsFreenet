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
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node.UserAlerts;

/**
 * Inform the user that their datastore is way below recommended datastore size.
 * Include link to go to datastore size step in first time wizard to reconfigure.
 *
 * Use currently configured datastore size, not the current size on disk.
 * There may already be a resize datastore operation queued or in progress,
 * and this alert should be based on the final size when it is done.
 *
 * In the text, recommend 20%, but only show warning below 10%, to encourage the
 * user to configure with a big margin so alert is not triggered too soon again.
 *
 * If the user dismisses the warning, wait with showing it again until Freenet
 * has been upgraded to a new version, to avoid showing it too often.
 */
public partial class DatastoreTooSmallAlert : IUserAlert {
	private readonly NodeClientCore core;

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("DataStoreTooSmallAlert."+key);
	}

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("DataStoreTooSmallAlert."+key, pattern, value);
	}

	public DatastoreTooSmallAlert(NodeClientCore core) {
		this.core = core;
	}

	public virtual bool UserCanDismiss() {
		return true;
	}

	public virtual string GetTitle() {
		return L10n("title");
	}

	public virtual string GetShortText() {
		return GetTitle();
	}

	public virtual string GetText() {
		Freenet.Config.Config config = core.GetNode().GetConfig();

		// Datastore size as configured in wizard is the sum of these three.
		long storeSize = config.JGet("node").GetLong("storeSize");
		long clientCacheSize = config.JGet("node").GetLong("clientCacheSize");
		long slashdotCacheSize = config.JGet("node").GetLong("slashdotCacheSize");
		long totalSize = storeSize + clientCacheSize + slashdotCacheSize;
		// And this corrective factor, since size on disk is up towards 3.6% larger.
		totalSize = (long)((double)totalSize * 1.036);
		// And round it, in case manually configured and not exact multiple of GiB.
		long currentSize = (totalSize + 512*1024*1024) / (1024*1024*1024);
		// Calculate available size the same way as in wizard, recommend at least 20% of that.
		long availableSize = DATASTORE_SIZE.MaxDatastoreSize(core.GetNode()) / (1024*1024*1024);
		long minSize = availableSize / 5;
		// Wizard never recommends sizes above 100 GiB, so claim a minimum of at most 50 GiB.
		if (minSize > 50) minSize = 50;

		StringBuilder sb = new StringBuilder();
		sb.Append(L10n("description", "size", JavaString.ValueOf(minSize)));
		sb.Append(" ");
		sb.Append(L10n("current", "size", currentSize + " GiB"));
		sb.Append(L10n("available", "size", availableSize + " GiB"));
		return sb.ToString();
	}

	public virtual HTMLNode GetHTMLText() {
		Freenet.Config.Config config = core.GetNode().GetConfig();

		// Datastore size as configured in wizard is the sum of these three.
		long storeSize = config.JGet("node").GetLong("storeSize");
		long clientCacheSize = config.JGet("node").GetLong("clientCacheSize");
		long slashdotCacheSize = config.JGet("node").GetLong("slashdotCacheSize");
		long totalSize = storeSize + clientCacheSize + slashdotCacheSize;
		// And this corrective factor, since size on disk is up towards 3.6% larger.
		totalSize = (long)((double)totalSize * 1.036);
		// And round it, in case manually configured and not exact multiple of GiB.
		long currentSize = (totalSize + 512*1024*1024) / (1024*1024*1024);
		// Calculate available size the same way as in wizard, recommend at least 20% of that.
		long availableSize = DATASTORE_SIZE.MaxDatastoreSize(core.GetNode()) / (1024*1024*1024);
		long minSize = availableSize / 5;
		// Wizard never recommends sizes above 100 GiB, so claim a minimum of at most 50 GiB.
		if (minSize > 50) minSize = 50;

		HTMLNode alertNode = new HTMLNode("div");
		alertNode.AddChild("p", L10n("description", "size", JavaString.ValueOf(minSize)));
		HTMLNode sizesNode = new HTMLNode("p");
		sizesNode.AddChild("#", L10n("current", "size", currentSize + " GiB"));
		sizesNode.AddChild("br");
		sizesNode.AddChild("#", L10n("available", "size", availableSize + " GiB"));
		alertNode.AddChild(sizesNode);
		alertNode.AddChild("a", "href", "/wizard/?step=DATASTORE_SIZE&singlestep=true")
			.AddChild("#", L10n("submit"));

		return alertNode;
	}

	public virtual short GetPriorityClass() {
		return IUserAlert.WARNING;
	}

	public virtual bool IsValid() {
		Freenet.Config.Config config = core.GetNode().GetConfig();

		// Datastore size as configured in wizard is the sum of these three.
		long storeSize = config.JGet("node").GetLong("storeSize");
		long clientCacheSize = config.JGet("node").GetLong("clientCacheSize");
		long slashdotCacheSize = config.JGet("node").GetLong("slashdotCacheSize");
		long totalSize = storeSize + clientCacheSize + slashdotCacheSize;
		// And this corrective factor, since size on disk is up towards 3.6% larger.
		totalSize = (long)((double)totalSize * 1.036);
		// And round it, in case manually configured and not exact multiple of GiB.
		long currentSize = (totalSize + 512*1024*1024) / (1024*1024*1024);
		// Calculate available size the same way as in wizard, only warn if below 10% of that.
		long availableSize = DATASTORE_SIZE.MaxDatastoreSize(core.GetNode()) / (1024*1024*1024);
		long minSize = availableSize / 10;
		// Wizard never recommends sizes above 100 GiB, so never warn if above 25 GiB.
		if (minSize > 25) minSize = 25;

		// Check if warning has already been dismissed on this Freenet version
		int currentVersion = Version.BuildNumber();
		int dismissedVersion = core.GetNode().GetConfig().JGet("node").GetInt("datastoreTooSmallDismissed");

		return currentSize < minSize && currentVersion != dismissedVersion;
	}

	public virtual void IsValid(bool validity) {
	}

	public virtual string DismissButtonText() {
		return NodeL10n.GetBase().GetString("UserAlert.hide");
	}

	public virtual bool ShouldUnregisterOnDismiss() {
		return true;
	}

	public virtual void OnDismiss() {
		string currentVersion = JavaString.ValueOf(Version.BuildNumber());

		try {
			core.GetNode().GetConfig().JGet("node").JSet("datastoreTooSmallDismissed", currentVersion);
		} catch (ConfigException e) {
		}
	}

	public virtual string Anchor() {
		return "datastore-too-small";
	}

	public virtual bool IsEventNotification() {
		return false;
	}

	public virtual long GetUpdatedTime() {
		return Java.CurrentTimeMillis();
	}

	public virtual FCPMessage GetFCPMessage() {
		return new FeedMessage(GetTitle(), GetShortText(), GetText(), GetPriorityClass(), GetUpdatedTime());
	}
}
