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
using static Freenet.Compat.TimeUnit;
using PeerLoadStats = Freenet.Node.NodeStats.PeerLoadStats;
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
 * Track average round-trip time for each peer node, get a geometric mean.
 */
public partial class NodePinger : IRunnable {
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodePinger));

    private static readonly bool __staticInit1 = StaticInit1();

    private static bool StaticInit1() {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
    	return true;

    }

	private readonly Freenet.Node.Node node;
	private double meanPing = 0;

	public static readonly double CRAZY_MAX_PING_TIME = 365.25 * ((long)(1) * 86400000);

	internal NodePinger(Freenet.Node.Node n) { this.capacityInputRealtime = new CapacityChecker(this, true, true); this.capacityInputBulk = new CapacityChecker(this, true, false); this.capacityOutputRealtime = new CapacityChecker(this, false, true); this.capacityOutputBulk = new CapacityChecker(this, false, false);
		this.node = n;
	}

	internal virtual void Start() {
		Run();
	}
	
	public virtual void Run() {
        try {
        PeerNode[] peers = null;
        lock (node.GetPeers()) {
        	peers = node.GetPeers().ConnectedPeers();
        }
        if(peers == null || peers.Length == 0) return;

        // Now we don't have to care about synchronization anymore
        RecalculateMean(peers);
        capacityInputRealtime.Calculate(peers);
        capacityInputBulk.Calculate(peers);
        capacityOutputRealtime.Calculate(peers);
        capacityOutputBulk.Calculate(peers);
        } finally {
        	// Requeue after to avoid exacerbating overload
        	node.GetTicker().QueueTimedJob(this, 200);
        }
	}

	/** Recalculate the mean ping time */
	private void RecalculateMean(PeerNode[] peers) {
		if(peers.Length == 0) return;
		meanPing = CalculateMedianPing(peers);
		if(logMINOR)
			Logger.Minor(this, "Median ping: "+meanPing);
	}
	
	private double CalculateMedianPing(PeerNode[] peers) {
		double[] allPeers = new double[peers.Length];
        for(int i = 0; i < peers.Length; i++) {
            PeerNode peer = peers[i];
            allPeers[i] = peer.AveragePingTime();
        }
		
		JavaArrays.Sort(allPeers);
		return allPeers[peers.Length / 2];
	}

	public virtual double AveragePingTime() {
		return meanPing;
	}
	
	internal CapacityChecker capacityInputRealtime;
	internal CapacityChecker capacityInputBulk;
	internal CapacityChecker capacityOutputRealtime;
	internal CapacityChecker capacityOutputBulk;
	
	public partial class CapacityChecker {
	internal NodePinger outer;

		internal bool isInput;
		internal bool isRealtime;
		internal double min;
		internal double median;
		internal double firstQuartile;
		internal double lastQuartile;
		internal double max;
		
		internal CapacityChecker(NodePinger outer, bool input, bool realtime) { this.outer = outer;
			isInput = input;
			isRealtime = realtime;
		}
		
		internal virtual void Calculate(PeerNode[] peers) {
			double[] allPeers = new double[peers.Length];
			int x = 0;
			foreach (PeerNode peer in peers) {
				PeerLoadStats stats = peer.GetOutputLoadTracker(isRealtime).GetLastIncomingLoadStats();
				if(stats == null) continue;
				allPeers[x++] = stats.PeerLimit(isInput);
			}
			if(x != peers.Length) {
				allPeers = JavaArrays.CopyOf(allPeers, x);
			}
			JavaArrays.Sort(allPeers);
			if(x == 0) return;
			lock (this) {
				min = allPeers[0];
				median = allPeers[x / 2];
				firstQuartile = allPeers[x / 4];
				lastQuartile = allPeers[(x * 3) / 4];
				max = allPeers[x - 1];
				if(logMINOR) Logger.Minor(this, "Quartiles for peer capacities: "+(isInput?"input ":"output ")+(isRealtime?"realtime: ":"bulk: ")+JavaArrays.ToString(GetQuartiles()));
			}
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual double[] GetQuartiles() {
			return new double[] { min, firstQuartile, median, lastQuartile, max };
		}
		
		/** Get min(half the median, first quartile). Used as a threshold. */
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual double GetThreshold() {
			return Math.Min(median/2, firstQuartile);
		}
	}

	public virtual double CapacityThreshold(bool isRealtime, bool isInput) {
		return GetCapacityChecker(isRealtime, isInput).GetThreshold();
	}

	private CapacityChecker GetCapacityChecker(bool isRealtime, bool isInput) {
		if(isRealtime) {
			return isInput ? capacityInputRealtime : capacityOutputRealtime;
		} else {
			return isInput ? capacityInputBulk: capacityOutputBulk;
		}
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }


            public override void ShouldUpdate() {
            }
        
	}
}
