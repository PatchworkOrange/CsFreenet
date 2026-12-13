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

namespace Freenet.Clients.Http.Updateableelements;

public partial class UpdaterConstants {
	public static readonly string	FINISHED					= "Finished";

	// Updaters
	/** Replaces the element and reloads the page if the content is FINISHED */
	public static readonly string	PROGRESSBAR_UPDATER			= "progressBar";

	/** Replaces the element and refreshes the total image fetching message */
	public static readonly string	IMAGE_ELEMENT_UPDATER		= "ImageElementUpdater";

	/** Replaces the element and replaces the title with the value of a hidden input named 'pageTitle' */
	public static readonly string	CONNECTIONS_TABLE_UPDATER	= "ConnectionsList";

	/** Simply replaces the element */
	public static readonly string	REPLACER_UPDATER			= "ReplacerUpdater";

	/** Replaces the element, and updates the messages */
	public static readonly string	XMLALERT_UPDATER			= "XmlAlertUpdater";
	// End of Updaters

	// 10 minute timeout.
	// We get a notification on page closure unless the browser dies, and
	// CSS fetches and manual downloads can occupy many connections (e.g.
	// The Activelink Index has 8 CSS's), so don't set it too low.
	
	public static readonly int		KEEPALIVE_INTERVAL_SECONDS	= 600;

	public static readonly string	SUCCESS						= "SUCCESS";

	public static readonly string	FAILURE						= "FAILURE";

	public static readonly string	SEPARATOR					= ":";

	// Paths
	public static readonly string	dataPath					= "/pushdata/";

	public static readonly string	notificationPath			= "/pushnotifications/";

	public static readonly string	keepalivePath				= "/keepalive/";

	public static readonly string	failoverPath				= "/failover/";

	public static readonly string	leavingPath					= "/leaving/";

	public static readonly string	dismissAlertPath			= "/dismissalert/";

	public static readonly string	logWritebackPath			= "/logwriteback/";
	// End of Paths
}
