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

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Interface which returns the time at which the failure table timeout on any given node will 
 * expire for a specific key.
 * @author toad
 */
public partial interface ITimedOutNodesList {

	/** When does the timeout for this node end?
	 * @param peer The peer we are proposing to route to.
	 * @param htl Timeouts with lower HTL than this will be ignored.
	 * @param now The current time from System.currentTimeMillis().
	 * @param forPerNodeFailureTables If true, return the timeout for purposes of
	 * per-node failure tables i.e. which to route to (paranoid high); if false,
	 * return the timeout for purposes of RecentlyFailed request quenching 
	 * (trusting low).
	 * @return The time at which the timeout ends for the node in question.
	 * -1 if there is no timeout. */
	long GetTimeoutTime(PeerNode peer, short htl, long now, bool forPerNodeFailureTables);

}
