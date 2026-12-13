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

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial interface IUserAlert {
	
	/**
	 * Can the user dismiss the alert?
	 * If not, it persists until it is unregistered.
	 */
	public bool UserCanDismiss();
	
	/**
	 * Title of alert (must be short!).
	 */
	public string GetTitle();
	
	/**
	 * Content of alert (plain text).
	 */
	public string GetText();

	/**
	 * Content of alert (HTML).
	 */
	public HTMLNode GetHTMLText();
	
	/**
	 * *Really* concise text of alert. Should be comfortably under a line even when translated
	 * into a verbose language. Will link to the full details.
	 */
	public string GetShortText();
	
	/**
	 * Priority class
	 */
	public short GetPriorityClass();
	
	/**
	 * Is the alert valid right now? Suggested use is to synchronize on the
	 * alert, then check this, then get the data.
	 */
	public bool IsValid();
	
	public void IsValid(bool validity);
	
	public string DismissButtonText();
	
	public bool ShouldUnregisterOnDismiss();
	
	/**
	 * Method to be called upon alert dismissal
	 */
	public void OnDismiss();
	
	/**
	 * @return A unique, short name for the alert. Can be simply hashCode(), not visible to the user.
	 * MUST NOT contain spaces or commas.
	 */
	public string Anchor();

	/**
	 * @return True if this is an event notification. Event notifications can be bulk deleted.
	 * Eventually they will be handled differently - logged to a separate event log, and only
	 * the last few displayed on the homepage.
	 */
	public bool IsEventNotification();

	/**
	 * @param The identifier of the subscription
	 * @return A FCPMessage that is sent subscribing FCPClients
	 */
	public FCPMessage GetFCPMessage();
	
	/**
	 * @return The Unix timestamp of when the alert was last updated
	 */
	public long GetUpdatedTime();

	/** An error which prevents normal operation */
	public const short CRITICAL_ERROR = 0;
	/** An error which prevents normal operation but might be temporary */
	public const short ERROR = 1;
	/** An error; limited anonymity due to not enough connections, for example */
	public const short WARNING = 2;
	/** Something minor */
	public const short MINOR = 3;
}
