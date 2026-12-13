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
using DECODED = Freenet.IO.Comm.IIncomingPacketFilter.DECODED;

namespace Freenet.IO.Comm;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class IncomingPacketFilterImpl : IIncomingPacketFilter {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(IncomingPacketFilterImpl));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	private FNPPacketMangler mangler;
	private NodeCrypto crypto;
	private Freenet.Node.Node node;
	private readonly EntropySource fnpTimingSource;

	public IncomingPacketFilterImpl(FNPPacketMangler mangler, Freenet.Node.Node node, NodeCrypto crypto) {
		this.mangler = mangler;
		this.node = node;
		this.crypto = crypto;
		fnpTimingSource = new EntropySource();
	}

	public virtual bool IsDisconnected(IPeerContext context) {
		if(context == null) return false;
		return !context.IsConnected();
	}
	
	private static readonly AtomicLong successfullyDecodedPackets = new AtomicLong();
	private static readonly AtomicLong failedDecodePackets = new AtomicLong();
	
	public static long[] GetDecodedPackets() {
		if(!logMINOR) return null;
		long decoded = successfullyDecodedPackets.Get();
		long failed = failedDecodePackets.Get();
		return new long[] { decoded, decoded+failed };
	}

	public virtual DECODED Process(byte[] buf, int offset, int length, Peer peer, long now) {
		if(logMINOR) Logger.Minor(this, "Packet length "+length+" from "+peer);
		node.GetRandom().AcceptTimerEntropy(fnpTimingSource, 0.25);
		PeerNode opn = node.GetPeers().GetByPeer(peer, mangler);

		if(opn != null) {
			if(opn.HandleReceivedPacket(buf, offset, length, now, peer)) {
				if(logMINOR) successfullyDecodedPackets.IncrementAndGet();
				return DECODED.DECODED;
			}
		} else {
			Logger.Normal(this, "Got packet from unknown address");
		}
		DECODED decoded = mangler.Process(buf, offset, length, peer, opn, now);
		if(decoded == DECODED.DECODED) {
			if(logMINOR) successfullyDecodedPackets.IncrementAndGet();
		} else if(decoded == DECODED.NOT_DECODED) {
			
			foreach (PeerNode pn in crypto.GetPeerNodes()) {
				if(pn == opn) continue;
				if(pn.HandleReceivedPacket(buf, offset, length, now, peer)) {
					if(logMINOR) successfullyDecodedPackets.IncrementAndGet();
					return DECODED.DECODED;
				}
			}
			
			if(logMINOR) failedDecodePackets.IncrementAndGet();
		}
		return decoded;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate() {
			}
		
	}
}
