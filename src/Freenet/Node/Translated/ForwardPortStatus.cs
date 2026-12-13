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

namespace Freenet.Pluginmanager;

public partial class ForwardPortStatus {
	
	public readonly int status;
	/** The port forward definitely succeeded. */
	public const int DEFINITE_SUCCESS = 3;
	/** The port forward probably succeeded. I.e. it succeeded unless there was
	 * for example hostile action on the part of the router. */
	public const int PROBABLE_SUCCESS = 2;
	/** The port forward may have succeeded. Or it may not have. We should 
	 * definitely try to check out of band. See UP&P: Many routers say they've
	 * forwarded the port when they haven't. */
	public const int MAYBE_SUCCESS = 1;
	/** The port forward is in progress */
	public const int IN_PROGRESS = 0;
	/** The port forward probably failed */
	public const int PROBABLE_FAILURE = -1;
	/** The port forward definitely failed. */
	public const int DEFINITE_FAILURE = -2;
	
	public readonly string reasonString;
	
	/** Some plugins may need to change the external port. They can return it
	 * to the node here. */
	public readonly int externalPort;
	
	public ForwardPortStatus(int status, string reason, int externalPort) {
		this.status = status;
		this.reasonString = reason;
		this.externalPort = externalPort;
	}
}
