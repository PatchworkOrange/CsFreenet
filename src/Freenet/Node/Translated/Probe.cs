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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node.Probe;

/**
 * Handles starting, routing, and responding to Metropolis-Hastings corrected probes.
 *
 * Possible future additions to these probes' results include:
 * <ul>
 * <li>Starting a regular request for a key.</li>
 * <li>Success rates for remote requests by HTL; perhaps over some larger amount of time than the past hour.</li>
 * </ul>
 *
 * @see freenet.node.probe Explanation of Metropolis-Hastings correction
 */
public partial class Probe : IByteCounter {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(Probe));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(Probe));
	private static volatile bool logWARNING;

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	private const string SOURCE_DISCONNECT = "Previous step in probe chain no longer connected.";

	/**
	 * Maximum hopsToLive value to clamp requests to.
	 */
	public const byte MAX_HTL = 70;

	/**
	 * Maximum number of forwarding attempts to make before failing with DISCONNECTED.
	 */
	public const int MAX_SEND_ATTEMPTS = 50;

	/**
	 * Probability of HTL decrement at HTL = 1.
	 */
	public static readonly float DECREMENT_PROBABILITY = 0.2f;

	/**
	 * In ms, per HTL above HTL = 1.
	 */
	public static readonly long TIMEOUT_PER_HTL = ((long)(3) * 1000);

	/**
	 * In ms, to account for probabilistic decrement at HTL = 1.
	 */
	public static readonly long TIMEOUT_HTL1 = (long) (TIMEOUT_PER_HTL / DECREMENT_PROBABILITY);

	/**
	 * To make the timing less obvious when a node responds with a local result instead of forwarding at
	 * HTL = 1, delay for a number of milliseconds, specifically an exponential distribution with this constant as
	 * its mean.
	 */
	public static readonly long WAIT_BASE = ((long)(1) * 1000);

	/**
	 * Maximum number of milliseconds to wait before sending a response.
	 */
	public static readonly long WAIT_MAX = ((long)(2) * 1000);

	/**
	 * Maximum number of probes accepted from a single peer in the past minute.
	 */
	public readonly int COUNTER_MAX_PEER = 10;

	/**
	 * Maximum number of probes started locally in the past minute. This is the maximum conceivable value; the
	 * probes should be used with a number of requests per minute closer to the per-peer limit times the minimum
	 * expected number of peers. Around this value, and certainly above it, remote OVERLOADs may start coming
	 * in, which are not useful. The Metropolis-Hastings correction makes behavior potentially inconsistent, so
	 * keeping an eye on remote OVERLOADs is wise.
	 */
	public readonly int COUNTER_MAX_LOCAL;

	/**
	 * Number of accepted probes in the last minute, keyed by peer.
	 */
	private readonly IDictionary<PeerNode, Counter> accepted;

	private readonly Freenet.Node.Node node;

	private JavaTimer timer;

	//Whether to respond to different types of probe requests.
	private volatile bool respondBandwidth;
	private volatile bool respondBuild;
	private volatile bool respondIdentifier;
	private volatile bool respondLinkLengths;
	private volatile bool respondLocation;
	private volatile bool respondStoreSize;
	private volatile bool respondUptime;
	private volatile bool respondRejectStats;
	private volatile bool respondOverallBulkOutputCapacityUsage;

	private long probeIdentifier;

	/**
	 * Applies multiplicative Gaussian noise of mean 1.0 and the specified sigma to the input value.
	 * @param input Value to apply noise to.
	 * @param sigma Proportion change at one standard deviation.
	 * @return Value +/- Gaussian percentage.
	 */
	private double RandomNoise(double input, double sigma) {
		return node.GetNodeStats().RandomNoise(input, sigma);
	}

	private double RandomLocationNoise(double input, double sigma) {
		// additive shift, because node locations are all equal
		double randomShift = (node.GetRandom().NextDouble() - 0.5) * sigma;
		double location = input + randomShift;
		// address edge cases
		if (location < 0.0) {
			return location + 1.0;
		}
		if (location >= 1.0) {
			return location - 1.0;
		}
		return location;
	}

	/**
	 * Counts as probe request transfer.
	 * @param bytes Bytes received.
	 */
	public virtual void SentBytes(int bytes) {
		node.GetNodeStats().probeRequestCtr.SentBytes(bytes);
	}

	/**
	 * Counts as probe request transfer.
	 * @param bytes Bytes received.
	 */
	public virtual void ReceivedBytes(int bytes) {
		node.GetNodeStats().probeRequestCtr.ReceivedBytes(bytes);
	}

	/**
	 * No payload in probes.
	 * @param bytes Ignored.
	 */
	public virtual void SentPayload(int bytes) {}

	public Probe(Freenet.Node.Node node) { this.COUNTER_MAX_LOCAL = COUNTER_MAX_PEER * OpennetManager.MAX_PEERS_FOR_SCALING;
		this.node = node;
		this.accepted = JavaCollections.SynchronizedMap(new JavaHashMap<PeerNode, Counter>());
		this.timer = new JavaTimer(true);

		int sortOrder = 0;
		SubConfig nodeConfig = node.GetConfig().JGet("node");

		nodeConfig.Register("probeBandwidth", true, sortOrder++, true, true, "Node.probeBandwidthShort",
			"Node.probeBandwidthLong", new BooleanCallback_Anon1(this));
		respondBandwidth = nodeConfig.GetBoolean("probeBandwidth");
		nodeConfig.Register("probeBuild", true, sortOrder++, true, true, "Node.probeBuildShort",
			"Node.probeBuildLong", new BooleanCallback_Anon2(this));
		respondBuild = nodeConfig.GetBoolean("probeBuild");
		nodeConfig.Register("probeIdentifier", true, sortOrder++, true, true,
			"Node.probeRespondIdentifierShort", "Node.probeRespondIdentifierLong", new BooleanCallback_Anon3(this));
		respondIdentifier = nodeConfig.GetBoolean("probeIdentifier");
		nodeConfig.Register("probeLinkLengths", true, sortOrder++, true, true, "Node.probeLinkLengthsShort",
			"Node.probeLinkLengthsLong", new BooleanCallback_Anon4(this));
		respondLinkLengths = nodeConfig.GetBoolean("probeLinkLengths");
		nodeConfig.Register("probeLocation", true, sortOrder++, true, true, "Node.probeLocationShort",
			"Node.probeLocationLong", new BooleanCallback_Anon5(this));
		respondLocation = nodeConfig.GetBoolean("probeLocation");
		nodeConfig.Register("probeStoreSize", true, sortOrder++, true, true, "Node.probeStoreSizeShort",
			"Node.probeStoreSizeLong", new BooleanCallback_Anon6(this));
		respondStoreSize = nodeConfig.GetBoolean("probeStoreSize");
		nodeConfig.Register("probeUptime", true, sortOrder++, true, true, "Node.probeUptimeShort",
			"Node.probeUptimeLong", new BooleanCallback_Anon7(this));
		respondUptime = nodeConfig.GetBoolean("probeUptime");
		nodeConfig.Register("probeRejectStats", true, sortOrder++, true, true, "Node.probeRejectStatsShort",
				"Node.probeRejectStatsLong", new BooleanCallback_Anon8(this));
			respondRejectStats = nodeConfig.GetBoolean("probeRejectStats");
			
		nodeConfig.Register("probeOverallBulkOutputCapacityUsage", true, sortOrder++, true, true, "Node.respondOverallBulkOutputCapacityUsage",
				"Node.respondOverallBulkOutputCapacityUsageLong", new BooleanCallback_Anon9(this));
		respondOverallBulkOutputCapacityUsage = nodeConfig.GetBoolean("probeOverallBulkOutputCapacityUsage");

		nodeConfig.Register("identifier", -1, sortOrder++, true, true, "Node.probeIdentifierShort",
			"Node.probeIdentifierLong", new LongCallback_Anon1(this, node), false);
		probeIdentifier = nodeConfig.GetLong("identifier");

		/*
		 * set() is not used when setting up an option with its default value, so do so manually to avoid using
		 * an identifier of -1.
		 */
		try {
			if(probeIdentifier == -1) {
				nodeConfig.GetOption("identifier").SetValue("-1");
				//TODO: Store config here as it has changed?
				node.GetConfig().Store();
			}
		} catch (InvalidConfigValueException e) {
			Logger.Error(typeof(Probe), "node.identifier set() unexpectedly threw.", e);
		} catch (NodeNeedRestartException e) {
			Logger.Error(typeof(Probe), "node.identifier set() unexpectedly threw.", e);
		}
	}

	/**
	 * Sends an outgoing probe request.
	 * @param htl htl for this outgoing probe: should be [1, MAX_HTL]
	 * @param listener will be called with results.
	 * @see Listener
	 */
	public virtual void Start(byte htl, long uid, Freenet.Node.Probe.ProbeType type, IListener listener) {
		Request(DMT.CreateProbeRequest(htl, uid, type), null, listener);
	}

	/**
	 * Processes an incoming probe request; relays results back to source.
	 * If the probe has a positive HTL, routes with MH correction and probabilistically decrements HTL.
	 * If the probe comes to have an HTL of zero: (an incoming HTL of less than one is discarded.)
	 * Returns (as node settings allow) exactly one of:
	 * <ul>
	 *         <li>unique identifier and integer 7-day uptime percentage</li>
	 *         <li>uptime: 48-hour percentage or 7-day percentage</li>
	 *         <li>output bandwidth</li>
	 *         <li>store size</li>
	 *         <li>link lengths</li>
	 *         <li>location</li>
	 *         <li>build number</li>
	 * </ul>
	 *
	 * @param message probe request, containing HTL
	 */
	public virtual void Request(Message message, PeerNode source) {
		Request(message, source, new ResultRelay(this, source, message.GetLong(DMT.UID)));
	}

	/**
	 * Processes a probe request, calling the listener with any results.
	 * @param source node from which the probe request was received. If null, it is considered to have been sent
	 * by the local node.
	 * @param listener listener for probe response.
	 */
	private void Request(Message message, PeerNode source, IListener listener) {
		long uid = message.GetLong(DMT.UID);
		byte typeCode = message.GetByte(DMT.TYPE);
		Freenet.Node.Probe.ProbeType type;
		if (Freenet.Node.Probe.ProbeType.IsValid(typeCode)) {
			type = Freenet.Node.Probe.ProbeType.ValueOf(typeCode);
			if (logDEBUG) Logger.Debug(typeof(Probe), "Probe type is " + type.Name() + ".");
		} else {
			if (logMINOR) Logger.Minor(typeof(Probe), "Invalid probe type " + typeCode + ".");
			listener.OnError(Freenet.Node.Probe.ProbeError.UNRECOGNIZED_TYPE, typeCode, true);
			return;
		}
		byte htl = message.GetByte(DMT.HTL);
		if (htl < 1) {
			if (logWARNING) {
				Logger.Warning(typeof(Probe), "Received out-of-bounds HTL of " + htl + " from " +
				    source.GetIdentityString() + " (" + source.UserToString() + "); discarding.");
			}
			return;
		} else if (htl > MAX_HTL) {
			if (logMINOR) {
				Logger.Minor(typeof(Probe), "Received out-of-bounds HTL of " + htl + " from " +
				    source.GetIdentityString() + " (" + source.UserToString() + "); interpreting as " +
				    MAX_HTL + ".");
			}
			htl = MAX_HTL;
		}
		bool availableSlot = true;
		TimerTask task = null;
		//Allocate one of this peer's probe request slots for 60 seconds; send an overload if none are available.
		lock (accepted) {
			//If no counter exists for the current source, add one.
			if (!accepted.ContainsKey(source)) {
				// Null source is started locally.
				accepted.JPut(source, new Counter(source == null ? COUNTER_MAX_LOCAL : COUNTER_MAX_PEER));
			}
			Counter counter = accepted.JGet(source);
			if (counter.Value() == counter.maxAccepted) {
				//Set a flag instead of sending inside the lock.
				availableSlot = false;
			} else {
				//There's a free slot; increment the counter.
				counter.Increment();
				task = new TimerTask_Anon1(this, counter, source);
			}
		}
		if (!availableSlot) {
			//Send an overload error back to the source.
			if (logDEBUG) Logger.Debug(typeof(Probe), "Already accepted maximum number of probes; rejecting incoming.");
			listener.OnError(Freenet.Node.Probe.ProbeError.OVERLOAD, null, true);
			return;
		}
		//One-minute window on acceptance; free up this probe slot in 60 seconds.
		timer.Schedule(task, ((long)(1) * 60000));

		/*
		 * Route to a peer, using Metropolis-Hastings correction and ignoring backoff to get a more uniform
		 * endpoint distribution. HTL is decremented before routing so that it's possible to respond locally without
		 * attempting to route first. Send a local response if HTL is zero now or becomes zero while trying to route.
		 * During routing HTL decrements if a candidate is rejected by the Metropolis-Hastings correction.
		 */
		htl = ProbabilisticDecrement(htl);
		if (htl == 0 || !Route(type, uid, htl, listener)) {
			long wait = WAIT_MAX;
			while (wait >= WAIT_MAX) {
				wait = GetRandomizedWaitStepTime();
			}
			timer.Schedule(new TimerTask_Anon2(this, listener, type), wait);
		}
	}

	private long GetRandomizedWaitStepTime() {
		return (long) (-Math.Log(node.GetRandom().NextDouble() + 0.0000001) * WAIT_BASE / Math.E);
	}

	/**
	 * Attempts to route the message to a peer. If the maximum number of send attempts is exceeded, fails with the
	 * error CANNOT_FORWARD.
	 * @return True if no further action needed; false if HTL decremented to zero and a local response is needed.
	 */
	private bool Route(Freenet.Node.Probe.ProbeType type, long uid, byte htl, IListener listener) {
		//Recreate the request so that any sub-messages or unintended fields are not forwarded.
		Message message = DMT.CreateProbeRequest(htl, uid, type);
		PeerNode[] peers;
		//Degree of the local node.
		int degree;
		PeerNode candidate;
		/*
		 * Attempt to forward until success or until reaching the send attempt limit.
		 */
		for (int sendAttempts = 0; sendAttempts < MAX_SEND_ATTEMPTS; sendAttempts++) {
			peers = node.GetConnectedPeers();
			degree = peers.Length;
			//Can't handle a probe request if not connected to peers.
			if (degree == 0 ) {
				if (logMINOR) {
					Logger.Minor(typeof(Probe), "Aborting probe request: no connections.");
				}

				/*
				 * If this is a locally-started request, not a relayed one, give an error.
				 * Otherwise, in this case there's nowhere to send the error.
				 */
				listener.OnError(Freenet.Node.Probe.ProbeError.DISCONNECTED, null, true);
				return true;
			}

			candidate = peers[node.GetRandom().NextInt(degree)];

			if (candidate.IsConnected()) {
				//acceptProbability is the MH correction.
				float acceptProbability;
				int candidateDegree = candidate.GetDegree();
				/* Candidate's degree is unknown; fall back to random walk by accepting this candidate
				 * regardless of its degree.
				 */
				if (candidateDegree == 0) acceptProbability = 1.0f;
				else acceptProbability = (float)degree / candidateDegree;

				if (logDEBUG) Logger.Debug(typeof(Probe), "acceptProbability is " + acceptProbability);
				if (node.GetRandom().NextFloat() < acceptProbability) {
					if (logDEBUG) Logger.Debug(typeof(Probe), "Accepted candidate.");
					//Filter for response to this probe with requested result type.
					MessageFilter filter = CreateResponseFilter(type, candidate, uid, htl);
					message.JSet(DMT.HTL, htl);
					try {
						node.GetUSM().AddAsyncFilter(filter, new ResultListener(this, listener), this);
						if (logDEBUG) Logger.Debug(typeof(Probe), "Sending.");
						candidate.SendAsync(message, null, this);
						return true;
					} catch (NotConnectedException e) {
						if (logMINOR) Logger.Minor(typeof(Probe), "Peer became disconnected between check and send attempt.", e);
						// Peer no longer connected - sending was not successful. Try again.
					} catch (DisconnectedException e) {
						if (logMINOR) Logger.Minor(typeof(Probe), "Peer became disconnected while attempting to add filter.", e);
						// Peer no longer connected - cannot send. Try again.
					}
				} else {
					/*
					 * Metropolis-Hastings correction rejected - decrement HTL so that it can run out depending on
					 * relative degrees.
					 */
					htl = ProbabilisticDecrement(htl);

					if (htl == 0) return false;
				}
			} else {
				if (logMINOR) Logger.Minor(typeof(Probe), "Peer in connectedPeers was not connected.", new Exception());
			}
		}

		// Send attempt limit reached.
		if (logWARNING) {
			Logger.Warning(typeof(Probe), "Aborting probe request: send attempt limit reached.");
		}

		listener.OnError(Freenet.Node.Probe.ProbeError.CANNOT_FORWARD, null, true);
		return true;
	}

	/**
	 * Set the timer used to relay. Protected for testing.
     *
	 * @param timer - the replacement timer to use for scheduling responses and routing
	 */
	protected internal virtual void SetTimer(JavaTimer timer) {
		this.timer = timer;
	}

	/**
	 * @param type probe result type requested.
	 * @param candidate node to filter for response from.
	 * @param uid probe request uid, also to be used in any result.
	 * @param htl current probe HTL; used to calculate timeout.
	 * @return filter for the requested result type, probe error, and probe refusal.
	 */
	private static MessageFilter CreateResponseFilter(Freenet.Node.Probe.ProbeType type, PeerNode candidate, long uid, byte htl) {
		long timeout = (htl - 1) * TIMEOUT_PER_HTL + TIMEOUT_HTL1;
		MessageFilter filter = CreateFilter(candidate, uid, timeout);

		switch (type) {
			case var _ when type == Freenet.Node.Probe.ProbeType.BANDWIDTH: filter.SetType(DMT.ProbeBandwidth); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.BUILD: filter.SetType(DMT.ProbeBuild); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.IDENTIFIER: filter.SetType(DMT.ProbeIdentifier); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.LINK_LENGTHS: filter.SetType(DMT.ProbeLinkLengths); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.LOCATION: filter.SetType(DMT.ProbeLocation); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.STORE_SIZE: filter.SetType(DMT.ProbeStoreSize); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.UPTIME_48H:
			case var _ when type == Freenet.Node.Probe.ProbeType.UPTIME_7D: filter.SetType(DMT.ProbeUptime); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.REJECT_STATS: filter.SetType(DMT.ProbeRejectStats); break;
			case var _ when type == Freenet.Node.Probe.ProbeType.OVERALL_BULK_OUTPUT_CAPACITY_USAGE: filter.SetType(DMT.ProbeOverallBulkOutputCapacityUsage); break;
			default: throw new NotSupportedException("Missing filter for " + type.Name());
		}

		//Refusal or an error should also be listened for so it can be relayed.
		filter.Or(CreateFilter(candidate, uid, timeout).SetType(DMT.ProbeRefused)
		      .Or(CreateFilter(candidate, uid, timeout).SetType(DMT.ProbeError)));

		return filter;
	}

	private static MessageFilter CreateFilter(PeerNode source, long uid, long timeout) {
		return MessageFilter.Create().SetSource(source).SetField(DMT.UID, uid).SetTimeout(timeout);
	}

	/**
	 * Depending on node settings, sends a message to source containing either a refusal or the requested result.
	 */
	private void Respond(Freenet.Node.Probe.ProbeType type, IListener listener) {

		if (!RespondTo(type)) {
			listener.OnRefused();
			return;
		}

		/*
		 * This adds noise to the results to make information less identifiable. The goal is making it difficult
		 * to determine which value a node actually has; that any given value could mean a small range of common
		 * values. Different result types have different sigma values such that one sigma contains multiple
		 * reasonable values.
		 */
		switch (type) {
		case var _ when type == Freenet.Node.Probe.ProbeType.BANDWIDTH:
			/*
			 * 5% noise:
			 * Reasonable output bandwidth limit is 20 KiB and people are likely to set limits in increments
			 * of 1 KiB. 1 KiB / 20 KiB = 0.05 sigma.
			 * 1,024 (2^10) bytes per KiB.
			 */
			listener.OnOutputBandwidth((float)RandomNoise((double)node.GetOutputBandwidthLimit()/(1 << 10), 0.05));
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.BUILD:
			listener.OnBuild(node.GetNodeUpdater().GetMainVersion());
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.IDENTIFIER:
			/*
			 * 5% noise:
			 * Reasonable uptime percentage is at least ~40 hours a week, or ~20%. This uptime is
			 * quantized so only something above a full percentage point (0.01 * 168 hours = 1.68 hours) of
			 * change will be guaranteed (from a percentage with a decimal component close to zero) to be
			 * reflected. 1% / 20% = 0.05 sigma.
			 *
			 * 7-day uptime with random noise, then quantized. Quantization is to make it very, very
			 * difficult to get useful information out of any given result because it is included with an
			 * identifier,
			 */
			long percent = JavaMath.Round(RandomNoise(100*node.GetUptimeEstimator().GetUptimeWeek(), 0.05));
			//Clamp to byte.
			if (percent > sbyte.MaxValue) percent = sbyte.MaxValue;
			else if (percent < sbyte.MinValue) percent = sbyte.MinValue;
			listener.OnIdentifier(probeIdentifier, (byte)percent);
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.LINK_LENGTHS:
			PeerNode[] peers = node.GetConnectedPeers();
			float[] linkLengths = new float[peers.Length];
			int i = 0;
			/*
			 * 1% noise:
			 * Link lengths are in the range [0.0, 0.5], and any change is enough to make the
			 * match not exact between locations. Taking as an example a link length of 0.2. and with the
			 * assumption that a change of 0.002 is enough to make it still useful for statistics but not
			 * useful for identification, 0.002 change / 0.2 link length = 0.01 sigma.
			 */
			double myLoc = node.GetLocation();
			foreach (PeerNode peer in peers) {
				double peerLoc = peer.GetLocation();
				if (Location.IsValid(peerLoc)) {
					linkLengths[i++] = (float)RandomNoise(Location.Distance(myLoc, peerLoc), 0.01);
				}
			}
			linkLengths = JavaArrays.CopyOf(linkLengths, i);
			JavaArrays.Sort(linkLengths);
			listener.OnLinkLengths(linkLengths);
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.LOCATION:
			/*
			 * Noise that stays within 50% of the peers short distance connections: shift the location
			 * by a value drawn from a linear distribution between -0.0025 and +0.0025 (long_distance/2).
			 */
			listener.OnLocation((float)RandomLocationNoise(node.GetLocation(), OpennetManager.LONG_DISTANCE / 2));
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.STORE_SIZE:
			/*
			 * 5% noise:
			 * Reasonable datastore size is 20 GiB, and size is likely set in, at most, increments of 1 GiB.
			 * 1 GiB / 20 GiB = 0.05 sigma.
			 * 1,073,741,824 bytes (2^30) per GiB.
			 */
			listener.OnStoreSize((float)RandomNoise((double)node.GetStoreSize()/(1 << 30), 0.05));
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.UPTIME_48H:
			/*
			 * 8% noise:
			 * Continuing with the assumption that reasonable weekly uptime is around 40 hours, this allows
			 * for 6 hours per day, 12 hours per 48 hours, or 25%. A half-hour seems a sufficient amount of
			 * ambiguity, so 0.5 hours / 48 hours ~= 1%, and 1% / 25% = 0.04 sigma.
			 */
			listener.OnUptime((float)RandomNoise(100*node.GetUptimeEstimator().GetUptime(), 0.04));
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.UPTIME_7D:
			/*
			 * 2.4% noise:
			 * As a 168-hour uptime covers a longer period 1 hour of ambiguity seems sufficient.
			 * 1 hour / 168 hours ~= 0.6%, and 0.6% / 20% = 0.03 sigma.
			 */
			listener.OnUptime((float)RandomNoise(100*node.GetUptimeEstimator().GetUptimeWeek(), 0.03));
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.REJECT_STATS:
			byte[] stats = node.GetNodeStats().GetNoisyRejectStats();
			listener.OnRejectStats(stats);
			break;
		case var _ when type == Freenet.Node.Probe.ProbeType.OVERALL_BULK_OUTPUT_CAPACITY_USAGE:
			byte bandwidthClass = 
				DMT.BandwidthClassForCapacityUsage(node.GetOutputBandwidthLimit());
			listener.OnOverallBulkOutputCapacity(bandwidthClass, 
					(float)RandomNoise(node.GetNodeStats().GetBandwidthLiabilityUsage(), 0.1));
			break;
		default:
			throw new NotSupportedException("Missing response for " + type.Name());
		}
	}

	private bool RespondTo(Freenet.Node.Probe.ProbeType type) {
		switch (type){
		case var _ when type == Freenet.Node.Probe.ProbeType.BANDWIDTH: return respondBandwidth;
		case var _ when type == Freenet.Node.Probe.ProbeType.BUILD: return respondBuild;
		case var _ when type == Freenet.Node.Probe.ProbeType.IDENTIFIER: return respondIdentifier;
		case var _ when type == Freenet.Node.Probe.ProbeType.LINK_LENGTHS: return respondLinkLengths;
		case var _ when type == Freenet.Node.Probe.ProbeType.LOCATION: return respondLocation;
		case var _ when type == Freenet.Node.Probe.ProbeType.STORE_SIZE: return respondStoreSize;
		case var _ when type == Freenet.Node.Probe.ProbeType.UPTIME_48H:
		case var _ when type == Freenet.Node.Probe.ProbeType.UPTIME_7D: return respondUptime;
		case var _ when type == Freenet.Node.Probe.ProbeType.REJECT_STATS: return respondRejectStats;
		case var _ when type == Freenet.Node.Probe.ProbeType.OVERALL_BULK_OUTPUT_CAPACITY_USAGE: return respondOverallBulkOutputCapacityUsage;
		default: throw new NotSupportedException("Missing permissions check for " + type.Name());
		}
	}

	/**
	 * Decrements 20% of the time at HTL 1; otherwise always. This is to protect the responding node, whereas the
	 * anonymity of the node which initiated the request is not a concern.
	 * @param htl current HTL
	 * @return new HTL
	 */
	private byte ProbabilisticDecrement(byte htl) {
		; // assert htl > 0
		if (htl == 1) {
			if (node.GetRandom().NextFloat() < DECREMENT_PROBABILITY) return 0;
			return 1;
		}
		return (byte)(htl - 1);
	}

	/**
	 * Filter listener which determines the type of result and calls the appropriate probe listener method.
	 */
	public partial class ResultListener : IAsyncMessageFilterCallback {
	internal Probe outer;


		internal readonly IListener listener;

		/**
		 * @param listener to call appropriate methods for events such as matched messages or timeout.
		 */
		public ResultListener(Probe outer, IListener listener) { this.outer = outer;
			this.listener = listener;
		}

		public virtual void OnDisconnect(IPeerContext context) {
			if (logDEBUG) Logger.Debug(typeof(Probe), "Next node in chain disconnected.");
			listener.OnError(Freenet.Node.Probe.ProbeError.DISCONNECTED, null, true);
		}

		/**
		 * Parses provided message and calls appropriate Probe.Listener method for the type of result.
		 * @param message Probe result.
		 */
		public virtual void OnMatched(Message message) {
			if(logDEBUG) Logger.Debug(typeof(Probe), "Matched " + message.GetSpec().GetName());
			if (message.GetSpec().JEquals(DMT.ProbeBandwidth)) {
				listener.OnOutputBandwidth(message.GetFloat(DMT.OUTPUT_BANDWIDTH_UPPER_LIMIT));
			} else if (message.GetSpec().JEquals(DMT.ProbeBuild)) {
				listener.OnBuild(message.GetInt(DMT.BUILD));
			} else if (message.GetSpec().JEquals(DMT.ProbeIdentifier)) {
				listener.OnIdentifier(message.GetLong(DMT.PROBE_IDENTIFIER), message.GetByte(DMT.UPTIME_PERCENT));
			} else if (message.GetSpec().JEquals(DMT.ProbeLinkLengths)) {
				listener.OnLinkLengths(message.GetFloatArray(DMT.LINK_LENGTHS));
			} else if (message.GetSpec().JEquals(DMT.ProbeLocation)) {
				listener.OnLocation(message.GetFloat(DMT.LOCATION));
			} else if (message.GetSpec().JEquals(DMT.ProbeStoreSize)) {
				listener.OnStoreSize(message.GetFloat(DMT.STORE_SIZE));
			} else if (message.GetSpec().JEquals(DMT.ProbeUptime)) {
				listener.OnUptime(message.GetFloat(DMT.UPTIME_PERCENT));
			} else if (message.GetSpec().JEquals(DMT.ProbeRejectStats)) {
				listener.OnRejectStats(message.GetShortBufferBytes(DMT.REJECT_STATS));
			} else if (message.GetSpec().JEquals(DMT.ProbeOverallBulkOutputCapacityUsage)) {
				listener.OnOverallBulkOutputCapacity(message.GetByte(DMT.OUTPUT_BANDWIDTH_CLASS), message.GetFloat(DMT.CAPACITY_USAGE));
			} else if (message.GetSpec().JEquals(DMT.ProbeError)) {
				byte rawError = message.GetByte(DMT.TYPE);
				if (Freenet.Node.Probe.ProbeError.IsValid(rawError)) {
					listener.OnError(Freenet.Node.Probe.ProbeError.ValueOf(rawError), null, false);
				} else {
					//Not recognized locally.
					listener.OnError(Freenet.Node.Probe.ProbeError.UNKNOWN, rawError, false);
				}
			} else if (message.GetSpec().JEquals(DMT.ProbeRefused)) {
				listener.OnRefused();
			}  else {
				throw new NotSupportedException("Missing handling for " + message.GetSpec().GetName());
			}
		}

		public virtual void OnRestarted(IPeerContext context) {}

		public virtual void OnTimeout() {
			if (logDEBUG) Logger.Debug(typeof(Probe), "Timed out.");
			listener.OnError(Freenet.Node.Probe.ProbeError.TIMEOUT, null, true);
		}

		public virtual bool ShouldTimeout() {
			return false;
		}
	}

	/**
	 * Listener which relays responses to the node specified during construction. Used for received probe requests.
	 * This leads to reconstructing the messages, but removes potentially harmful sub-messages and also removes the
	 * need for duplicate message sending code elsewhere, If the result includes a trace this would be the place
	 * to add local results to it.
	 */
	public partial class ResultRelay : IListener {
	internal Probe outer;


		internal readonly PeerNode source;
		internal readonly long uid;

		/**
		 * @param source peer from which the request was received and to which send the response.
		 * @throws IllegalArgumentException if source is null.
		 */
		public ResultRelay(Probe outer, PeerNode source, long uid) { this.outer = outer;
			this.source = source;
			this.uid = uid;
		}

		internal virtual void Send(Message message) {
			if (!source.IsConnected()) {
				if (logDEBUG) Logger.Debug(typeof(Probe), SOURCE_DISCONNECT);
				return;
			}
			if (logDEBUG) Logger.Debug(typeof(Probe), "Relaying " + message.GetSpec().GetName() + " back" +
			                                          " to " + source.UserToString());
			try {
				source.SendAsync(message, null, outer);
			} catch (NotConnectedException e) {
				if (logDEBUG) Logger.Debug(typeof(Probe), SOURCE_DISCONNECT, e);
			}
		}

		public virtual void OnError(Freenet.Node.Probe.ProbeError error, byte? code, bool local) {
			Send(DMT.CreateProbeError(uid, error));
		}

		public virtual void OnRefused() {
			Send(DMT.CreateProbeRefused(uid));
		}

		public virtual void OnOutputBandwidth(float outputBandwidth) {
			Send(DMT.CreateProbeBandwidth(uid, outputBandwidth));
		}

		public virtual void OnBuild(int build) {
			Send(DMT.CreateProbeBuild(uid, build));
		}

		public virtual void OnIdentifier(long identifier, byte uptimePercentage) {
			Send(DMT.CreateProbeIdentifier(uid, identifier, uptimePercentage));
		}

		public virtual void OnLinkLengths(float[] linkLengths) {
			Send(DMT.CreateProbeLinkLengths(uid, linkLengths));
		}

		public virtual void OnLocation(float location) {
			Send(DMT.CreateProbeLocation(uid, location));
		}

		public virtual void OnStoreSize(float storeSize) {
			Send(DMT.CreateProbeStoreSize(uid, storeSize));
		}

		public virtual void OnUptime(float uptimePercentage) {
			Send(DMT.CreateProbeUptime(uid, uptimePercentage));
		}

		public virtual void OnRejectStats(byte[] stats) {
			if(stats.Length < 4) {
				Logger.Warning(this, "Unknown length for stats: "+stats.Length);
				OnError(Freenet.Node.Probe.ProbeError.UNKNOWN, Freenet.Node.Probe.ProbeError.UNKNOWN.code, true);
			} else {
				if(stats.Length > 4)
					stats = JavaArrays.CopyOf(stats, 4);
				Send(DMT.CreateProbeRejectStats(uid, stats));
			}
		}

		public virtual void OnOverallBulkOutputCapacity(
				byte bandwidthClassForCapacityUsage, float capacityUsage) {
			Send(DMT.CreateProbeOverallBulkOutputCapacityUsage(uid, bandwidthClassForCapacityUsage, capacityUsage));
			// TODO Auto-generated method stub
			
		}
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
				logWARNING = Logger.ShouldLog(LogLevel.WARNING, this);
			}
		
	}

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon1(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondBandwidth;
			}

			public override void Set(bool val) {
				outer.respondBandwidth = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon2 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon2(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondBuild;
			}

			public override void Set(bool val) {
				outer.respondBuild = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon3 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon3(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondIdentifier;
			}

			public override void Set(bool val) {
				outer.respondIdentifier = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon4 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon4(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondLinkLengths;
			}

			public override void Set(bool val) {
				outer.respondLinkLengths = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon5 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon5(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondLocation;
			}

			public override void Set(bool val) {
				outer.respondLocation = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon6 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon6(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondStoreSize;
			}

			public override void Set(bool val) {
				outer.respondStoreSize = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon7 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon7(Probe outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.respondUptime;
			}

			public override void Set(bool val) {
				outer.respondUptime = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon8 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon8(Probe outer) : base() { this.outer = outer; }

				public override bool Get() {
					return outer.respondRejectStats;
				}

				public override void Set(bool val) {
					outer.respondRejectStats = val;
				}
			
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon9 : BooleanCallback {
	internal Probe outer;

		internal BooleanCallback_Anon9(Probe outer) : base() { this.outer = outer; }


					public override bool Get() {
						return outer.respondOverallBulkOutputCapacityUsage;
					}

					public override void Set(bool val)
							{
						outer.respondOverallBulkOutputCapacityUsage = val;
					}
			
		
		public bool JGet() => Get();
}

	public partial class LongCallback_Anon1 : LongCallback {
	internal Probe outer;

		internal Freenet.Node.Node node;
		internal LongCallback_Anon1(Probe outer, Freenet.Node.Node node) : base() { this.outer = outer; this.node = node; }

			public override long Get() {
				return outer.probeIdentifier;
			}

			public override void Set(long val) {
				outer.probeIdentifier = val;
				//-1 is reserved for picking a random value; don't pick it randomly.
				while(outer.probeIdentifier == -1) outer.probeIdentifier = node.GetRandom().NextLong();
			}
		
		public long JGet() => Get();
}

	public partial class TimerTask_Anon1 : TimerTask {
	internal Probe outer;

		internal Counter counter;
		internal PeerNode source;
		internal TimerTask_Anon1(Probe outer, Counter counter, PeerNode source) : base() { this.outer = outer; this.counter = counter; this.source = source; }

					public override void Run() {
						lock (outer.accepted) {
							counter.Decrement();
							/* Once the counter hits zero, there's no reason to keep it around as it
							 * can just be recreated when this peer sends another probe request
							 * without changing behavior. To do otherwise would accumulate counters
							 * at zero over time.
							 */
							if (counter.Value() == 0) {
								outer.accepted.JRemove(source);
							}
						}
					}
				
	}

	public partial class TimerTask_Anon2 : TimerTask {
	internal Probe outer;

		internal IListener listener;
		internal Freenet.Node.Probe.ProbeType type;
		internal TimerTask_Anon2(Probe outer, IListener listener, Freenet.Node.Probe.ProbeType type) : base() { this.outer = outer; this.listener = listener; this.type = type; }

				public override void Run() {
					outer.Respond(type, listener);
				}
			
	}
}
