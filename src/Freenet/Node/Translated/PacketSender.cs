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

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * @author amphibian
 *
 *         Thread that sends a packet whenever: - A packet needs to be resent immediately -
 *         Acknowledgments or resend requests need to be sent urgently.
 */
// j16sdiz (22-Dec-2008):
// FIXME this is the only class implements Ticker, everbody is using this as
// a generic task scheduler. Either rename this class, or create another tricker for non-Packet tasks
public partial class PacketSender : IRunnable {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PacketSender));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(PacketSender));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/** Maximum time we will queue a message for in milliseconds */
	internal static readonly long MAX_COALESCING_DELAY = ((long)(100) * 1);
	/** Maximum time we will queue a message for in milliseconds if it is bulk data.
	 * Note that we will send the data immediately anyway because it will normally be big
	 * enough to send a full packet. However this impacts the choice of whether to send
	 * realtime or bulk data, see PeerMessageQueue.addMessages(). */
	internal static readonly long MAX_COALESCING_DELAY_BULK = ((long)(5) * 1000);
	/** If opennet is enabled, and there are fewer than this many connections,
	 * we MAY attempt to contact old opennet peers (opennet peers we have
	 * dropped from the routing table but kept around in case we can't connect). */
	internal const int MIN_CONNECTIONS_TRY_OLD_OPENNET_PEERS = 5;
	/** We send connect attempts to old-opennet-peers no more than once every
	 * this many milliseconds. */
	internal static readonly long MIN_OLD_OPENNET_CONNECT_DELAY_NO_CONNS = ((long)(10) * 1000);
	/** We send connect attempts to old-opennet-peers no more than once every
	 * this many milliseconds. */
	internal static readonly long MIN_OLD_OPENNET_CONNECT_DELAY = ((long)(60) * 1000);
	internal NativeThread myThread;
	internal Freenet.Node.Node node;
	internal NodeStats stats;
	internal long lastReportedNoPackets;
	internal long lastReceivedPacketFromAnyNode;
	private MersenneTwister localRandom;

	internal PacketSender(Freenet.Node.Node node) {
		this.node = node;
		myThread = new NativeThread(this, "PacketSender thread for " + node.GetDarknetPortNumber(), NativeThread.MAX_PRIORITY, false);
		myThread.SetDaemon(true);
		localRandom = node.CreateRandom();
	}

	internal virtual void Start(NodeStats stats) {
		this.stats = stats;
		Logger.Normal(this, "Starting PacketSender");
		Console.WriteLine("Starting PacketSender");
		myThread.Start();
	}

	private void SchedulePeriodicJob() {
		
		node.GetTicker().QueueTimedJob(new Runnable_Anon1(this), 1000);
	}

	public virtual void Run() {
		if(logMINOR) Logger.Minor(this, "In PacketSender.run()");

                SchedulePeriodicJob();
		/*
		 * Index of the point in the nodes list at which we sent a packet and then
		 * ran out of bandwidth. We start the loop from here next time.
		 */
		while(true) {
			lastReceivedPacketFromAnyNode = lastReportedNoPackets;
			try {
				RealRun();
			} catch(Exception t) {
				Logger.Error(this, "Caught in PacketSender: " + t, t);
				Console.Error.WriteLine("Caught in PacketSender: " + t);
				t.PrintStackTrace();
			}
		}
	}

	/**
	 * Send loop. Strategy:
	 * - Each peer can tell us when its data needs to be sent by. This is usually 100ms after it
	 * is posted. It could vary by message type. Acknowledgements also become valid 100ms after 
	 * being queued.
	 * - If any peer's data is overdue, send the data from the most overdue peer.
	 * - If there are peers with more than a packet's worth of data queued, send the data from the
	 * peer with the oldest data.
	 * - If there are peers with overdue ack's, send to the peer whose acks are oldest.
	 * 
	 * It does not attempt to ensure fairness, it attempts to minimise latency. Fairness is best
	 * dealt with at a higher level e.g. requests, although some transfers are not part of requests,
	 * e.g. bulk f2f transfers, so we may need to reconsider this eventually...
	 */
	private void RealRun() {
		long now = Java.CurrentTimeMillis();
                PeerManager pm;
		PeerNode[] nodes;

        pm = node.GetPeers();
        nodes = pm.MyPeers();

		long nextActionTime = long.MaxValue;
		long oldTempNow = now;

		bool canSendThrottled;

		int MAX_PACKET_SIZE = node.GetDarknetCrypto().GetSocket().GetMaxPacketSize();
		long count = node.GetOutputThrottle().GetCount();
		if(count > MAX_PACKET_SIZE)
			canSendThrottled = true;
		else {
			long canSendAt = node.GetOutputThrottle().GetNanosPerTick() * (MAX_PACKET_SIZE - count);
			canSendAt = MILLISECONDS.Convert(canSendAt + TimeUnit.MILLISECONDS.ToNanos(1) - 1, NANOSECONDS);
			if(logMINOR)
				Logger.Minor(this, "Can send throttled packets in "+canSendAt+"ms");
			nextActionTime = Math.Min(nextActionTime, now + canSendAt);
			canSendThrottled = false;
		}
		
		/** The earliest time at which a peer needs to send a packet, which is before
		 * now. Throttled if canSendThrottled, otherwise not throttled. 
		 * Note: we only use it to sort the full-packed peers by priority, don't rely on it when setting nextActionTime!*/
		long lowestUrgentSendTime = long.MaxValue;
		/** The peer(s) which lowestUrgentSendTime is referring to */
		List<PeerNode> urgentSendPeers = null;
		/** The earliest time at which a peer needs to send a packet, which is after
		 * now, where there is a full packet's worth of data to send. 
		 * Throttled if canSendThrottled, otherwise not throttled. */
		long lowestFullPacketSendTime = long.MaxValue;
		/** The peer(s) which lowestFullPacketSendTime is referring to */
		List<PeerNode> urgentFullPacketPeers = null;
		/** The earliest time at which a peer needs to send an ack, before now. */
		long lowestAckTime = long.MaxValue;
		/** The peer(s) which lowestAckTime is referring to */
		List<PeerNode> ackPeers = null;
		/** The earliest time at which a peer needs to handshake. */
		long lowestHandshakeTime = long.MaxValue;
		/** The peer(s) which lowestHandshakeTime is referring to */
		List<PeerNode> handshakePeers = null;

		foreach (PeerNode pn in nodes) {
			now = Java.CurrentTimeMillis();
			
			// Basic peer maintenance.
			
			// For purposes of detecting not having received anything, which indicates a 
			// serious connectivity problem, we want to look for *any* packets received, 
			// including auth packets.
			lastReceivedPacketFromAnyNode =
				Math.Max(pn.LastReceivedPacketTime(), lastReceivedPacketFromAnyNode);
			pn.MaybeOnConnect();
			if(pn.ShouldDisconnectAndRemoveNow() && !pn.IsDisconnecting()) {
				// Might as well do it properly.
				node.GetPeers().DisconnectAndRemove(pn, true, true, false);
			}

			if(pn.IsConnected()) {
				
				bool shouldThrottle = pn.ShouldThrottle();
				
				pn.CheckForLostPackets();

				// Is the node dead?
				// It might be disconnected in terms of FNP but trying to reconnect via JFK's, so we need to use the time when we last got a *data* packet.
				if(now - pn.LastReceivedDataPacketTime() > pn.MaxTimeBetweenReceivedPackets()) {
					Logger.Normal(this, "Disconnecting from " + pn + " - haven't received packets recently");
					// Hopefully this is a transient network glitch, but stuff will have already started to timeout, so lets dump the pending messages.
					pn.Disconnected(true, false);
					continue;
				} else if(now - pn.LastReceivedAckTime() > pn.MaxTimeBetweenReceivedAcks() && !pn.IsDisconnecting()) {
					// FIXME better to disconnect immediately??? Or check canSend()???
					Logger.Normal(this, "Disconnecting from " + pn + " - haven't received acks recently");
					// Do it properly.
					// There appears to be connectivity from them to us but not from us to them.
					// So it is helpful for them to know that we are disconnecting.
					node.GetPeers().Disconnect(pn, true, true, false, true, false, ((long)(5) * 1000));
					continue;
				} else if(pn.IsRoutable() && pn.NoLongerRoutable()) {
					/*
					 NOTE: Whereas isRoutable() && noLongerRoutable() are generally mutually exclusive, this
					 code will only execute because of the scheduled-runnable in start() which executes
					 updateVersionRoutablity() on all our peers. We don't disconnect the peer, but mark it
					 as being incompatible.
					 */
					pn.Invalidate(now);
					Logger.Normal(this, "shouldDisconnectNow has returned true : marking the peer as incompatible: "+pn);
					continue;
				}

				// The peer is connected.
				
				if(canSendThrottled || !shouldThrottle) {
					// We can send to this peer.
					long sendTime = pn.GetNextUrgentTime(now);
					if(sendTime != long.MaxValue) {
						if(sendTime <= now) {
							// Message is urgent.
							if(sendTime < lowestUrgentSendTime) {
								lowestUrgentSendTime = sendTime;
								if(urgentSendPeers != null)
									urgentSendPeers.Clear();
								else
									urgentSendPeers = new List<PeerNode>();
							}
							if(sendTime <= lowestUrgentSendTime)
								urgentSendPeers.JAdd(pn);
						} else if(pn.FullPacketQueued()) {
							if(sendTime < lowestFullPacketSendTime) {
								lowestFullPacketSendTime = sendTime;
								if(urgentFullPacketPeers != null)
									urgentFullPacketPeers.Clear();
								else
									urgentFullPacketPeers = new List<PeerNode>();
							}
							if(sendTime <= lowestFullPacketSendTime)
								urgentFullPacketPeers.JAdd(pn);
						}
					}
				} else if(shouldThrottle && !canSendThrottled) {
					long ackTime = pn.TimeSendAcks();
					if(ackTime != long.MaxValue) {
						if(ackTime <= now) {
							if(ackTime < lowestAckTime) {
								lowestAckTime = ackTime;
								if(ackPeers != null)
									ackPeers.Clear();
								else
									ackPeers = new List<PeerNode>();
							}
							if(ackTime <= lowestAckTime)
								ackPeers.JAdd(pn);
						}
					}
				}
				
				if(canSendThrottled || !shouldThrottle) {
					long urgentTime = pn.GetNextUrgentTime(now);
					// Should spam the logs, unless there is a deadlock
					if(urgentTime < long.MaxValue && logMINOR)
						Logger.Minor(this, "Next urgent time: " + urgentTime + "(in "+(urgentTime - now)+") for " + pn);
					nextActionTime = Math.Min(nextActionTime, urgentTime);
				} else {
					nextActionTime = Math.Min(nextActionTime, pn.TimeCheckForLostPackets());
				}
			} else
				// Not connected

				if(pn.NoContactDetails())
					pn.StartARKFetcher();

			long handshakeTime = pn.TimeSendHandshake(now);
			if(handshakeTime != long.MaxValue) {
				if(handshakeTime < lowestHandshakeTime) {
					lowestHandshakeTime = handshakeTime;
					if(handshakePeers != null)
						handshakePeers.Clear();
					else
						handshakePeers = new List<PeerNode>();
				}
				if(handshakeTime <= lowestHandshakeTime)
					handshakePeers.JAdd(pn);
			}
			
			long tempNow = Java.CurrentTimeMillis();
			if((tempNow - oldTempNow) > ((long)(5) * 1000))
				Logger.Error(this, "tempNow is more than 5 seconds past oldTempNow (" + (tempNow - oldTempNow) + ") in PacketSender working with " + pn.UserToString());
			oldTempNow = tempNow;
		}
		
		// We may send a packet, send an ack-only packet, or send a handshake.
		
		PeerNode toSendPacket = null;
		PeerNode toSendAckOnly = null;
		PeerNode toSendHandshake = null;
		
		long t = long.MaxValue;
		
		if(lowestUrgentSendTime <= now) {
			// We need to send a full packet.
			toSendPacket = urgentSendPeers.JGet(localRandom.NextInt(urgentSendPeers.Size()));
			t = lowestUrgentSendTime;
		} else if(lowestFullPacketSendTime < long.MaxValue) {
			toSendPacket = urgentFullPacketPeers.JGet(localRandom.NextInt(urgentFullPacketPeers.Size()));
			t = lowestFullPacketSendTime;
		} else if(lowestAckTime <= now) {
			// We need to send an ack
			toSendAckOnly = ackPeers.JGet(localRandom.NextInt(ackPeers.Size()));
			t = lowestAckTime;
		}
		
		if(lowestHandshakeTime <= now && t > lowestHandshakeTime) {
			toSendHandshake = handshakePeers.JGet(localRandom.NextInt(handshakePeers.Size()));
			toSendPacket = null;
			toSendAckOnly = null;
		}
		
		if(toSendPacket != null) {
			try {
				if(toSendPacket.MaybeSendPacket(now, false)) {
					// Round-robin over the loop to update nextActionTime appropriately
					nextActionTime = now;
				}
			} catch (BlockedTooLongException e) {
				Logger.Error(this, "Waited too long: "+TimeUtil.FormatTime(e.delta)+" to allocate a packet number to send to "+toSendPacket+" : "+("(new packet format)")+" (version "+toSendPacket.GetVersionNumber()+") - DISCONNECTING!");
				toSendPacket.ForceDisconnect();
			}
		} else if(toSendAckOnly != null) {
			try {
				if(toSendAckOnly.MaybeSendPacket(now, true)) {
                    // Round-robin over the loop to update nextActionTime appropriately
                    nextActionTime = now;
				}
			} catch (BlockedTooLongException e) {
				Logger.Error(this, "Waited too long: "+TimeUtil.FormatTime(e.delta)+" to allocate a packet number to send to "+toSendAckOnly+" : "+("(new packet format)")+" (version "+toSendAckOnly.GetVersionNumber()+") - DISCONNECTING!");
				toSendAckOnly.ForceDisconnect();
			}
		}
		
		/* Estimating of nextActionTime logic:
		* FullPackets:
		*  - A full packet available, bandwidth available  -->> now
		*  - A full packet available for non-throttled peer -->> now
		*  - A full packet available, no bandwidth -->> wait till bandwidth available
		*  - No packet -->> don't care, will wake up anyway when one arrives, goto Nothing
		* UrgentMessages: Only applies when there's enough bandwidth to send a full packet, Includes any urgent acks 
		*  - There's an urgent message, deadline(urgentMessage) > now -->> deadline(urgentMessage)
		*  - There's an urgent message, deadline(urgentMessage) <= now -->> now
		*  - There's an urgent message, but there's not enough bandwidth for a full packet -->> wait till bandwidth available
		*  - There's no urgent message -->> don't care, goto Nothing 
		* Nothing:
		*  -->> timeCheckForLostPackets 
		*/
		
		if(toSendHandshake != null) {
			// Send handshake if necessary
			long beforeHandshakeTime = Java.CurrentTimeMillis();
			toSendHandshake.GetOutgoingMangler().SendHandshake(toSendHandshake, false);
			long afterHandshakeTime = Java.CurrentTimeMillis();
			if((afterHandshakeTime - beforeHandshakeTime) > ((long)(2) * 1000))
				Logger.Error(this, "afterHandshakeTime is more than 2 seconds past beforeHandshakeTime (" + (afterHandshakeTime - beforeHandshakeTime) + ") in PacketSender working with " + toSendHandshake.UserToString());
		}
		
		// All of these take into account whether the data can be sent already.
		// So we can include them in nextActionTime.
		nextActionTime = Math.Min(nextActionTime, lowestUrgentSendTime);
		nextActionTime = Math.Min(nextActionTime, lowestFullPacketSendTime);
		nextActionTime = Math.Min(nextActionTime, lowestAckTime);
		nextActionTime = Math.Min(nextActionTime, lowestHandshakeTime);

		// FIXME: If we send something we will have to go around the loop again.
		// OPTIMISATION: We could track the second best, and check how many are in the array.
		
		/* Attempt to connect to old-opennet-peers.
		 * Constantly send handshake packets, in order to get through a NAT.
		 * Most JFK(1)'s are less than 300 bytes. 25*300/15 = avg 500B/sec bandwidth cost.
		 * Well worth it to allow us to reconnect more quickly. */

		OpennetManager om = node.GetOpennet();
		if(om != null && node.GetUptime() > ((long)(30) * 1000)) {
			OpennetPeerNode[] peers = om.GetOldPeers();

			foreach (OpennetPeerNode pn in peers) {
				long lastConnected = pn.TimeLastConnected(now);
				if(lastConnected <= 0)
					Logger.Error(this, "Last connected is zero or negative for old-opennet-peer "+pn);
				// Will be removed by next line.
				if(now - lastConnected > OpennetManager.MAX_TIME_ON_OLD_OPENNET_PEERS) {
					om.PurgeOldOpennetPeer(pn);
					if(logMINOR) Logger.Minor(this, "Removing old opennet peer (too old): "+pn+" age is "+TimeUtil.FormatTime(now - lastConnected));
					continue;
				}
				if(pn.IsConnected()) continue; // Race condition??
				if(pn.NoContactDetails()) {
					pn.StartARKFetcher();
					continue;
				}
				if(pn.ShouldSendHandshake()) {
					// Send handshake if necessary
					long beforeHandshakeTime = Java.CurrentTimeMillis();
					pn.GetOutgoingMangler().SendHandshake(pn, true);
					long afterHandshakeTime = Java.CurrentTimeMillis();
					if((afterHandshakeTime - beforeHandshakeTime) > ((long)(2) * 1000))
						Logger.Error(this, "afterHandshakeTime is more than 2 seconds past beforeHandshakeTime (" + (afterHandshakeTime - beforeHandshakeTime) + ") in PacketSender working with " + pn.UserToString());
				}
			}

		}

		long oldNow = now;

		// Send may have taken some time
		now = Java.CurrentTimeMillis();

		if((now - oldNow) > ((long)(10) * 1000))
			Logger.Error(this, "now is more than 10 seconds past oldNow (" + (now - oldNow) + ") in PacketSender");

		long sleepTime = nextActionTime - now;
		
		// MAX_COALESCING_DELAYms maximum sleep time - same as the maximum coalescing delay
		sleepTime = Math.Min(sleepTime, MAX_COALESCING_DELAY);

		if(now - node.GetStartupTime() > ((long)(5) * 60000))
			if(now - lastReceivedPacketFromAnyNode > Node.ALARM_TIME) {
				Logger.Error(this, "Have not received any packets from any node in last " + SECONDS.Convert(Node.ALARM_TIME, MILLISECONDS) + " seconds");
				lastReportedNoPackets = now;
			}

		if(sleepTime > 0) {
			// Update logging only when have time to do so
			try {
				if(logMINOR)
					Logger.Minor(this, "Sleeping for " + sleepTime);
				lock (this) {
					Monitor.Wait(this, (int)Math.Min(int.MaxValue, sleepTime));
				}
			} catch(ThreadInterruptedException e) {
			// Ignore, just wake up. Probably we got interrupt()ed
			// because a new packet came in.
			}
		} else {
			if(logDEBUG)
				Logger.Debug(this, "Next urgent time is "+(now - nextActionTime)+"ms in the past");
		}
	}

	/** Wake up, and send any queued packets. */
	internal virtual void WakeUp() {
		// Wake up if needed
		lock (this) {
			Monitor.PulseAll(this);
		}
	}

	protected internal virtual string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("PacketSender."+key, patterns, values);
	}

	protected internal virtual string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("PacketSender."+key, pattern, value);
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal PacketSender outer;

		internal Runnable_Anon1(PacketSender outer) : base() { this.outer = outer; }


			public virtual void Run() {
				try {
					long now = Java.CurrentTimeMillis();
					if (logMINOR)
						Logger.Minor(typeof(PacketSender),
								"Starting shedulePeriodicJob() at " + now);
					PeerManager pm = outer.node.GetPeers();
					pm.MaybeLogPeerNodeStatusSummary(now);
					pm.MaybeUpdateOldestNeverConnectedDarknetPeerAge(now);
					outer.stats.MaybeUpdatePeerManagerUserAlertStats(now);
					outer.stats.MaybeUpdateNodeIOStats(now);
					pm.MaybeUpdatePeerNodeRoutableConnectionStats(now);

					if (logMINOR)
						Logger.Minor(typeof(PacketSender),
								"Finished running shedulePeriodicJob() at "
										+ Java.CurrentTimeMillis());
				} finally {
					outer.node.GetTicker().QueueTimedJob(this, 1000);
				}
			}
		
	}
}
