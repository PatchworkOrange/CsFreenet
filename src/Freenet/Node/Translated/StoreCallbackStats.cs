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

namespace Freenet.Node.Stats;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * This class wraps StoreCallback instance to provide methods required to display stats
 *
 * @author nikotyan
 */
public partial class StoreCallbackStats : IDataStoreStats {

	private readonly IStoreCallback storeStats;
	private readonly IStoreLocationStats nodeStats;
	public readonly StoreAccessStats sessionAccessStats;
	/** If the store type does not support this, it will be null, to avoid producing bogus
	 * numbers. */
	public readonly StoreAccessStats totalAccessStats;

	public StoreCallbackStats(IStoreCallback @delegate, IStoreLocationStats nodeStats) {
		this.storeStats = @delegate;
		this.nodeStats = nodeStats;
		this.sessionAccessStats = @delegate.GetSessionAccessStats();
		this.totalAccessStats = @delegate.GetTotalAccessStats();
	}

	public virtual long Keys() {
		return storeStats.KeyCount();
	}

	public virtual long Capacity() {
		return storeStats.GetMaxKeys();
	}

	public virtual long DataSize() {
		return Keys() * storeStats.DataLength();
	}

	public virtual double AvgLocation() {
		return nodeStats.AvgLocation();
	}

	public virtual double Utilization() {
		return (1.0 * Keys() / Capacity());
	}

	public virtual double AvgSuccess() {
		return nodeStats.AvgSuccess();
	}

	public virtual double FurthestSuccess() {
		return nodeStats.FurthestSuccess();
	}

	public virtual double AvgDist() {
		return nodeStats.AvgDist();
	}

	public virtual double DistanceStats() {
		return nodeStats.DistanceStats();
	}
	
	public virtual StoreAccessStats GetSessionAccessStats() {
		return sessionAccessStats;
	}
	
	public virtual StoreAccessStats GetTotalAccessStats() {
		if(totalAccessStats == null) throw new StatsNotAvailableException();
		return totalAccessStats;
	}
}
