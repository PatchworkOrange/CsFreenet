using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Add/alter the containers contained in the database, so that
 * the upload/download statistics persist.
 * 
 * @author Artefact2
 */
public class PersistentStatsPutter {
    public const int OFFSET = 60000;

	private long latestNodeBytesOut = 0;
	private long latestNodeBytesIn = 0;
	private long latestUptimeVal = 0;
	private BandwidthStatsContainer latestBW = new BandwidthStatsContainer();
	private UptimeContainer latestUptime = new UptimeContainer();

	public virtual BandwidthStatsContainer GetLatestBWData() {
		return this.latestBW;
	}

	public virtual UptimeContainer GetLatestUptimeData() {
		return this.latestUptime;
	}

	public virtual void UpdateData(Freenet.Node.Node n) {
		// Update our values
		// 0 : total bytes out, 1 : total bytes in
		long[] nodeBW = n.GetCollector().GetTotalIO();
		this.latestBW.totalBytesOut += nodeBW[0] - this.latestNodeBytesOut;
		this.latestBW.totalBytesIn += nodeBW[1] - this.latestNodeBytesIn;
		this.latestBW.creationTime = Java.CurrentTimeMillis();
		this.latestNodeBytesOut = nodeBW[0];
		this.latestNodeBytesIn = nodeBW[1];
		
		long uptime = n.GetUptime();
		this.latestUptime.totalUptime += uptime - this.latestUptimeVal;
		this.latestUptime.creationTime = Java.CurrentTimeMillis();
		this.latestUptimeVal = uptime;
	}

    public virtual void AddFrom(PersistentStatsPutter stored) {
        this.latestBW.AddFrom(stored.latestBW);
        this.latestUptime.AddFrom(stored.latestUptime);
    }

}
