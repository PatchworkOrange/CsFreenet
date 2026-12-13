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

namespace Freenet.Node.Probe;

public partial class Counter {
	/**
	 * Maximum number of accepted probes in the past minute.
	 */
	public readonly int maxAccepted;

	private int c = 0;

	public Counter(int maxAccepted) {
		this.maxAccepted = maxAccepted;
	}

	public virtual void Increment() {
		c++;
		if (c > maxAccepted) {
			/*
			 * The counter should never be incremented above the maximum, as an increment should
			 * only happen after it has been confirmed to be below the limit. If this happens, it
			 * indicates a concurrency problem or logic error.
			 */
			throw new InvalidOperationException("Number of accepted probes exceeds the maximum: " + c);
		}
	}

	public virtual void Decrement() {
		c--;
		if (c < 0) {
			/*
			 * The counter should never be decremented lower than zero, as a decrement should always
			 * be paired with an increment before it, and if a counter reaches zero it should be
			 * removed to avoid memory leaks. If this happens, it indicates a concurrency problem or
			 * logic error.
			 */
			throw new InvalidOperationException("Number of accepted probes is negative: " + c);
		}
	}

	public virtual int Value() {
		return c;
	}
}
