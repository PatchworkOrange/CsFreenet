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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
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
 * Tracks the Location of the node. Negotiates swap attempts.
 * Initiates swap attempts. Deals with locking.
 */
public partial class LocationManager : IByteCounter {

    public const string FOIL_PITCH_BLACK_ATTACK_PREFIX = "mitigate-pitch-black-attack-";
    public static long PITCH_BLACK_MITIGATION_FREQUENCY_ONE_DAY = ((long)(1) * 86400000);
    public static long PITCH_BLACK_MITIGATION_STARTUP_DELAY = ((long)(2) * 3600000);

    public partial class MyCallback : SendMessageOnErrorCallback {
	internal LocationManager outer;


        internal RecentlyForwardedItem item;

        public MyCallback(LocationManager outer, Message message, PeerNode pn, RecentlyForwardedItem item) : base(message, pn, outer) { this.outer = outer;
            this.item = item;
        }

		public virtual void Disconnected() {
            base.Disconnected();
            outer.RemoveRecentlyForwardedItem(item);
        }

		public virtual void Acknowledged() {
            item.successfullyForwarded = true;
        }
    }

    internal static readonly long TIMEOUT = ((long)(60) * 1000);
    internal const int SWAP_MAX_HTL = 10;
    /** Number of swap evaluations, either incoming or outgoing, between resetting our location.
     * There is a 2 in SWAP_RESET chance that a reset will occur on one or other end of a swap request.
     *
     * ALCHEMY: This depends on a number of factors, not least the size of the network. It is hard to
     * get a good value from simulations. But it can take time to recover after a random reset, so we
     * have increased it from 4000 to 16000 on 8 april 2008. At the time location churn was significant,
     * and some of it likely caused by this. OTOH if we get major keyspace fragmentation, we must
     * reduce it to 8000 or 4000. */
    internal const int SWAP_RESET = 16000;
	// FIXME vary automatically
    internal static readonly long SEND_SWAP_INTERVAL = ((long)(8) * 1000);
    /** The average time between sending a swap request, and completion. */
    internal BootstrappingDecayingRunningAverage averageSwapTime;
    /** Minimum swap delay */
    internal static readonly long MIN_SWAP_TIME = Node.MIN_INTERVAL_BETWEEN_INCOMING_SWAP_REQUESTS;
    /** Maximum swap delay */
    internal static readonly long MAX_SWAP_TIME = ((long)(1) * 60000);
    /** Don't start swapping until our peers have had a reasonable chance to reconnect. */
    private static readonly long STARTUP_DELAY = ((long)(1) * 60000);
    private static bool logMINOR;
    internal RandomSource r;
    internal SwapRequestSender sender;
    internal Freenet.Node.Node node;
    internal long timeLastSuccessfullySwapped;
    public static Clock systemClockUTC = Clock.System(ZoneOffset.UTC);

    public LocationManager(RandomSource r, Freenet.Node.Node node) {
        loc = r.NextDouble();
        sender = new SwapRequestSender(this);
        this.r = r;
        this.node = node;
        recentlyForwardedIDs = new Dictionary<long, RecentlyForwardedItem>();
        // FIXME persist to disk!
        averageSwapTime = new BootstrappingDecayingRunningAverage(SEND_SWAP_INTERVAL, 0, int.MaxValue, 20, null);
        timeLocSet = Java.CurrentTimeMillis();

    }

    private double loc;
    private long timeLocSet;
    private double locChangeSession = 0.0;

    internal int numberOfRemotePeerLocationsSeenInSwaps = 0;

    /**
     * @return The current Location of this node.
     */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double GetLocation() {
        return loc;
    }

    /**
     * @param l
     */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetLocation(double l) {
    	if(!Location.IsValid(l)) {
    		Logger.Error(this, "Setting invalid location: "+l, new Exception("error"));
    		return;
    	}
        this.loc = l;
        timeLocSet = Java.CurrentTimeMillis();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateLocationChangeSession(double newLoc) {
    	double oldLoc = loc;
		double diff = Location.Change(oldLoc, newLoc);
		if(logMINOR) Logger.Minor(this, "updateLocationChangeSession: oldLoc: "+oldLoc+" -> newLoc: "+newLoc+" moved: "+diff);
		this.locChangeSession += diff;
    }

    /**
     * Start a thread to send FNPSwapRequests every second when
     * we are not locked.
     */
    public virtual void Start() {
    	if(node.IsEnableSwapping()) {
          node.GetTicker().QueueTimedJob(sender, STARTUP_DELAY);
      }
		node.GetTicker().QueueTimedJob(new Runnable_Anon1(this), ((long)(10) * 1000));
    	// Insert key to probe whether its part of the keyspace is operational. If it is not, switch location to it.
        node.GetTicker().QueueTimedJob(new Runnable_Anon2(this), (int) (node.GetFastWeakRandom().NextFloat() * PITCH_BLACK_MITIGATION_STARTUP_DELAY));
    }

    /** @return the millis to wait until the next pitch black check: tomorrow and at least 12 hours in the future. */
    private long GetNextPitchBlackMitigationDelayMillisecondsTomorrow(LocalDateTime now) {
        return Math.Max(((long)(12) * 3600000), GetMillisUntilRandomTimeTomorrow(now));
    }

    private long GetMillisUntilRandomTimeTomorrow(LocalDateTime now) {
        LocalDateTime tomorrowTime = now
            .PlusDays(1)
            .WithHour(node.GetFastWeakRandom().NextInt(23))
            .WithMinute(node.GetFastWeakRandom().NextInt(59))
            .WithSecond(node.GetFastWeakRandom().NextInt(59));
        return now.Until(tomorrowTime, ChronoUnit.MILLIS);
    }

    public virtual string GetPitchBlackPrefix(string middleSubstring) {
        return FOIL_PITCH_BLACK_ATTACK_PREFIX + middleSubstring;
    }

    private void TryToRequestPitchBlackCheckFromYesterday(
        IHighLevelSimpleClient highLevelSimpleClient,
        FileInfo insertInfoFromYesterday) {
        ClientKSK insertFromYesterday = ClientKSK.Create(insertInfoFromYesterday.GetName());
        byte[] expectedContent;
        try {
            expectedContent = File.ReadAllBytes(insertInfoFromYesterday.FullName);
        } catch (FileNotFoundException e) {
            Logger.Warning(
                e,
                "Could not read from insert info file from yesterday because the file was not found: "
                    + insertInfoFromYesterday.GetName());
            return;
        } catch (IOException e) {
            Logger.Warning(
                e,
                "Could not read from insert info file from yesterday: "
                    + insertInfoFromYesterday.GetName());
            return;
        }
        // check the SSK
        FetchResult sskFetchResult = null;
        try {
            sskFetchResult = highLevelSimpleClient.Fetch(insertFromYesterday.GetURI());
            if (!JavaArrays.Equals(expectedContent, sskFetchResult.AsByteArray())) {
                // if we received false data, this is definitely an attack: move there to provide a good node in the location
                SwitchLocationToDefendAgainstPitchBlackAttack(insertFromYesterday);
            }
        } catch (FetchException e) {
            if (IsRequestExceptionBecauseUriIsNotAvailable(e) && node.GetFastWeakRandom().NextBoolean()) {
                // switch to the attacked location with only 50% probability,
                // because it could be caused by the defensive swap of another node
                // which made its current content inaccessible.
                SwitchLocationToDefendAgainstPitchBlackAttack(insertFromYesterday);
            }
            return;
        } catch (IOException e) {
            Logger.Warning(
                e,
                "Could not convert fetched data into byteArray. fetch: "
                    + sskFetchResult);
            return;
        }
        // check the CHK
        ArrayBucket randomBucketToInsert = new ArrayBucket(expectedContent);
        InsertBlock chkInsertBlock = new InsertBlock(
            randomBucketToInsert,
            null,
            FreenetURI.EMPTY_CHK_URI);
        FreenetURI calculatedChkUri;
        try {
            calculatedChkUri = highLevelSimpleClient.Insert(chkInsertBlock, true, null);
        } catch (InsertException e) {
            Logger.Error(
                e,
                "Could not create CHK for expected content.");
            return;
        }
        try {
            highLevelSimpleClient.Fetch(calculatedChkUri);
        } catch (FetchException e) {
            if (IsRequestExceptionBecauseUriIsNotAvailable(e) && node.GetFastWeakRandom().NextBoolean()) {
                // switch to the attacked location with only 50% probability,
                // because it could be caused by the defensive swap of another node
                // which made its current content inaccessible.
                try {
                    SwitchLocationToDefendAgainstPitchBlackAttack(new ClientCHK(calculatedChkUri));
                } catch (MalformedURLException exception) {
                    Logger.Error(
                        exception,
                        "Could not create ClientCHK from CHKUri for calculated CHK URI:"
                            + calculatedChkUri);
                    return;
                }
            }
        }

    }

    private void SwitchLocationToDefendAgainstPitchBlackAttack(ClientKey insertFromYesterday) {
        double probedLocationFromYesterday = insertFromYesterday
            .GetNodeKey()
            .ToNormalizedDouble();
        if (insertFromYesterday is ClientSSK) {
            // decide between SSK and pubkey at random, because they always break together.
            if (node.GetFastWeakRandom().NextBoolean()) {
                probedLocationFromYesterday = Util.KeyDigestAsNormalizedDouble(
                    ((ClientSSK) insertFromYesterday).GetPubKey().GetRoutingKey());
            }
        }
        Logger.Warning(
            this,
            "could not fetch the insert from yesterday: "
                + insertFromYesterday.GetURI().ToString()
                + ", assuming we are under attack: switching location to failed location: "
                + probedLocationFromYesterday);
        SetLocation(probedLocationFromYesterday);
    }

    private void TryToInsertPitchBlackCheck(
        IHighLevelSimpleClient highLevelSimpleClient,
        string nameForInsert) {
        // create some random data of up to 1021 bytes to insert to the KSK
        byte[] contentLengthSource = new byte[2];
        node.GetFastWeakRandom().NextBytes(contentLengthSource);
        // bytes are -127 to 128,
        // so this gives us 253 to 1021 bytes of size
        int contentLength = (5 * 127)
            + (3 * contentLengthSource[0])
            + contentLengthSource[1] / 64; // -1 to 2
        byte[] randomContentToInsert = new byte[contentLength];
        node.GetFastWeakRandom().NextBytes(randomContentToInsert);
        ArrayBucket randomBucketToInsert = new ArrayBucket(randomContentToInsert);
        // create the KSK
        ClientKSK insertForToday = (ClientKSK.Create(nameForInsert));
        InsertBlock kskInsertBlock = new InsertBlock(
            randomBucketToInsert,
            null,
            insertForToday.GetInsertURI());
        // create the CHK
        InsertBlock chkInsertBlock = new InsertBlock(
            randomBucketToInsert,
            null,
            FreenetURI.EMPTY_CHK_URI);
        try {
            highLevelSimpleClient.Insert(kskInsertBlock, false, null);
            highLevelSimpleClient.Insert(chkInsertBlock, false, null);
            // create a file to check on the next run tomorrow
            FileInfo succeededInsertFile = node.UserDir().File(nameForInsert);
            try { using (Stream fileOutputStream = JavaIO.OpenWrite(succeededInsertFile)) {
                fileOutputStream.Write(randomContentToInsert);
            } } catch (IOException e) {
                Logger.Error(
                    e,
                    "Could not write successful insert content to file: " + nameForInsert);
            }
        } catch (InsertException e) {
            Logger.Error(
                this,
                "could not insert pitch black detection data to KSK for today: "
                    + insertForToday.GetURI().ToString()
                    + ", trying again tomorrow.");
        }
    }

    private static bool IsRequestExceptionBecauseUriIsNotAvailable(FetchException fetchException) {
        return FetchException.FetchExceptionMode.DATA_NOT_FOUND.JEquals(fetchException.GetMode());
    }

    /**
     * Sends an FNPSwapRequest every second unless the LM is locked
     * (which it will be most of the time)
     */
    public partial class SwapRequestSender : IRunnable {
	internal LocationManager outer;
	internal SwapRequestSender(LocationManager outer) { this.outer = outer; }


        public virtual void Run() {
		    Thread.CurrentThread.SetName("SwapRequestSender");
            while(true) {
                try {
                    long startTime = Java.CurrentTimeMillis();
                    double nextRandom = outer.r.NextDouble();
                    while(true) {
                        long sleepTime = outer.GetSendSwapInterval();
                        sleepTime = (long)(sleepTime * nextRandom);
                        sleepTime = Math.Min(sleepTime, int.MaxValue);
                        long endTime = startTime + sleepTime;
                        long now = Java.CurrentTimeMillis();
                        long diff = endTime - now;
                        try {
                            if(diff > 0)
                                JavaThread.Sleep(Math.Min((int)diff, ((long)(10) * 1000)));
                        } catch (ThreadInterruptedException e) {
                            // Ignore
                        }
                        if(Java.CurrentTimeMillis() >= endTime) break;
                    }
                    // FIXME shut down the swap initiator thread when swapping is disabled and re-enable it when swapping comes back up.
                    if(outer.SwappingDisabled()) {
                    	continue;
                    }
                    // Don't send one if we are locked
                    if(outer.Lock()) {
                        if(Java.CurrentTimeMillis() - outer.timeLastSuccessfullySwapped > ((long)(30) * 1000)) {
                            try {
                                bool myFlag = false;
                                double myLoc = outer.GetLocation();
                                foreach (PeerNode pn in outer.node.GetPeers().ConnectedPeers()) {
                                	PeerLocation l = pn.location;
                                    if(pn.IsRoutable()) {
                                    	lock (l) {
                                    		double ploc = l.GetLocation();
                                    		if(Location.Equals(ploc, myLoc)) {
                                    			// Don't reset location unless we're SURE there is a problem.
                                    			// If the node has had its location equal to ours for at least 2 minutes, and ours has been likewise...
                                    			long now = Java.CurrentTimeMillis();
                                    			if(now - l.GetLocationSetTime() > ((long)(2) * 60000) && now - outer.timeLocSet > ((long)(2) * 60000)) {
                                    				myFlag = true;
                                    				// Log an ERROR
                                    				// As this is an ERROR, it results from either a bug or malicious action.
                                    				// If it happens very frequently, it indicates either an attack or a serious bug.
                                    				Logger.Error(this, "Randomizing location: my loc="+myLoc+" but loc="+ploc+" for "+pn);
                                    				break;
                                    			} else {
                                    				Logger.Normal(this, "Node "+pn+" has identical location to us, waiting until this has persisted for 2 minutes...");
                                    			}
                                    		}
                                    	}
                                    }
                                }
                                if(myFlag) {
                                    outer.SetLocation(outer.node.GetRandom().NextDouble());
                                    outer.AnnounceLocChange(true, true, true);
                                    outer.node.WriteNodeFile();
                                }
                            } finally {
                                outer.Unlock(false);
                            }
                        } else outer.Unlock(false);
                    } else {
                        continue;
                    }
                    // Send a swap request
                    outer.StartSwapRequest();
                } catch (Exception t) {
                    Logger.Error(this, "Caught "+t, t);
                }
            }
        }
    }

    /**
     * Create a new SwapRequest, send it from this node out into
     * the wilderness.
     */
    private void StartSwapRequest() {
    	node.GetExecutor().Execute(new OutgoingSwapRequestHandler(this),
                "Outgoing swap request handler for port "+node.GetDarknetPortNumber());
    }

    /**
     * Should we swap? LOCKING: Call without holding locks.
     * @return
     */
    public virtual bool SwappingDisabled() {
    	// Swapping on opennet nodes, even hybrid nodes, causes significant and unnecessary location churn.
    	// Simulations show significantly improved performance if all opennet enabled nodes don't participate in swapping.
    	// FIXME: Investigate the possibility of enabling swapping on hybrid nodes with mostly darknet peers (more simulation needed).
    	// FIXME: Hybrid nodes with all darknet peers who haven't upgraded to HIGH.
    	// Probably we should have a useralert for this to get the user to do the right thing ... but we could auto-detect
    	// it and start swapping... however, we should not start swapping just because we temporarily have no opennet peers
    	// on startup.
    	return node.IsOpennetEnabled();
	}

	public virtual long GetSendSwapInterval() {
    	long interval = (long) averageSwapTime.CurrentValue();
    	if(interval < MIN_SWAP_TIME)
    		interval = MIN_SWAP_TIME;
    	if(interval > MAX_SWAP_TIME)
    		interval = MAX_SWAP_TIME;
    	return interval;
	}

	/**
     * Similar to OutgoingSwapRequestHandler, except that we did
     * not initiate the SwapRequest.
     */
    public partial class IncomingSwapRequestHandler : IRunnable {
	internal LocationManager outer;


        internal Message origMessage;
        internal PeerNode pn;
        internal long uid;
        internal RecentlyForwardedItem item;

        internal IncomingSwapRequestHandler(LocationManager outer, Message msg, PeerNode pn, RecentlyForwardedItem item) { this.outer = outer;
            this.origMessage = msg;
            this.pn = pn;
            this.item = item;
            uid = origMessage.GetLong(DMT.UID);
        }

        public virtual void Run() {
            MessageDigest md = SHA256.GetMessageDigest();

            bool reachedEnd = false;
            try {
            // We are already locked by caller
            // Because if we can't get lock they need to send a reject

            // Firstly, is their message valid?

            byte[] hisHash = ((ShortBuffer)origMessage.GetObject(DMT.HASH)).GetData();

            if(hisHash.Length != md.GetDigestLength()) {
                Logger.Error(this, "Invalid SwapRequest from peer: wrong length hash "+hisHash.Length+" on "+uid);
                // FIXME: Should we send a reject?
                return;
            }

            // Looks okay, lets get on with it
            // Only one ID because we are only receiving
            outer.AddForwardedItem(uid, uid, pn, null);

            // Create my side

            long random = outer.r.NextLong();
            double myLoc = outer.GetLocation();
            double[] friendLocs = outer.node.GetPeers().GetPeerLocationDoubles(false);
            long[] myValueLong = new long[1+1+friendLocs.Length];
            myValueLong[0] = random;
            myValueLong[1] = JavaNum.DoubleToLongBits(myLoc);
            for(int i=0;i<friendLocs.Length;i++)
                myValueLong[i+2] = JavaNum.DoubleToLongBits(friendLocs[i]);
            byte[] myValue = Fields.LongsToBytes(myValueLong);

            byte[] myHash = md.Digest(myValue);

            Message m = DMT.CreateFNPSwapReply(uid, myHash);

            MessageFilter filter =
                MessageFilter.Create().SetType(DMT.FNPSwapCommit).SetField(DMT.UID, uid).SetTimeout(TIMEOUT).SetSource(pn);

            outer.node.GetUSM().Send(pn, m, outer);

            Message commit;
            try {
                commit = outer.node.GetUSM().WaitFor(filter, outer);
            } catch (DisconnectedException e) {
            	if(logMINOR) Logger.Minor(this, "Disconnected from "+pn+" while waiting for SwapCommit");
                return;
            }

            if(commit == null) {
                // Timed out. Abort
                Logger.Error(this, "Timed out waiting for SwapCommit on "+uid+" - this can happen occasionally due to connection closes, if it happens often, there may be a serious problem");
                return;
            }

            // We have a SwapCommit

            byte[] hisBuf = ((ShortBuffer)commit.GetObject(DMT.DATA)).GetData();

            if((hisBuf.Length % 8 != 0) || (hisBuf.Length < 16)) {
                Logger.Error(this, "Bad content length in SwapComplete - malicious node? on "+uid);
                return;
            }

            // First does it verify?

            byte[] rehash = md.Digest(hisBuf);

            if(!JavaArrays.Equals(rehash, hisHash)) {
                Logger.Error(this, "Bad hash in SwapCommit - malicious node? on "+uid);
                return;
            }

            // Now decode it

            long[] hisBufLong = Fields.BytesToLongs(hisBuf);
	    if(hisBufLong.Length < 2) {
		    Logger.Error(this, "Bad buffer length (no random, no location)- malicious node? on "+uid);
		    return;
	    }

            long hisRandom = hisBufLong[0];

            double hisLoc = BitConverter.Int64BitsToDouble(hisBufLong[1]);
            if(!Location.IsValid(hisLoc)) {
                Logger.Error(this, "Bad loc: "+hisLoc+" on "+uid);
                return;
            }
            outer.RegisterKnownLocation(hisLoc);

            double[] hisFriendLocs = new double[hisBufLong.Length-2];
            for(int i=0;i<hisFriendLocs.Length;i++) {
                hisFriendLocs[i] = BitConverter.Int64BitsToDouble(hisBufLong[i+2]);
                if(!Location.IsValid(hisFriendLocs[i])) {
                    Logger.Error(this, "Bad friend loc: "+hisFriendLocs[i]+" on "+uid);
                    return;
                }
                outer.RegisterLocationLink(hisLoc, hisFriendLocs[i]);
                outer.RegisterKnownLocation(hisFriendLocs[i]);
            }

            outer.numberOfRemotePeerLocationsSeenInSwaps += hisFriendLocs.Length;

            // Send our SwapComplete

            Message confirm = DMT.CreateFNPSwapComplete(uid, myValue);
            //confirm.addSubMessage(DMT.createFNPSwapLocations(extractUIDs(friendLocsAndUIDs)));

            outer.node.GetUSM().Send(pn, confirm, outer);

            bool shouldSwap = outer.ShouldSwap(myLoc, friendLocs, hisLoc, hisFriendLocs, random ^ hisRandom);

            outer.SpyOnLocations(commit, true, shouldSwap, myLoc);

            if(shouldSwap) {
                outer.timeLastSuccessfullySwapped = Java.CurrentTimeMillis();
                // Swap
                outer.UpdateLocationChangeSession(hisLoc);
                outer.SetLocation(hisLoc);
                if(logMINOR) Logger.Minor(this, "Swapped: "+myLoc+" <-> "+hisLoc+" - "+uid);
                swaps++;
                outer.AnnounceLocChange(true, false, false);
                outer.node.WriteNodeFile();
            } else {
            	if(logMINOR) Logger.Minor(this, "Didn't swap: "+myLoc+" <-> "+hisLoc+" - "+uid);
                noSwaps++;
            }

            reachedEnd = true;

            // Randomise our location every 2*SWAP_RESET swap attempts, whichever way it went.
            if(outer.node.GetRandom().NextInt(SWAP_RESET) == 0) {
                outer.SetLocation(outer.node.GetRandom().NextDouble());
                outer.AnnounceLocChange(true, true, false);
                outer.node.WriteNodeFile();
            }
        } catch (Exception t) {
            Logger.Error(this, "Caught "+t, t);
        } finally {
            outer.Unlock(reachedEnd); // we only count the time taken by our outgoing swap requests
            outer.RemoveRecentlyForwardedItem(item);
        }
        }

    }

    /**
     * Locks the LocationManager.
     * Sends an FNPSwapRequest out into the network.
     * Waits for a reply.
     * Etc.
     */
    public partial class OutgoingSwapRequestHandler : IRunnable {
	internal LocationManager outer;
	internal OutgoingSwapRequestHandler(LocationManager outer) { this.outer = outer; }


        internal RecentlyForwardedItem item;

        public virtual void Run() {
            long uid = outer.r.NextLong();
            if(!outer.Lock()) return;
            bool reachedEnd = false;
            try {
                startedSwaps++;
                // We can't lock friends_locations, so lets just
                // pretend that they're locked
                long random = outer.r.NextLong();
                double myLoc = outer.GetLocation();
                double[] friendLocs = outer.node.GetPeers().GetPeerLocationDoubles(false);
                long[] myValueLong = new long[1+1+friendLocs.Length];
                myValueLong[0] = random;
                myValueLong[1] = JavaNum.DoubleToLongBits(myLoc);
                for(int i=0;i<friendLocs.Length;i++)
                    myValueLong[i+2] = JavaNum.DoubleToLongBits(friendLocs[i]);
                byte[] myValue = Fields.LongsToBytes(myValueLong);

                byte[] myHash = SHA256.Digest(myValue);

                Message m = DMT.CreateFNPSwapRequest(uid, myHash, SWAP_MAX_HTL);

                PeerNode pn = outer.node.GetPeers().GetRandomPeer();
                if(pn == null) {
                    // Nowhere to send
                    return;
                }
                // Only 1 ID because we are sending; we won't receive
                item = outer.AddForwardedItem(uid, uid, null, pn);

                if(logMINOR) Logger.Minor(this, "Sending SwapRequest "+uid+" to "+pn);

                MessageFilter filter1 =
                    MessageFilter.Create().SetType(DMT.FNPSwapRejected).SetField(DMT.UID, uid).SetSource(pn).SetTimeout(TIMEOUT);
                MessageFilter filter2 =
                    MessageFilter.Create().SetType(DMT.FNPSwapReply).SetField(DMT.UID, uid).SetSource(pn).SetTimeout(TIMEOUT);
                MessageFilter filter = filter1.Or(filter2);

                outer.node.GetUSM().Send(pn, m, outer);

                if(logMINOR) Logger.Minor(this, "Waiting for SwapReply/SwapRejected on "+uid);
                Message reply;
                try {
                    reply = outer.node.GetUSM().WaitFor(filter, outer);
                } catch (DisconnectedException e) {
                	if(logMINOR) Logger.Minor(this, "Disconnected while waiting for SwapReply/SwapRejected for "+uid);
                    return;
                }

                if(reply == null) {
                    if(pn.IsRoutable() && (Java.CurrentTimeMillis() - pn.TimeLastConnectionCompleted() > TIMEOUT*2)) {
                        // Timed out! Abort...
                        Logger.Error(this, "Timed out waiting for SwapRejected/SwapReply on "+uid);
                    }
                    return;
                }

                if(reply.GetSpec() == DMT.FNPSwapRejected) {
                    // Failed. Abort.
                	if(logMINOR) Logger.Minor(this, "Swap rejected on "+uid);
                    return;
                }

                // We have an FNPSwapReply, yay
                // FNPSwapReply is exactly the same format as FNPSwapRequest
                byte[] hisHash = ((ShortBuffer)reply.GetObject(DMT.HASH)).GetData();

                Message confirm = DMT.CreateFNPSwapCommit(uid, myValue);
                //confirm.addSubMessage(DMT.createFNPSwapLocations(extractUIDs(friendLocsAndUIDs)));

                filter1.ClearOr();
                MessageFilter filter3 = MessageFilter.Create().SetField(DMT.UID, uid).SetType(DMT.FNPSwapComplete).SetTimeout(TIMEOUT).SetSource(pn);
                filter = filter1.Or(filter3);

                outer.node.GetUSM().Send(pn, confirm, outer);

                if(logMINOR) Logger.Minor(this, "Waiting for SwapComplete: uid = "+uid);

                try {
                    reply = outer.node.GetUSM().WaitFor(filter, outer);
                } catch (DisconnectedException e) {
                	if(logMINOR) Logger.Minor(this, "Disconnected waiting for SwapComplete on "+uid);
                    return;
                }

                if(reply == null) {
                    if(pn.IsRoutable() && (Java.CurrentTimeMillis() - pn.TimeLastConnectionCompleted() > TIMEOUT*2)) {
                        // Hrrrm!
                        Logger.Error(this, "Timed out waiting for SwapComplete - malicious node?? on "+uid);
                    }
                    return;
                }

                if(reply.GetSpec() == DMT.FNPSwapRejected) {
                    Logger.Error(this, "Got SwapRejected while waiting for SwapComplete. This can happen occasionally because of badly timed disconnects, but if it happens frequently it indicates a bug or an attack");
                    return;
                }

                byte[] hisBuf = ((ShortBuffer)reply.GetObject(DMT.DATA)).GetData();

                if((hisBuf.Length % 8 != 0) || (hisBuf.Length < 16)) {
                    Logger.Error(this, "Bad content length in SwapComplete - malicious node? on "+uid);
                    return;
                }

                // First does it verify?

                byte[] rehash = SHA256.Digest(hisBuf);

                if(!JavaArrays.Equals(rehash, hisHash)) {
                    Logger.Error(this, "Bad hash in SwapComplete - malicious node? on "+uid);
                    return;
                }

                // Now decode it

		    long[] hisBufLong = Fields.BytesToLongs(hisBuf);
		    if(hisBufLong.Length < 2) {
			    Logger.Error(this, "Bad buffer length (no random, no location)- malicious node? on " + uid);
			    return;
		    }

                long hisRandom = hisBufLong[0];

                double hisLoc = BitConverter.Int64BitsToDouble(hisBufLong[1]);
                if(!Location.IsValid(hisLoc)) {
                    Logger.Error(this, "Bad loc: "+hisLoc+" on "+uid);
                    return;
                }
                outer.RegisterKnownLocation(hisLoc);

                double[] hisFriendLocs = new double[hisBufLong.Length-2];
                for(int i=0;i<hisFriendLocs.Length;i++) {
                    hisFriendLocs[i] = BitConverter.Int64BitsToDouble(hisBufLong[i+2]);
                    if(!Location.IsValid(hisFriendLocs[i])) {
                        Logger.Error(this, "Bad friend loc: "+hisFriendLocs[i]+" on "+uid);
                        return;
                    }
                    outer.RegisterLocationLink(hisLoc, hisFriendLocs[i]);
                    outer.RegisterKnownLocation(hisFriendLocs[i]);
                }

                outer.numberOfRemotePeerLocationsSeenInSwaps += hisFriendLocs.Length;

                bool shouldSwap = outer.ShouldSwap(myLoc, friendLocs, hisLoc, hisFriendLocs, random ^ hisRandom);

                outer.SpyOnLocations(reply, true, shouldSwap, myLoc);

                if(shouldSwap) {
                    outer.timeLastSuccessfullySwapped = Java.CurrentTimeMillis();
                    // Swap
                    outer.UpdateLocationChangeSession(hisLoc);
                    outer.SetLocation(hisLoc);
                    if(logMINOR) Logger.Minor(this, "Swapped: "+myLoc+" <-> "+hisLoc+" - "+uid);
                    swaps++;
                    outer.AnnounceLocChange(true, false, false);
                    outer.node.WriteNodeFile();
                } else {
                	if(logMINOR) Logger.Minor(this, "Didn't swap: "+myLoc+" <-> "+hisLoc+" - "+uid);
                    noSwaps++;
                }

                reachedEnd = true;

                // Randomise our location every 2*SWAP_RESET swap attempts, whichever way it went.
                if(outer.node.GetRandom().NextInt(SWAP_RESET) == 0) {
                    outer.SetLocation(outer.node.GetRandom().NextDouble());
                    outer.AnnounceLocChange(true, true, false);
                    outer.node.WriteNodeFile();
                }

            } catch (Exception t) {
                Logger.Error(this, "Caught "+t, t);
            } finally {
                outer.Unlock(reachedEnd);
                if(item != null)
                    outer.RemoveRecentlyForwardedItem(item);
            }
        }

    }

    /**
     * Tell all connected peers that our location has changed
     */
    protected internal virtual void AnnounceLocChange() {
	    AnnounceLocChange(false, false, false);
    }

    private void AnnounceLocChange(bool log, bool randomReset, bool fromDupLocation) {
        Message msg = DMT.CreateFNPLocChangeNotificationNew(GetLocation(), node.GetPeers().GetPeerLocationDoubles(true));
        node.GetPeers().LocalBroadcast(msg, false, true, this);
	if(log)
		RecordLocChange(randomReset, fromDupLocation);
    }

    private void RecordLocChange(bool randomReset, bool fromDupLocation) {
        node.GetExecutor().Execute(new Runnable_Anon3(this, fromDupLocation, randomReset), "Record new location");
	}

	private bool locked;

    public static int swaps;
    public static int noSwaps;
    public static int startedSwaps;
    public static int swapsRejectedAlreadyLocked;
    public static int swapsRejectedNowhereToGo;
    public static int swapsRejectedRateLimit;
    public static int swapsRejectedRecognizedID;

    internal long lockedTime;

    /**
     * Lock the LocationManager.
     * @return True if we managed to lock the LocationManager,
     * false if it was already locked.
     */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool Lock() {
        if(locked) {
        	if(logMINOR) Logger.Minor(this, "Already locked");
        	return false;
        }
        if(logMINOR) Logger.Minor(this, "Locking on port "+node.GetDarknetPortNumber());
        locked = true;
        lockedTime = Java.CurrentTimeMillis();
        return true;
    }

    /**
     * Unlock the node for swapping.
     * @param logSwapTime If true, log the swap time. */
    internal virtual void Unlock(bool logSwapTime) {
    	Message nextMessage;
    	lock (this) {
        if(!locked)
            throw new InvalidOperationException("Unlocking when not locked!");
        long lockTime = Java.CurrentTimeMillis() - lockedTime;
        if(logMINOR) {
        	Logger.Minor(this, "Unlocking on port "+node.GetDarknetPortNumber());
        	Logger.Minor(this, "lockTime: "+lockTime);
        }
        averageSwapTime.Report(lockTime);

        if(incomingMessageQueue.JIsEmpty()) {
        	locked = false;
        	return;
        }

        // Otherwise, stay locked, and start the next one from the queue.

        nextMessage = incomingMessageQueue.RemoveFirst();
        lockedTime = Java.CurrentTimeMillis();

    	}

        long oldID = nextMessage.GetLong(DMT.UID);
        long newID = oldID+1;
        PeerNode pn = (PeerNode) nextMessage.GetSource();

    	InnerHandleSwapRequest(oldID, newID, pn, nextMessage);
    }

    /**
     * Should we swap? This method implements the core of the Freenet
     * 0.7 routing algorithm - the criteria for swapping.
     * Oskar says this is derived from the Metropolis-Hastings algorithm.
     *
     * Anyway:
     * Two nodes choose each other and decide to attempt a switch. They
     * calculate the distance of all their edges currently (that is the
     * distance between their currend ID and that of their neighbors), and
     * multiply up all these values to get A. Then they calculate the
     * distance to all their neighbors as it would be if they switched
     * IDs, and multiply up these values to get B.
     *
     * If A > B then they switch.
     *
     * If A <= B, then calculate p = A / B. They then switch with
     * probability p (that is, switch if rand.nextFloat() < p).
     *
     * @param myLoc My location as a double.
     * @param friendLocs Locations of my friends as doubles.
     * @param hisLoc His location as a double
     * @param hisFriendLocs Locations of his friends as doubles.
     * @param rand Shared random number used to decide whether to swap.
     * @return
     */
    private bool ShouldSwap(double myLoc, double[] friendLocs, double hisLoc, double[] hisFriendLocs, long rand) {

        // A = distance from us to all our neighbours, for both nodes,
        // all multiplied together

        // Dump

    	if(Math.Abs(hisLoc - myLoc) <= double.Epsilon * 2)
    		return false; // Probably swapping with self

        StringBuilder sb = new StringBuilder();

        sb.Append("my: ").Append(myLoc).Append(", his: ").Append(hisLoc).Append(", myFriends: ");
        sb.Append(friendLocs.Length).Append(", hisFriends: ").Append(hisFriendLocs.Length).Append(" mine:\n");

        foreach (double loc in friendLocs) {
            sb.Append(loc);
            sb.Append(' ');
        }

        sb.Append("\nhis:\n");

        foreach (double loc in hisFriendLocs) {
            sb.Append(loc);
            sb.Append(' ');
        }

        if(logMINOR) Logger.Minor(this, sb.ToString());

        double A = 1.0;
        foreach (double loc in friendLocs) {
            if(Math.Abs(loc - myLoc) <= double.Epsilon*2) continue;
            A *= Location.Distance(loc, myLoc);
        }
        foreach (double loc in hisFriendLocs) {
            if(Math.Abs(loc - hisLoc) <= double.Epsilon*2) continue;
            A *= Location.Distance(loc, hisLoc);
        }

        // B = the same, with our two values swapped
        double B = 1.0;
        foreach (double loc in friendLocs) {
            if(Math.Abs(loc - hisLoc) <= double.Epsilon*2) continue;
            B *= Location.Distance(loc, hisLoc);
        }
        foreach (double loc in hisFriendLocs) {
            if(Math.Abs(loc - myLoc) <= double.Epsilon*2) continue;
            B *= Location.Distance(loc, myLoc);
        }

        //Logger.normal(this, "A="+A+" B="+B);

        if(A>B) return true;

        double p = A / B;

        // Take last 63 bits, then turn into a double
        double randProb = ((double)(rand & long.MaxValue))
                / ((double) long.MaxValue);

        //Logger.normal(this, "p="+p+" randProb="+randProb);

        if(randProb < p) return true;
        return false;
    }

    internal static readonly double SWAP_ACCEPT_PROB = 0.25;

    Dictionary<long, RecentlyForwardedItem> recentlyForwardedIDs;

    public partial class RecentlyForwardedItem {
        internal long incomingID; // unnecessary?
        internal long outgoingID;
        internal long addedTime;
        internal long lastMessageTime; // can delete when no messages for 2*TIMEOUT
        internal PeerNode requestSender;
        internal PeerNode routedTo;
        // Set when a request is accepted. Unset when we send one.
        internal bool successfullyForwarded;

        internal RecentlyForwardedItem(long id, long outgoingID, PeerNode from, PeerNode to) {
            this.incomingID = id;
            this.outgoingID = outgoingID;
            requestSender = from;
            routedTo = to;
            addedTime = Java.CurrentTimeMillis();
            lastMessageTime = addedTime;
        }
    }

    /** Queue of swap requests to handle after this one. */
    private readonly JavaLinkedList<Message> incomingMessageQueue = new JavaLinkedList<Message>();

    internal const int MAX_INCOMING_QUEUE_LENGTH = 10;

    /** Prevent timeouts and deadlocks due to A waiting for B waiting for A */
    internal static readonly long MAX_TIME_ON_INCOMING_QUEUE = ((long)(30) * 1000);

    internal virtual void RemoveTooOldQueuedItems() {
    	while(true) {
    		Message first;
    		lock (this) {
    			if(incomingMessageQueue.JIsEmpty()) return;
    			first = incomingMessageQueue.GetFirst();
    			if(first.Age() < MAX_TIME_ON_INCOMING_QUEUE) return;
    			incomingMessageQueue.RemoveFirst();
    			if(logMINOR) Logger.Minor(this, "Cancelling queued item: "+first+" - too long on queue, maybe circular waiting?");
    			swapsRejectedAlreadyLocked++;
    		}
            long oldID = first.GetLong(DMT.UID);
            PeerNode pn = (PeerNode) first.GetSource();

            // Reject
            Message reject = DMT.CreateFNPSwapRejected(oldID);
            try {
                pn.SendAsync(reject, null, this);
            } catch (NotConnectedException e1) {
            	if(logMINOR) Logger.Minor(this, "Lost connection rejecting SwapRequest (locked) from "+pn);
            }
    	}
    }

    /**
     * Handle an incoming SwapRequest
     * @return True if we have handled the message, false if it needs
     * to be handled otherwise.
     */
    public virtual bool HandleSwapRequest(Message m, PeerNode pn) {
        long oldID = m.GetLong(DMT.UID);
        long newID = oldID + 1;
        /**
         * UID is used to record the state i.e. UID x, came in from node a, forwarded to node b.
         * We increment it on each hop, because in order for the node selection to be as random as
         * possible we *must allow loops*! I.e. the same swap chain may pass over the same node
         * twice or more. However, if we get a request with either the incoming or the outgoing
         * UID, we can safely kill it as it's clearly the result of a bug.
         */
        RecentlyForwardedItem item = recentlyForwardedIDs.JGet(oldID);
        if(item != null) {
        	if(logMINOR) Logger.Minor(this, "Rejecting - same ID as previous request");
            // Reject
            Message reject = DMT.CreateFNPSwapRejected(oldID);
            try {
                pn.SendAsync(reject, null, this);
            } catch (NotConnectedException e) {
            	if(logMINOR) Logger.Minor(this, "Lost connection to "+pn+" rejecting SwapRequest");
            }
            swapsRejectedRecognizedID++;
            return true;
        }
        if(pn.ShouldRejectSwapRequest()) {
        	if(logMINOR) Logger.Minor(this, "Advised to reject SwapRequest by PeerNode - rate limit");
            // Reject
            Message reject = DMT.CreateFNPSwapRejected(oldID);
            try {
                pn.SendAsync(reject, null, this);
            } catch (NotConnectedException e) {
            	if(logMINOR) Logger.Minor(this, "Lost connection rejecting SwapRequest from "+pn);
            }
            swapsRejectedRateLimit++;
            return true;
        }
        if(logMINOR) Logger.Minor(this, "SwapRequest from "+pn+" - uid="+oldID);
        int htl = m.GetInt(DMT.HTL);
        if(htl > SWAP_MAX_HTL) {
        	Logger.Error(this, "Bogus swap HTL: "+htl+" from "+pn+" uid="+oldID);
        	htl = SWAP_MAX_HTL;
        }
        htl--;
        if(!node.IsEnableSwapping() || htl <= 0 && SwappingDisabled()) {
            // Reject
            Message reject = DMT.CreateFNPSwapRejected(oldID);
            try {
                pn.SendAsync(reject, null, this);
            } catch (NotConnectedException e1) {
            	if(logMINOR) Logger.Minor(this, "Lost connection rejecting SwapRequest (locked) from "+pn);
            }
            return true;
        }
        // Either forward it or handle it
        if(htl <= 0) {
        	if(logMINOR) Logger.Minor(this, "Accepting?... "+oldID);
            // Accept - handle locally
        	LockOrQueue(m, oldID, newID, pn);
        	return true;
        } else {
            m.JSet(DMT.HTL, htl);
            m.JSet(DMT.UID, newID);
            if(logMINOR) Logger.Minor(this, "Forwarding... "+oldID);
            while(true) {
                // Forward
                PeerNode randomPeer = node.GetPeers().GetRandomPeer(pn);
                if(randomPeer == null) {
                	if(logMINOR) Logger.Minor(this, "Late reject "+oldID);
                    Message reject = DMT.CreateFNPSwapRejected(oldID);
                    try {
                        pn.SendAsync(reject, null, this);
                    } catch (NotConnectedException e1) {
                        Logger.Normal(this, "Late reject but disconnected from sender: "+pn);
                    }
                    swapsRejectedNowhereToGo++;
                    return true;
                }
                if(logMINOR) Logger.Minor(this, "Forwarding "+oldID+" to "+randomPeer);
                item = AddForwardedItem(oldID, newID, pn, randomPeer);
                item.successfullyForwarded = false;
                try {
                    // Forward the request.
                    // Note that we MUST NOT send this blocking as we are on the
                    // receiver thread.
                    randomPeer.SendAsync(m.CloneAndDropSubMessages(), new MyCallback(this, DMT.CreateFNPSwapRejected(oldID), pn, item), this);
                } catch (NotConnectedException e) {
                	if(logMINOR) Logger.Minor(this, "Not connected");
                    // Try a different node
                    continue;
                }
                return true;
            }
        }
    }

    /**
     * If we can obtain the lock, then execute the swap by calling innerHandleSwapRequest().
     * If we can queue the message, queue it.
     * Otherwise, reject it.
     */
    internal virtual void LockOrQueue(Message msg, long oldID, long newID, PeerNode pn) {
    	bool runNow = false;
    	bool reject = false;
		if(logMINOR)
			Logger.Minor(this, "Locking on port "+node.GetDarknetPortNumber()+" for uid "+oldID+" from "+pn);
    	lock (this) {
    		if(!locked) {
    			locked = true;
    			runNow = true;
    	        lockedTime = Java.CurrentTimeMillis();
    		} else {
    			// Locked.
    			if((!node.IsEnableSwapQueueing()) ||
    					incomingMessageQueue.Size() > MAX_INCOMING_QUEUE_LENGTH) {
    				// Reject anyway.
    				reject = true;
    				swapsRejectedAlreadyLocked++;
    				if(logMINOR) Logger.Minor(this, "Incoming queue length too large: "+incomingMessageQueue.Size()+" rejecting "+msg);
    			} else {
    				// Queue it.
    				incomingMessageQueue.AddLast(msg);
    				if(logMINOR) Logger.Minor(this, "Queued "+msg+" queue length "+incomingMessageQueue.Size());
    			}
    		}
    	}
    	if(reject) {
    		if(logMINOR) Logger.Minor(this, "Rejecting "+msg);
            Message rejected = DMT.CreateFNPSwapRejected(oldID);
            try {
                pn.SendAsync(rejected, null, this);
            } catch (NotConnectedException e1) {
            	if(logMINOR) Logger.Minor(this, "Lost connection rejecting SwapRequest (locked) from "+pn);
            }
    	} else if(runNow) {
    		if(logMINOR) Logger.Minor(this, "Running "+msg);
    		bool completed = false;
    		try {
    			InnerHandleSwapRequest(oldID, newID, pn, msg);
    			completed = true;
    		} finally {
    			if(!completed)
    				Unlock(false);
    		}
    	}
    }

    private void InnerHandleSwapRequest(long oldID, long newID, PeerNode pn, Message m) {
    	RecentlyForwardedItem item = AddForwardedItem(oldID, newID, pn, null);
        // Locked, do it
        IncomingSwapRequestHandler isrh =
            new IncomingSwapRequestHandler(this, m, pn, item);
        if(logMINOR) Logger.Minor(this, "Handling... "+oldID+" from "+pn);
        node.GetExecutor().Execute(isrh, "Incoming swap request handler for port "+node.GetDarknetPortNumber());
	}

	private RecentlyForwardedItem AddForwardedItem(long uid, long oid, PeerNode pn, PeerNode randomPeer) {
        RecentlyForwardedItem item = new RecentlyForwardedItem(uid, oid, pn, randomPeer);
        lock (recentlyForwardedIDs) {
        	recentlyForwardedIDs.JPut(uid, item);
			recentlyForwardedIDs.JPut(oid, item);
        }
        return item;
    }

    /**
     * Handle an unmatched FNPSwapReply
     * @return True if we recognized and forwarded this reply.
     */
    public virtual bool HandleSwapReply(Message m, PeerNode source) {
        long uid = m.GetLong(DMT.UID);
		RecentlyForwardedItem item = recentlyForwardedIDs.JGet(uid);
        if(item == null) {
            Logger.Error(this, "Unrecognized SwapReply: ID "+uid);
            return false;
        }
        if(item.requestSender == null) {
        	if(logMINOR) Logger.Minor(this, "SwapReply from "+source+" on chain originated locally "+uid);
            return false;
        }
        if(item.routedTo == null) {
            Logger.Error(this, "Got SwapReply on "+uid+" but routedTo is null!");
            return false;
        }
        if(source != item.routedTo) {
            Logger.Error(this, "Unmatched swapreply "+uid+" from wrong source: From "+source+
                    " should be "+item.routedTo+" to "+item.requestSender);
            return true;
        }
        item.lastMessageTime = Java.CurrentTimeMillis();
        // Returning to source - use incomingID
        byte[] hisHash = ((ShortBuffer)m.GetObject(DMT.HASH)).GetData();
        Message fwd = DMT.CreateFNPSwapReply(item.incomingID, hisHash);
        if(logMINOR) Logger.Minor(this, "Forwarding SwapReply "+uid+" from "+source+" to "+item.requestSender);
        try {
            item.requestSender.SendAsync(fwd, null, this);
        } catch (NotConnectedException e) {
        	if(logMINOR) Logger.Minor(this, "Lost connection forwarding SwapReply "+uid+" to "+item.requestSender);
        }
        return true;
    }

    /**
     * Handle an unmatched FNPSwapRejected
     * @return True if we recognized and forwarded this message.
     */
    public virtual bool HandleSwapRejected(Message m, PeerNode source) {
        long uid = m.GetLong(DMT.UID);
		RecentlyForwardedItem item = recentlyForwardedIDs.JGet(uid);
        if(item == null) return false;
        if(item.requestSender == null){
        	if(logMINOR) Logger.Minor(this, "Got a FNPSwapRejected without any requestSender set! we can't and won't claim it! UID="+uid);
        	return false;
        }
        if(item.routedTo == null) {
            Logger.Error(this, "Got SwapRejected on "+uid+" but routedTo is null!");
            return false;
        }
        if(source != item.routedTo) {
            Logger.Error(this, "Unmatched swapreply "+uid+" from wrong source: From "+source+
                    " should be "+item.routedTo+" to "+item.requestSender);
            return true;
        }
        RemoveRecentlyForwardedItem(item);
        item.lastMessageTime = Java.CurrentTimeMillis();
        if(logMINOR) Logger.Minor(this, "Forwarding SwapRejected "+uid+" from "+source+" to "+item.requestSender);
        m = m.CloneAndDropSubMessages();
        // Returning to source - use incomingID
        m.JSet(DMT.UID, item.incomingID);
        try {
            item.requestSender.SendAsync(m, null, this);
        } catch (NotConnectedException e) {
        	if(logMINOR) Logger.Minor(this, "Lost connection forwarding SwapRejected "+uid+" to "+item.requestSender);
        }
        return true;
    }

    /**
     * Handle an unmatched FNPSwapCommit
     * @return True if we recognized and forwarded this message.
     */
    public virtual bool HandleSwapCommit(Message m, PeerNode source) {
        long uid = m.GetLong(DMT.UID);
		RecentlyForwardedItem item = recentlyForwardedIDs.JGet(uid);
        if(item == null) return false;
        if(item.routedTo == null) return false;
        if(source != item.requestSender) {
            Logger.Error(this, "Unmatched swapreply "+uid+" from wrong source: From "+source+
                    " should be "+item.requestSender+" to "+item.routedTo);
            return true;
        }
        item.lastMessageTime = Java.CurrentTimeMillis();
        if(logMINOR) Logger.Minor(this, "Forwarding SwapCommit "+uid+ ',' +item.outgoingID+" from "+source+" to "+item.routedTo);
        m = m.CloneAndDropSubMessages();
        // Sending onwards - use outgoing ID
        m.JSet(DMT.UID, item.outgoingID);
        try {
            item.routedTo.SendAsync(m, new SendMessageOnErrorCallback(DMT.CreateFNPSwapRejected(item.incomingID), item.requestSender, this), this);
        } catch (NotConnectedException e) {
        	if(logMINOR) Logger.Minor(this, "Lost connection forwarding SwapCommit "+uid+" to "+item.routedTo);
        }
        SpyOnLocations(m, false);
        return true;
    }

	/**
     * Handle an unmatched FNPSwapComplete
     * @return True if we recognized and forwarded this message.
     */
    public virtual bool HandleSwapComplete(Message m, PeerNode source) {
        long uid = m.GetLong(DMT.UID);
        if(logMINOR) Logger.Minor(this, "handleSwapComplete("+uid+ ')');
        RecentlyForwardedItem item = recentlyForwardedIDs.JGet(uid);
        if(item == null) {
        	if(logMINOR) Logger.Minor(this, "Item not found: "+uid+": "+m);
            return false;
        }
        if(item.requestSender == null) {
        	if(logMINOR) Logger.Minor(this, "Not matched "+uid+": "+m);
            return false;
        }
        if(item.routedTo == null) {
            Logger.Error(this, "Got SwapComplete on "+uid+" but routedTo == null! (meaning we accepted it, presumably)");
            return false;
        }
        if(source != item.routedTo) {
            Logger.Error(this, "Unmatched swapreply "+uid+" from wrong source: From "+source+
                    " should be "+item.routedTo+" to "+item.requestSender);
            return true;
        }
        if(logMINOR) Logger.Minor(this, "Forwarding SwapComplete "+uid+" from "+source+" to "+item.requestSender);
        m = m.CloneAndDropSubMessages();
        // Returning to source - use incomingID
        m.JSet(DMT.UID, item.incomingID);
        try {
            item.requestSender.SendAsync(m, null, this);
        } catch (NotConnectedException e) {
            Logger.Normal(this, "Lost connection forwarding SwapComplete "+uid+" to "+item.requestSender);
        }
        item.lastMessageTime = Java.CurrentTimeMillis();
        RemoveRecentlyForwardedItem(item);
        SpyOnLocations(m, false);
        return true;
    }

    private void SpyOnLocations(Message m, bool ignoreIfOld) {
    	SpyOnLocations(m, ignoreIfOld, false, -1.0);
    }

    /** Spy on locations in somebody else's swap request. Greatly increases the
     * speed at which we can gather location data to estimate the network's size.
     * @param swappingWithMe True if this node is participating in the swap, false if it is
     * merely spying on somebody else's swap.
     */
    private void SpyOnLocations(Message m, bool ignoreIfOld, bool swappingWithMe, double myLoc) {

    	long[] uids = null;

    	Message uidsMessage = m.GetSubMessage(DMT.FNPSwapNodeUIDs);
    	if(uidsMessage != null) {
    		uids = Fields.BytesToLongs(((ShortBuffer) uidsMessage.GetObject(DMT.NODE_UIDS)).GetData());
    	}

        byte[] data = ((ShortBuffer)m.GetObject(DMT.DATA)).GetData();

        if(data.Length < 16 || data.Length % 8 != 0) {
        	Logger.Error(this, "Data invalid length in swap commit: "+data.Length, new Exception("error"));
        	return;
        }

        double[] locations = Fields.BytesToDoubles(data, 8, data.Length-8);

        double hisLoc = locations[0];
        if(!Location.IsValid(hisLoc)) {
        	Logger.Error(this, "Invalid hisLoc in swap commit: "+hisLoc, new Exception("error"));
        	return;
        }

        if(uids != null) {
        	RegisterKnownLocation(hisLoc, uids[0]);
        	if(swappingWithMe)
        		RegisterKnownLocation(myLoc, uids[0]);
        } else if (!ignoreIfOld)
        	RegisterKnownLocation(hisLoc);

        for(int i=1;i<locations.Length;i++) {
        	double loc = locations[i];
        	if(uids != null) {
        		RegisterKnownLocation(loc, uids[i-1]);
        		RegisterLink(uids[0], uids[i-1]);
        	} else if(!ignoreIfOld) {
        		RegisterKnownLocation(loc);
        		RegisterLocationLink(hisLoc, loc);
        	}
        }

	}

    public virtual void ClearOldSwapChains() {
        long now = Java.CurrentTimeMillis();
        lock (recentlyForwardedIDs) {
            RecentlyForwardedItem[] items = new RecentlyForwardedItem[recentlyForwardedIDs.Size()];
            if(items.Length < 1)
            	return;
            items = recentlyForwardedIDs.Values.ToArray();
            foreach (RecentlyForwardedItem item in items) {
                if(now - item.lastMessageTime > (TIMEOUT*2)) {
                    RemoveRecentlyForwardedItem(item);
                }
            }
        }
    }

    /**
     * We lost the connection to a node, or it was restarted.
     */
    public virtual void LostOrRestartedNode(PeerNode pn) {
        IList<RecentlyForwardedItem> v = new List<RecentlyForwardedItem>();
        lock (recentlyForwardedIDs) {
        	IEnumerable<KeyValuePair<long, RecentlyForwardedItem>> entrySet = recentlyForwardedIDs.ToList();
			foreach (KeyValuePair<long, RecentlyForwardedItem> entry in entrySet) {
				long l = entry.GetKey();
				RecentlyForwardedItem item = entry.GetValue();

                if(item == null) {
                	Logger.Error(this, "Key is "+l+" but no value on recentlyForwardedIDs - shouldn't be possible");
                	continue;
                }
                if(item.routedTo != pn) continue;
                if(item.successfullyForwarded) {
                    v.JAdd(item);
                }
            }

			// remove them
			foreach (RecentlyForwardedItem item in v)
				RemoveRecentlyForwardedItem(item);
        }
		int dumped=v.Size();
		if (dumped!=0 && logMINOR)
			Logger.Minor(this, "lostOrRestartedNode dumping "+dumped+" swap requests for "+pn.GetPeer());
        foreach (RecentlyForwardedItem item in v) {
            // Just reject it to avoid locking problems etc
            Message msg = DMT.CreateFNPSwapRejected(item.incomingID);
            if(logMINOR) Logger.Minor(this, "Rejecting in lostOrRestartedNode: "+item.incomingID+ " from "+item.requestSender);
            try {
                item.requestSender.SendAsync(msg, null, this);
            } catch (NotConnectedException e1) {
                Logger.Normal(this, "Both sender and receiver disconnected for "+item);
            }
        }
    }

    private void RemoveRecentlyForwardedItem(RecentlyForwardedItem item) {
    	if(logMINOR) Logger.Minor(this, "Removing: "+item);
        if(item == null) {
            Logger.Error(this, "removeRecentlyForwardedItem(null)", new Exception("error"));
        }
        lock (recentlyForwardedIDs) {
        	recentlyForwardedIDs.JRemove(item.incomingID);
			recentlyForwardedIDs.JRemove(item.outgoingID);
        }
    }

    private static readonly long MAX_AGE = ((long)(7) * 86400000);

    private readonly TimeSortedHashtable<double> knownLocs = new TimeSortedHashtable<double>();

    internal virtual void RegisterLocationLink(double d, double t) {
    	if(logMINOR) Logger.Minor(this, "Known Link: "+d+ ' ' +t);
    }

    internal virtual void RegisterKnownLocation(double d, long uid) {
    	if(logMINOR) Logger.Minor(this, "LOCATION: "+d+" UID: "+uid);
    	RegisterKnownLocation(d);
    }

    internal virtual void RegisterKnownLocation(double d) {
    	if(logMINOR) Logger.Minor(this, "Known Location: "+d);
        long now = Java.CurrentTimeMillis();

        lock (knownLocs) {
        	Logger.Minor(this, "Adding location "+d+" knownLocs size "+knownLocs.Size());
        	knownLocs.Push(d, now);
        	Logger.Minor(this, "Added location "+d+" knownLocs size "+knownLocs.Size());
        	knownLocs.RemoveBefore(now - MAX_AGE);
        	Logger.Minor(this, "Added and pruned location "+d+" knownLocs size "+knownLocs.Size());
        }
		if(logMINOR) Logger.Minor(this, "Estimated net size(session): "+knownLocs.Size());
    }

    internal virtual void RegisterLink(long uid1, long uid2) {
    	if(logMINOR) Logger.Minor(this, "UID LINK: "+uid1+" , "+uid2);
    }

    //Return the estimated network size based on locations seen after timestamp or for the whole session if -1
    public virtual int GetNetworkSizeEstimate(long timestamp) {
   		return knownLocs.CountValuesAfter(timestamp);
	}

    /**
     * Method called by Node.getKnownLocations(long timestamp)
     *
     * @return an array containing two cells : Locations and their last seen time for a given timestamp.
     */
    public virtual object[] GetKnownLocations(long timestamp) {
    	lock (knownLocs) {
    		return knownLocs.PairsAfter(timestamp, new Double[knownLocs.Size()]);
    	}
	}

	public static void SetClockForTesting(Clock clock) {
        systemClockUTC = clock;
  }

	public static Clock GetClockForTesting() {
        return systemClockUTC;
  }

	public static double[] ExtractLocs(PeerNode[] peers, bool indicateBackoff) {
		double[] locs = new double[peers.Length];
		for(int i=0;i<peers.Length;i++) {
			locs[i] = peers[i].GetLocation();
			if(indicateBackoff) {
				if(peers[i].IsRoutingBackedOffEither())
					locs[i] += 1;
				else
					locs[i] = -1 - locs[i];
			}
		}
		return locs;
	}

	public static long[] ExtractUIDs(PeerNode[] peers) {
		long[] uids = new long[peers.Length];
		for(int i=0;i<peers.Length;i++)
			uids[i] = peers[i].swapIdentifier;
		return uids;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double GetLocChangeSession() {
		return locChangeSession;
	}

	public virtual int GetAverageSwapTime() {
		return (int) averageSwapTime.CurrentValue();
	}

	public virtual void ReceivedBytes(int x) {
		node.GetNodeStats().SwappingReceivedBytes(x);
	}

	public virtual void SentBytes(int x) {
		node.GetNodeStats().SwappingSentBytes(x);
	}

	public virtual void SentPayload(int x) {
		Logger.Error(this, "LocationManager sentPayload()?", new Exception("debug"));
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal LocationManager outer;

		internal Runnable_Anon1(LocationManager outer) : base() { this.outer = outer; }


			public virtual void Run() {
				try {
					outer.ClearOldSwapChains();
					outer.RemoveTooOldQueuedItems();
				} finally {
					outer.node.GetTicker().QueueTimedJob(this, ((long)(10) * 1000));
				}
			}

		
	}

	public partial class Runnable_Anon2 : IRunnable {
	internal LocationManager outer;

		internal Runnable_Anon2(LocationManager outer) : base() { this.outer = outer; }


            public virtual void Run() {
                LocalDateTime now = LocalDateTime.Now(systemClockUTC);
                long millisUntilNextRequestTomorrow = outer.GetNextPitchBlackMitigationDelayMillisecondsTomorrow(now);
                outer.node.GetTicker().QueueTimedJob(this, millisUntilNextRequestTomorrow);
                if (outer.SwappingDisabled()) {
                    return;
                }
                string isoDateStringToday = DateTimeFormatter.ISO_DATE
                    .Format(now);
                string isoDateStringYesterday = DateTimeFormatter.ISO_DATE
                    .Format(now.MinusDays(1));
                FileInfo[] previousInsertFromToday = outer.node.UserDir().Dir()
                    .ListFiles((file, name) => name.JStartsWith(outer.GetPitchBlackPrefix(
                        isoDateStringToday)));
                IHighLevelSimpleClient highLevelSimpleClient = outer.node.GetClientCore().MakeClient(
                    RequestStarter.INTERACTIVE_PRIORITY_CLASS,
                    true,
                    false);

                if (previousInsertFromToday != null
                    && previousInsertFromToday.Length == 0) {
                    byte[] randomContentForKSK = new byte[20];
                    outer.node.GetSecureRandom().NextBytes(randomContentForKSK);
                    string randomPart = Base64.Encode(randomContentForKSK);
                    string nameForInsert = outer.GetPitchBlackPrefix(isoDateStringToday + "-" + randomPart);
                    outer.TryToInsertPitchBlackCheck(highLevelSimpleClient, nameForInsert);
                }

                FileInfo[] foilPitchBlackStatusFiles = outer.node.UserDir().Dir()
                    .ListFiles((file, name) => name.JStartsWith(outer.GetPitchBlackPrefix("")));
                if (foilPitchBlackStatusFiles != null) {
                    FileInfo[] successfulInsertFromYesterday = JavaArrays.Stream(foilPitchBlackStatusFiles)
                        .Filter(file => file.GetName().JContains(isoDateStringYesterday))
                        .ToArray();
                    foreach (FileInfo f in successfulInsertFromYesterday) {
                        outer.TryToRequestPitchBlackCheckFromYesterday(
                            highLevelSimpleClient,
                            successfulInsertFromYesterday[0]
                        );
                        // cleanup file, regardless of success
                        if (!f.JDelete()) {
                            f.DeleteOnExit();
                        }
                    }
                    // delete files from more than one day ago
                    FileInfo[] leftoverFiles = JavaArrays.Stream(foilPitchBlackStatusFiles)
                        .Filter(file => !file.GetName().JContains(isoDateStringToday))
                        .ToArray();
                    foreach (FileInfo f in leftoverFiles) {
                        if (!f.JDelete()) {
                            f.DeleteOnExit();
                        }
                    }
                }
            }
        
	}

	public partial class Runnable_Anon3 : IRunnable {
	internal LocationManager outer;

		internal bool fromDupLocation;
		internal bool randomReset;
		internal Runnable_Anon3(LocationManager outer, bool fromDupLocation, bool randomReset) : base() { this.outer = outer; this.fromDupLocation = fromDupLocation; this.randomReset = randomReset; }


			public virtual void Run() {
				FileInfo locationLog = outer.node.NodeDir().File("location.log.txt");
				if(locationLog.JExists() && locationLog.Length > 1024*1024*10)
					locationLog.JDelete();
				Stream os = null;
				try {
					os = JavaIO.OpenWrite(locationLog, true);
					TextWriter bw = JavaIO.Buffered(JavaCharsets.NewWriter(os, Encoding.Latin1));
					JavaDateFormat df = JavaDateFormat.DefaultDateTimeInstance();
					df.TimeZone = TimeZoneInfo.Utc;
					bw.Write(""+df.Format(new JavaDate())+" : "+outer.GetLocation()+(randomReset ? " (random reset"+(fromDupLocation?" from duplicated location" : "")+")" : "")+'\n');
					bw.Close();
					os = null;
				} catch (IOException e) {
					Logger.Error(this, "Unable to write changed location to "+locationLog+" : "+e, e);
				} finally {
					Closer.Close(os);
				}
			}

        
	}
}
