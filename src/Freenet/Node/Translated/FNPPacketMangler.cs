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
using Curves = Freenet.Crypt.ECDSA.Curves;
using Status = Freenet.IO.AddressTracker.Status;
using DECODED = Freenet.IO.Comm.IIncomingPacketFilter.DECODED;
using LocalAddressException = Freenet.IO.Comm.Peer.LocalAddressException;
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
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
 * Handles connection setup and more complex packet decoding (cases where we don't immediately know
 * which peer sent the packet). Connection setup uses JFKi, but with an outer obfuscation layer
 * keyed on the "identity" of both the peer and this node.
 * 
 * @see freenet.io.comm.IncomingPacketFilter
 * @see NewPacketFormat
 */
public partial class FNPPacketMangler : IOutgoingPacketMangler {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FNPPacketMangler));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(FNPPacketMangler));

	private readonly Freenet.Node.Node node;
	private readonly NodeCrypto crypto;
	private readonly IPacketSocketHandler sock;
	/**
	 * Objects cached during JFK message exchange: JFK(3,4) with authenticator as key
	 * The messages are cached in hashmaps because the message retrieval from the cache
	 * can be performed in constant time( given the key)
	 */
	private readonly IDictionary<ByteArrayWrapper, byte[]> authenticatorCache;
	/** The following is used in the HMAC calculation of JFK message3 and message4 */
	private static readonly byte[] JFK_PREFIX_INITIATOR = "I".JGetBytesUtf8();
	private static readonly byte[] JFK_PREFIX_RESPONDER = "R".JGetBytesUtf8();

	/* How often shall we generate a new exponential and add it to the FIFO? */
	public const int DH_GENERATION_INTERVAL = 30000; // 30sec
	/* How big is the FIFO? */
	public const int DH_CONTEXT_BUFFER_SIZE = 20;
	/*
	* The FIFO itself
	* Get a lock on dhContextFIFO before touching it!
	*/
	private readonly JavaLinkedList<ECDHLightContext> ecdhContextFIFO = new JavaLinkedList<ECDHLightContext>();
	private ECDHLightContext ecdhContextToBePrunned;
	private static readonly ECDH.Curves ecdhCurveToUse = ECDH.Curves.P256;
	private long jfkECDHLastGenerationTimestamp = 0;

	private static readonly int HASH_LENGTH = SHA256.GetDigestLength();
	/** The size of the key used to authenticate the hmac */
	private static readonly int TRANSIENT_KEY_SIZE = HASH_LENGTH;
	/** The key used to authenticate the hmac */
	private readonly byte[] transientKey = new byte[TRANSIENT_KEY_SIZE];
	public static readonly long TRANSIENT_KEY_REKEYING_MIN_INTERVAL = ((long)(30) * 60000);
	/** The rekeying interval for the session key (keytrackers) */
	public static readonly long SESSION_KEY_REKEYING_INTERVAL = ((long)(60) * 60000);
	/** The max amount of time we will accept to use the current tracker when it should have been replaced */
	public static readonly long MAX_SESSION_KEY_REKEYING_DELAY = ((long)(5) * 60000);
	/** The amount of data sent before we ask for a rekey */
	public static readonly int AMOUNT_OF_BYTES_ALLOWED_BEFORE_WE_REKEY = 1024 * 1024 * 1024;
	/** The Runnable in charge of rekeying on a regular basis */
	private readonly IRunnable transientKeyRekeyer;

        private long lastConnectivityStatusUpdate;
        private Status lastConnectivityStatus;


	public FNPPacketMangler(Freenet.Node.Node node, NodeCrypto crypt, IPacketSocketHandler sock) { this.transientKeyRekeyer = new Runnable(() => {
			MaybeResetTransientKey();
		});
		this.node = node;
		this.crypto = crypt;
		this.sock = sock;
		authenticatorCache = new JavaHashMap<ByteArrayWrapper, byte[]>();
	}

	/**
	 * Start up the FNPPacketMangler. By the time this is called, all objects will have been constructed,
	 * but not all will have been started yet.
	 */
	public virtual void Start() {
		// Run it directly so that the transient key is set.
		MaybeResetTransientKey();
		// Fill the DH FIFO on-thread
		for(int i=0;i<DH_CONTEXT_BUFFER_SIZE;i++) {
			_fillJFKECDHFIFO();
		}
		this.authHandlingThread.Start(node.GetExecutor(), "FNP incoming auth packet handler thread");
	}

	/**
	 * Decrypt and authenticate packet.
	 * Then feed it to USM.checkFilters.
	 * Packets generated should have a PeerNode on them.
	 * Note that the buffer can be modified by this method.
	 */
	public virtual DECODED Process(byte[] buf, int offset, int length, Peer peer, PeerNode opn, long now) {

		if(opn != null && opn.GetOutgoingMangler() != this) {
			Logger.Error(this, "Apparently contacted by "+opn+") on "+this, new Exception("error"));
			opn = null;
		}
		bool wantAnonAuth = crypto.WantAnonAuth();

		if(opn != null) {
			if(logMINOR) Logger.Minor(this, "Trying exact match");
			if(length > Node.SYMMETRIC_KEY_LENGTH /* iv */ + HASH_LENGTH + 2 && !node.IsStopping()) {
				// Might be an auth packet
				if(TryProcessAuth(buf, offset, length, opn, peer, false, now)) {
					return DECODED.DECODED;
				}
				// Might be a reply to us sending an anon auth packet.
				// I.e. we are not the seednode, they are.
				if(TryProcessAuthAnonReply(buf, offset, length, opn, peer, now)) {
					return DECODED.DECODED;
				}
			}
		}
		PeerNode[] peers = crypto.GetPeerNodes();
		if(node.IsStopping()) return DECODED.SHUTTING_DOWN;
		// Disconnected node connecting on a new IP address?
		if(length > Node.SYMMETRIC_KEY_LENGTH /* iv */ + HASH_LENGTH + 2) {
			foreach (PeerNode pn in peers) {
				if(pn == opn) continue;
				if(logDEBUG)
					Logger.Debug(this, "Trying auth with "+pn);
				if(TryProcessAuth(buf, offset, length, pn, peer,false, now)) {
					return DECODED.DECODED;
				}
				if(pn.HandshakeUnknownInitiator()) {
					// Might be a reply to us sending an anon auth packet.
					// I.e. we are not the seednode, they are.
					if(TryProcessAuthAnonReply(buf, offset, length, pn, peer, now)) {
						return DECODED.DECODED;
					}
				}
			}
		}
		
		bool wantAnonAuthChangeIP = wantAnonAuth && crypto.WantAnonAuthChangeIP();
		
		if(wantAnonAuth && wantAnonAuthChangeIP) {
			if(CheckAnonAuthChangeIP(opn, buf, offset, length, peer, now)) return DECODED.DECODED;
		}

		bool didntTryOldOpennetPeers;
		OpennetManager opennet = node.GetOpennet();
		if(opennet != null) {
			// Try old opennet connections.
			if(opennet.WantPeer(null, false, true, true, ConnectionType.RECONNECT)) {
				// We want a peer.
				// Try old connections.
				foreach (PeerNode oldPeer in opennet.GetOldPeers()) {
					if(TryProcessAuth(buf, offset, length, oldPeer, peer, true, now)) return DECODED.DECODED;
				}
				didntTryOldOpennetPeers = false;
			} else
				didntTryOldOpennetPeers = true;
		} else
			didntTryOldOpennetPeers = false;
		if(wantAnonAuth) {
			if(TryProcessAuthAnon(buf, offset, length, peer))
				return DECODED.DECODED;
		}
		
		if(wantAnonAuth && !wantAnonAuthChangeIP) {
			if(CheckAnonAuthChangeIP(opn, buf, offset, length, peer, now)) {
				// This can happen when a node is upgraded from a SeedClientPeerNode to an OpennetPeerNode.
				//Logger.error(this, "Last resort match anon-auth against all anon setup peernodes succeeded - this should not happen! (It can happen if they change address)");
				return DECODED.DECODED;
			}
		}

                // Don't log too much if we are a seednode
                if(logMINOR && crypto.IsOpennet() && wantAnonAuth) {
                	if(!didntTryOldOpennetPeers)
                		Logger.Minor(this,"Unmatchable packet from "+peer);
                } else
                    Logger.Normal(this,"Unmatchable packet from "+peer);
                
                if(!didntTryOldOpennetPeers)
                	return DECODED.NOT_DECODED;
                else
                	return DECODED.DIDNT_WANT_OPENNET;
	}
	
	private bool CheckAnonAuthChangeIP(PeerNode opn, byte[] buf, int offset, int length, Peer peer, long now) {
		PeerNode[] anonPeers = crypto.GetAnonSetupPeerNodes();
		if(length > Node.SYMMETRIC_KEY_LENGTH /* iv */ + HASH_LENGTH + 3) {
			foreach (PeerNode pn in anonPeers) {
				if(pn == opn) continue;
				if(TryProcessAuthAnonReply(buf, offset, length, pn, peer, now)) {
					return true;
				}
			}
		}
		return false;
	}

	/**
	 * Is this a negotiation packet? If so, process it.
	 * @param buf The buffer to read bytes from
	 * @param offset The offset at which to start reading
	 * @param length The number of bytes to read
	 * @param pn The PeerNode we think is responsible
	 * @param peer The Peer to send a reply to
	 * @param now The time at which the packet was received
	 * @return True if we handled a negotiation packet, false otherwise.
	 */
	private bool TryProcessAuth(byte[] buf, int offset, int length, PeerNode pn, Peer peer, bool oldOpennetPeer, long now) {
		IBlockCipher authKey = pn.incomingSetupCipher;
		if(logDEBUG) Logger.Debug(this, "Decrypt key: "+HexUtil.BytesToHex(pn.incomingSetupKey)+" for "+peer+" : "+pn+" in tryProcessAuth");
		// Does the packet match IV E( H(data) data ) ?
		int ivLength = PCFBMode.LengthIV(authKey);
		int digestLength = HASH_LENGTH;
		if(length < digestLength + ivLength + 4) {
			if(logMINOR) {
				if(buf.Length < length) {
					if(logDEBUG) Logger.Debug(this, "The packet is smaller than the decrypted size: it's probably the wrong tracker ("+buf.Length+'<'+length+')');
				} else {
					Logger.Minor(this, "Too short: "+length+" should be at least "+(digestLength + ivLength + 4));
				}
			}
			return false;
		}
		// IV at the beginning
		PCFBMode pcfb = PCFBMode.Create(authKey, buf, offset);
		// Then the hash, then the data
		// => Data starts at ivLength + digestLength
		// Decrypt the hash
		byte[] hash = JavaArrays.CopyOfRange(buf, offset+ivLength, offset+ivLength+digestLength);
		pcfb.BlockDecipher(hash, 0, hash.Length);

		int dataStart = ivLength + digestLength + offset+2;

		int byte1 = ((pcfb.Decipher(buf[dataStart-2])) & 0xff);
		int byte2 = ((pcfb.Decipher(buf[dataStart-1])) & 0xff);
		int dataLength = (byte1 << 8) + byte2;
		if(logDEBUG) Logger.Debug(this, "Data length: "+dataLength+" (1 = "+byte1+" 2 = "+byte2+ ')');
		if(dataLength > length - (ivLength+hash.Length+2)) {
			if(logDEBUG) Logger.Debug(this, "Invalid data length "+dataLength+" ("+(length - (ivLength+hash.Length+2))+") in tryProcessAuth");
			return false;
		}
		// Decrypt the data
		byte[] payload = JavaArrays.CopyOfRange(buf, dataStart, dataStart+dataLength);
		pcfb.BlockDecipher(payload, 0, payload.Length);

		byte[] realHash = SHA256.Digest(payload);

		if(MessageDigest.IsEqual(realHash, hash)) {
			// Got one
			ProcessDecryptedAuth(payload, pn, peer, oldOpennetPeer);
			pn.ReportIncomingBytes(length);
			return true;
		} else {
			if(logDEBUG) Logger.Debug(this, "Incorrect hash in tryProcessAuth for "+peer+" (length="+dataLength+"): \nreal hash="+HexUtil.BytesToHex(realHash)+"\n bad hash="+HexUtil.BytesToHex(hash));
			return false;
		}
	}

	/**
	 * Might be an anonymous-initiator negotiation packet (i.e.
	 * we are the responder).
	 * Anonymous initiator is used for seednode connections,
	 * and will in future be used for other things for example
	 * one-side-only invites, password based invites etc.
	 * @param buf The buffer to read bytes from
	 * @param offset The offset at which to start reading
	 * @param length The number of bytes to read
	 * @param peer The Peer to send a reply to
	 * @return True if we handled a negotiation packet, false otherwise.
	 */
	private bool TryProcessAuthAnon(byte[] buf, int offset, int length, Peer peer) {
		IBlockCipher authKey = crypto.GetAnonSetupCipher();
		// Does the packet match IV E( H(data) data ) ?
		int ivLength = PCFBMode.LengthIV(authKey);
		int digestLength = HASH_LENGTH;
		if(length < digestLength + ivLength + 5) {
			if(logMINOR) Logger.Minor(this, "Too short: "+length+" should be at least "+(digestLength + ivLength + 5));
			return false;
		}
		// IV at the beginning
		PCFBMode pcfb = PCFBMode.Create(authKey, buf, offset);
		// Then the hash, then the data
		// => Data starts at ivLength + digestLength
		// Decrypt the hash
		byte[] hash = JavaArrays.CopyOfRange(buf, offset+ivLength, offset+ivLength+digestLength);
		pcfb.BlockDecipher(hash, 0, hash.Length);

		int dataStart = ivLength + digestLength + offset+2;

		int byte1 = ((pcfb.Decipher(buf[dataStart-2])) & 0xff);
		int byte2 = ((pcfb.Decipher(buf[dataStart-1])) & 0xff);
		int dataLength = (byte1 << 8) + byte2;
		if(logMINOR) Logger.Minor(this, "Data length: "+dataLength+" (1 = "+byte1+" 2 = "+byte2+ ')');
		if(dataLength > length - (ivLength+hash.Length+2)) {
			if(logMINOR) Logger.Minor(this, "Invalid data length "+dataLength+" ("+(length - (ivLength+hash.Length+2))+") in tryProcessAuthAnon");
			return false;
		}
		// Decrypt the data
		byte[] payload = JavaArrays.CopyOfRange(buf, dataStart, dataStart+dataLength);
		pcfb.BlockDecipher(payload, 0, payload.Length);

		byte[] realHash = SHA256.Digest(payload);

		if(MessageDigest.IsEqual(realHash, hash)) {
			// Got one
			ProcessDecryptedAuthAnon(payload, peer);
			return true;
		} else {
			if(logMINOR) Logger.Minor(this, "Incorrect hash in tryProcessAuthAnon for "+peer+" (length="+dataLength+"): \nreal hash="+HexUtil.BytesToHex(realHash)+"\n bad hash="+HexUtil.BytesToHex(hash));
			return false;
		}
	}

	/**
	 * Might be a reply to an anonymous-initiator negotiation
	 * packet (i.e. we are the initiator).
	 * Anonymous initiator is used for seednode connections,
	 * and will in future be used for other things for example
	 * one-side-only invites, password based invites etc.
	 * @param buf The buffer to read bytes from
	 * @param offset The offset at which to start reading
	 * @param length The number of bytes to read
	 * @param pn The PeerNode we think is responsible
	 * @param peer The Peer to send a reply to
	 * @param now The time at which the packet was received
	 * @return True if we handled a negotiation packet, false otherwise.
	 */
	private bool TryProcessAuthAnonReply(byte[] buf, int offset, int length, PeerNode pn, Peer peer, long now) {
		IBlockCipher authKey = pn.anonymousInitiatorSetupCipher;
		// Does the packet match IV E( H(data) data ) ?
		int ivLength = PCFBMode.LengthIV(authKey);
		int digestLength = HASH_LENGTH;
		if(length < digestLength + ivLength + 5) {
			if(logDEBUG) Logger.Debug(this, "Too short: "+length+" should be at least "+(digestLength + ivLength + 5));
			return false;
		}
		// IV at the beginning
		PCFBMode pcfb = PCFBMode.Create(authKey, buf, offset);
		// Then the hash, then the data
		// => Data starts at ivLength + digestLength
		// Decrypt the hash
		byte[] hash = JavaArrays.CopyOfRange(buf, offset+ivLength, offset+ivLength+digestLength);
		pcfb.BlockDecipher(hash, 0, hash.Length);

		int dataStart = ivLength + digestLength + offset+2;

		int byte1 = ((pcfb.Decipher(buf[dataStart-2])) & 0xff);
		int byte2 = ((pcfb.Decipher(buf[dataStart-1])) & 0xff);
		int dataLength = (byte1 << 8) + byte2;
		if(logDEBUG) Logger.Minor(this, "Data length: "+dataLength+" (1 = "+byte1+" 2 = "+byte2+ ')');
		if(dataLength > length - (ivLength+hash.Length+2)) {
			if(logDEBUG) Logger.Debug(this, "Invalid data length "+dataLength+" ("+(length - (ivLength+hash.Length+2))+") in tryProcessAuth");
			return false;
		}
		// Decrypt the data
		byte[] payload = JavaArrays.CopyOfRange(buf, dataStart, dataStart+dataLength);
		pcfb.BlockDecipher(payload, 0, payload.Length);

		byte[] realHash = SHA256.Digest(payload);

		if(MessageDigest.IsEqual(realHash, hash)) {
			// Got one
			ProcessDecryptedAuthAnonReply(payload, peer, pn);
			return true;
		} else {
			if(logDEBUG) Logger.Debug(this, "Incorrect hash in tryProcessAuth for "+peer+" (length="+dataLength+"): \nreal hash="+HexUtil.BytesToHex(realHash)+"\n bad hash="+HexUtil.BytesToHex(hash));
			return false;
		}
	}

	// Anonymous-initiator setup types
	/** Connect to a node hoping it will act as a seednode for us */
	internal const byte SETUP_OPENNET_SEEDNODE = 1;

	/**
	 * Process an anonymous-initiator connection setup packet. For a normal setup
	 * (@see processDecryptedAuth()), we know the node that is trying to contact us.
	 * But in this case, we don't know the node yet, and we are doing a
	 * special-purpose connection setup. At the moment the only type supported is
	 * for a new node connecting to a seednode in order to announce. In future,
	 * nodes may support other anonymous-initiator connection types such as when a
	 * node (which is certain of its connectivity) issues one-time invites which
	 * allow a new node to connect to it.
	 * @param payload The decrypted payload of the packet.
	 * @param replyTo The address the packet came in from.
	 */
	private void ProcessDecryptedAuthAnon(byte[] payload, Peer replyTo) {
		if(logMINOR) Logger.Minor(this, "Processing decrypted auth packet from "+replyTo+" length "+payload.Length);

		/** Protocol version. Should be 1. */
		int version = payload[0];
		/** Negotiation type. Common to anonymous-initiator auth and normal setup.
		 *   2 = JFK.
		 *   3 = JFK, reuse PacketTracker
		 * Other types might indicate other DH variants, or even non-DH-based
		 * algorithms such as password based key setup. */
		int negType = payload[1];
		/** Packet phase. */
		int packetType = payload[2];
		/** Setup type. This is specific to anonymous-initiator setup, and specifies the
		 * purpose of the connection. At the moment it is SETUP_OPENNET_SEEDNODE to indicate
		 * we are connecting to a seednode (which doesn't know us). Invites might require
		 * a different setupType. */
		int setupType = payload[3];

		if(logMINOR) Logger.Minor(this, "Received anonymous auth packet (phase="+packetType+", v="+version+", nt="+negType+", setup type="+setupType+") from "+replyTo+"");

		if(version != 1) {
			Logger.Error(this, "Decrypted auth packet but invalid version: "+version);
			return;
		}
		if(!(negType == 10)) {
			if(negType > 10)
				Logger.Error(this, "Unknown neg type: "+negType);
			else
				Logger.Warning(this, "Received a setup packet with unsupported obsolete neg type: "+negType);
			return;
		}

		// Known setup types
		if(setupType != SETUP_OPENNET_SEEDNODE) {
			Logger.Error(this, "Unknown setup type "+negType);
			return;
		}

		// We are the RESPONDER.
		// Therefore, we can only get packets of phase 1 and 3 here.

		if(packetType == 0 || packetType == 2) {
			this.authHandlingThread.Execute(new Runnable(() => {
					if(packetType == 0) {
						// Phase 1
						ProcessJFKMessage1(payload,4,null,replyTo, true, setupType, negType);
					} else if(packetType == 2) {
						// Phase 3
						ProcessJFKMessage3(payload, 4, null, replyTo, false, true, setupType, negType);
					}
				}));
		} else {
			Logger.Error(this, "Invalid phase "+packetType+" for anonymous-initiator (we are the responder) from "+replyTo);
		}
		
	}

	private void ProcessDecryptedAuthAnonReply(byte[] payload, Peer replyTo, PeerNode pn) {
		if(logMINOR) Logger.Minor(this, "Processing decrypted auth packet from "+replyTo+" for "+pn+" length "+payload.Length);

		/** Protocol version. Should be 1. */
		int version = payload[0];
		/** Negotiation type.
		 *   2 = JFK.
		 *   3 = JFK, reuse PacketTracker
		 * Other types might indicate other DH variants, or even non-DH-based
		 * algorithms such as password based key setup. */
		int negType = payload[1];
		/** Packet phase. */
		int packetType = payload[2];
		/** Setup type. See above. */
		int setupType = payload[3];

		if(logMINOR) Logger.Minor(this, "Received anonymous auth packet (phase="+packetType+", v="+version+", nt="+negType+", setup type="+setupType+") from "+replyTo+"");

		if(version != 1) {
			Logger.Error(this, "Decrypted auth packet but invalid version: "+version);
			return;
		}
		if(!(negType == 10)) {
			if(negType > 10)
				Logger.Error(this, "Unknown neg type: "+negType);
			else
				Logger.Warning(this, "Received a setup packet with unsupported obsolete neg type: "+negType);
			return;
		}

		// Known setup types
		if(setupType != SETUP_OPENNET_SEEDNODE) {
			Logger.Error(this, "Unknown setup type "+negType);
			return;
		}

		// We are the INITIATOR.
		// Therefore, we can only get packets of phase 2 and 4 here.

		if(packetType == 1 || packetType == 3) {
			authHandlingThread.Execute(new Runnable(() => {
					if(packetType == 1) {
						// Phase 2
						ProcessJFKMessage2(payload, 4, pn, replyTo, true, setupType, negType);
					} else if(packetType == 3) {
						// Phase 4
						ProcessJFKMessage4(payload, 4, pn, replyTo, false, true, setupType, negType);
					}
				}));
		} else {
			Logger.Error(this, "Invalid phase "+packetType+" for anonymous-initiator (we are the initiator) from "+replyTo);
		}
		
	}
	
	private readonly SerialExecutor authHandlingThread = new SerialExecutor(NativeThread.HIGH_PRIORITY, 1000);

	/**
	 * Process a decrypted, authenticated auth packet.
	 * @param payload The packet payload, after it has been decrypted.
	 */
	private void ProcessDecryptedAuth(byte[] payload, PeerNode pn, Peer replyTo, bool oldOpennetPeer) {
		if(logMINOR) Logger.Minor(this, "Processing decrypted auth packet from "+replyTo+" for "+pn);
		if(pn.IsDisabled()) {
			if(logMINOR) Logger.Minor(this, "Won't connect to a disabled peer ("+pn+ ')');
			return;  // We don't connect to disabled peers
		}

		int negType = payload[1];
		int packetType = payload[2];
		int version = payload[0];

		if(logMINOR) {
			long now = Java.CurrentTimeMillis();
			long last = pn.LastSentPacketTime();
			string delta = "never";
			if (last>0) {
				delta = TimeUtil.FormatTime(now-last, 2, true)+" ago";
			}
			Logger.Minor(this, "Received auth packet for "+pn.GetPeer()+" (phase="+packetType+", v="+version+", nt="+negType+") (last packet sent "+delta+") from "+replyTo+"");
		}

		/* Format:
		 * 1 byte - version number (1)
		 * 1 byte - negotiation type (0 = simple DH, will not be supported when implement JFKi || 1 = StS)
		 * 1 byte - packet type (0-3)
		 */
		if(version != 1) {
			Logger.Error(this, "Decrypted auth packet but invalid version: "+version);
			return;
		}

		if(negType >= 0 && negType < 10) {
			// negType 0 through 5 no longer supported, used old FNP.
			Logger.Warning(this, "Old neg type "+negType+" not supported");
			return;
		} else if (negType == 10) {
			// negType == 10 => Changes the method of ack encoding (from single-ack to cummulative range acks)
		    // negType == 9 => Lots of changes:
		    //      Security fixes:
		    //      - send Ni' (a hash of Ni) in JFK1 to prevent a potential CPU DoS		    
		    //      Improvements:
		    //      - use ECDSA with P256 instead of DSA2048
		    //      - use a 128bit nonce instead of a 64bit one
		    //      - use the hash of the pubkey as an identity instead of just random (forgeable) data
		    // negType == 8 => use ECDH with P256 instead of DH1024
			// negType == 7 => same as 6, but determine the initial sequence number by hashing the identity
			// instead of negotiating it
			/*
			 * We implement Just Fast Keying key management protocol with active identity protection
			 * for the initiator and no identity protection for the responder
			 * M1:
			 * This is a straightforward DiffieHellman exponential.
			 * The Initiator Nonce serves two purposes;it allows the initiator to use the same
			 * exponentials during different sessions while ensuring that the resulting session
			 * key will be different,can be used to differentiate between parallel sessions
			 * M2:
			 * Responder replies with a signed copy of his own exponential, a random nonce and
			 * an authenticator which provides sufficient defense against forgeries,replays
			 * We slightly deviate JFK here;we do not send any public key information as specified in the JFK docs
			 * M3:
			 * Initiator echoes the data sent by the responder including the authenticator.
			 * This helps the responder verify the authenticity of the returned data.
			 * M4:
			 * Encrypted message of the signature on both nonces, both exponentials using the same keys as in the previous message
			 */
			if(packetType<0 || packetType>3) {
				Logger.Error(this,"Unknown PacketType" + packetType + "from" + replyTo + "from" +pn);
				return ;
			} else authHandlingThread.Execute(new Runnable(() => {
					if(packetType==0) {
						/*
						 * Initiator- This is a straightforward DiffieHellman exponential.
						 * The Initiator Nonce serves two purposes;it allows the initiator to use the same
						 * exponentials during different sessions while ensuring that the resulting
						 * session key will be different,can be used to differentiate between
						 * parallel sessions
						 */
						ProcessJFKMessage1(payload,3,pn,replyTo,false,-1,negType);

					} else if(packetType==1) {
						/*
						 * Responder replies with a signed copy of his own exponential, a random
						 * nonce and an authenticator calculated from a transient hash key private
						 * to the responder.
						 */
						ProcessJFKMessage2(payload,3,pn,replyTo,false,-1,negType);
					} else if(packetType==2) {
						/*
						 * Initiator echoes the data sent by the responder.These messages are
						 * cached by the Responder.Receiving a duplicate message simply causes
						 * the responder to Re-transmit the corresponding message4
						 */
						ProcessJFKMessage3(payload, 3, pn, replyTo, oldOpennetPeer, false, -1, negType);
					} else if(packetType==3) {
						/*
						 * Encrypted message of the signature on both nonces, both exponentials
						 * using the same keys as in the previous message.
						 * The signature is non-message recovering
						 */
						ProcessJFKMessage4(payload, 3, pn, replyTo, oldOpennetPeer, false, -1, negType);
					}
				}));
		} else {
			Logger.Error(this, "Decrypted auth packet but unknown negotiation type "+negType+" from "+replyTo+" possibly from "+pn);
			return;
		}
	}

	/*
	 * Initiator Method:Message1
	 * Process Message1
	 * Receive the Initiator nonce and DiffieHellman Exponential
	 * @param The packet phase number
	 * @param The peerNode we are talking to. CAN BE NULL if anonymous initiator, since we are the responder.
	 * @param The peer to which we need to send the packet
	 * @param unknownInitiator If true, we (the responder) don't know the
	 * initiator, and should check for fields which would be skipped in a
	 * normal setup where both sides know the other (indicated with * below).
	 * @param setupType The type of unknown-initiator setup.
	 *
	 * format :
	 * Ni'
	 * g^i
	 * *IDr'
	 *
	 * See http://www.wisdom.weizmann.ac.il/~reingold/publications/jfk-tissec.pdf
	 * Just Fast Keying: Key Agreement In A Hostile Internet
	 * Aiello, Bellovin, Blaze, Canetti, Ioannidis, Keromytis, Reingold.
	 * ACM Transactions on Information and System Security, Vol 7 No 2, May 2004, Pages 1-30.
	 *
	 */
	private void ProcessJFKMessage1(byte[] payload,int offset,PeerNode pn,Peer replyTo, bool unknownInitiator, int setupType, int negType)
	{
		long t1=Java.CurrentTimeMillis();
		int modulusLength = GetModulusLength(negType);
		// Pre negtype 9 we were sending Ni as opposed to Ni'
		int nonceSizeHashed = HASH_LENGTH;
		if(logMINOR) Logger.Minor(this, "Got a JFK(1) message, processing it - "+pn);
		// FIXME: follow the spec and send IDr' ?
		if(payload.Length < nonceSizeHashed + modulusLength + 3 + (unknownInitiator ? NodeCrypto.IDENTITY_LENGTH : 0)) {
			Logger.Error(this, "Packet too short from "+pn+": "+payload.Length+" after decryption in JFK(1), should be "+(nonceSizeHashed + modulusLength));
			return;
		}
		// get Ni'
		byte[] nonceInitiator = new byte[nonceSizeHashed];
		Array.Copy(payload, offset, nonceInitiator, 0, nonceSizeHashed);
		offset += nonceSizeHashed;

		// get g^i
		byte[] hisExponential = JavaArrays.CopyOfRange(payload, offset, offset + modulusLength);
		if(unknownInitiator) {
			// Check IDr'
			offset += modulusLength;
			byte[] expectedIdentityHash = JavaArrays.CopyOfRange(payload, offset, offset + NodeCrypto.IDENTITY_LENGTH);
			if(!MessageDigest.IsEqual(expectedIdentityHash, crypto.GetIdentityHash())) {
				Logger.Error(this, "Invalid unknown-initiator JFK(1), IDr' is "+HexUtil.BytesToHex(expectedIdentityHash)+" should be "+HexUtil.BytesToHex(crypto.GetIdentityHash()));
				return;
			}
		}
		
		if(ThrottleRekey(pn, replyTo)) return;
		   

		    try {
		    	SendJFKMessage2(nonceInitiator, hisExponential, pn, replyTo, unknownInitiator, setupType, negType);
		    } catch (NoContextsException e) {
		    	HandleNoContextsException(e, NoContextsException.CONTEXT.REPLYING);
		    	return;
		    }

		long t2=Java.CurrentTimeMillis();
		if((t2-t1)>500) {
			Logger.Error(this,"Message1 timeout error:Processing packet for "+pn);
		}
	}
	
	private long lastLoggedNoContexts = -1;
	private static long LOG_NO_CONTEXTS_INTERVAL = ((long)(1) * 60000);

	private void HandleNoContextsException(NoContextsException e,
			Freenet.Node.FNPPacketMangler.NoContextsException.CONTEXT context) {
		if(node.GetUptime() < ((long)(30) * 1000)) {
			Logger.Warning(this, "No contexts available, unable to handle or send packet ("+context+") on "+this);
			return;
		}
		// Log it immediately.
		Logger.Warning(this, "No contexts available "+context+" - running out of entropy or severe CPU usage problems?");
		// More loudly periodically.
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(now < lastLoggedNoContexts + LOG_NO_CONTEXTS_INTERVAL)
				return;
			lastLoggedNoContexts = now;
		}
		LogLoudErrorNoContexts();
	}

	private void LogLoudErrorNoContexts() {
		// If this is happening regularly post-startup then it's unlikely that reading the disk will help.
		// FIXME localise this, give a useralert etc.
		// RNG exhaustion shouldn't happen for Windows users at all, and may not happen on Linux depending on the JVM version, so lets leave it for now.
		Console.Error.WriteLine("FREENET IS HAVING PROBLEMS CONNECTING: Either your CPU is overloaded or it is having trouble reading from the random number generator");
		Console.Error.WriteLine("If the problem is CPU usage, please shut down whatever applications are hogging the CPU.");
		if(FileUtil.detectedOS.IsUnix()) {
			FileInfo f = new FileInfo("/dev/hwrng");
			if(f.JExists())
				Console.Error.WriteLine("Installing \"rngd\" might help (e.g. apt-get install rng-tools).");
			Console.Error.WriteLine("The best solution is to install a hardware random number generator, or use turbid or similar software to take random data from an unconnected sound card.");
			Console.Error.WriteLine("The quick workaround is to add \"wrapper.java.additional.4=-Djava.security.egd=file:///dev/urandom\" to your wrapper.conf.");
		}
	}

	private readonly LRUMap<InetAddress, long> throttleRekeysByIP = LRUMap<InetAddress, long>.CreateSafeMap(InetAddressComparator.COMPARATOR);

	private const int REKEY_BY_IP_TABLE_SIZE = 1024;

	private bool ThrottleRekey(PeerNode pn, Peer replyTo) {
		if(pn != null) {
			return pn.ThrottleRekey();
		}
		long now = Java.CurrentTimeMillis();
		InetAddress addr = replyTo.GetAddress();
		lock (throttleRekeysByIP) {
			long l = throttleRekeysByIP.JGet(addr);
			if(l == null || l != null && now > l)
				throttleRekeysByIP.Push(addr, now);
			while(throttleRekeysByIP.Size() > REKEY_BY_IP_TABLE_SIZE || 
					((!throttleRekeysByIP.JIsEmpty()) && throttleRekeysByIP.PeekValue() < now - PeerNode.THROTTLE_REKEY))
				throttleRekeysByIP.PopKey();
			if(l != null && now - l < PeerNode.THROTTLE_REKEY) {
				Logger.Error(this, "Two JFK(1)'s initiated by same IP within "+PeerNode.THROTTLE_REKEY+"ms");
				return true;
			}
		}
		return false;
	}

	private const int MAX_NONCES_PER_PEER = 10;

	/*
	 * format:
	 * Ni',g^i
	 * We send IDr' only if unknownInitiator is set.
	 * @param pn The node to encrypt the message to. Cannot be null, because we are the initiator and we
	 * know the responder in all cases.
	 * @param replyTo The peer to send the actual packet to.
	 */
	private void SendJFKMessage1(PeerNode pn, Peer replyTo, bool unknownInitiator, int setupType, int negType) {
		if(logMINOR) Logger.Minor(this, "Sending a JFK(1) message to "+replyTo+" for "+pn.GetPeer());
		long now = Java.CurrentTimeMillis();
		int modulusLength = GetModulusLength(negType);
        // Pre negtype 9 we were sending Ni as opposed to Ni'
        int nonceSize = GetNonceSize(negType);
		
		KeyAgreementSchemeContext ctx = pn.GetKeyAgreementSchemeContext();
            if((ctx == null) || !(ctx is ECDHLightContext) || ((pn.jfkContextLifetime + DH_GENERATION_INTERVAL*DH_CONTEXT_BUFFER_SIZE) < now)) {
                pn.jfkContextLifetime = now;
                pn.SetKeyAgreementSchemeContext(ctx = GetECDHLightContext());
            }
		
		int offset = 0;
		byte[] nonce = new byte[nonceSize];
		byte[] myExponential = ctx.GetPublicKeyNetworkFormat();
		node.GetRandom().NextBytes(nonce);

		lock (pn.jfkNoncesSent) {
			pn.jfkNoncesSent.JAdd(nonce);
			if(pn.jfkNoncesSent.Size() > MAX_NONCES_PER_PEER)
				pn.jfkNoncesSent.RemoveFirst();
		}

		int nonceSizeHashed = HASH_LENGTH;
		byte[] message1 = new byte[nonceSizeHashed+modulusLength+(unknownInitiator ? NodeCrypto.IDENTITY_LENGTH : 0)];

		Array.Copy(SHA256.Digest(nonce), 0, message1, offset, nonceSizeHashed);
		offset += nonceSizeHashed;
		Array.Copy(myExponential, 0, message1, offset, modulusLength);

		if(unknownInitiator) {
			offset += modulusLength;
			Array.Copy(pn.identityHash, 0, message1, offset, pn.identityHash.Length);
			SendAnonAuthPacket(1,negType,0,setupType,message1,pn,replyTo,pn.anonymousInitiatorSetupCipher);
		} else {
			SendAuthPacket(1,negType,0,message1,pn,replyTo);
		}
		long t2=Java.CurrentTimeMillis();
		if((t2-now)>500) {
			Logger.Error(this,"Message1 timeout error:Sending packet for "+pn.GetPeer());
		}
	}

	/*
	 * format:
	 * Ni',Nr,g^r
	 * Signature[g^r,grpInfo(r)]
	 * Hashed JFKAuthenticator : HMAC{Hkr}[g^r, g^i, Nr, Ni', IPi]
	 *
	 * NB: we don't send IDr nor groupinfo as we know them: even if the responder doesn't know the initiator,
	 * the initiator ALWAYS knows the responder.
	 * @param pn The node to encrypt the message for. CAN BE NULL if anonymous-initiator.
	 * @param replyTo The peer to send the packet to.
	 */
	private void SendJFKMessage2(byte[] nonceInitator, byte[] hisExponential, PeerNode pn, Peer replyTo, bool unknownInitiator, int setupType, int negType) {
		if(logMINOR) Logger.Minor(this, "Sending a JFK(2) message to "+pn);
		int modulusLength = GetModulusLength(negType);
		int nonceSize = GetNonceSize(negType);
		// g^r
		// Neg type 8 and later use ECDH for generating the keys.
		KeyAgreementSchemeContext ctx = GetECDHLightContext();
		
		// Nr
		byte[] myNonce = new byte[nonceSize];
		node.GetRandom().NextBytes(myNonce);
		byte[] myExponential = ctx.GetPublicKeyNetworkFormat();
		// Neg type 9 and later use ECDSA signature.
		byte[] sig = ctx.ecdsaSig;
	    if(sig.Length != GetSignatureLength(negType))
	        throw new InvalidOperationException("This shouldn't happen: please report! We are attempting to send "+sig.Length+" bytes of signature in JFK2! "+pn.GetPeer());
	    byte[] authenticator = HMAC.MacWithSHA256(GetTransientKey(),AssembleJFKAuthenticator(myExponential, hisExponential, myNonce, nonceInitator, replyTo.GetAddress().GetAddress()));
		if(logDEBUG) Logger.Debug(this, "We are using the following HMAC : " + HexUtil.BytesToHex(authenticator));
        if(logDEBUG) Logger.Debug(this, "We have Ni' : " + HexUtil.BytesToHex(nonceInitator));
		byte[] message2 = new byte[nonceInitator.Length + nonceSize+modulusLength+
		                           sig.Length+
		                           HASH_LENGTH];

		int offset = 0;
		Array.Copy(nonceInitator, 0, message2, offset, nonceInitator.Length);
		offset += nonceInitator.Length;
		Array.Copy(myNonce, 0, message2, offset, myNonce.Length);
		offset += myNonce.Length;
		Array.Copy(myExponential, 0, message2, offset, modulusLength);
		offset += modulusLength;

	    Array.Copy(sig, 0, message2, offset, sig.Length);
	    offset += sig.Length;
		
		Array.Copy(authenticator, 0, message2, offset, HASH_LENGTH);

		if(unknownInitiator) {
			SendAnonAuthPacket(1,negType,1,setupType,message2,pn,replyTo,crypto.GetAnonSetupCipher());
		} else {
			SendAuthPacket(1,negType,1,message2,pn,replyTo);
		}
	}

	/*
	 * Assemble what will be the jfk-Authenticator :
	 * computed over the Responder exponentials and the Nonces and
	 * used by the responder to verify that the round-trip has been done
	 *
	 */
	private byte[] AssembleJFKAuthenticator(byte[] gR, byte[] gI, byte[] nR, byte[] nI, byte[] address) {
		byte[] authData=new byte[gR.Length + gI.Length + nR.Length + nI.Length + address.Length];
		int offset = 0;

		Array.Copy(gR, 0, authData, offset ,gR.Length);
		offset += gR.Length;
		Array.Copy(gI, 0, authData, offset, gI.Length);
		offset += gI.Length;
		Array.Copy(nR, 0,authData, offset, nR.Length);
		offset += nR.Length;
		Array.Copy(nI, 0,authData, offset, nI.Length);
		offset += nI.Length;
		Array.Copy(address, 0, authData, offset, address.Length);

		return authData;
	}

	/*
	 * Initiator Method:Message2
	 * @see{sendJFKMessage2} for packet format details.
	 * Note that this packet is exactly the same for known initiator as for unknown initiator.
	 *
	 * @param payload The buffer containing the decrypted auth packet.
	 * @param inputOffset The offset in the buffer at which the packet starts.
	 * @param replyTo The peer to which we need to send the packet
	 * @param pn The peerNode we are talking to. Cannot be null as we are the initiator.
	 */
	private void ProcessJFKMessage2(byte[] payload,int inputOffset,PeerNode pn,Peer replyTo, bool unknownInitiator, int setupType, int negType)
	{
		long t1=Java.CurrentTimeMillis();
		int modulusLength = GetModulusLength(negType);
		// Pre negtype 9 we were sending Ni as opposed to Ni'
		int nonceSize = GetNonceSize(negType);
		int nonceSizeHashed = HASH_LENGTH;
		
		if(logMINOR) Logger.Minor(this, "Got a JFK(2) message, processing it - "+pn.GetPeer());
		// FIXME: follow the spec and send IDr' ?
		int expectedLength = nonceSizeHashed + nonceSize + modulusLength + HASH_LENGTH*2;
		if(payload.Length < expectedLength + 3) {
			Logger.Error(this, "Packet too short from "+pn.GetPeer()+": "+payload.Length+" after decryption in JFK(2), should be "+(expectedLength + 3));
			return;
		}

		byte[] nonceInitiator = new byte[nonceSizeHashed];
		Array.Copy(payload, inputOffset, nonceInitiator, 0, nonceSizeHashed);
		inputOffset += nonceSizeHashed;
		byte[] nonceResponder = new byte[nonceSize];
		Array.Copy(payload, inputOffset, nonceResponder, 0, nonceSize);
		inputOffset += nonceSize;

		byte[] hisExponential = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset+modulusLength);
		inputOffset += modulusLength;

		int sigLength = GetSignatureLength(negType);
		byte[] sig = new byte[sigLength];
		Array.Copy(payload, inputOffset, sig, 0, sigLength);
		inputOffset += sigLength;

		byte[] authenticator = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset + HASH_LENGTH);
		inputOffset += HASH_LENGTH;

		// Check try to find the authenticator in the cache.
		// If authenticator is already present, indicates duplicate/replayed message2
		// Now simply transmit the corresponding message3
		object message3 = null;
		lock (authenticatorCache) {
			message3 = authenticatorCache.JGet(new ByteArrayWrapper(authenticator));
		}
		if(message3 != null) {
			Logger.Normal(this, "We replayed a message from the cache (shouldn't happen often) - "+pn.GetPeer());
			SendAuthPacket(1, negType, 3, (byte[]) message3, pn, replyTo);
			return;
		}

		// sanity check
		byte[] myNi = null;
		lock (pn.jfkNoncesSent) {
			foreach (byte[] buf in pn.jfkNoncesSent) {
				if(MessageDigest.IsEqual(nonceInitiator, SHA256.Digest(buf)))
					myNi = buf;
			}
		}
		// We don't except such a message;
		if(myNi == null) {
			if(ShouldLogErrorInHandshake(t1)) {
				Logger.Normal(this, "We received an unexpected JFK(2) message from "+pn.GetPeer()+" (time since added: "+pn.TimeSinceAddedOrRestarted()+" time last receive:"+pn.LastReceivedPacketTime()+')');
			}
			return;
		}

		    // Verify the ECDSA signature ; We are assuming that it's the curve we expect
		    if(!ECDSA.Verify(Curves.P256, pn.peerECDSAPubKey, sig, hisExponential)) {
	              if(pn.peerECDSAPubKeyHash == null) {
	            	  // FIXME remove when remove DSA support.
	            	  // Caused by nodes running broken early versions of negType9.
	            	  Logger.Error(this, "Peer attempting negType "+negType+" with ECDSA but no ECDSA key known: "+pn.UserToString());
	            	  return;
	              }
		    	  Logger.Error(this, "The ECDSA signature verification has failed in JFK(2)!! "+pn.GetPeer());
	              if(logDEBUG) Logger.Debug(this, "Expected signature on "+HexUtil.BytesToHex(hisExponential)+
	            		  " with "+HexUtil.BytesToHex(pn.peerECDSAPubKeyHash)+
	            		  " signature "+HexUtil.BytesToHex(sig));
	              return;
		    }


		// At this point we know it's from the peer, so we can report a packet received.
		pn.ReceivedPacket(true, false);

		SendJFKMessage3(1, negType, 3, myNi, nonceResponder, hisExponential, authenticator, pn, replyTo, unknownInitiator, setupType);

		long t2=Java.CurrentTimeMillis();
		if((t2-t1)>500) {
			Logger.Error(this,"Message2 timeout error:Processing packet for "+pn.GetPeer());
		}
	}

	/*
	 * Initiator Method:Message3
	 * Process Message3
	 * Send the Initiator nonce,Responder nonce and DiffieHellman Exponential of the responder
	 * and initiator in the clear.(unVerifiedData)
	 * Send the authenticator which allows the responder to verify that a roundtrip occured
	 * Compute the signature of the unVerifiedData and encrypt it using a shared key
	 * which is derived from DHExponentials and the nonces; add a HMAC to protect it
	 *
	 * Format:
	 * Ni, Nr, g^i, g^r
	 * Authenticator - HMAC{Hkr}[g^r, g^i, Nr, Ni', IPi]
	 * HMAC{Ka}(cyphertext)
	 * IV + E{KE}[S{i}[Ni',Nr,g^i,g^r,idR, bootID, znoderefI], bootID, znoderefI*]
	 *
	 * * Noderef is sent whether or not unknownInitiator is true, however if it is, it will
	 * be a *full* noderef, otherwise it will exclude the pubkey etc.
	 *
	 * @param payload The buffer containing the decrypted auth packet.
	 * @param replyTo The peer to which we need to send the packet.
	 * @param pn The PeerNode we are talking to. CAN BE NULL in the case of anonymous initiator since we are the
	 * responder.
	 * @return byte Message3
	 */
	private void ProcessJFKMessage3(byte[] payload, int inputOffset, PeerNode pn,Peer replyTo, bool oldOpennetPeer, bool unknownInitiator, int setupType, int negType)
	{
		long t1 = Java.CurrentTimeMillis();
		int modulusLength = GetModulusLength(negType);
		int nonceSize = GetNonceSize(negType);
		if(logMINOR) Logger.Minor(this, "Got a JFK(3) message, processing it - "+pn);

		IBlockCipher c = null;
		try { c = new Rijndael(256, 256); } catch (UnsupportedCipherException e) { throw new Exception(e.Message, e); }

		int expectedLength =
			nonceSize*2 + // Ni, Nr
			modulusLength*2 + // g^i, g^r
			HASH_LENGTH + // authenticator
			HASH_LENGTH + // HMAC of the cyphertext
			(c.GetBlockSize() >> 3) + // IV
			HASH_LENGTH + // it's at least a signature
			8 +	      // a bootid
			8 + // packet tracker ID
			1;	      // znoderefI* is at least 1 byte long

		if(payload.Length < expectedLength + 3) {
			Logger.Error(this, "Packet too short from "+pn+": "+payload.Length+" after decryption in JFK(3), should be "+(expectedLength + 3));
			return;
		}

		// Ni
		byte[] nonceInitiator = new byte[nonceSize];
		Array.Copy(payload, inputOffset, nonceInitiator, 0, nonceSize);
		inputOffset += nonceSize;
		if(logDEBUG) Logger.Debug(this, "We are receiving Ni : " + HexUtil.BytesToHex(nonceInitiator));
		// Before negtype 9 we didn't hash it!
		byte[] nonceInitiatorHashed = SHA256.Digest(nonceInitiator);
		    
		// Nr
		byte[] nonceResponder = new byte[nonceSize];
		Array.Copy(payload, inputOffset, nonceResponder, 0, nonceSize);
		inputOffset += nonceSize;
		// g^i
		byte[] initiatorExponential = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset+modulusLength);
		inputOffset += modulusLength;
		// g^r
		byte[] responderExponential = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset+modulusLength);
		inputOffset += modulusLength;

		byte[] authenticator = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset+HASH_LENGTH);
		inputOffset += HASH_LENGTH;

		// We *WANT* to check the hmac before we do the lookup on the hashmap
		// @see http://bugs.hyphanet.org/view.php?id=1604
		if(!HMAC.VerifyWithSHA256(GetTransientKey(), AssembleJFKAuthenticator(responderExponential, initiatorExponential, nonceResponder, nonceInitiatorHashed, replyTo.GetAddress().GetAddress()) , authenticator)) {
			if(ShouldLogErrorInHandshake(t1)) {
			    if(logDEBUG) Logger.Debug(this, "We received the following HMAC : " + HexUtil.BytesToHex(authenticator));
			    if(logDEBUG) Logger.Debug(this, "We have Ni' : " + HexUtil.BytesToHex(nonceInitiatorHashed));
				Logger.Normal(this, "The HMAC doesn't match; let's discard the packet (either we rekeyed or we are victim of forgery) - JFK3 - "+pn);
			}
			return;
		}
		// Check try to find the authenticator in the cache.
		// If authenticator is already present, indicates duplicate/replayed message3
		// Now simply transmit the corresponding message4
		object message4 = null;
		lock (authenticatorCache) {
			message4 = authenticatorCache.JGet(new ByteArrayWrapper(authenticator));
		}
		if(message4 != null) {
			Logger.Normal(this, "We replayed a message from the cache (shouldn't happen often) - "+pn);
			// We are replaying a JFK(4).
			// Therefore if it is anon-initiator it is encrypted with our setup key.
			if(unknownInitiator) {
				SendAnonAuthPacket(1,negType,3,setupType, (byte[]) message4, null, replyTo, crypto.GetAnonSetupCipher());
			} else {
				SendAuthPacket(1, negType, 3, (byte[]) message4, pn, replyTo);
			}
			return;
		} else {
			if(logDEBUG) Logger.Debug(this, "No message4 found for "+HexUtil.BytesToHex(authenticator)+" responderExponential "+Fields.HashCode(responderExponential)+" initiatorExponential "+Fields.HashCode(initiatorExponential)+" nonceResponder "+Fields.HashCode(nonceResponder)+" nonceInitiator "+Fields.HashCode(nonceInitiatorHashed)+" address "+HexUtil.BytesToHex(replyTo.GetAddress().GetAddress()));
		}

		byte[] hmac = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset+HASH_LENGTH);
		inputOffset += HASH_LENGTH;

		byte[] computedExponential;

            ECPublicKey initiatorKey = ECDH.GetPublicKey(initiatorExponential, ecdhCurveToUse);
            ECPublicKey responderKey = ECDH.GetPublicKey(responderExponential, ecdhCurveToUse);
            ECDHLightContext ctx = FindECDHContextByPubKey(responderKey);
            if (ctx == null) {
                Logger.Error(this, "WTF? the HMAC verified but we don't know about that exponential! SHOULDN'T HAPPEN! - JFK3 - "+pn);
                // Possible this is a replay or severely delayed? We don't keep
                // every exponential we ever use.
                return;
            }
            computedExponential = ctx.GetHMACKey(initiatorKey);

		if(logDEBUG) Logger.Debug(this, "The shared Master secret is : "+HexUtil.BytesToHex(computedExponential) +" for " + pn);
		
		/* 0 is the outgoing key for the initiator, 7 for the responder */
		byte[] outgoingKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "7");
		byte[] incommingKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "0");
		byte[] Ke = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "1");
		byte[] Ka = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "2");

		byte[] hmacKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "3");
		byte[] ivKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "4");
		byte[] ivNonce = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "5");

		/* Bytes  1-4:  Initial sequence number for the initiator
		 * Bytes  5-8:  Initial sequence number for the responder
		 * Bytes  9-12: Initial message id for the initiator
		 * Bytes 13-16: Initial message id for the responder
		 * Note that we are the responder */
		byte[] sharedData = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "6");
		Array.Fill(computedExponential, (byte)0);
		int theirInitialSeqNum = ((sharedData[0] & 0xFF) << 24)
				| ((sharedData[1] & 0xFF) << 16)
				| ((sharedData[2] & 0xFF) << 8)
				| (sharedData[3] & 0xFF);
		int ourInitialSeqNum = ((sharedData[4] & 0xFF) << 24)
				| ((sharedData[5] & 0xFF) << 16)
				| ((sharedData[6] & 0xFF) << 8)
				| (sharedData[7] & 0xFF);
		int theirInitialMsgID, ourInitialMsgID;

			theirInitialMsgID =
				unknownInitiator ? GetInitialMessageID(crypto.GetMyIdentity()) :
					GetInitialMessageID(pn.identity, crypto.GetMyIdentity());
			ourInitialMsgID =
				unknownInitiator ? GetInitialMessageID(crypto.GetMyIdentity()) :
					GetInitialMessageID(crypto.GetMyIdentity(), pn.identity);

		if(logMINOR)
			Logger.Minor(this, "Their initial message ID: "+theirInitialMsgID+" ours "+ourInitialMsgID);

		c.Initialize(Ke);
		int ivLength = PCFBMode.LengthIV(c);
		int decypheredPayloadOffset = 0;
		// We compute the HMAC of ("I"+cyphertext) : the cyphertext includes the IV!
		byte[] decypheredPayload = JavaArrays.CopyOf(JFK_PREFIX_INITIATOR, JFK_PREFIX_INITIATOR.Length + payload.Length - inputOffset);
		decypheredPayloadOffset += JFK_PREFIX_INITIATOR.Length;
		Array.Copy(payload, inputOffset, decypheredPayload, decypheredPayloadOffset, decypheredPayload.Length-decypheredPayloadOffset);
		if(!HMAC.VerifyWithSHA256(Ka, decypheredPayload, hmac)) {
			Logger.Error(this, "The inner-HMAC doesn't match; let's discard the packet JFK(3) - "+pn);
			return;
		}

		PCFBMode pk = PCFBMode.Create(c, decypheredPayload, decypheredPayloadOffset);
		// Get the IV
		decypheredPayloadOffset += ivLength;
		// Decrypt the payload
		pk.BlockDecipher(decypheredPayload, decypheredPayloadOffset, decypheredPayload.Length-decypheredPayloadOffset);
		/*
		 * DecipheredData Format:
		 * Signature
		 * Node Data (starting with BootID)
		 */
		int sigLength = GetSignatureLength(negType);
		byte[] sig = new byte[sigLength];
		Array.Copy(decypheredPayload, decypheredPayloadOffset, sig, 0, sigLength);
		decypheredPayloadOffset += sigLength;
		byte[] data = new byte[decypheredPayload.Length - decypheredPayloadOffset];
		Array.Copy(decypheredPayload, decypheredPayloadOffset, data, 0, decypheredPayload.Length - decypheredPayloadOffset);
		int ptr = 0;
		long trackerID;
		trackerID = Fields.BytesToLong(data, ptr);
		if(trackerID < 0) trackerID = -1;
		ptr += 8;
		long bootID = Fields.BytesToLong(data, ptr);
		ptr += 8;
		byte[] hisRef = JavaArrays.CopyOfRange(data, ptr, data.Length);

		// construct the peernode
		if(unknownInitiator) {
			pn = GetPeerNodeFromUnknownInitiator(hisRef, setupType, pn, replyTo);
		}
		if(pn == null) {
			if(unknownInitiator) {
				// Reject
				Logger.Normal(this, "Rejecting... unable to construct PeerNode");
			} else {
				Logger.Error(this, "PeerNode is null and unknownInitiator is false!");
			}
			return;
		}

		// verify the signature
		byte[] toVerify = AssembleDHParams(nonceInitiatorHashed, nonceResponder, initiatorExponential, responderExponential, crypto.GetIdentity(negType), data);
		    if(!ECDSA.Verify(Curves.P256, pn.peerECDSAPubKey, sig, toVerify)) {
	              Logger.Error(this, "The ECDSA signature verification has failed!! JFK(3) - "+pn.GetPeer());
	                return;
		    }


		// At this point we know it's from the peer, so we can report a packet received.
		pn.ReceivedPacket(true, false);

		IBlockCipher outgoingCipher = null;
		IBlockCipher incommingCipher = null;
		IBlockCipher ivCipher = null;
		try {
			outgoingCipher = new Rijndael(256, 256);
			incommingCipher = new Rijndael(256, 256);
			ivCipher = new Rijndael(256, 256);
		} catch (UnsupportedCipherException e) {
			throw new Exception(e.Message, e);
		}
		outgoingCipher.Initialize(outgoingKey);
		incommingCipher.Initialize(incommingKey);
		ivCipher.Initialize(ivKey);

		// Promote if necessary
		bool dontWant = false;
		if(oldOpennetPeer && pn is OpennetPeerNode /* true */) {
			OpennetManager opennet = node.GetOpennet();
			OpennetPeerNode opn = (OpennetPeerNode) pn;
			if(opennet == null) {
				Logger.Normal(this, "Dumping incoming old-opennet peer as opennet just turned off: "+pn+".");
				return;
			}
			/* When an old-opennet-peer connects, add it at the top of the LRU, so that it isn't
			 * immediately dropped when there is no droppable peer to drop. If it was dropped
			 * from the bottom of the LRU list, we would not have added it to the LRU; so it was
			 * somewhere in the middle. */
			if(!opennet.WantPeer(opn, false, false, true, ConnectionType.RECONNECT)) {
				Logger.Normal(this, "No longer want peer "+pn+" - dumping it after connecting");
				dontWant = true;
				opennet.PurgeOldOpennetPeer(opn);
			}
			// wantPeer will call node.peers.addPeer(), we don't have to.
		}
		if((!dontWant) && !crypto.AllowConnection(pn, replyTo.GetFreenetAddress())) {
			if(pn is DarknetPeerNode) {
				Logger.Error(this, "Dropping peer "+pn+" because don't want connection due to others on the same IP address!");
				Console.WriteLine("Disconnecting permanently from your friend \""+((DarknetPeerNode)pn).GetName()+"\" because other peers are using the same IP address!");
			}
			Logger.Normal(this, "Rejecting connection because already have something with the same IP");
			dontWant = true;
		}

		long newTrackerID = pn.CompletedHandshake(
				bootID, hisRef, 0, hisRef.Length, outgoingCipher, outgoingKey, incommingCipher,
				incommingKey, replyTo, true, negType, trackerID, false, false, hmacKey, ivCipher,
				ivNonce, ourInitialSeqNum, theirInitialSeqNum, ourInitialMsgID, theirInitialMsgID);
		
		if(newTrackerID > 0) {

			// Send reply
			SendJFKMessage4(1, negType, 3, nonceInitiatorHashed, nonceResponder,initiatorExponential, responderExponential,
					c, Ke, Ka, authenticator, hisRef, pn, replyTo, unknownInitiator, setupType, newTrackerID, newTrackerID == trackerID);

			if(dontWant) {
				node.GetPeers().DisconnectAndRemove(pn, true, true, true); // Let it connect then tell it to remove it.
			} else {
				pn.MaybeSendInitialMessages();
			}
		} else {
			Logger.Error(this, "Handshake failure! with "+pn.GetPeer());
			// Don't send the JFK(4). We have not successfully connected.
		}

		if (logMINOR) Logger.Minor(this, "Seed client connected with negtype " + negType);

		long t2=Java.CurrentTimeMillis();
		if((t2-t1)>500) {
			Logger.Error(this,"Message3 Processing packet for "+pn.GetPeer()+" took "+TimeUtil.FormatTime(t2-t1, 3, true));
		}
	}

	private PeerNode GetPeerNodeFromUnknownInitiator(byte[] hisRef, int setupType, PeerNode pn, Peer from) {
		if(setupType == SETUP_OPENNET_SEEDNODE) {
			OpennetManager om = node.GetOpennet();
			if(om == null) {
				Logger.Error(this, "Opennet disabled, ignoring seednode connect attempt");
				// FIXME Send some sort of explicit rejection message.
				return null;
			}
			SimpleFieldSet @ref = OpennetManager.ValidateNoderef(hisRef, 0, hisRef.Length, null, true);
			if(@ref == null) {
				Logger.Error(this, "Invalid noderef");
				// FIXME Send some sort of explicit rejection message.
				return null;
			}
			PeerNode seed;
			try {
				seed = new SeedClientPeerNode(@ref, node, crypto);
				// Don't tell tracker yet as we don't have the address yet.
			} catch (FSParseException e) {
				Logger.Error(this, "Invalid seed client noderef: "+e+" from "+from, e);
				return null;
			} catch (PeerParseException e) {
				Logger.Error(this, "Invalid seed client noderef: "+e+" from "+from, e);
				return null;
			} catch (ReferenceSignatureVerificationException e) {
				Logger.Error(this, "Invalid seed client noderef: "+e+" from "+from, e);
				return null;
			} catch (PeerTooOldException e) {
                Logger.Error(this, "Invalid seed client noderef: "+e+" from "+from, e);
                return null;
            }
			if(seed.JEquals(pn)) {
				Logger.Normal(this, "Already connected to seednode");
				return pn;
			}
			node.GetPeers().AddPeer(seed);
			return seed;
		} else {
			Logger.Error(this, "Unknown setup type");
			return null;
		}
	}

	/*
	 * Responder Method:Message4
	 * Process Message4
	 *
	 * Format:
	 * HMAC{Ka}[cyphertext]
	 * IV + E{Ke}[S{R}[Ni', Nr, g^i, g^r, IDi, bootID, znoderefR, znoderefI], bootID, znoderefR]
	 *
	 * @param payload The decrypted auth packet.
	 * @param pn The PeerNode we are talking to. Cannot be null as we are the initiator.
	 * @param replyTo The Peer we are replying to.
	 */
	private bool ProcessJFKMessage4(byte[] payload, int inputOffset, PeerNode pn, Peer replyTo, bool oldOpennetPeer, bool unknownInitiator, int setupType, int negType)
	{
		long t1 = Java.CurrentTimeMillis();
		int modulusLength = GetModulusLength(negType);
		int signLength = GetSignatureLength(negType);
		if(logMINOR) Logger.Minor(this, "Got a JFK(4) message, processing it - "+pn.GetPeer());
		if(pn.jfkMyRef == null) {
			string error = "Got a JFK(4) message but no pn.jfkMyRef for "+pn;
			if(node.GetUptime() < ((long)(60) * 1000)) {
				Logger.Minor(this, error);
			} else {
				Logger.Error(this, error);
			}
		}
		IBlockCipher c = null;
		try { c = new Rijndael(256, 256); } catch (UnsupportedCipherException e) { throw new Exception(e.Message, e); }

		int expectedLength =
			HASH_LENGTH + // HMAC of the cyphertext
			(c.GetBlockSize() >> 3) + // IV
			signLength + // the signature
			9 + // ID of packet tracker, plus boolean byte
			8+ // bootID
			1; // znoderefR

		if(payload.Length - inputOffset < expectedLength + 3) {
			Logger.Error(this, "Packet too short from "+pn.GetPeer()+": "+payload.Length+" after decryption in JFK(4), should be "+(expectedLength + 3));
			return false;
		}
		byte[] jfkBuffer = pn.GetJFKBuffer();
		if(jfkBuffer == null) {
			Logger.Normal(this, "We have already handled this message... might be a replay or a bug - "+pn);
			return false;
		}

		byte[] hmac = JavaArrays.CopyOfRange(payload, inputOffset, inputOffset+HASH_LENGTH);
		inputOffset += HASH_LENGTH;

		c.Initialize(pn.jfkKe);
		int ivLength = PCFBMode.LengthIV(c);
		int decypheredPayloadOffset = 0;
		// We compute the HMAC of ("R"+cyphertext) : the cyphertext includes the IV!
		byte[] decypheredPayload = JavaArrays.CopyOf(JFK_PREFIX_RESPONDER, JFK_PREFIX_RESPONDER.Length + payload.Length - inputOffset);
		decypheredPayloadOffset += JFK_PREFIX_RESPONDER.Length;
		Array.Copy(payload, inputOffset, decypheredPayload, decypheredPayloadOffset, payload.Length-inputOffset);
		if(!HMAC.VerifyWithSHA256(pn.jfkKa, decypheredPayload, hmac)) {
			Logger.Normal(this, "The digest-HMAC doesn't match; let's discard the packet - "+pn.GetPeer());
			return false;
		}

		// Try to find the HMAC in the cache:
		// If it is already present it indicates duplicate/replayed message4 and we can discard
		// If it's not, we can add it with a timestamp
		byte[] message4Timestamp = null;
		lock (authenticatorCache) {
			ByteArrayWrapper hmacBAW = new ByteArrayWrapper(hmac);
			message4Timestamp = authenticatorCache.JGet(hmacBAW);
			if(message4Timestamp == null) { // normal behaviour
				authenticatorCache.JPut(hmacBAW, Fields.LongToBytes(t1));
			}
		}
		if(message4Timestamp != null) {
			Logger.Normal(this, "We got a replayed message4 (first handled at "+TimeUtil.FormatTime(t1-Fields.BytesToLong(message4Timestamp))+") from - "+pn);
			return true;
		}

		// Get the IV
		PCFBMode pk = PCFBMode.Create(c, decypheredPayload, decypheredPayloadOffset);
		decypheredPayloadOffset += ivLength;
		// Decrypt the payload
		pk.BlockDecipher(decypheredPayload, decypheredPayloadOffset, decypheredPayload.Length - decypheredPayloadOffset);
		/*
		 * DecipheredData Format:
		 * Signature-r,s
		 * bootID, znoderef
		 */
        byte[] sig = new byte[signLength];
        Array.Copy(decypheredPayload, decypheredPayloadOffset, sig, 0, signLength);
        decypheredPayloadOffset += signLength;
		byte[] data = new byte[decypheredPayload.Length - decypheredPayloadOffset];
		Array.Copy(decypheredPayload, decypheredPayloadOffset, data, 0, decypheredPayload.Length - decypheredPayloadOffset);
		int ptr = 0;
		long trackerID;
		bool reusedTracker;
		trackerID = Fields.BytesToLong(data, ptr);
		ptr += 8;
		reusedTracker = data[ptr++] != 0;
		long bootID = Fields.BytesToLong(data, ptr);
		ptr += 8;
		byte[] hisRef = JavaArrays.CopyOfRange(data, ptr, data.Length);

		// verify the signature
		int dataLen = hisRef.Length + 8 + 9;
		int nonceSize = GetNonceSize(negType);
		int nonceSizeHashed = HASH_LENGTH;
		byte[] identity = crypto.GetIdentity(negType);
		byte[] locallyGeneratedText = new byte[nonceSizeHashed + nonceSize + modulusLength * 2 + identity.Length + dataLen + pn.jfkMyRef.Length];
		int bufferOffset = nonceSizeHashed + nonceSize + modulusLength*2;
		Array.Copy(jfkBuffer, 0, locallyGeneratedText, 0, bufferOffset);
		Array.Copy(identity, 0, locallyGeneratedText, bufferOffset, identity.Length);
		bufferOffset += identity.Length;
		// bootID
		Array.Copy(data, 0, locallyGeneratedText, bufferOffset, dataLen);
		bufferOffset += dataLen;
		Array.Copy(pn.jfkMyRef, 0, locallyGeneratedText, bufferOffset, pn.jfkMyRef.Length);
	        if(!ECDSA.Verify(Curves.P256, pn.peerECDSAPubKey, sig, locallyGeneratedText)) {
	            Logger.Error(this, "The ECDSA signature verification has failed!! JFK(4) - "+pn.GetPeer()+" length "+locallyGeneratedText.Length+" hisRef "+hisRef.Length+" hash "+Fields.HashCode(hisRef)+" myRef "+pn.jfkMyRef.Length+" hash "+Fields.HashCode(pn.jfkMyRef)+" boot ID "+bootID);
	            return true;
	        }


		// Received a packet
		pn.ReceivedPacket(true, false);

		// Promote if necessary
		bool dontWant = false;
		if(oldOpennetPeer && pn is OpennetPeerNode /* true */) {
		    OpennetPeerNode opn = (OpennetPeerNode) pn;
			OpennetManager opennet = node.GetOpennet();
			if(opennet == null) {
				Logger.Normal(this, "Dumping incoming old-opennet peer as opennet just turned off: "+pn+".");
				return true;
			}
			/* When an old-opennet-peer connects, add it at the top of the LRU, so that it isn't
			 * immediately dropped when there is no droppable peer to drop. If it was dropped
			 * from the bottom of the LRU list, we would not have added it to the LRU; so it was
			 * somewhere in the middle. */
			if(!opennet.WantPeer(opn, false, false, true, ConnectionType.RECONNECT)) {
				Logger.Normal(this, "No longer want peer "+pn+" - dumping it after connecting");
				dontWant = true;
				opennet.PurgeOldOpennetPeer(opn);
			}
			// wantPeer will call node.peers.addPeer(), we don't have to.
		}
		if((!dontWant) && !crypto.AllowConnection(pn, replyTo.GetFreenetAddress())) {
			Logger.Normal(this, "Rejecting connection because already have something with the same IP");
			dontWant = true;
		}

		// We change the key
		IBlockCipher ivCipher = null;
		IBlockCipher outgoingCipher = null;
		IBlockCipher incommingCipher = null;
		try {
			ivCipher = new Rijndael(256, 256);
			outgoingCipher = new Rijndael(256, 256);
			incommingCipher = new Rijndael(256, 256);
		} catch (UnsupportedCipherException e) {
			throw new Exception(e.Message, e);
		}

		outgoingCipher.Initialize(pn.outgoingKey);
		incommingCipher.Initialize(pn.incommingKey);
		ivCipher.Initialize(pn.ivKey);

		long newTrackerID = pn.CompletedHandshake(
				bootID, hisRef, 0, hisRef.Length, outgoingCipher, pn.outgoingKey, incommingCipher,
				pn.incommingKey, replyTo, false, negType, trackerID, true, reusedTracker, pn.hmacKey,
				ivCipher, pn.ivNonce, pn.ourInitialSeqNum, pn.theirInitialSeqNum, pn.ourInitialMsgID,
				pn.theirInitialMsgID);
		if(newTrackerID >= 0) {
			if(dontWant) {
				node.GetPeers().DisconnectAndRemove(pn, true, true, true);
			} else {
				pn.MaybeSendInitialMessages();
			}
		} else {
			Logger.Error(this, "Handshake failed!");
		}

		// cleanup
		// FIXME: maybe we should copy zeros/garbage into it before leaving it to the GC
		pn.SetJFKBuffer(null);
		pn.jfkKa = null;
		pn.jfkKe = null;
		pn.outgoingKey = null;
		pn.incommingKey = null;
		pn.hmacKey = null;
		pn.ivKey = null;
		pn.ivNonce = null;
		pn.ourInitialSeqNum = 0;
		pn.theirInitialSeqNum = 0;
		pn.ourInitialMsgID = 0;
		pn.theirInitialMsgID = 0;
		// We want to clear it here so that new handshake requests
		// will be sent with a different DH pair
		pn.SetKeyAgreementSchemeContext(null);
		lock (pn.jfkNoncesSent) {
			// FIXME TRUE MULTI-HOMING: winner-takes-all, kill all other connection attempts since we can't deal with multiple active connections
			// Also avoids leaking
			pn.jfkNoncesSent.Clear();
		}

		long t2=Java.CurrentTimeMillis();
		if((t2-t1)>500)
			Logger.Error(this,"Message4 timeout error:Processing packet from "+pn.GetPeer());
		return true;
	}

	/*
	 * Format:
	 * Ni, Nr, g^i, g^r
	 * Authenticator - HMAC{Hkr}[g^r, g^i, Nr, Ni', IPi]
	 * HMAC{Ka}(cyphertext)
	 * IV + E{KE}[S{i}[Ni',Nr,g^i,g^r,idR, bootID, znoderefI], bootID, znoderefI]
	 *
	 * @param pn The PeerNode to encrypt the message for. Cannot be null as we are the initiator.
	 * @param replyTo The Peer to send the packet to.
	 */

	private void SendJFKMessage3(int version,int negType,int phase,byte[] nonceInitiator,byte[] nonceResponder,byte[] hisExponential, byte[] authenticator, PeerNode pn, Peer replyTo, bool unknownInitiator, int setupType)
	{
		if(logMINOR) Logger.Minor(this, "Sending a JFK(3) message to "+pn.GetPeer());
		int modulusLength = GetModulusLength(negType);
		int signLength = GetSignatureLength(negType);
		int nonceSize = GetNonceSize(negType);
        // Pre negtype 9 we were sending Ni as opposed to Ni'
        byte[] nonceInitiatorHashed = SHA256.Digest(nonceInitiator);
        
		long t1=Java.CurrentTimeMillis();
		IBlockCipher c = null;
		try { c = new Rijndael(256, 256); } catch (UnsupportedCipherException e) { throw new Exception(e.Message, e); }
		KeyAgreementSchemeContext ctx = pn.GetKeyAgreementSchemeContext();
		if(ctx == null) return;
		byte[] ourExponential = ctx.GetPublicKeyNetworkFormat();
		pn.jfkMyRef = unknownInitiator ? crypto.MyCompressedHeavySetupRef() : crypto.MyCompressedSetupRef();
		byte[] data = new byte[8 + 8 + pn.jfkMyRef.Length];
		int ptr = 0;
		long trackerID;
		trackerID = pn.GetReusableTrackerID();
		Array.Copy(Fields.LongToBytes(trackerID), 0, data, ptr, 8);
		ptr += 8;
		if(logMINOR) Logger.Minor(this, "Sending tracker ID "+trackerID+" in JFK(3)");
		Array.Copy(Fields.LongToBytes(pn.GetOutgoingBootID()), 0, data, ptr, 8);
		ptr += 8;
		Array.Copy(pn.jfkMyRef, 0, data, ptr, pn.jfkMyRef.Length);
		byte[] message3 = new byte[nonceSize*2 + // nI, nR
		                           modulusLength*2 + // g^i, g^r
		                           HASH_LENGTH + // authenticator
		                           HASH_LENGTH + // HMAC(cyphertext)
		                           (c.GetBlockSize() >> 3) + // IV
		                           signLength + // Signature
		                           data.Length]; // The bootid+noderef
		int offset = 0;
		// Ni
		Array.Copy(nonceInitiator, 0, message3, offset, nonceSize);
		offset += nonceSize;
		if(logDEBUG) Logger.Debug(this, "We are sending Ni : " + HexUtil.BytesToHex(nonceInitiator));
		// Nr
		Array.Copy(nonceResponder, 0, message3, offset, nonceSize);
		offset += nonceSize;
		// g^i
		Array.Copy(ourExponential, 0,message3, offset, ourExponential.Length);
		offset += ourExponential.Length;
		// g^r
		Array.Copy(hisExponential, 0,message3, offset, hisExponential.Length);
		offset += hisExponential.Length;

		// Authenticator
		Array.Copy(authenticator, 0, message3, offset, HASH_LENGTH);
		offset += HASH_LENGTH;
		/*
		 * Digital Signature of the message with the private key belonging to the initiator/responder
		 * It is assumed to be non-message recovering
		 */
		// save parameters so that we can verify message4
		byte[] toSign = AssembleDHParams(nonceInitiatorHashed, nonceResponder, ourExponential, hisExponential, pn.GetPubKeyHash(), data);
		pn.SetJFKBuffer(toSign);
		byte[] sig = crypto.EcdsaSign(toSign);

		byte[] computedExponential=((ECDHLightContext)ctx).GetHMACKey(ECDH.GetPublicKey(hisExponential, ecdhCurveToUse));

		if(logDEBUG) Logger.Debug(this, "The shared Master secret is : "+HexUtil.BytesToHex(computedExponential)+ " for " + pn);
		/* 0 is the outgoing key for the initiator, 7 for the responder */
		pn.outgoingKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "0");
		pn.incommingKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "7");
		pn.jfkKe = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "1");
		pn.jfkKa = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "2");

		pn.hmacKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "3");
		pn.ivKey = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "4");
		pn.ivNonce = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "5");

		/* Bytes  1-4:  Initial sequence number for the initiator
		 * Bytes  5-8:  Initial sequence number for the responder
		 * Bytes  9-12: Initial message id for the initiator
		 * Bytes 13-16: Initial message id for the responder
		 * Note that we are the initiator */
		byte[] sharedData = ComputeJFKSharedKey(computedExponential, nonceInitiatorHashed, nonceResponder, "6");
	    Array.Fill(computedExponential, (byte)0);
		pn.ourInitialSeqNum = ((sharedData[0] & 0xFF) << 24)
				| ((sharedData[1] & 0xFF) << 16)
				| ((sharedData[2] & 0xFF) << 8)
				| (sharedData[3] & 0xFF);
		pn.theirInitialSeqNum = ((sharedData[4] & 0xFF) << 24)
				| ((sharedData[5] & 0xFF) << 16)
				| ((sharedData[6] & 0xFF) << 8)
				| (sharedData[7] & 0xFF);

			pn.theirInitialMsgID =
				unknownInitiator ? GetInitialMessageID(pn.identity) :
					GetInitialMessageID(pn.identity, crypto.GetMyIdentity());
			pn.ourInitialMsgID =
				unknownInitiator ? GetInitialMessageID(pn.identity) :
					GetInitialMessageID(crypto.GetMyIdentity(), pn.identity);

		if(logMINOR)
			Logger.Minor(this, "Their initial message ID: "+pn.theirInitialMsgID+" ours "+pn.ourInitialMsgID);


		c.Initialize(pn.jfkKe);
		int ivLength = PCFBMode.LengthIV(c);
		byte[] iv = new byte[ivLength];
		node.GetRandom().NextBytes(iv);
		PCFBMode pcfb = PCFBMode.Create(c, iv);
		int cleartextOffset = 0;
		byte[] cleartext = new byte[JFK_PREFIX_INITIATOR.Length + ivLength + sig.Length + data.Length];
		Array.Copy(JFK_PREFIX_INITIATOR, 0, cleartext, cleartextOffset, JFK_PREFIX_INITIATOR.Length);
		cleartextOffset += JFK_PREFIX_INITIATOR.Length;
		Array.Copy(iv, 0, cleartext, cleartextOffset, ivLength);
		cleartextOffset += ivLength;
		Array.Copy(sig, 0, cleartext, cleartextOffset, sig.Length);
		cleartextOffset += sig.Length;
		Array.Copy(data, 0, cleartext, cleartextOffset, data.Length);
		cleartextOffset += data.Length;

		int cleartextToEncypherOffset = JFK_PREFIX_INITIATOR.Length + ivLength;
		pcfb.BlockEncipher(cleartext, cleartextToEncypherOffset, cleartext.Length-cleartextToEncypherOffset);

		// We compute the HMAC of (prefix + cyphertext) Includes the IV!
		byte[] hmac = HMAC.MacWithSHA256(pn.jfkKa, cleartext);

		// copy stuffs back to the message
		Array.Copy(hmac, 0, message3, offset, HASH_LENGTH);
		offset += HASH_LENGTH;
		Array.Copy(iv, 0, message3, offset, ivLength);
		offset += ivLength;
		Array.Copy(cleartext, cleartextToEncypherOffset, message3, offset, cleartext.Length-cleartextToEncypherOffset);

		// cache the message
		lock (authenticatorCache) {
			if(!MaybeResetTransientKey())
				authenticatorCache.JPut(new ByteArrayWrapper(authenticator),message3);
		}
		long timeSent = Java.CurrentTimeMillis();
		if(unknownInitiator) {
			SendAnonAuthPacket(1, negType, 2, setupType, message3, pn, replyTo, pn.anonymousInitiatorSetupCipher);
		} else {
			SendAuthPacket(1, negType, 2, message3, pn, replyTo);
		}

		/* Re-send the packet after 5sec if we don't get any reply */
		node.GetTicker().QueueTimedJob(new Runnable_Anon1(this, message3, negType, pn, replyTo, setupType, timeSent, unknownInitiator), ((long)(5) * 1000));
		long t2=Java.CurrentTimeMillis();
		if((t2-t1)>((long)(500) * 1))
			Logger.Error(this,"Message3 timeout error:Sending packet for "+pn.GetPeer());
	}

	private int GetInitialMessageID(byte[] identity) {
		MessageDigest md = SHA256.GetMessageDigest();
		md.Update(identity);
		// Similar to JFK keygen, should be safe enough.
		md.Update("INITIAL0".JGetBytesUtf8());
		byte[] hashed = md.Digest();
		return Fields.BytesToInt(hashed, 0);
	}

	private int GetInitialMessageID(byte[] identity, byte[] otherIdentity) {
		MessageDigest md = SHA256.GetMessageDigest();
		md.Update(identity);
		md.Update(otherIdentity);
		// Similar to JFK keygen, should be safe enough.
		md.Update("INITIAL1".JGetBytesUtf8());
		byte[] hashed = md.Digest();
		return Fields.BytesToInt(hashed, 0);
	}

	/*
	 * Format:
	 * HMAC{Ka}(cyphertext)
	 * IV, E{Ke}[S{R}[Ni',Nr,g^i,g^r,idI, bootID, znoderefR, znoderefI],bootID,znoderefR]
	 *
	 * @param replyTo The Peer we are replying to.
	 * @param pn The PeerNode to encrypt the auth packet to. Cannot be null, because even in anonymous initiator,
	 * we will have created one before calling this method.
	 */
	private void SendJFKMessage4(int version,int negType,int phase,byte[] nonceInitiatorHashed,byte[] nonceResponder,byte[] initiatorExponential,byte[] responderExponential, IBlockCipher c, byte[] Ke, byte[] Ka, byte[] authenticator, byte[] hisRef, PeerNode pn, Peer replyTo, bool unknownInitiator, int setupType, long newTrackerID, bool sameAsOldTrackerID)
	{
		if(logMINOR)
			Logger.Minor(this, "Sending a JFK(4) message to "+pn.GetPeer());
		long t1=Java.CurrentTimeMillis();

		byte[] myRef = crypto.MyCompressedSetupRef();
		byte[] data = new byte[9 + 8 + myRef.Length + hisRef.Length];
		int ptr = 0;
		Array.Copy(Fields.LongToBytes(newTrackerID), 0, data, ptr, 8);
		ptr += 8;
		data[ptr++] = (byte) (sameAsOldTrackerID ? 1 : 0);

		Array.Copy(Fields.LongToBytes(pn.GetOutgoingBootID()), 0, data, ptr, 8);
		ptr += 8;
		Array.Copy(myRef, 0, data, ptr, myRef.Length);
		ptr += myRef.Length;
		Array.Copy(hisRef, 0, data, ptr, hisRef.Length);

		byte[] @params = AssembleDHParams(nonceInitiatorHashed, nonceResponder, initiatorExponential, responderExponential, pn.GetPubKeyHash(), data);
		if(logMINOR)
			Logger.Minor(this, "Message length "+@params.Length+" myRef: "+myRef.Length+" hash "+Fields.HashCode(myRef)+" hisRef: "+hisRef.Length+" hash "+Fields.HashCode(hisRef)+" boot ID "+node.GetBootId());
		byte[] sig = crypto.EcdsaSign(@params);

		int ivLength = PCFBMode.LengthIV(c);
		byte[] iv=new byte[ivLength];
		node.GetRandom().NextBytes(iv);
		PCFBMode pk=PCFBMode.Create(c, iv);
		// Don't include the last bit
		int dataLength = data.Length - hisRef.Length;
		byte[] cyphertext = new byte[JFK_PREFIX_RESPONDER.Length + ivLength + sig.Length + dataLength];
		int cleartextOffset = 0;
		Array.Copy(JFK_PREFIX_RESPONDER, 0, cyphertext, cleartextOffset, JFK_PREFIX_RESPONDER.Length);
		cleartextOffset += JFK_PREFIX_RESPONDER.Length;
		Array.Copy(iv, 0, cyphertext, cleartextOffset, ivLength);
		cleartextOffset += ivLength;
		Array.Copy(sig, 0, cyphertext, cleartextOffset, sig.Length);
		cleartextOffset += sig.Length;
		Array.Copy(data, 0, cyphertext, cleartextOffset, dataLength);
		cleartextOffset += dataLength;
		// Now encrypt the cleartext[Signature]
		int cleartextToEncypherOffset = JFK_PREFIX_RESPONDER.Length + ivLength;
		pk.BlockEncipher(cyphertext, cleartextToEncypherOffset, cyphertext.Length - cleartextToEncypherOffset);

		// We compute the HMAC of (prefix + iv + signature)
		byte[] hmac = HMAC.MacWithSHA256(Ka, cyphertext);

		// Message4 = hmac + IV + encryptedSignature
		byte[] message4 = new byte[HASH_LENGTH + ivLength + (cyphertext.Length - cleartextToEncypherOffset)];
		int offset = 0;
		Array.Copy(hmac, 0, message4, offset, HASH_LENGTH);
		offset += HASH_LENGTH;
		Array.Copy(iv, 0, message4, offset, ivLength);
		offset += ivLength;
		Array.Copy(cyphertext, cleartextToEncypherOffset, message4, offset, cyphertext.Length - cleartextToEncypherOffset);

		// cache the message
		lock (authenticatorCache) {
			if(!MaybeResetTransientKey())
				authenticatorCache.JPut(new ByteArrayWrapper(authenticator), message4);
			if(logDEBUG) Logger.Debug(this, "Storing JFK(4) for "+HexUtil.BytesToHex(authenticator));
		}

		if(unknownInitiator) {
			SendAnonAuthPacket(1, negType, 3, setupType, message4, pn, replyTo, crypto.GetAnonSetupCipher());
		} else {
			SendAuthPacket(1, negType, 3, message4, pn, replyTo);
		}
		long t2=Java.CurrentTimeMillis();
		if((t2-t1)>500)
			Logger.Error(this,"Message4 timeout error:Sending packet for "+pn.GetPeer());
	}

	/**
	 * Send an auth packet.
	 */
	private void SendAuthPacket(int version, int negType, int phase, byte[] data, PeerNode pn, Peer replyTo) {
		if(pn == null) throw new ArgumentException("pn shouldn't be null here!");
		byte[] output = new byte[data.Length+3];
		output[0] = (byte) version;
		output[1] = (byte) negType;
		output[2] = (byte) phase;
		Array.Copy(data, 0, output, 3, data.Length);
		if(logMINOR) {
			long now = Java.CurrentTimeMillis();
			string delta = "never";
			long last = pn.LastSentPacketTime();
			delta = TimeUtil.FormatTime(now - last, 2, true) + " ago";
			Logger.Minor(this, "Sending auth packet for "+ JavaString.ValueOf(pn.GetPeer())+" (phase="+phase+", ver="+version+", nt="+negType+") (last packet sent "+delta+") to "+replyTo+" data.length="+data.Length+" to "+replyTo);
		}
		SendAuthPacket(output, pn.outgoingSetupCipher, pn, replyTo, false);
	}

	/**
	 * @param version
	 * @param negType
	 * @param phase
	 * @param setupType
	 * @param data
	 * @param pn May be null. If not null, used for details such as anti-firewall hacks.
	 * @param replyTo
	 * @param cipher
	 */
	private void SendAnonAuthPacket(int version, int negType, int phase, int setupType, byte[] data, PeerNode pn, Peer replyTo, IBlockCipher cipher) {
		byte[] output = new byte[data.Length+4];
		output[0] = (byte) version;
		output[1] = (byte) negType;
		output[2] = (byte) phase;
		output[3] = (byte) setupType;
		Array.Copy(data, 0, output, 4, data.Length);
		if(logMINOR) Logger.Minor(this, "Sending anon auth packet (phase="+phase+", ver="+version+", nt="+negType+", setup="+setupType+") data.length="+data.Length);
		SendAuthPacket(output, cipher, pn, replyTo, true);
	}

	/**
	 * Send an auth packet (we have constructed the payload, now hash it, pad it, encrypt it).
	 */
	private void SendAuthPacket(byte[] output, IBlockCipher cipher, PeerNode pn, Peer replyTo, bool anonAuth) {
		int length = output.Length;
		if(length > sock.GetMaxPacketSize()) {
			throw new InvalidOperationException("Cannot send auth packet: too long: "+length);
		}
		byte[] iv = new byte[PCFBMode.LengthIV(cipher)];
		node.GetRandom().NextBytes(iv);
		byte[] hash = SHA256.Digest(output);
		if(logDEBUG) Logger.Debug(this, "Data hash: "+HexUtil.BytesToHex(hash));
		int prePaddingLength = iv.Length + hash.Length + 2 /* length */ + output.Length;
		int maxPacketSize = sock.GetMaxPacketSize();
		int paddingLength;
		if(prePaddingLength < maxPacketSize) {
			paddingLength = node.GetFastWeakRandom().NextInt(Math.Min((int)100, maxPacketSize - prePaddingLength));
		} else {
			paddingLength = 0; // Avoid oversize packets if at all possible, the MTU is an estimate and may be wrong, and fragmented packets are often dropped by firewalls.
			// Tell the devs, this shouldn't happen.
			Logger.Error(this, "Warning: sending oversize auth packet (anonAuth="+anonAuth+") of "+prePaddingLength+" bytes!");
		}
		if(paddingLength < 0) paddingLength = 0;
		byte[] data = new byte[prePaddingLength + paddingLength];
		PCFBMode pcfb = PCFBMode.Create(cipher, iv);
		Array.Copy(iv, 0, data, 0, iv.Length);
		pcfb.BlockEncipher(hash, 0, hash.Length);
		Array.Copy(hash, 0, data, iv.Length, hash.Length);
		if(logMINOR) Logger.Minor(this, "Payload length: "+length+" padded length "+data.Length);
		data[hash.Length+iv.Length] = (byte) pcfb.Encipher((byte)(length>>8));
		data[hash.Length+iv.Length+1] = (byte) pcfb.Encipher((byte)length);
		pcfb.BlockEncipher(output, 0, output.Length);
		Array.Copy(output, 0, data, hash.Length+iv.Length+2, output.Length);

		Util.RandomBytes(node.GetFastWeakRandom(), data, hash.Length+iv.Length+2+output.Length, paddingLength);
		try {
			SendPacket(data, replyTo, pn);
			node.GetNodeStats().ReportAuthBytes(data.Length + sock.GetHeadersLength(replyTo));
		} catch (LocalAddressException e) {
			Logger.Warning(this, "Tried to send auth packet to local address: "+replyTo+" for "+pn+" - maybe you should set allowLocalAddresses for this peer??");
		}
	}

	private void SendPacket(byte[] data, Peer replyTo, PeerNode pn) {
		if(pn != null) {
			if(pn.IsIgnoreSource()) {
				Peer p = pn.GetPeer();
				if(p != null) replyTo = p;
			}
		}
		sock.SendPacket(data, replyTo, pn == null ? crypto.GetConfig().AlwaysAllowLocalAddresses() : pn.AllowLocalAddresses());
		if(pn != null)
			pn.ReportOutgoingBytes(data.Length);
		if(PeerNode.ShouldThrottle(replyTo, node)) {
			node.GetOutputThrottle().ForceGrab(data.Length);
		}
	}

	/**
	 * Should we log an error for an event that could easily be
	 * caused by a handshake across a restart boundary?
	 */
	private bool ShouldLogErrorInHandshake(long now) {
		if(now - node.GetStartupTime() < Node.HANDSHAKE_TIMEOUT*2)
			return false;
		return true;
	}

	/* (non-Javadoc)
	 * @see freenet.node.OutgoingPacketMangler#sendHandshake(freenet.node.PeerNode)
	 */
	public virtual void SendHandshake(PeerNode pn, bool notRegistered) {
		int negType = pn.SelectNegType(this);
		if(negType == -1) {
			// Pick a random negType from what I do support
			int[] negTypes = SupportedNegTypes(true);
			negType = negTypes[node.GetRandom().NextInt(negTypes.Length)];
			Logger.Normal(this, "Cannot send handshake to "+pn+" because no common negTypes, choosing random negType of "+negType);
		}
		if(logMINOR) Logger.Minor(this, "Possibly sending handshake to "+pn+" negotiation type "+negType);

		Peer peer = pn.GetHandshakeIP();
		if(peer == null) {
			pn.CouldNotSendHandshake(notRegistered);
			return;
		}
		Peer oldPeer = peer;
		peer = peer.DropHostName();
		if(peer == null) {
			Logger.Error(this, "No address for peer "+oldPeer+" so cannot send handshake");
			pn.CouldNotSendHandshake(notRegistered);
			return;
		}
		try {
			SendJFKMessage1(pn, peer, pn.HandshakeUnknownInitiator(), pn.HandshakeSetupType(), negType);
		} catch (NoContextsException e) {
			HandleNoContextsException(e, NoContextsException.CONTEXT.SENDING);
			return;
		}
		if(logMINOR)
			Logger.Minor(this, "Sending handshake to "+peer+" for "+pn);
		pn.SentHandshake(notRegistered);
	}

	/* (non-Javadoc)
	 * @see freenet.node.OutgoingPacketMangler#isDisconnected(freenet.io.comm.PeerContext)
	 */
	public virtual bool IsDisconnected(IPeerContext context) {
		if(context == null) return false;
		return !context.IsConnected();
	}

	public virtual int[] SupportedNegTypes(bool forPublic) {
		return new int[] { 10 };
	}

	public virtual ISocketHandler GetSocketHandler() {
		return sock;
	}

	public virtual Peer[] GetPrimaryIPAddress() {
		return crypto.GetDetector().GetPrimaryPeers();
	}

	public virtual byte[] GetCompressedNoderef() {
		return crypto.MyCompressedFullRef();
	}

	public virtual bool AlwaysAllowLocalAddresses() {
		return crypto.GetConfig().AlwaysAllowLocalAddresses();
	}


	private ECDHLightContext _genECDHLightContext() {
        ECDHLightContext ctx = new ECDHLightContext(ecdhCurveToUse);
        ctx.SetECDSASignature(crypto.EcdsaSign(ctx.GetPublicKeyNetworkFormat()));
        if(logDEBUG) Logger.Debug(this, "ECDSA Signature: "+HexUtil.BytesToHex(ctx.ecdsaSig)+" for "+HexUtil.BytesToHex(ctx.GetPublicKeyNetworkFormat()));
        return ctx;
    }

    private void _fillJFKECDHFIFOOffThread() {
        // do it off-thread
        node.GetExecutor().Execute(new PrioRunnable(() => {
                _fillJFKECDHFIFO();
            }, NativeThread.MIN_PRIORITY), "ECDH exponential signing");
    }
    
	private void _fillJFKECDHFIFO() {
        lock (ecdhContextFIFO) {
            int size = ecdhContextFIFO.Size();
            if((size > 0) && (size + 1 > DH_CONTEXT_BUFFER_SIZE)) {
                ECDHLightContext result = null;
                long oldestSeen = long.MaxValue;

                foreach (ECDHLightContext tmp in ecdhContextFIFO) {
                    if(tmp.lifetime < oldestSeen) {
                        oldestSeen = tmp.lifetime;
                        result = tmp;
                    }
                }
                ecdhContextFIFO.JRemove(ecdhContextToBePrunned = result);
            }

            ecdhContextFIFO.AddLast(_genECDHLightContext());
        }
    }
	
    /**
     * Change the ECDH key on a regular basis but at most once every 30sec
     *
     * @return {@link ECDHLightContext}
     * @throws NoContextsException 
     */
    private ECDHLightContext GetECDHLightContext() {
        long now = Java.CurrentTimeMillis();
        ECDHLightContext result = null;

        lock (ecdhContextFIFO) {
            result = ecdhContextFIFO.PollFirst();
            
            // Shall we replace one element of the queue ?
            if((jfkECDHLastGenerationTimestamp + DH_GENERATION_INTERVAL) < now) {
                jfkECDHLastGenerationTimestamp = now;
                _fillJFKECDHFIFOOffThread();
            }
            
            // Don't generate on-thread as it might block.
            if(result == null)
                throw new NoContextsException();

            ecdhContextFIFO.AddLast(result);
        }

        if(logMINOR) Logger.Minor(this, "getECDHLightContext() is serving "+result.GetHashCode());
        return result;
    }
    
    public partial class NoContextsException : Exception {
    	
    	public partial class CONTEXT : JavaEnum<CONTEXT> {
	public static readonly CONTEXT SENDING = new CONTEXT(0, "SENDING");
	public static readonly CONTEXT REPLYING = new CONTEXT(1, "REPLYING");

	internal CONTEXT(int __ordinal, string __name) : base(__ordinal, __name) { }
}
    }

	 /**
     * Used in processJFK[3|4]
     * That's O^(n) ... but we have only a few elements and
     * we call it only once a round-trip has been done
     *
     * @param exponential
     * @return the corresponding ECDHLightContext with the right exponent
     */
    private ECDHLightContext FindECDHContextByPubKey(ECPublicKey exponential) {
        lock (ecdhContextFIFO) {
            foreach (ECDHLightContext result in ecdhContextFIFO) {
                if(exponential.JEquals(result.GetPublicKey())) {
                    return result;
                }
            }

            if((ecdhContextToBePrunned != null) && ((ecdhContextToBePrunned.GetPublicKey()).JEquals(exponential)))
                return ecdhContextToBePrunned;
        }
        return null;
    }

	/*
	 * Prepare DH parameters of message2 for them to be signed (useful in message3 to check the sig)
	 */
	private byte[] AssembleDHParams(byte[] nonceInitiator,byte[] nonceResponder,byte[] initiatorExponential, byte[] responderExponential, byte[] id, byte[] sa) {
		byte[] result = new byte[nonceInitiator.Length + nonceResponder.Length + initiatorExponential.Length + responderExponential.Length + id.Length + sa.Length];
		int offset = 0;

		Array.Copy(nonceInitiator, 0,result,offset,nonceInitiator.Length);
		offset += nonceInitiator.Length;
		Array.Copy(nonceResponder,0 ,result,offset,nonceResponder.Length);
		offset += nonceResponder.Length;
		Array.Copy(initiatorExponential, 0, result,offset, initiatorExponential.Length);
		offset += initiatorExponential.Length;
		Array.Copy(responderExponential, 0, result, offset, responderExponential.Length);
		offset += responderExponential.Length;
		Array.Copy(id, 0, result , offset,id.Length);
		offset += id.Length;
		Array.Copy(sa, 0, result , offset,sa.Length);

		return result;
	}

	private byte[] GetTransientKey() {
		lock (authenticatorCache) {
			return transientKey;
		}
	}

	// FIXME this is our Key Derivation Function for JFK.
	// FIXME we should move it to freenet/crypt/
	private byte[] ComputeJFKSharedKey(byte[] exponential, byte[] nI, byte[] nR, string what) {
		; // Assert("0".JEquals(what) || "1".JEquals(what) || "2".JEquals(what) || "3".JEquals(what)
//				|| "4".JEquals(what) || "5".JEquals(what) || "6".JEquals(what) || "7".JEquals(what))

		byte[] number = what.JGetBytesUtf8();

		byte[] toHash = new byte[nI.Length + nR.Length + number.Length];
		int offset = 0;
		Array.Copy(nI, 0, toHash, offset, nI.Length);
		offset += nI.Length;
		Array.Copy(nR, 0, toHash, offset, nR.Length);
		offset += nR.Length;
		Array.Copy(number, 0, toHash, offset, number.Length);

		return HMAC.MacWithSHA256(exponential, toHash);
	}

	private long timeLastReset = -1;

	/**
	 * How big can the authenticator cache get before we flush it ?
	 * n * 40 bytes (32 for the authenticator and 8 for the timestamp)
	 *
	 * We push to it until we reach the cap where we rekey or we reach the PFS interval
	 */
	private int GetAuthenticatorCacheSize() {
		if(crypto.IsOpennet() && node.WantAnonAuth(true)) // seednodes
			return 5000; // 200kB
		else
			return 250; // 10kB
	}
	
	/**
	 * Change the transient key used by JFK.
	 *
	 * It will determine the PFS interval, hence we call it at least once every 30mins.
	 *
	 * @return True if we reset the transient key and therefore the authenticator cache.
	 */
	private bool MaybeResetTransientKey() {
		long now = Java.CurrentTimeMillis();
		bool isCacheTooBig = true;
		int authenticatorCacheSize = 0;
		int AUTHENTICATOR_CACHE_SIZE = GetAuthenticatorCacheSize();
		lock (authenticatorCache) {
			authenticatorCacheSize = authenticatorCache.Size();
			if(authenticatorCacheSize < AUTHENTICATOR_CACHE_SIZE) {
				isCacheTooBig = false;
				if(now - timeLastReset < TRANSIENT_KEY_REKEYING_MIN_INTERVAL)
					return false;
			}
			timeLastReset = now;

			node.GetRandom().NextBytes(transientKey);

			// reset the authenticator cache
			authenticatorCache.Clear();
		}
		node.GetTicker().QueueTimedJob(transientKeyRekeyer, "JFKmaybeResetTransientKey"+now, TRANSIENT_KEY_REKEYING_MIN_INTERVAL, false, false);
		Logger.Normal(this, "JFK's TransientKey has been changed and the message cache flushed because "+(isCacheTooBig ? ("the cache is oversized ("+authenticatorCacheSize+')') : "it's time to rekey")+ " on " + this);
		return true;
	}

	public virtual Status GetConnectivityStatus() {
		long now = Java.CurrentTimeMillis();
		if (now - lastConnectivityStatusUpdate < ((long)(3) * 60000))
			return lastConnectivityStatus;

		Status value;
		if (crypto.GetConfig().AlwaysHandshakeAggressively())
			value = AddressTracker.Status.DEFINITELY_NATED;
		else
			value = sock.GetDetectedConnectivityStatus();

		lastConnectivityStatusUpdate = now;

		return lastConnectivityStatus = value;
	}

	public virtual bool AllowConnection(PeerNode pn, FreenetInetAddress addr) {
		return crypto.AllowConnection(pn, addr);
	}

	public virtual void SetPortForwardingBroken() {
		crypto.SetPortForwardingBroken();
	}
	
	/** @returns the modulus length in bytes for a given negType */
	private int GetModulusLength(int negType) {
	        return ecdhCurveToUse.modulusSize;
	}
	
	private int GetSignatureLength(int negType) {
	       return ECDSA.Curves.P256.maxSigSize;
	}
	
	private int GetNonceSize(int negType) {
		return 16;
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal FNPPacketMangler outer;

		internal byte[] message3;
		internal int negType;
		internal PeerNode pn;
		internal Peer replyTo;
		internal int setupType;
		internal long timeSent;
		internal bool unknownInitiator;
		internal Runnable_Anon1(FNPPacketMangler outer, byte[] message3, int negType, PeerNode pn, Peer replyTo, int setupType, long timeSent, bool unknownInitiator) : base() { this.outer = outer; this.message3 = message3; this.negType = negType; this.pn = pn; this.replyTo = replyTo; this.setupType = setupType; this.timeSent = timeSent; this.unknownInitiator = unknownInitiator; }

			public virtual void Run() {
				if(pn.TimeLastConnectionCompleted() < timeSent) {
					if(logMINOR) Logger.Minor(this, "Resending JFK(3) to "+pn+" for "+outer.node.GetDarknetPortNumber());
					if(unknownInitiator) {
						outer.SendAnonAuthPacket(1, negType, 2, setupType, message3, pn, replyTo, pn.anonymousInitiatorSetupCipher);
					} else {
						outer.SendAuthPacket(1, negType, 2, message3, pn, replyTo);
					}
				}
			}
		
	}
}
