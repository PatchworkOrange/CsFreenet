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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * 302 error code.
 * 
 * @author Florent Daigni&egrave;re &lt;nextgens@freenetproject.org&gt;
 */
public partial class RedirectPluginHTTPException : PluginHTTPException {
	private const long serialVersionUID = -1;
	
	public const short code = 302; // Found
	public readonly string newLocation;

	/**
	 * Creates a new redirect exception.
	 * 
	 * @param message
	 *            The message to put in the reply
	 * @param newLocation
	 *            The location to redirect to
	 */
	public RedirectPluginHTTPException(string message, string newLocation) : base(message, null) {
		this.newLocation = newLocation;
	}

	/**
	 * Creates a new redirect exception.
	 * 
	 * @param message
	 *            The message to put in the reply
	 * @param location
	 *            unsued
	 * @param newLocation
	 *            The location to redirect to
	 * @deprecated use {@link #RedirectPluginHTTPException(String, String)}
	 *             instead
	 */
	public RedirectPluginHTTPException(string message, string location, string newLocation) : base(message, location) {
		this.newLocation = newLocation;
	}

}
