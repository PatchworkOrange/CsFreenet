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
using SentPacket = Freenet.Node.NewPacketFormat.SentPacket;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/** NewPacketFormat's context for each SessionKey. Specifically, packet numbers are unique
 * to a SessionKey, because the packet number is used in encrypting the packet. Hence this
 * class has everything to do with packet numbers - which to use next, which we've sent
 * packets on and are waiting for acks, which we've received and should ack etc.
 * @author toad
 */
public partial class NewPacketFormatKeyContext {

	public int firstSeqNumUsed = -1;
	public int nextSeqNum;
	public int highestReceivedSeqNum;

	public byte[][] seqNumWatchList;
	/** Index of the packet with the lowest sequence number */
	public int watchListPointer = 0;
	public int watchListOffset = 0;
	
	private readonly JavaTreeMap<int, long> acks = new JavaTreeMap<int, long>();
	private readonly IDictionary<int, SentPacket> sentPackets = new JavaHashMap<int, SentPacket>();
	/** Keep this many sent times for lost packets, so we can compute an accurate round trip time if
	 * they are acked after we had decided they were lost. */
	private const int MAX_LOST_SENT_TIMES = 128;
	/** We add all lost packets sequence numbers and the corresponding sent time to this cache. */
	private readonly SentTimeCache lostSentTimes = new SentTimeCache(MAX_LOST_SENT_TIMES);
	
	private readonly object sequenceNumberLock = new object();
	
	private const int REKEY_THRESHOLD = 100;
	/** All acks must be sent within 200ms */
	internal const int MAX_ACK_DELAY = 200;
	/** Minimum RTT for purposes of calculating whether to retransmit. 
	 * Must be greater than MAX_ACK_DELAY */
	private const int MIN_RTT_FOR_RETRANSMIT = 250;
	
	private int maxSeenInFlight;
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NewPacketFormatKeyContext));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NewPacketFormatKeyContext));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	internal NewPacketFormatKeyContext(int ourFirstSeqNum, int theirFirstSeqNum) { this.seqNumWatchList = null;
		ourFirstSeqNum &= 0x7FFFFFFF;
		theirFirstSeqNum &= 0x7FFFFFFF;
		
		this.nextSeqNum = ourFirstSeqNum;
		this.watchListOffset = theirFirstSeqNum;
		
		this.highestReceivedSeqNum = theirFirstSeqNum - 1;
		if(this.highestReceivedSeqNum == -1) this.highestReceivedSeqNum = int.MaxValue;
	}
	
	internal virtual bool CanAllocateSeqNum() {
		lock (sequenceNumberLock) {
			return nextSeqNum != firstSeqNumUsed;
		}
	}

	internal virtual int AllocateSequenceNumber(IBasePeerNode pn) {
		lock (sequenceNumberLock) {
			if(firstSeqNumUsed == -1) {
				firstSeqNumUsed = nextSeqNum;
				if(logMINOR) Logger.Minor(this, "First seqnum used for " + this + " is " + firstSeqNumUsed);
			} else {
				if(nextSeqNum == firstSeqNumUsed) {
					Logger.Error(this, "Blocked because we haven't rekeyed yet");
					pn.StartRekeying();
					return -1;
				}
				
				if(firstSeqNumUsed > nextSeqNum) {
					if(firstSeqNumUsed - nextSeqNum < REKEY_THRESHOLD) pn.StartRekeying();
				} else {
					if((NewPacketFormat.NUM_SEQNUMS - nextSeqNum) + firstSeqNumUsed < REKEY_THRESHOLD) pn.StartRekeying();
				}
			}
			int seqNum = nextSeqNum++;
			if(nextSeqNum < 0) {
				nextSeqNum = 0;
			}
			return seqNum;
		}
	}

	/** One of our outgoing packets has been acknowledged. */
	public virtual void Ack(int ack, IBasePeerNode pn, SessionKey key) {
		long rtt;
		int maxSize;
		bool validAck = false;
		long ackReceived = Java.CurrentTimeMillis();
		if(logDEBUG) Logger.Debug(this, "Acknowledging packet "+ack+" from "+pn);
		SentPacket sent;
		lock (sentPackets) {
			sent = sentPackets.JRemove(ack);
			maxSize = (maxSeenInFlight * 2) + 10;
		}
		if(sent != null) {
			rtt = sent.Acked(key);
			validAck = true;
		} else {
			if(logDEBUG) Logger.Debug(this, "Already acked or lost "+ack);
			long packetSent = lostSentTimes.QueryAndRemove(ack);
			if(packetSent < 0) {
				if(logDEBUG) Logger.Debug(this, "No time for "+ack+" - maybe acked twice?");
				return;
			}
			rtt = ackReceived - packetSent;
		}

		if(pn == null)
			return;
		int rt = (int) Math.Min(rtt, int.MaxValue);
		pn.ReportPing(rt);
		if(validAck)
			pn.ReceivedAck(ackReceived);
		PacketThrottle throttle = pn.GetThrottle();
		if(throttle == null)
			return;
		throttle.SetRoundTripTime(rt);
		if(validAck)
			throttle.NotifyOfPacketAcknowledged(maxSize);
	}

	/** Queue an ack.
	 * @return -1 If the ack was already queued, or the total number queued.
	 */
	public virtual int QueueAck(int seqno) {
		lock (acks) {
			if(!acks.ContainsKey(seqno)) {
				acks.JPut(seqno, Java.CurrentTimeMillis());
				return acks.Size();
			} else return -1;
		}
	}

	public virtual void Sent(int sequenceNumber, int length) {
		lock (sentPackets) {
			SentPacket sentPacket = sentPackets.JGet(sequenceNumber);
			if(sentPacket != null) sentPacket.Sent(length);
		}
	}

	public partial class AddedAcks {
	internal NewPacketFormatKeyContext outer;

		/** Are there any urgent acks? */
		internal bool anyUrgentAcks;
		internal readonly IDictionary<int, long> moved;
		
		public AddedAcks(NewPacketFormatKeyContext outer, bool mustSend, IDictionary<int, long> moved) { this.outer = outer;
			this.anyUrgentAcks = mustSend;
			this.moved = moved;
		}

		public virtual void Abort() {
			lock (outer.acks) {
				outer.acks.PutAll(moved);
			}
		}
	}
	
	/** Add as many acks as possible to the packet.
	 * @return True if there are any old acks i.e. acks that will force us to send a packet
	 * even if there isn't anything else in it. */
	public virtual AddedAcks AddAcks(NPFPacket packet, int maxPacketSize, long now) {
		bool mustSend = false;
		IDictionary<int, long> moved = null;
		int numAcks = 0;
		lock (acks) {
			IRemovableIterator<KeyValuePair<int, long>> it = acks.Iterator();
			while (it.HasNext() && packet.GetLength() < maxPacketSize) {
				KeyValuePair<int, long> entry = it.Next();
				int ack = entry.GetKey();
				// All acks must be sent within 200ms.
				if(logDEBUG) Logger.Debug(this, "Trying to ack "+ack);
				if(!packet.AddAck(ack, maxPacketSize)) {
					if(logDEBUG) Logger.Debug(this, "Can't add ack "+ack);
					break;
				}
				if(entry.GetValue() + MAX_ACK_DELAY < now)
					mustSend = true;
				if(moved == null) {
					// FIXME some more memory efficient representation, since this will normally be very small?
					moved = new JavaHashMap<int, long>();
				}
				moved.JPut(ack, entry.GetValue());
				++numAcks;
				it.Remove();
			}
		}
		if(numAcks == 0)
			return null;
		return new AddedAcks(this, mustSend, moved);
	}

	public virtual int CountSentPackets() {
		lock (sentPackets) {
			return sentPackets.Size();
		}
	}

	public virtual void Sent(SentPacket sentPacket, int seqNum, int length) {
	    sentPacket.Sent(length);
		lock (sentPackets) {
			sentPackets.JPut(seqNum, sentPacket);
			int inFlight = sentPackets.Size();
			if(inFlight > maxSeenInFlight) {
				maxSeenInFlight = inFlight;
				if (logDEBUG) {
					Logger.Debug(this, "Max seen in flight new record: " + maxSeenInFlight +
							" for " + this);
				}
			}
		}
	}
	
	public virtual long TimeCheckForLostPackets(double averageRTT) {
		long timeCheck = long.MaxValue;
		// Because MIN_RTT_FOR_RETRANSMIT > MAX_ACK_DELAY, and because averageRTT() includes the
		// actual ack delay, we don't need to add it on here.
		double avgRtt = Math.Max(MIN_RTT_FOR_RETRANSMIT, averageRTT);
		long maxDelay = (long)(avgRtt + MAX_ACK_DELAY * 1.1);
		lock (sentPackets) {
			foreach (SentPacket s in sentPackets.Values) {
				long t = s.GetSentTime() + maxDelay;
				if (t < timeCheck) {
				    timeCheck = t;
			    }
			}
		}
		return timeCheck;
	}

	public virtual void CheckForLostPackets(double averageRTT, long curTime, IBasePeerNode pn) {
		//Mark packets as lost
		int bigLostCount = 0;
		int count = 0;
		
		// Because MIN_RTT_FOR_RETRANSMIT > MAX_ACK_DELAY, and because averageRTT() includes the
		// actual ack delay, we don't need to add it on here.
		double avgRtt = Math.Max(MIN_RTT_FOR_RETRANSMIT, averageRTT);
		long maxDelay = (long)(avgRtt + MAX_ACK_DELAY * 1.1);
		long threshold = curTime - maxDelay;
		
		lock (sentPackets) {
			IRemovableIterator<KeyValuePair<int, SentPacket>> it = sentPackets.Iterator();
			while(it.HasNext()) {
				KeyValuePair<int, SentPacket> e = it.Next();
				SentPacket s = e.GetValue();
				if (s.GetSentTime() < threshold) {
					if (logMINOR) {
						Logger.Minor(this, "Assuming packet " + e.GetKey() + " has been lost. "
						                + "Delay " + (curTime - s.GetSentTime()) + "ms, "
						                + "threshold " + threshold + "ms");
					}
					// Store the packet sentTime in our lost sent times cache, so we can calculate
					// RTT if an ack may surface later on.
					if(!s.messages.JIsEmpty()) {
				        lostSentTimes.Report(e.GetKey(), s.GetSentTime());
			        }
			        // Mark the packet as lost and remove it from our active packets.
			        s.Lost();
					it.Remove();
					bigLostCount++;
				} else {
					count++;
				}
			}
		}
		if(count > 0 && logMINOR)
			Logger.Minor(this, "" + count + " packets in flight with threshold " + maxDelay + "ms");
		if(bigLostCount != 0 && pn != null) {
			PacketThrottle throttle = pn.GetThrottle();
			if(throttle != null) {
				throttle.NotifyOfPacketsLost(bigLostCount);
			}
			pn.BackoffOnResend();
		}
	}

	public virtual long TimeCheckForAcks() {
		long ret = long.MaxValue;
		lock (acks) {
			foreach (long l in acks.Values) {
				long timeout = l + MAX_ACK_DELAY;
				if(ret > timeout) ret = timeout;
			}
		}
		return ret;
	}

	public virtual void Disconnected() {
		lock (sentPackets) {
			foreach (SentPacket s in sentPackets.Values) {
				s.Lost();
			}
			sentPackets.Clear();
		}
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}

