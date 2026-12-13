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
using IncomingLoadSummaryStats = Freenet.Node.PeerNode.IncomingLoadSummaryStats;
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
 * Contains various status information for a {@link PeerNode}. Used e.g. in
 * {@link DarknetConnectionsToadlet} to reduce race-conditions while creating
 * the page.
 * 
 * @author David 'Bombe' Roden &lt;bombe@freenetproject.org&gt;
 * @version $Id$
 */
public partial class PeerNodeStatus {

	/** This is the preferred string form of the address. */
	private readonly string peerAddress;
	/** This one is always an IP address or null. */
	private readonly string peerAddressNumerical;
	/** This one is always an IP address or null. */
	private readonly byte[] peerAddressBytes;

	private readonly int peerPort;

	private readonly int statusValue;

	private readonly string statusName;

	private readonly string statusCSSName;

	private readonly double location;
	private readonly double[] peersLocation;

	private readonly string version;

	private readonly int simpleVersion;

	private readonly long routingBackoffLengthRT;
	private readonly long routingBackoffLengthBulk;

	private readonly long routingBackedOffUntilRT;
	private readonly long routingBackedOffUntilBulk;

	private readonly bool connected;

	private readonly bool routable;

	private readonly bool isFetchingARK;

	private readonly bool isOpennet;

	private readonly double averagePingTime;
	private readonly double averagePingTimeCorrected;

	private readonly bool publicInvalidVersion;

	private readonly bool publicReverseInvalidVersion;

	private readonly double backedOffPercentRT;
	private readonly double backedOffPercentBulk;

	private string lastBackoffReasonRT;
	private string lastBackoffReasonBulk;

	private long timeLastRoutable;

	private long timeLastConnectionCompleted;

	private long peerAddedTime;

	private IDictionary<string,long> localMessagesReceived;

	private IDictionary<string,long> localMessagesSent;
	
	private readonly int hashCode;
	
	private readonly double pReject;

	private long totalBytesIn;
	
	private long totalBytesOut;

	private long totalBytesInSinceStartup;
		
	private long totalBytesOutSinceStartup;
	
	private double percentTimeRoutableConnection;
	
	private PacketThrottle throttle;
	
	private long clockDelta;
	
	private readonly bool recordStatus;
	
	private readonly bool isSeedServer;
	
	private readonly bool isSeedClient;
	
	private readonly bool isSearchable;
	
	private readonly long resendBytesSent;
	
	private readonly int reportedUptimePercentage;
	
	private readonly double selectionRate;

	private readonly long messageQueueLengthBytes;
	
	private readonly long messageQueueLengthTime;
	// int's because that's what they are transferred as
	
	public readonly IncomingLoadSummaryStats incomingLoadStatsRealTime;

	public readonly IncomingLoadSummaryStats incomingLoadStatsBulk;
	
	public readonly bool hasFullNoderef;

	internal PeerNodeStatus(PeerNode peerNode, bool noHeavy) {
		Peer p = peerNode.GetPeer();
		if(p == null) {
			peerAddress = null;
			peerAddressNumerical = null;
			peerAddressBytes = null;
			peerPort = -1;
		} else {
			FreenetInetAddress a = p.GetFreenetAddress();
			peerAddress = a.ToString();
			InetAddress i = a.GetAddress(false);
			if(i != null) {
				peerAddressNumerical = i.GetHostAddress();
				peerAddressBytes = i.GetAddress();
			} else {
				peerAddressNumerical = null;
				peerAddressBytes = null;
			}
			peerPort = p.GetPort();
		}
		this.selectionRate = peerNode.SelectionRate();
		this.statusValue = peerNode.GetPeerNodeStatus();
		this.statusName = peerNode.GetPeerNodeStatusString();
		this.statusCSSName = peerNode.GetPeerNodeStatusCSSClassName();
		this.location = peerNode.GetLocation();
		this.peersLocation = peerNode.GetPeersLocationArray();
		this.version = peerNode.GetVersion();
		this.simpleVersion = peerNode.GetSimpleVersion();
		this.routingBackoffLengthRT = peerNode.GetRoutingBackoffLength(true);
		this.routingBackoffLengthBulk = peerNode.GetRoutingBackoffLength(false);
		this.routingBackedOffUntilRT = peerNode.GetRoutingBackedOffUntil(true);
		this.routingBackedOffUntilBulk = peerNode.GetRoutingBackedOffUntil(false);
		this.connected = peerNode.IsConnected();
		this.routable = peerNode.IsRoutable();
		this.isFetchingARK = peerNode.IsFetchingARK();
		this.isOpennet = peerNode.IsOpennet();
		this.averagePingTime = peerNode.AveragePingTime();
		this.averagePingTimeCorrected = peerNode.AveragePingTimeCorrected();
		this.publicInvalidVersion = peerNode.PublicInvalidVersion();
		this.publicReverseInvalidVersion = peerNode.PublicReverseInvalidVersion();
		this.backedOffPercentRT = peerNode.GetBackedOffPercentRT().CurrentValue();
		this.backedOffPercentBulk = peerNode.GetBackedOffPercentBulk().CurrentValue();
		this.lastBackoffReasonRT = peerNode.GetLastBackoffReason(true);
		this.lastBackoffReasonBulk = peerNode.GetLastBackoffReason(false);
		this.timeLastRoutable = peerNode.TimeLastRoutable();
		this.timeLastConnectionCompleted = peerNode.TimeLastConnectionCompleted();
		this.peerAddedTime = peerNode.GetPeerAddedTime();
		if(!noHeavy) {
			this.localMessagesReceived = peerNode.GetLocalNodeReceivedMessagesFromStatistic();
			this.localMessagesSent = peerNode.GetLocalNodeSentMessagesToStatistic();
		} else {
			this.localMessagesReceived = null;
			this.localMessagesSent = null;
		}
		this.hashCode = peerNode.hashCode;
		this.pReject = peerNode.GetPRejected();
		this.totalBytesIn = peerNode.GetTotalInputBytes();
		this.totalBytesOut = peerNode.GetTotalOutputBytes();
		this.totalBytesInSinceStartup = peerNode.GetTotalInputSinceStartup();
		this.totalBytesOutSinceStartup = peerNode.GetTotalOutputSinceStartup();
		this.percentTimeRoutableConnection = peerNode.GetPercentTimeRoutableConnection();
		this.throttle = peerNode.GetThrottle();
		this.clockDelta = peerNode.GetClockDelta();
		this.recordStatus = peerNode.RecordStatus();
		this.isSeedClient = peerNode is SeedClientPeerNode;
		this.isSeedServer = peerNode is SeedServerPeerNode;
		this.isSearchable = peerNode.IsRealConnection();
		this.resendBytesSent = peerNode.GetResendBytesSent();
		this.reportedUptimePercentage = peerNode.GetUptime();
		messageQueueLengthBytes = peerNode.GetMessageQueueLengthBytes();
		messageQueueLengthTime = peerNode.GetProbableSendQueueTime();
		incomingLoadStatsRealTime = peerNode.GetIncomingLoadStats(true);
		incomingLoadStatsBulk = peerNode.GetIncomingLoadStats(false);
		hasFullNoderef = peerNode.HasFullNoderef();
	}
	
	public virtual long GetMessageQueueLengthBytes() {
		return messageQueueLengthBytes;
	}
	
	public virtual long GetMessageQueueLengthTime() {
		return messageQueueLengthTime;
	}

	/**
	 * @return the localMessagesReceived
	 */
	public virtual IDictionary<string, long> GetLocalMessagesReceived() {
		return localMessagesReceived;
	}

	/**
	 * @return the localMessagesSent
	 */
	public virtual IDictionary<string, long> GetLocalMessagesSent() {
		return localMessagesSent;
	}

	/**
	 * @return the peerAddedTime
	 */
	public virtual long GetPeerAddedTime() {
		return peerAddedTime;
	}

	/**
	 * Counts the peers in <code>peerNodes</code> that have the specified
	 * status.
	 * @param peerNodeStatuses The peer nodes' statuses
	 * @param status The status to count
	 * @return The number of peers that have the specified status.
	 */
	public static int GetPeerStatusCount(PeerNodeStatus[] peerNodeStatuses, int status) {
		int count = 0;
		foreach (PeerNodeStatus peerNodeStatus in peerNodeStatuses) {
			if (peerNodeStatus.GetStatusValue() == status) {
				count++;
			}
		}
		return count;
	}

	/**
	 * @return the timeLastConnectionCompleted
	 */
	public virtual long GetTimeLastConnectionCompleted() {
		return timeLastConnectionCompleted;
	}

	/**
	 * @return the backedOffPercent
	 */
	public virtual double GetBackedOffPercent(bool realTime) {
		return realTime ? backedOffPercentRT : backedOffPercentBulk;
	}

	/**
	 * @return the lastBackoffReason
	 */
	public virtual string GetLastBackoffReason(bool realTime) {
		return realTime ? lastBackoffReasonRT : lastBackoffReasonBulk;
	}

	/**
	 * @return the timeLastRoutable
	 */
	public virtual long GetTimeLastRoutable() {
		return timeLastRoutable;
	}

	/**
	 * @return the publicInvalidVersion
	 */
	public virtual bool IsPublicInvalidVersion() {
		return publicInvalidVersion;
	}

	/**
	 * @return the publicReverseInvalidVersion
	 */
	public virtual bool IsPublicReverseInvalidVersion() {
		return publicReverseInvalidVersion;
	}

	/**
	 * @return the averagePingTime
	 */
	public virtual double GetAveragePingTime() {
		return averagePingTime;
	}
	
	/**
	 * @return The ping time for purposes of retransmissions.
	 */
	public virtual double GetAveragePingTimeCorrected() {
		return averagePingTimeCorrected;
	}

	/**
	 * @return the getRoutingBackedOffUntil
	 */
	public virtual long GetRoutingBackedOffUntil(bool realTime) {
		return realTime ? routingBackedOffUntilRT : routingBackedOffUntilBulk;
	}

	/**
	 * @return the location
	 */
	public virtual double GetLocation() {
		return location;
	}

	public virtual double[] GetPeersLocation() {
		return peersLocation;
	}
	
	/**
	 * @return the peerAddress, in its preferred string format.
	 */
	public virtual string GetPeerAddress() {
		return peerAddress;
	}

	/**
	 * @return the peer address, in numerical form, or null if not known.
	 */
	public virtual string GetPeerAddressNumerical() {
		return peerAddressNumerical;
	}

	/**
	 * @return the peer address, as raw bytes, or null if not known.
	 */
	public virtual byte[] GetPeerAddressBytes() {
		return peerAddressBytes;
	}

	/**
	 * @return the peerPort
	 */
	public virtual int GetPeerPort() {
		return peerPort;
	}
	
	/**
	 * @return the string representation of peerAddress and peerPort
	 */
	public virtual string GetPeerAddressAndPort() {
		if(peerAddressBytes != null && peerAddressBytes.Length == 16) { // IPv6 address have [] around
			return '[' + peerAddress + "]:" + peerPort;
		} else {
			return peerAddress + ':' + peerPort;
		}
	}

	/**
	 * @return the routingBackoffLength
	 */
	public virtual long GetRoutingBackoffLength(bool realTime) {
		return realTime ? routingBackoffLengthRT : routingBackoffLengthBulk;
	}

	/**
	 * @return the statusCSSName
	 */
	public virtual string GetStatusCSSName() {
		return statusCSSName;
	}

	/**
	 * @return the statusName
	 */
	public virtual string GetStatusName() {
		return statusName;
	}

	/**
	 * @return the statusValue
	 */
	public virtual int GetStatusValue() {
		return statusValue;
	}

	/**
	 * @return the version
	 */
	public virtual string GetVersion() {
		return version;
	}

	/**
	 * @return the connected
	 */
	public virtual bool IsConnected() {
		return connected;
	}

	/**
	 * @return the routable
	 */
	public virtual bool IsRoutable() {
		return routable;
	}

	/**
	 * @return the isFetchingARK
	 */
	public virtual bool IsFetchingARK() {
		return isFetchingARK;
	}

	/**
	 * @return the isOpennet
	 */
	public virtual bool IsOpennet() {
		return isOpennet;
	}

	/**
	 * @return the simpleVersion
	 */
	public virtual int GetSimpleVersion() {
		return simpleVersion;
	}

	public override string ToString() {
		return statusName + ' ' + GetPeerAddressAndPort() + ' ' + location + ' ' + version + " RT backoff: " + routingBackoffLengthRT + " (" + (Math.Max(routingBackedOffUntilRT - Java.CurrentTimeMillis(), 0)) + " ) bulk backoff: " + routingBackoffLengthBulk + " (" + (Math.Max(routingBackedOffUntilBulk - Java.CurrentTimeMillis(), 0)) + ')';
	}

	public int GetHashCode() {
		return hashCode;
	}

	public virtual double GetPReject() {
		return pReject;
	}

	public virtual long GetTotalInputBytes() {
		return totalBytesIn;
	}
	
	public virtual long GetTotalOutputBytes() {
		return totalBytesOut;
	}

	public virtual long GetTotalInputSinceStartup() {
		return totalBytesInSinceStartup;
	}
	
	public virtual long GetTotalOutputSinceStartup() {
		return totalBytesOutSinceStartup;
	}
	
	public virtual double GetPercentTimeRoutableConnection() {
		return percentTimeRoutableConnection;
	}

	public virtual PacketThrottle GetThrottle() {
		return throttle;
	}

	public virtual long GetClockDelta() {
		return clockDelta;
	}
	
	public virtual bool RecordStatus() {
		return recordStatus;
	}

	public virtual bool IsSeedServer() {
		return isSeedServer;
	}

	public virtual bool IsSeedClient() {
		return isSeedClient;
	}
	
	public virtual bool IsSearchable() {
		return isSearchable;
	}
	
	public virtual long GetResendBytesSent() {
		return resendBytesSent;
	}
	
	public virtual int GetReportedUptimePercentage() {
		return reportedUptimePercentage;
	}

	public virtual double GetSelectionRate() {
		return selectionRate;
	}
}
