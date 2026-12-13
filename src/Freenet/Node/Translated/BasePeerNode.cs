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
using LocalAddressException = Freenet.IO.Comm.Peer.LocalAddressException;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/** Base interface for PeerNode, for purposes of the transport layer. Will be overridden
 * for unit tests to simplify testing. 
 * @author toad
 */
public partial interface IBasePeerNode : IPeerContext {

	SessionKey GetCurrentKeyTracker();

	SessionKey GetPreviousKeyTracker();

	SessionKey GetUnverifiedKeyTracker();

	void ReceivedPacket(bool dontLog, bool dataPacket);

	void Verified(SessionKey s);

	void StartRekeying();

	void MaybeRekey();

	void ReportIncomingBytes(int length);

	void ReportOutgoingBytes(int length);
	
	IDecodingMessageGroup StartProcessingDecryptedMessages(int count);
	
	void ReportPing(long rt);

	double AveragePingTime();

	void WakeUpSender();

	int GetMaxPacketSize();

	PeerMessageQueue GetMessageQueue();

	bool ShouldPadDataPackets();

	void SendEncryptedPacket(byte[] data) ;

	void SentPacket();

	bool ShouldThrottle();

	void SentThrottledBytes(int length);

	void OnNotificationOnlyPacketSent(int length);

	void ResentBytes(int bytesToResend);

	JavaRandom PaddingGen();

	void HandleMessage(Message msg);

	/** Average ping time incorporating variance, calculated like TCP SRTT, as with RFC 2988. */
	double AveragePingTimeCorrected();

	/** Double the RTT when we resend a packet. */
	void BackoffOnResend();

	/** Report when a packet was acked. */
	void ReceivedAck(long currentTimeMillis);
}
