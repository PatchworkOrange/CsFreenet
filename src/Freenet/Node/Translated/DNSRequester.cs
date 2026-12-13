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
 * @author amphibian
 * 
 * Thread that does DNS queries for unconnected peers
 */
public partial class DNSRequester : IRunnable {

    internal Freenet.Node.Node node;
    private long lastLogTime;
    private readonly ISet<double> recentNodeIdentitySet = new HashSet<double>();
    private readonly JavaLinkedList<double> recentNodeIdentityQueue = new JavaLinkedList<double>();
    // Only set when doing simulations.
    internal static bool DISABLE = false;


    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(DNSRequester));
    private static readonly bool __staticInit1 = StaticInit1();
    private static bool StaticInit1() {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
    	return true;
    }

    internal DNSRequester(Freenet.Node.Node node) {
        this.node = node;
    }

    internal virtual void Start() {
    	Logger.Normal(this, "Starting DNSRequester");
    	Console.WriteLine("Starting DNSRequester");
    	node.GetExecutor().Execute(this, "DNSRequester thread for "+node.GetDarknetPortNumber());
    }

    public virtual void Run() {
        while (ShouldContinue()) {
            try {
                RealRun();
            } catch (Exception t) {
                Logger.Error(this, "Caught in DNSRequester: "+t, t);
            }
        }
    }

    private void RealRun() {
        // run DNS requests for not recently checked, unconnected
        // nodes to avoid the coupon collector's problem
        PeerNode[] nodesToCheck = JavaArrays.Stream(GetPeers())
            .Filter(peerNode => !peerNode.IsConnected())
            // identify recent nodes by location, because the exact location cannot be used twice
            // (that already triggers the simplest pitch black attack defenses)
            // Double may not be comparable in general (floating point),
            // but just checking for equality with itself is safe
            .Filter(peerNode => !recentNodeIdentitySet.JContains(peerNode.GetLocation()))
            .ToArray();

        if(logMINOR) {
            long now = Java.CurrentTimeMillis();
            if((now - lastLogTime) > 100) {
            		Logger.Minor(this, "Processing DNS Requests (log rate-limited)");
            }
            lastLogTime = now;
        }

        int unconnectedNodesLength = nodesToCheck.Length;
        bool peerHasHostname = false;
        if (unconnectedNodesLength > 0) {
            // check a randomly chosen node that has not been checked
            // recently to avoid sending bursts of DNS requests
            PeerNode pn = nodesToCheck[node.GetFastWeakRandom().NextInt(unconnectedNodesLength)];
            peerHasHostname = pn.GetNominalPeer().Stream()
                .Map((__p => __p.GetFreenetAddress()))
                .Filter((__o => __o != null))
                .AnyMatch((__p => __p.HasHostname()));
            if (unconnectedNodesLength < 5) {
                // no need for optimizations: just clear all state
                recentNodeIdentitySet.Clear();
                recentNodeIdentityQueue.Clear();
            } else {
                // do not request this node again,
                // until at least 81% of the other unconnected nodes have been checked
                recentNodeIdentitySet.JAdd(pn.GetLocation());
                recentNodeIdentityQueue.OfferFirst(pn.GetLocation());
                while (recentNodeIdentityQueue.Size() > (0.81 * unconnectedNodesLength)) {
                    recentNodeIdentitySet.JRemove(recentNodeIdentityQueue.RemoveLast());
                }
            }
            // Try new DNS lookup
            UpdatePeer(pn);
        }
        int nextWaitTime = GetNextWaitTime(peerHasHostname, node.NoConnectedPeers());
        try {
            SleepUntilNextRun(nextWaitTime);  // sleep 1-61s ...
        } catch (ThreadInterruptedException e) {
            // Ignore, just wake up. Just sleeping to not busy wait anyway
        }
    }

    // made available for testing
    protected internal virtual void SleepUntilNextRun(long waitTime) {
        lock (this) {
            Monitor.Wait(this, (int)Math.Min(int.MaxValue, waitTime));
        }
    }

    // made available for testing
    protected internal virtual bool ShouldContinue() {
        return true;
    }

    // made available for testing
    protected internal virtual void UpdatePeer(PeerNode pn) {
        pn.MaybeUpdateHandshakeIPs(false);
    }

    // made available for testing
    protected internal virtual PeerNode[] GetPeers() {
        return node.GetPeers().MyPeers();
    }

    /**
     * Determines the time to wait for the next {@link PeerNode} update.
     *
     * @param peerHasHostname - whether the peer's addresses include a hostname (a DNS name)
     * @param noConnectedPeers {@code true} if the node has no connections, {@code false} otherwise
     * @return seconds to wait
     */
    private int GetNextWaitTime(bool peerHasHostname, bool noConnectedPeers) {
        // wait longer after DNS requests
        int multiplier = peerHasHostname ? 100 : 1;
        // fast checks during startup (for seednodes), throttled after first connection
        int lowerBound = noConnectedPeers ? 1 : 10;
        int maxOfRandomInt = noConnectedPeers ? 4 : 600;
        return GetRandomWaitTimeValue(multiplier, lowerBound, maxOfRandomInt);
    }

    private int GetRandomWaitTimeValue(int multiplier, int lowerBound, int maxOfRandomInt) {
        return multiplier * (lowerBound + node.GetFastWeakRandom().NextInt(maxOfRandomInt));
    }

    public virtual void ForceRun() {
        lock (this) {
            Monitor.PulseAll(this);
        }
    }

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }


            public override void ShouldUpdate() {
            }
        
	}
}
