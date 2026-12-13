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
using LocalAddressException = Freenet.IO.Comm.Peer.LocalAddressException;
using AddedAcks = Freenet.Node.NewPacketFormatKeyContext.AddedAcks;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class NewPacketFormat : IPacketFormat {

	private const int HMAC_LENGTH = 10;
	// FIXME Use a more efficient structure - int[] or maybe just a big byte[].
	// FIXME increase this significantly to let it ride over network interruptions.
	private const int NUM_SEQNUMS_TO_WATCH_FOR = 1024;
	// FIXME This should be globally allocated according to available memory etc. For links with
	// high bandwidth and high latency, and lots of memory, a much bigger buffer would be helpful.
	private static readonly int MAX_RECEIVE_BUFFER_SIZE = 256 * 1024;
	private const int MSG_WINDOW_SIZE = 65536;
	private const int NUM_MESSAGE_IDS = 268435456;
	internal const long NUM_SEQNUMS = 2147483648L;
	private static readonly long MAX_MSGID_BLOCK_TIME = ((long)(10) * 60000);
	private const int MAX_ACKS = 500;
	internal static bool DO_KEEPALIVES = true;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NewPacketFormat));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NewPacketFormat));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	private readonly IBasePeerNode pn;

	/** The actual buffer of outgoing messages that have not yet been acked.
	 * LOCKING: Protected by sendBufferLock. */
	private readonly IList<IDictionary<int, MessageWrapper>> startedByPrio;
	/** The next message ID for outgoing messages.
	 * LOCKING: Protected by (this). */
	private int nextMessageID;
	/** The first message id that hasn't been acked by the receiver.
	 * LOCKING: Protected by (this). */
	private int messageWindowPtrAcked;
	/** All messages that have been acked (we remove those which are out of window to
	 * limit space usage).
	 * LOCKING: Protected by (this). */
	private readonly SparseBitmap ackedMessages = new SparseBitmap();

	private readonly IDictionary<int, PartiallyReceivedBuffer> receiveBuffers = new JavaHashMap<int, PartiallyReceivedBuffer>();
	private readonly IDictionary<int, SparseBitmap> receiveMaps = new JavaHashMap<int, SparseBitmap>();
	/** The first message id that hasn't been fully received */
	private int messageWindowPtrReceived;
	private readonly SparseBitmap receivedMessages= new SparseBitmap();

	/** How much of our receive buffer have we used? Equal to how much is used of the
	 * sender's send buffer. The receive buffer is actually implemented in receiveBuffers.
	 * LOCKING: Protected by receiveBufferSizeLock. */
	private int receiveBufferUsed = 0;
	/** How much of the other side's buffer have we used? Or alternatively, how much space
	 * have we used in our send buffer, namely startedByPrio? 
	 * LOCKING: Protected by sendBufferLock */
	private int sendBufferUsed = 0;
	/** Lock protecting buffer usage counters, and the buffer itself (startedByPrio). 
	 * MUST BE TAKEN LAST. 
	 * Justification: The outgoing buffer and the buffer usage should be protected by 
	 * the same lock, for consistency. The buffer usage and the connection status must
	 * be protected by the same lock, so we don't send packets when we are disconnected 
	 * and get race conditions in onDisconnect(). The incoming buffer estimate could be
	 * separated in theory. */
	private readonly object sendBufferLock = new object();
	/** Lock protecting the size of the receive buffer. */
	private readonly object receiveBufferSizeLock = new object();
	
	private long timeLastSentPacket;
	private long timeLastSentPayload;

	internal NewPacketFormat(IBasePeerNode pn, int ourInitialMsgID, int theirInitialMsgID) {
		this.pn = pn;

		startedByPrio = new List<IDictionary<int, MessageWrapper>>(DMT.NUM_PRIORITIES);
		for(int i = 0; i < DMT.NUM_PRIORITIES; i++) {
			startedByPrio.JAdd(new JavaHashMap<int, MessageWrapper>());
		}

		// Make sure the numbers are within the ranges we want
		ourInitialMsgID = (ourInitialMsgID & 0x7FFFFFFF) % NUM_MESSAGE_IDS;
		theirInitialMsgID = (theirInitialMsgID & 0x7FFFFFFF) % NUM_MESSAGE_IDS;

		nextMessageID = ourInitialMsgID;
		messageWindowPtrAcked = ourInitialMsgID;
		messageWindowPtrReceived = theirInitialMsgID;
	}

	public virtual bool HandleReceivedPacket(byte[] buf, int offset, int length, long now, Peer replyTo) {
		NPFPacket packet = null;
		SessionKey s = null;
		for(int i = 0; i < 3; i++) {
			if(i == 0) {
				s = pn.GetCurrentKeyTracker();
			} else if (i == 1) {
				s = pn.GetPreviousKeyTracker();
			} else {
				s = pn.GetUnverifiedKeyTracker();
			}
			if(s == null) continue;
			packet = TryDecipherPacket(buf, offset, length, s);
			if(packet != null) {
				if(logDEBUG) Logger.Debug(this, "Decrypted packet with tracker " + i);
				break;
			}
		}
		if(packet == null) {
			if(logMINOR) Logger.Minor(this, "Could not decrypt received packet");
			return false;
		}

		pn.ReceivedPacket(false, true);
		pn.Verified(s);
		pn.MaybeRekey();
		pn.ReportIncomingBytes(length);

		IList<byte[]> finished = HandleDecryptedPacket(packet, s);
		if(logMINOR && !finished.JIsEmpty()) 
			Logger.Minor(this, "Decoded messages: "+finished.Size());
		IDecodingMessageGroup group = pn.StartProcessingDecryptedMessages(finished.Size());
		foreach (byte[] buffer in finished) {
			group.ProcessDecryptedMessage(buffer, 0, buffer.Length, 0);
		}
		group.Complete();

		return true;
	}

	internal virtual IList<byte[]> HandleDecryptedPacket(NPFPacket packet, SessionKey sessionKey) {
		IList<byte[]> fullyReceived = new JavaLinkedList<byte[]>();

		NewPacketFormatKeyContext keyContext = sessionKey.packetContext;
		foreach (int ack in packet.GetAcks()) {
			keyContext.Ack(ack, pn, sessionKey);
		}
		
		bool dontAck = false;
		bool wakeUp = false;
		if(packet.GetError() || packet.GetFragments().JIsEmpty()) {
			if(logMINOR) Logger.Minor(this, "Not acking because " + (packet.GetError() ? "error" : "no fragments"));
			dontAck = true;
		}
		IList<byte[]> l = packet.GetLossyMessages();
		if(l != null && !l.JIsEmpty())
		{
		    List<Message> lossyMessages = new List<Message>(l.Size());
			foreach (byte[] buf in l) {
				// FIXME factor out parsing once we are sure these are not bogus.
				// For now we have to be careful.
				Message msg = Message.DecodeMessageLax(buf, pn, 0);
				if(msg == null) {
					lossyMessages.Clear();
					break;
				}
				if(!msg.GetSpec().IsLossyPacketMessage()) {
					lossyMessages.Clear();
					break;
				}
				lossyMessages.JAdd(msg);
			}
			// Handle them *before* the rest.
			if(logMINOR && !lossyMessages.JIsEmpty()) Logger.Minor(this, "Successfully parsed "+lossyMessages.Size()+" lossy packet messages");
			foreach (Message msg in lossyMessages)
				pn.HandleMessage(msg);
		}
		foreach (MessageFragment fragment in packet.GetFragments()) {
			if(messageWindowPtrReceived + MSG_WINDOW_SIZE > NUM_MESSAGE_IDS) {
				int upperBound = (messageWindowPtrReceived + MSG_WINDOW_SIZE) % NUM_MESSAGE_IDS;
				if((fragment.messageID > upperBound) && (fragment.messageID < messageWindowPtrReceived)) {
					if(logMINOR) Logger.Minor(this, "Received message "+fragment.messageID+" outside window, acking");
					continue;
				}
			} else {
				int upperBound = messageWindowPtrReceived + MSG_WINDOW_SIZE;
				if(!((fragment.messageID >= messageWindowPtrReceived) && (fragment.messageID < upperBound))) {
					if(logMINOR) Logger.Minor(this, "Received message "+fragment.messageID+" outside window, acking");
					continue;
				}
			}
			lock (receivedMessages) {
				if(receivedMessages.JContains(fragment.messageID, fragment.messageID)) continue;
			}

			PartiallyReceivedBuffer recvBuffer = receiveBuffers.JGet(fragment.messageID);
			SparseBitmap recvMap = receiveMaps.JGet(fragment.messageID);
			if(recvBuffer == null) {
				if(logMINOR) Logger.Minor(this, "Message id " + fragment.messageID + ": Creating buffer");

				recvBuffer = new PartiallyReceivedBuffer(this);
				if(fragment.firstFragment) {
					if(!recvBuffer.SetMessageLength(fragment.messageLength)) {
						dontAck = true;
						continue;
					}
				} else {
					lock (receiveBufferSizeLock) {
						if((receiveBufferUsed + fragment.fragmentLength) > MAX_RECEIVE_BUFFER_SIZE) {
							if(logMINOR) Logger.Minor(this, "Could not create buffer, would excede max size");
							dontAck = true;
							continue;
						}
					}
				}

				recvMap = new SparseBitmap();
				receiveBuffers.JPut(fragment.messageID, recvBuffer);
				receiveMaps.JPut(fragment.messageID, recvMap);
			} else {
				if(fragment.firstFragment) {
					if(!recvBuffer.SetMessageLength(fragment.messageLength)) {
						dontAck = true;
						continue;
					}
				}
			}

			if(!recvBuffer.JAdd(fragment.fragmentData, fragment.fragmentOffset)) {
				dontAck = true;
				continue;
			}
			if(fragment.fragmentLength == 0) {
				Logger.Warning(this, "Received fragment of length 0");
				continue;
			}
			recvMap.JAdd(fragment.fragmentOffset, fragment.fragmentOffset + fragment.fragmentLength - 1);
			if((recvBuffer.messageLength != -1) && recvMap.JContains(0, recvBuffer.messageLength - 1)) {
				receiveBuffers.JRemove(fragment.messageID);
				receiveMaps.JRemove(fragment.messageID);

				lock (receivedMessages) {
					if(receivedMessages.JContains(fragment.messageID, fragment.messageID)) continue;
					receivedMessages.JAdd(fragment.messageID, fragment.messageID);

					int oldWindow = messageWindowPtrReceived;
					while(receivedMessages.JContains(messageWindowPtrReceived, messageWindowPtrReceived)) {
						messageWindowPtrReceived++;
						if(messageWindowPtrReceived == NUM_MESSAGE_IDS) messageWindowPtrReceived = 0;
					}

					if(messageWindowPtrReceived < oldWindow) {
						receivedMessages.Remove(oldWindow, NUM_MESSAGE_IDS - 1);
						receivedMessages.Remove(0, messageWindowPtrReceived);
					} else {
						receivedMessages.Remove(oldWindow, messageWindowPtrReceived);
					}
				}

				lock (receiveBufferSizeLock) {
					receiveBufferUsed -= recvBuffer.messageLength;
					if(logDEBUG) Logger.Debug(this, "Removed " + recvBuffer.messageLength + " from buffer. Total is now " + receiveBufferUsed);
				}

				fullyReceived.JAdd(recvBuffer.buffer);
				
				if(logMINOR) Logger.Minor(this, "Message id " + fragment.messageID + ": Completed");
			} else {
				if(logDEBUG) Logger.Debug(this, "Message id " + fragment.messageID + ": " + recvMap);
			}
		}

		if(!dontAck) {
			int seqno = packet.GetSequenceNumber();
			int acksQueued = keyContext.QueueAck(seqno);
			bool addedAck = acksQueued >= 0;
			if(acksQueued > MAX_ACKS)
				wakeUp = true;
			if(addedAck) {
				if(!wakeUp) {
					lock (receiveBufferSizeLock) {
						if(receiveBufferUsed > MAX_RECEIVE_BUFFER_SIZE / 2)
							wakeUp = true;
					}
				}
				if(wakeUp)
					pn.WakeUpSender();
			}
		}


		return fullyReceived;
	}

	private NPFPacket TryDecipherPacket(byte[] buf, int offset, int length, SessionKey sessionKey) {
		NewPacketFormatKeyContext keyContext = sessionKey.packetContext;
		// Create the watchlist if the key has changed
		if(keyContext.seqNumWatchList == null) {
			if(logMINOR) Logger.Minor(this, "Creating watchlist starting at " + keyContext.watchListOffset);
			
			keyContext.seqNumWatchList = JavaArrays.NewJagged<byte>(NUM_SEQNUMS_TO_WATCH_FOR, 4);

			int seqNum = keyContext.watchListOffset;
			for(int i = 0; i < keyContext.seqNumWatchList.Length; i++) {
				keyContext.seqNumWatchList[i] = NewPacketFormat.EncryptSequenceNumber(seqNum++, sessionKey);
				if(seqNum < 0) seqNum = 0;
			}
		}

		// Move the watchlist if needed
		int highestReceivedSeqNum;
		lock (this) {
			highestReceivedSeqNum = keyContext.highestReceivedSeqNum;
		}
		// The entry for the highest received sequence number is kept in the middle of the list
		int oldHighestReceived = (int) ((0L + keyContext.watchListOffset + (keyContext.seqNumWatchList.Length / 2)) % NUM_SEQNUMS);
		if(SeqNumGreaterThan(highestReceivedSeqNum, oldHighestReceived, 31)) {
			int moveBy;
			if(highestReceivedSeqNum > oldHighestReceived) {
				moveBy = highestReceivedSeqNum - oldHighestReceived;
			} else {
				moveBy = ((int) (NUM_SEQNUMS - oldHighestReceived)) + highestReceivedSeqNum;
			}

			if(moveBy > keyContext.seqNumWatchList.Length) {
				Logger.Warning(this, "Moving watchlist pointer by " + moveBy);
			} else if(moveBy < 0) {
				Logger.Warning(this, "Tried moving watchlist pointer by " + moveBy);
				moveBy = 0;
			} else {
				if(logDEBUG) Logger.Debug(this, "Moving watchlist pointer by " + moveBy);
			}

			int seqNum = (int) ((0L + keyContext.watchListOffset + keyContext.seqNumWatchList.Length) % NUM_SEQNUMS);
			for(int i = keyContext.watchListPointer; i < (keyContext.watchListPointer + moveBy); i++) {
				keyContext.seqNumWatchList[i % keyContext.seqNumWatchList.Length] = EncryptSequenceNumber(seqNum++, sessionKey);
				if(seqNum < 0) seqNum = 0;
			}

			keyContext.watchListPointer = (keyContext.watchListPointer + moveBy) % keyContext.seqNumWatchList.Length;
			keyContext.watchListOffset = (int) ((0L + keyContext.watchListOffset + moveBy) % NUM_SEQNUMS);
		}

		for(int i = 0; i < keyContext.seqNumWatchList.Length; i++) {
			int index = (keyContext.watchListPointer + i) % keyContext.seqNumWatchList.Length;
			if (!Fields.ByteArrayEqual(
						buf, keyContext.seqNumWatchList[index],
						offset + HMAC_LENGTH, 0,
						keyContext.seqNumWatchList[index].Length))
				continue;
			
			int sequenceNumber = (int) ((0L + keyContext.watchListOffset + i) % NUM_SEQNUMS);
			if(logDEBUG) Logger.Debug(this, "Received packet matches sequence number " + sequenceNumber);
			NPFPacket p = DecipherFromSeqnum(buf, offset, length, sessionKey, sequenceNumber);
			if(p != null) {
				if(logMINOR) Logger.Minor(this, "Received packet " + p.GetSequenceNumber()+" on "+sessionKey);
				return p;
			}
		}

		return null;
	}

	/** Must NOT modify buf contents. */
	private NPFPacket DecipherFromSeqnum(byte[] buf, int offset, int length, SessionKey sessionKey, int sequenceNumber) {
		IBlockCipher ivCipher = sessionKey.ivCipher;

		byte[] IV = new byte[ivCipher.GetBlockSize() / 8];
		Array.Copy(sessionKey.ivNonce, 0, IV, 0, IV.Length);
		IV[IV.Length - 4] = (byte) (sequenceNumber >>> 24);
		IV[IV.Length - 3] = (byte) (sequenceNumber >>> 16);
		IV[IV.Length - 2] = (byte) (sequenceNumber >>> 8);
		IV[IV.Length - 1] = (byte) (sequenceNumber);

		ivCipher.Encipher(IV, IV);

		byte[] payload = JavaArrays.CopyOfRange(buf, offset + HMAC_LENGTH, offset + length);
		byte[] hash = JavaArrays.CopyOfRange(buf, offset, offset + HMAC_LENGTH);
		byte[] localHash = JavaArrays.CopyOf(HMAC.MacWithSHA256(sessionKey.hmacKey, payload), HMAC_LENGTH);
		if (!MessageDigest.IsEqual(hash, localHash)) {
			if (logMINOR) {
				Logger.Minor(this, "Failed to validate the HMAC using TrackerID="+sessionKey.trackerID);
			}

			return null;
		}

		PCFBMode payloadCipher = PCFBMode.Create(sessionKey.incommingCipher, IV);
		payloadCipher.BlockDecipher(payload, 0, payload.Length);

		NPFPacket p = NPFPacket.Create(payload, pn);

		NewPacketFormatKeyContext keyContext = sessionKey.packetContext;
		lock (this) {
			if(SeqNumGreaterThan(sequenceNumber, keyContext.highestReceivedSeqNum, 31)) {
				keyContext.highestReceivedSeqNum = sequenceNumber;
			}
		}

		return p;
	}

	private bool SeqNumGreaterThan(long i1, long i2, int serialBits) {
		//halfValue is half the window of possible numbers, so this returns true if the distance from
		//i2->i1 is smaller than i1->i2. See RFC1982 for details and limitations.

		long halfValue = (long) Math.Pow(2, serialBits - 1);
		return (((i1 < i2) && ((i2 - i1) > halfValue)) || ((i1 > i2) && (i1 - i2 < halfValue)));
	}

	internal static byte[] EncryptSequenceNumber(int seqNum, SessionKey sessionKey) {
		byte[] seqNumBytes = new byte[4];
		seqNumBytes[0] = (byte) (seqNum >>> 24);
		seqNumBytes[1] = (byte) (seqNum >>> 16);
		seqNumBytes[2] = (byte) (seqNum >>> 8);
		seqNumBytes[3] = (byte) (seqNum);

		IBlockCipher ivCipher = sessionKey.ivCipher;

		byte[] IV = new byte[ivCipher.GetBlockSize() / 8];
		Array.Copy(sessionKey.ivNonce, 0, IV, 0, IV.Length);
		Array.Copy(seqNumBytes, 0, IV, IV.Length - seqNumBytes.Length, seqNumBytes.Length);
		ivCipher.Encipher(IV, IV);

		PCFBMode cipher = PCFBMode.Create(sessionKey.incommingCipher, IV);
		cipher.BlockEncipher(seqNumBytes, 0, seqNumBytes.Length);

		return seqNumBytes;
	}

	public virtual bool MaybeSendPacket(long now, bool ackOnly)
	{
		SessionKey sessionKey = pn.GetPreviousKeyTracker();
		if(sessionKey != null) {
			// Try to sent an ack-only packet.
			if(MaybeSendPacket(true, sessionKey)) return true;
		}
		sessionKey = pn.GetUnverifiedKeyTracker();
		if(sessionKey != null) {
			// Try to sent an ack-only packet.
			if(MaybeSendPacket(true, sessionKey)) return true;
		}
		sessionKey = pn.GetCurrentKeyTracker();
		if(sessionKey == null) {
			Logger.Warning(this, "No key for encrypting hash");
			return false;
		}
		return MaybeSendPacket(ackOnly, sessionKey);
	}
	
	internal virtual bool MaybeSendPacket(bool ackOnly, SessionKey sessionKey)
	{
		int maxPacketSize = pn.GetMaxPacketSize();
		NewPacketFormatKeyContext keyContext = sessionKey.packetContext;

		NPFPacket packet = CreatePacket(maxPacketSize - HMAC_LENGTH, pn.GetMessageQueue(), sessionKey, ackOnly);
		if(packet == null) return false;

		int paddedLen = packet.GetLength() + HMAC_LENGTH;
		if(pn.ShouldPadDataPackets()) {
			int packetLength = paddedLen;
			if(logDEBUG) Logger.Debug(this, "Pre-padding length: " + packetLength);

			if(packetLength < 64) {
				paddedLen = 64 + pn.PaddingGen().NextInt(32);
			} else {
				paddedLen = ((packetLength + 63) / 64) * 64;
				if(paddedLen < maxPacketSize) {
					paddedLen += pn.PaddingGen().NextInt(Math.Min((int)64, maxPacketSize - paddedLen));
				} else if((packetLength <= maxPacketSize) && (paddedLen > maxPacketSize)) {
					paddedLen = maxPacketSize;
				}
			}
		}

		byte[] data = new byte[paddedLen];
		packet.ToBytes(data, HMAC_LENGTH, pn.PaddingGen());

		IBlockCipher ivCipher = sessionKey.ivCipher;

		byte[] IV = new byte[ivCipher.GetBlockSize() / 8];
		Array.Copy(sessionKey.ivNonce, 0, IV, 0, IV.Length);
		Array.Copy(data, HMAC_LENGTH, IV, IV.Length - 4, 4);

		ivCipher.Encipher(IV, IV);

		PCFBMode payloadCipher = PCFBMode.Create(sessionKey.outgoingCipher, IV);
		payloadCipher.BlockEncipher(data, HMAC_LENGTH, paddedLen - HMAC_LENGTH);

		//Add hash
		byte[] text = new byte[paddedLen - HMAC_LENGTH];
		Array.Copy(data, HMAC_LENGTH, text, 0, text.Length);

		byte[] hash = HMAC.MacWithSHA256(sessionKey.hmacKey, text);

		Array.Copy(hash, 0, data, 0, HMAC_LENGTH);

		try {
			if(logMINOR) {
				string fragments = null;
				foreach (MessageFragment frag in packet.GetFragments()) {
					if(fragments == null) fragments = JavaString.ValueOf(frag.messageID);
					else fragments = fragments + ", " + frag.messageID;
					fragments += " ("+frag.fragmentOffset+"->"+(frag.fragmentOffset+frag.fragmentLength-1)+")";
				}

				Logger.Minor(this, "Sending packet " + packet.GetSequenceNumber() + " ("
				                + data.Length + " bytes) with fragments " + fragments + " and "
				                + packet.GetAcks().Size() + " acks on "+this);
			}
			pn.SendEncryptedPacket(data);
		} catch (LocalAddressException e) {
			Logger.Error(this, "Caught exception while sending packet", e);
			return false;
		}
		
		packet.OnSent(data.Length, pn);

		if(!packet.GetFragments().JIsEmpty()) {
			keyContext.Sent(packet.GetSequenceNumber(), packet.GetLength());
		}

		long now = Java.CurrentTimeMillis();
		pn.SentPacket();
		pn.ReportOutgoingBytes(data.Length);
		if(pn.ShouldThrottle()) {
			pn.SentThrottledBytes(data.Length);
		}
		if(packet.GetFragments().JIsEmpty()) {
			pn.OnNotificationOnlyPacketSent(data.Length);
		}
		
		lock (this) {
			if(timeLastSentPacket < now) timeLastSentPacket = now;
			if(!packet.GetFragments().JIsEmpty()) {
				if(timeLastSentPayload < now) timeLastSentPayload = now;
			}
		}

		return true;
	}

	internal virtual NPFPacket CreatePacket(int maxPacketSize, PeerMessageQueue messageQueue, SessionKey sessionKey, bool ackOnly) {
		
		CheckForLostPackets();
		
		NPFPacket packet = new NPFPacket();
		SentPacket sentPacket = new SentPacket(this, sessionKey);
		
		bool mustSend = false;
		long now = Java.CurrentTimeMillis();
		
		NewPacketFormatKeyContext keyContext = sessionKey.packetContext;
		
		AddedAcks moved = keyContext.AddAcks(packet, maxPacketSize, now);
		if(moved != null && moved.anyUrgentAcks) {
			if(logDEBUG) Logger.Debug(this, "Must send because urgent acks");
			mustSend = true;
		}
		
		int numAcks = packet.CountAcks();
		
		if(numAcks > MAX_ACKS) {
			mustSend = true;
		}
		
		if(numAcks > 0) {
			if(logDEBUG) Logger.Debug(this, "Added acks for "+this+" for "+pn.ShortToString());
		}
		
		if(!ackOnly) {
			
			bool addedFragments = false;
			
			lock (sendBufferLock) {
				// Always finish what we have started before considering sending more packets.
				// Anything beyond this is beyond the scope of NPF and is PeerMessageQueue's job.
				foreach (IDictionary<int, MessageWrapper> started in startedByPrio) {
					//Try to finish messages that have been started
					IRemovableIterator<MessageWrapper> it = started.ValuesIterator();
					while (it.HasNext() && packet.GetLength() < maxPacketSize) {
						MessageWrapper wrapper = it.Next();
						while (packet.GetLength() < maxPacketSize) {
							MessageFragment frag = wrapper.GetMessageFragment(maxPacketSize - packet.GetLength());
							if (frag == null) break;
							mustSend = true;
							addedFragments = true;
							packet.AddMessageFragment(frag);
							sentPacket.AddFragment(frag);
						}
					}
				}
			}
			
			if(addedFragments) {
				if(logDEBUG) Logger.Debug(this, "Added fragments for "+this+" (must send)");
			}
			
		}
		
		if((!mustSend) && packet.GetLength() >= (maxPacketSize * 4 / 5)) {
			if(logDEBUG) Logger.Debug(this, "Must send because packet is big on acks alone");
			// Lots of acks to send, send a packet.
			mustSend = true;
		}
		
		if((!ackOnly) && (!mustSend)) {
			if(messageQueue.MustSendNow(now) || messageQueue.MustSendSize(packet.GetLength(), maxPacketSize)) {
				if(logDEBUG) Logger.Debug(this, "Must send because of message queue");
				mustSend = true;
			}
		}
		
		if((!mustSend) && numAcks > 0) {
			int maxSendBufferSize = MaxSendBufferSize();
			lock (sendBufferLock) {
				if(sendBufferUsed > maxSendBufferSize / 2) {
					if(logDEBUG) Logger.Debug(this, "Must send because other side buffer size is "+sendBufferUsed);
					mustSend = true;
				}
			}

		}
		
		bool checkedCanSend = false;
		bool cantSend = false;
		
		bool mustSendKeepalive = false;
		
		if(DO_KEEPALIVES) {
			lock (this) {
				if(!mustSend) {
					if(now - timeLastSentPacket > Node.KEEPALIVE_INTERVAL)
						mustSend = true;
				}
				if((!ackOnly) && now - timeLastSentPayload > Node.KEEPALIVE_INTERVAL && 
						packet.GetFragments().JIsEmpty())
					mustSendKeepalive = true;
			}
		}
		
		if(mustSendKeepalive) {
			if(!checkedCanSend)
				cantSend = !CanSend(sessionKey);
			checkedCanSend = true;
			if(!cantSend) {
				mustSend = true;
			}
		}
		
		if(!mustSend) {
			if(moved != null) {
				moved.Abort();
			}
			return null;
		}
		
		if(ackOnly && numAcks == 0) return null;
		
		if((!ackOnly) && (!cantSend)) {

			for(int i = 0; i < startedByPrio.Size(); i++) {
					//Add messages from the message queue
					while ((packet.GetLength() + 10) < maxPacketSize) { //Fragment header is max 9 bytes, allow min 1 byte data

						if (!checkedCanSend) {
							// Check in advance to avoid reordering message items.
							cantSend = !CanSend(sessionKey);
						}
						checkedCanSend = false;
						if (cantSend) break;
						bool wasGeneratedPing = false;

						MessageItem item = messageQueue.GrabQueuedMessageItem(i);
						if (item == null) {
							if (mustSendKeepalive && packet.NoFragments()) {
								// Create a ping for keepalive purposes.
								// It will be acked, this ensures both sides don't timeout.
								Message msg;
								lock (this) {
									msg = DMT.CreateFNPPing(pingCounter++);
								}
								item = new MessageItem(msg, null, null);
								item.SetDeadline(now + PacketSender.MAX_COALESCING_DELAY);
								wasGeneratedPing = true;
								// Should we report this on the PeerNode's stats? We'd need to run a job off-thread, so probably not worth it.
							} else {
								break;
							}
						}

						int messageID = GetMessageID();
						if (messageID == -1) {
							// CONCURRENCY: This will fail sometimes if we send messages to the same peer from different threads.
							// This doesn't happen at the moment because we use a single PacketSender for all ports and all peers.
							// We might in future split it across multiple threads but it'd be best to keep the same peer on the same thread.
							Logger.Error(this, "No availiable message ID, requeuing and sending packet (we already checked didn't we???)");
							if (!wasGeneratedPing) {
								messageQueue.PushfrontPrioritizedMessageItem(item);
								// No point adding to queue if it's just a ping:
								//  We will try again next time.
								//  But odds are the connection is broken and the other side isn't responding...
							}
							goto fragments_break;
						}

						if (logDEBUG)
							Logger.Debug(this, "Allocated " + messageID + " for " + item + " for " + this);

						MessageWrapper wrapper = new MessageWrapper(item, messageID);
						MessageFragment frag = wrapper.GetMessageFragment(maxPacketSize - packet.GetLength());
						if (frag == null) {
							messageQueue.PushfrontPrioritizedMessageItem(item);
							break;
						}
						packet.AddMessageFragment(frag);
						sentPacket.AddFragment(frag);

						//Priority of the one we grabbed might be higher than i
						IDictionary<int, MessageWrapper> queue = startedByPrio.JGet(item.GetPriority());
						lock (sendBufferLock) {
							// CONCURRENCY: This could go over the limit if we allow createPacket() for the same node on two threads in parallel. That's probably a bad idea anyway.
							sendBufferUsed += item.buf.Length;
							if (logDEBUG)
								Logger.Debug(this, "Added " + item.buf.Length + " to remote buffer. Total is now " + sendBufferUsed + " for " + pn.ShortToString());
							queue.JPut(messageID, wrapper);
						}
					}
				 fragments_continue: ;} fragments_break: ;
		
		}

		if(packet.GetLength() == 5) return null;

		int seqNum = keyContext.AllocateSequenceNumber(pn);
		if(seqNum == -1) return null;
		packet.SetSequenceNumber(seqNum);
		
		if(logDEBUG && ackOnly) {
			Logger.Debug(this, "Sending ack-only packet length "+packet.GetLength()+" for "+this);
		} else if(logDEBUG && !ackOnly) {
			Logger.Debug(this, "Sending packet length "+packet.GetLength()+" for "+this);
		}

		if(!packet.GetFragments().JIsEmpty()) {
			keyContext.Sent(sentPacket, seqNum, packet.GetLength());
		}

		return packet;
	}
	
	private int pingCounter;

	/**
	 * Maximum message size in bytes.
	 */
	public const int MAX_MESSAGE_SIZE = 4096;
	
	private int MaxSendBufferSize() {
		return MAX_RECEIVE_BUFFER_SIZE;
	}

	public virtual long TimeCheckForLostPackets() {
		long timeCheck = long.MaxValue;
		double averageRTT = AverageRTT();
		SessionKey key = pn.GetCurrentKeyTracker();
		if(key != null)
			timeCheck = Math.Min(timeCheck, ((key.packetContext)).TimeCheckForLostPackets(averageRTT));
		key = pn.GetPreviousKeyTracker();
		if(key != null)
			timeCheck = Math.Min(timeCheck, ((key.packetContext)).TimeCheckForLostPackets(averageRTT));
		key = pn.GetUnverifiedKeyTracker();
		if(key != null)
			timeCheck = Math.Min(timeCheck, ((key.packetContext)).TimeCheckForLostPackets(averageRTT));
		return timeCheck;
	}
	
	private long TimeCheckForAcks() {
		long timeCheck = long.MaxValue;
		SessionKey key = pn.GetCurrentKeyTracker();
		if(key != null)
			timeCheck = Math.Min(timeCheck, (key.packetContext).TimeCheckForAcks());
		key = pn.GetPreviousKeyTracker();
		if(key != null)
			timeCheck = Math.Min(timeCheck, (key.packetContext).TimeCheckForAcks());
		key = pn.GetUnverifiedKeyTracker();
		if(key != null)
			timeCheck = Math.Min(timeCheck, (key.packetContext).TimeCheckForAcks());
		return timeCheck;
	}

	public virtual void CheckForLostPackets() {
		if(pn == null) return;
		double averageRTT = AverageRTT();
		long curTime = Java.CurrentTimeMillis();
		SessionKey key = pn.GetCurrentKeyTracker();
		if(key != null)
			((key.packetContext)).CheckForLostPackets(averageRTT, curTime, pn);
		key = pn.GetPreviousKeyTracker();
		if(key != null)
			((key.packetContext)).CheckForLostPackets(averageRTT, curTime, pn);
		key = pn.GetUnverifiedKeyTracker();
		if(key != null)
			((key.packetContext)).CheckForLostPackets(averageRTT, curTime, pn);
	}

	public virtual IList<MessageItem> OnDisconnect() {
		int messageSize = 0;
		IList<MessageItem> items = new List<MessageItem>();
		// LOCKING: No packet may be sent while connected = false.
		// So we guarantee that no more packets are sent by setting this here.
		lock (sendBufferLock) {
			foreach (IDictionary<int, MessageWrapper> queue in startedByPrio) {
				foreach (MessageWrapper wrapper in queue.Values) {
					items.JAdd(wrapper.GetItem());
					messageSize += wrapper.GetLength();
				}
				queue.Clear();
			}
			sendBufferUsed -= messageSize;
			// This is just a check for logging/debugging purposes.
			if(sendBufferUsed != 0) {
				Logger.Warning(this, "Possible leak in transport code: Buffer size not empty after disconnecting on "+this+" for "+pn+" after removing "+messageSize+" total was "+sendBufferUsed);
				sendBufferUsed = 0;
			}
		}
		return items;
	}
	
	/** When do we need to send a packet?
	 * @return 0 if there is anything already in flight. The time that the oldest ack was
	 * queued at plus the lesser of half the RTT or 100ms if there are acks queued. 
	 * Otherwise Long.MAX_VALUE to indicate that we need to get messages from the queue. */
	public virtual long TimeNextUrgent(bool canSend, long now) {
		long ret = long.MaxValue;
		if(canSend) {
			// Is there anything in flight?
			// Packets in flight limit applies even if there is stuff to resend.
			lock (sendBufferLock) {
				foreach (IDictionary<int, MessageWrapper> started in startedByPrio) {
					foreach (MessageWrapper wrapper in started.Values) {
						if(wrapper.AllSent()) continue;
						// We do not reset the deadline when we resend.
						// The RTO computation logic should ensure that we don't use horrible amounts of bandwidth for retransmission.
						long d = wrapper.GetItem().GetDeadline();
						if(d > 0)
							ret = Math.Min(ret, d);
						else
							Logger.Error(this, "Started sending message "+wrapper.GetItem()+" but deadline is "+d);
					}
				}
			}
		}
		// Check for acks.
		ret = Math.Min(ret, TimeCheckForAcks());
		
		if(ret > now) {
		    // Always wake up after half an RTT, check whether stuff is lost or needs ack'ing.
		    ret = Math.Min(ret, now + Math.Min((int)100, (long)AverageRTT()/2));
		    
		    if(canSend && DO_KEEPALIVES) {
		        lock (this) {
		            ret = Math.Min(ret, timeLastSentPayload + Node.KEEPALIVE_INTERVAL);
		        }
		    }
		}

		return ret;
	}
	
	public virtual long TimeSendAcks() {
		return TimeCheckForAcks();
	}
	
	public virtual bool CanSend(SessionKey tracker) {
		
		bool canAllocateID;
		
		lock (this) {
			// Check whether we can allocate a message number.
			canAllocateID = 
				!SeqNumGreaterThan(nextMessageID, (messageWindowPtrAcked + MSG_WINDOW_SIZE) % NUM_MESSAGE_IDS, 28);
		}
		
		if(canAllocateID) {
			// Check whether we need to rekey.
			if(tracker == null) return false;
			NewPacketFormatKeyContext keyContext = tracker.packetContext;
			if(!keyContext.CanAllocateSeqNum()) {
				// We can't allocate more sequence numbers because we haven't rekeyed yet
				pn.StartRekeying();
				Logger.Error(this, "Can't send because we would block on "+this);
				return false;
			}
		}
		
		if(canAllocateID) {
			int bufferUsage;
			lock (sendBufferLock) {
				bufferUsage = sendBufferUsed;
			}
			int maxSendBufferSize = MaxSendBufferSize();
			if((bufferUsage + MAX_MESSAGE_SIZE) > maxSendBufferSize) {
				if(logDEBUG) Logger.Debug(this, "Cannot send: Would exceed remote buffer size. Remote at " + bufferUsage+" max is "+maxSendBufferSize+" on "+this);
				return false;
			}

		}
		
		if(tracker != null && pn != null) {
			PacketThrottle throttle = pn.GetThrottle();
			if(throttle == null) {
				// Ignore
			} else {
				int maxPackets = (int)Math.Min(int.MaxValue, pn.GetThrottle().GetWindowSize());
				// Impose a minimum so that we don't lose the ability to send anything.
				if(maxPackets < 1) maxPackets = 1;
				NewPacketFormatKeyContext packets = tracker.packetContext;
				if(maxPackets <= packets.CountSentPackets()) {
					// FIXME some packets will be visible from the outside yet only contain acks.
					// SECURITY/INVISIBILITY: They won't count here, this is bad.
					// However, counting packets in flight, rather than bytes of messages, is the right solution:
					// 1. It's closer to what TCP does.
					// 2. It avoids needing to have an excessively high minimum window size.
					// 3. It allows us to start work on any message even if it's big, while still having reasonably accurate congestion control.
					// This prevents us from getting into a situation where we never use up the full window but can never send big messages either.
					// 4. It's closer to what we used to do (only limit big packets), which seemed to work mostly.
					// 5. It avoids some complicated headaches with PeerMessageQueue. E.g. we need to avoid requeueing.
					// 6. In spite of the issue with acks, it's probably more "invisible" on the whole, in that the number of packets is visible,
					// whereas messages are supposed to not be visible.
					// Arguably we should count bytes rather than packets.
					if(logDEBUG) Logger.Debug(this, "Cannot send because "+packets.CountSentPackets()+" in flight of limit "+maxPackets+" on "+this);
					return false;
				}
			}
		}
		
		if(!canAllocateID) {
			lock (sendBufferLock) {
				foreach (IDictionary<int, MessageWrapper> started in startedByPrio) {
					foreach (MessageWrapper wrapper in started.Values) {
						if(!wrapper.AllSent()) return true;
					}
				}
			}
		}
		
		if(logDEBUG && !canAllocateID) Logger.Debug(this, "Cannot send because cannot allocate ID on "+this);
		return canAllocateID;
	}

	private long blockedSince = -1;
	private int GetMessageID() {
		int messageID;
		lock (this) {
			if(SeqNumGreaterThan(nextMessageID, (messageWindowPtrAcked + MSG_WINDOW_SIZE) % NUM_MESSAGE_IDS, 28)) {
				if(blockedSince == -1) {
					blockedSince = Java.CurrentTimeMillis();
				} else if(Java.CurrentTimeMillis() - blockedSince > MAX_MSGID_BLOCK_TIME) {
					throw new BlockedTooLongException(Java.CurrentTimeMillis() - blockedSince);
				}
				return -1;
			}
			blockedSince = -1;
			messageID = nextMessageID++;
			if(nextMessageID == NUM_MESSAGE_IDS) nextMessageID = 0;
		}
		return messageID;
	}

	private double AverageRTT() {
		if(pn != null) {
			return pn.AveragePingTimeCorrected();
		}
		return PeerNode.MIN_RTO;
	}

	public partial class SentPacket {
		internal NewPacketFormat npf;
		internal IList<MessageWrapper> messages = new List<MessageWrapper>();
		internal IList<int[]> ranges = new List<int[]>();
		internal long sentTime;

		internal SentPacket(NewPacketFormat npf, SessionKey key) {
			this.npf = npf;
		}

		internal virtual void AddFragment(MessageFragment frag) {
			messages.JAdd(frag.wrapper);
			ranges.JAdd(new int[] { frag.fragmentOffset, frag.fragmentOffset + frag.fragmentLength - 1 });
		}

		public virtual long Acked(SessionKey key) {
			IRemovableIterator<MessageWrapper> msgIt = messages.Iterator();
			IRemovableIterator<int[]> rangeIt = ranges.Iterator();

			while(msgIt.HasNext()) {
				MessageWrapper wrapper = msgIt.Next();
				int[] range = rangeIt.Next();
				
				if(logDEBUG)
					Logger.Debug(this, "Acknowledging "+range[0]+" to "+range[1]+" on "+wrapper.GetMessageID());

				if(wrapper.Ack(range[0], range[1], npf.pn)) {
					IDictionary<int, MessageWrapper> started = npf.startedByPrio.JGet(wrapper.GetPriority());
					MessageWrapper removed = null;
					lock (npf.sendBufferLock) {
						removed = started.JRemove(wrapper.GetMessageID());
						if(removed != null) {
							int size = wrapper.GetLength();
							npf.sendBufferUsed -= size;
							if(logDEBUG) Logger.Debug(this, "Removed " + size + " from remote buffer. Total is now " + npf.sendBufferUsed);
						}
					}
					if(removed == null && logMINOR) {
						// ack() can return true more than once, it just only calls the callbacks once.
						Logger.Minor(this, "Completed message "+wrapper.GetMessageID()+" but it is not in the map from "+wrapper);
					}

					if(removed != null) {
						if(logDEBUG) Logger.Debug(this, "Completed message "+wrapper.GetMessageID()+" from "+wrapper);

						bool couldSend = npf.CanSend(key);
						int id = wrapper.GetMessageID();
						lock (npf) {
							npf.ackedMessages.JAdd(id, id);

							int oldWindow = npf.messageWindowPtrAcked;
							while(npf.ackedMessages.JContains(npf.messageWindowPtrAcked, npf.messageWindowPtrAcked)) {
								npf.messageWindowPtrAcked++;
								if(npf.messageWindowPtrAcked == NUM_MESSAGE_IDS) npf.messageWindowPtrAcked = 0;
							}

							if(npf.messageWindowPtrAcked < oldWindow) {
								npf.ackedMessages.Remove(oldWindow, NUM_MESSAGE_IDS - 1);
								npf.ackedMessages.Remove(0, npf.messageWindowPtrAcked);
							} else {
								npf.ackedMessages.Remove(oldWindow, npf.messageWindowPtrAcked);
							}
						}
						if(!couldSend && npf.CanSend(key)) {
							//We aren't blocked anymore, notify packet sender
							npf.pn.WakeUpSender();
						}
					}
				}
			}

			return Java.CurrentTimeMillis() - sentTime;
		}

		public virtual void Lost() {
			IRemovableIterator<MessageWrapper> msgIt = messages.Iterator();
			IRemovableIterator<int[]> rangeIt = ranges.Iterator();

			while(msgIt.HasNext()) {
				MessageWrapper wrapper = msgIt.Next();
				int[] range = rangeIt.Next();

				wrapper.Lost(range[0], range[1]);
			}
		}

		public virtual void Sent(int length) {
			sentTime = Java.CurrentTimeMillis();
		}

		internal virtual long GetSentTime() {
			return sentTime;
		}
	}

	public partial class PartiallyReceivedBuffer {
		internal int messageLength;
		internal byte[] buffer;
		internal readonly NewPacketFormat npf;

		internal PartiallyReceivedBuffer(NewPacketFormat npf) {
			messageLength = -1;
			buffer = new byte[0];
			this.npf = npf;
		}

		internal virtual bool Add(byte[] data, int dataOffset) {
			if(buffer.Length < (dataOffset + data.Length)) {
				if(!Resize(dataOffset + data.Length)) return false;
			}

			Array.Copy(data, 0, buffer, dataOffset, data.Length);
			return true;
		}

		internal virtual bool SetMessageLength(int messageLength) {
			if(this.messageLength != -1 && this.messageLength != messageLength) {
				Logger.Warning(this, "Message length has already been set to a different length");
			}

			this.messageLength = messageLength;

			if(buffer.Length > messageLength) {
				Logger.Warning(this, "Buffer is larger than set message length! (" + buffer.Length + ">" + messageLength + ")");
			}

			return Resize(messageLength);
		}

		internal virtual bool Resize(int length) {
			if(logDEBUG) Logger.Debug(this, "Resizing from " + buffer.Length + " to " + length);

			lock (npf.receiveBufferSizeLock) {
				if((npf.receiveBufferUsed + (length - buffer.Length)) > MAX_RECEIVE_BUFFER_SIZE) {
					if(logMINOR) Logger.Minor(this, "Could not resize buffer, would excede max size");
					return false;
				}

				npf.receiveBufferUsed += (length - buffer.Length);
				if(logDEBUG) Logger.Debug(this, "Added " + (length - buffer.Length) + " to buffer. Total is now " + npf.receiveBufferUsed);
			}

			buffer = JavaArrays.CopyOf(buffer, length);

			return true;
		}
		internal bool JAdd(byte[] data, int dataOffset) => Add(data, dataOffset);
}
	
	public override string ToString() {
		if(pn != null) return base.ToString() +" for "+pn.ShortToString();
		else return base.ToString();
	}

	public virtual bool FullPacketQueued(int maxPacketSize) {
		return pn.GetMessageQueue().MustSendSize(HMAC_LENGTH /* FIXME estimate headers */, maxPacketSize);
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
