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

namespace Freenet.Clients.Http.Wizardsteps;

/**
 * A static utility class for performing l10n from wizard steps.
 */
public partial class WizardL10n {

	/**
	 * Cannot be instantiated.
	 * @throws OperationNotSupportedException if called, because this class should be not be instantiated.
	 */
	private WizardL10n() {
		throw new OperationNotSupportedException("Cannot instantiate WizardL10n; it is a utility class.");
	}

	public static string L10n(string key) {
		return NodeL10n.GetBase().GetString("FirstTimeWizardToadlet."+key);
	}

	public static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("FirstTimeWizardToadlet."+key, pattern, value);
	}

	public static string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("FirstTimeWizardToadlet."+key, patterns, values);
	}

	public static string L10nSec(string key) {
		return NodeL10n.GetBase().GetString("SecurityLevels."+key);
	}
}
