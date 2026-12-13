using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node.Probe;
using Freenet.Support;
using BitArray = Freenet.Support.BitArray;
using Buffer = Freenet.Support.Buffer;

namespace Freenet.IO.Comm;

/// <summary>
/// The message types of the Freenet node protocol, and helpers to create them. Each type's id on
/// the wire is the Java String.hashCode of its name, and fields are serialised in the order given.
/// </summary>
public static class DMT
{

	public const string UID = "uid";
	public const string SEND_TIME = "sendTime";
	public const string EXTERNAL_ADDRESS = "externalAddress";
	public const string BUILD = "build";
	public const string FIRST_GOOD_BUILD = "firstGoodBuild";
	public const string JOINER = "joiner";
	public const string REASON = "reason";
	public const string DESCRIPTION = "description";
	public const string TTL = "ttl";
	public const string PEERS = "peers";
	public const string URL = "url";
	public const string FORWARDERS = "forwarders";
	public const string FILE_LENGTH = "fileLength";
	public const string LAST_MODIFIED = "lastModified";
	public const string CHUNK_NO = "chunkNo";
	public const string DATA_SOURCE = "dataSource";
	public const string CACHED = "cached";
	public const string PACKET_NO = "packetNo";
	public const string DATA = "data";
	public const string IS_HASH = "isHash";
	public const string HASH = "hash";
	public const string SENT = "sent";
	public const string MISSING = "missing";
	public const string KEY = "key";
	public const string CHK_HEADER = "chkHeader";
	public const string FREENET_URI = "freenetURI";
	public const string FREENET_ROUTING_KEY = "freenetRoutingKey";
	public const string TEST_CHK_HEADERS = "testCHKHeaders";
	public const string HTL = "hopsToLive";
	public const string SUCCESS = "success";
	public const string FNP_SOURCE_PEERNODE = "sourcePeerNode";
	public const string PING_SEQNO = "pingSequenceNumber";
	public const string LOCATION = "location";
	public const string NEAREST_LOCATION = "nearestLocation";
	public const string BEST_LOCATION = "bestLocation";
	public const string TARGET_LOCATION = "targetLocation";
	public const string TYPE = "type";
	public const string PAYLOAD = "payload";
	public const string COUNTER = "counter";
	public const string UNIQUE_COUNTER = "uniqueCounter";
	public const string LINEAR_COUNTER = "linearCounter";
	public const string RETURN_LOCATION = "returnLocation";
	public const string BLOCK_HEADERS = "blockHeaders";
	public const string DATA_INSERT_REJECTED_REASON = "dataInsertRejectedReason";
	public const string STREAM_SEQNO = "streamSequenceNumber";
	public const string IS_LOCAL = "isLocal";
	public const string ANY_TIMED_OUT = "anyTimedOut";
	public const string PUBKEY_HASH = "pubkeyHash";
	public const string NEED_PUB_KEY = "needPubKey";
	public const string PUBKEY_AS_BYTES = "pubkeyAsBytes";
	public const string SOURCE_NODENAME = "sourceNodename";
	public const string TARGET_NODENAME = "targetNodename";
	public const string NODE_TO_NODE_MESSAGE_TYPE = "nodeToNodeMessageType";
	public const string NODE_TO_NODE_MESSAGE_TEXT = "nodeToNodeMessageText";
	public const string NODE_TO_NODE_MESSAGE_DATA = "nodeToNodeMessageData";
	public const string NODE_UIDS = "nodeUIDs";
	public const string MY_UID = "myUID";
	public const string PEER_LOCATIONS = "peerLocations";
	public const string PEER_UIDS = "peerUIDs";
	public const string BEST_LOCATIONS_NOT_VISITED = "bestLocationsNotVisited";
	public const string MAIN_JAR_KEY = "mainJarKey";
	public const string EXTRA_JAR_KEY = "extraJarKey";
	public const string REVOCATION_KEY = "revocationKey";
	public const string HAVE_REVOCATION_KEY = "haveRevocationKey";
	public const string MAIN_JAR_VERSION = "mainJarVersion";
	public const string EXTRA_JAR_VERSION = "extJarVersion";
	public const string REVOCATION_KEY_TIME_LAST_TRIED = "revocationKeyTimeLastTried";
	public const string REVOCATION_KEY_DNF_COUNT = "revocationKeyDNFCount";
	public const string REVOCATION_KEY_FILE_LENGTH = "revocationKeyFileLength";
	public const string MAIN_JAR_FILE_LENGTH = "mainJarFileLength";
	public const string EXTRA_JAR_FILE_LENGTH = "extraJarFileLength";
	public const string PING_TIME = "pingTime";
	public const string BWLIMIT_DELAY_TIME = "bwlimitDelayTime";
	public const string TIME = "time";
	public const string FORK_COUNT = "forkCount";
	public const string TIME_LEFT = "timeLeft";
	public const string PREV_UID = "prevUID";
	public const string OPENNET_NODEREF = "opennetNoderef";
	public const string REMOVE = "remove";
	public const string PURGE = "purge";
	public const string TRANSFER_UID = "transferUID";
	public const string NODEREF_LENGTH = "noderefLength";
	public const string PADDED_LENGTH = "paddedLength";
	public const string TIME_DELTAS = "timeDeltas";
	public const string HASHES = "hashes";
	public const string REJECT_CODE = "rejectCode";
	public const string ROUTING_ENABLED = "routingEnabled";
	public const string OFFER_AUTHENTICATOR = "offerAuthenticator";
	public const string DAWN_HTL = "dawnHtl";
	public const string SECRET = "secret";
	public const string NODE_IDENTITY = "nodeIdentity";
	public const string UPTIME_PERCENT_48H = "uptimePercent48H";
	public const string FRIEND_VISIBILITY = "friendVisibility";
	public const string ENABLE_INSERT_FORK_WHEN_CACHEABLE = "enableInsertForkWhenCacheable";
	public const string PREFER_INSERT = "preferInsert";
	public const string IGNORE_LOW_BACKOFF = "ignoreLowBackoff";
	public const string LIST_OF_UIDS = "listOfUIDs";
	public const string UID_STILL_RUNNING_FLAGS = "UIDStillRunningFlags";
	public const string PROBE_IDENTIFIER = "probeIdentifier";
	public const string STORE_SIZE = "storeSize";
	public const string LINK_LENGTHS = "linkLengths";
	public const string UPTIME_PERCENT = "uptimePercent";
	public const string EXPECTED_HASH = "expectedHash";
	public const string REJECT_STATS = "rejectStats";
	public const string OUTPUT_BANDWIDTH_CLASS = "outputBandwidthClass";
	public const string CAPACITY_USAGE = "capacityUsage";
	
	/** Very urgent */
	public const short PRIORITY_NOW =0;
	/** Short timeout, or urgent for other reasons - Accepted, RejectedLoop etc. */
	public const short PRIORITY_HIGH =1; // 
	/** Stuff that completes a request, and miscellaneous stuff. */
	public const short PRIORITY_UNSPECIFIED =2;
	/** Stuff that starts a request. */
	public const short PRIORITY_LOW =3; // long timeout, or moderately urgent
	/** Bulk data transfer for realtime requests. Not strictly inferior to 
	 * PRIORITY_BULK_DATA: we will not allow PRIORITY_REALTIME_DATA to starve 
	 * PRIORITY_BULK_DATA. */
	public const short PRIORITY_REALTIME_DATA =4;
	/**
	 * Bulk data transfer, bottom of the heap, high level limiting must ensure there is time to send it by 
	 * not accepting an infeasible number of requests; starvation will cause bwlimitDelayTime to go high and 
	 * requests to be rejected. That's the ultimate limiter if even output bandwidth liability fails.
	 */
	public const short PRIORITY_BULK_DATA =5;
	
	public const short NUM_PRIORITIES = 6;
	
	// Assimilation

	// New data transmission messages
	public static readonly MessageType packetTransmit = new MessageType("packetTransmit", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(PACKET_NO, typeof(int));
		t.AddField(SENT, typeof(BitArray));
		t.AddField(DATA, typeof(Buffer));
	});
	
	public static Message CreatePacketTransmit(long uid, int packetNo, BitArray sent, Buffer data, bool realTime) {
		Message msg = new Message(packetTransmit);
		msg.Set(UID, uid);
		msg.Set(PACKET_NO, packetNo);
		msg.Set(SENT, sent);
		msg.Set(DATA, data);
		if(realTime)
			msg.BoostPriority();
		return msg;
	}
	
	public static int PacketTransmitSize(int size, int _packets) {
		return size + 8 /* uid */ + 4 /* packet# */ + 
			BitArray.SerializedLength(_packets) + 4 /* Message header */;
	}
	
	public static int BulkPacketTransmitSize(int size) {
		return size + 8 /* uid */ + 4 /* packet# */ + 4 /* Message header */;
	}
	
	//This is of priority BULK_DATA to cut down on suprious resend requests, it will be queued after the packets it represents
	public static readonly MessageType allSent = new MessageType("allSent", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateAllSent(long uid, bool realTime) {
		Message msg = new Message(allSent);
		msg.Set(UID, uid);
		return msg;
	}

	public static readonly MessageType allReceived = new MessageType("allReceived", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	public static Message CreateAllReceived(long uid) {
		Message msg = new Message(allReceived);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType sendAborted = new MessageType("sendAborted", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(DESCRIPTION, typeof(string));
		t.AddField(REASON, typeof(int));
	});

	public static Message CreateSendAborted(long uid, int reason, string description) {
		Message msg = new Message(sendAborted);
		msg.Set(UID, uid);
		msg.Set(REASON, reason);
		msg.Set(DESCRIPTION, description);
		return msg;
	}

	public static readonly MessageType FNPBulkPacketSend = new MessageType("FNPBulkPacketSend", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(PACKET_NO, typeof(int));
		t.AddField(DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPBulkPacketSend(long uid, int packetNo, ShortBuffer data, bool realTime) {
		Message msg = new Message(FNPBulkPacketSend);
		msg.Set(UID, uid);
		msg.Set(PACKET_NO, packetNo);
		msg.Set(DATA, data);
		return msg;
	}
	
	public static Message CreateFNPBulkPacketSend(long uid, int packetNo, byte[] data, bool realTime) {
		return CreateFNPBulkPacketSend(uid, packetNo, new ShortBuffer(data), realTime);
	}
	
	public static readonly MessageType FNPBulkSendAborted = new MessageType("FNPBulkSendAborted", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPBulkSendAborted(long uid) {
		Message msg = new Message(FNPBulkSendAborted);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType FNPBulkReceiveAborted = new MessageType("FNPBulkReceiveAborted", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPBulkReceiveAborted(long uid) {
		Message msg = new Message(FNPBulkReceiveAborted);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType FNPBulkReceivedAll = new MessageType("FNPBulkReceivedAll", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPBulkReceivedAll(long uid) {
		Message msg = new Message(FNPBulkReceivedAll);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType testTransferSend = new MessageType("testTransferSend", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateTestTransferSend(long uid) {
		Message msg = new Message(testTransferSend);
		msg.Set(UID, uid);
		return msg;
	}

	public static readonly MessageType testTransferSendAck = new MessageType("testTransferSendAck", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateTestTransferSendAck(long uid) {
		Message msg = new Message(testTransferSendAck);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType testSendCHK = new MessageType("testSendCHK", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(FREENET_URI, typeof(string));
		t.AddField(CHK_HEADER, typeof(Buffer));
	});
	
	public static Message CreateTestSendCHK(long uid, string uri, Buffer header) {
		Message msg = new Message(testSendCHK);
		msg.Set(UID, uid);
		msg.Set(FREENET_URI, uri);
		msg.Set(CHK_HEADER, header);
		return msg;
	}

	public static readonly MessageType testRequest = new MessageType("testRequest", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(FREENET_ROUTING_KEY, typeof(Key));
		t.AddField(HTL, typeof(int));
	});
	
	public static Message CreateTestRequest(Key Key, long id, int htl) {
		Message msg = new Message(testRequest);
		msg.Set(UID, id);
		msg.Set(FREENET_ROUTING_KEY, Key);
		msg.Set(HTL, htl);
		return msg;
	}

	public static readonly MessageType testDataNotFound = new MessageType("testDataNotFound", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateTestDataNotFound(long uid) {
		Message msg = new Message(testDataNotFound);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType testDataReply = new MessageType("testDataReply", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(TEST_CHK_HEADERS, typeof(Buffer));
	});
	
	public static Message CreateTestDataReply(long uid, byte[] headers) {
		Message msg = new Message(testDataReply);
		msg.Set(UID, uid);
		msg.Set(TEST_CHK_HEADERS, new Buffer(headers));
		return msg;
	}
	
	public static readonly MessageType testSendCHKAck = new MessageType("testSendCHKAck", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(FREENET_URI, typeof(string));
	});
	public static Message CreateTestSendCHKAck(long uid, string key) {
		Message msg = new Message(testSendCHKAck);
		msg.Set(UID, uid);
		msg.Set(FREENET_URI, key);
		return msg;
	}
	
	public static readonly MessageType testDataReplyAck = new MessageType("testDataReplyAck", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateTestDataReplyAck(long id) {
		Message msg = new Message(testDataReplyAck);
		msg.Set(UID, id);
		return msg;
	}

	public static readonly MessageType testDataNotFoundAck = new MessageType("testDataNotFoundAck", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	public static Message CreateTestDataNotFoundAck(long id) {
		Message msg = new Message(testDataNotFoundAck);
		msg.Set(UID, id);
		return msg;
	}
	
	// Internal only messages
	
	public static readonly MessageType testReceiveCompleted = new MessageType("testReceiveCompleted", PRIORITY_UNSPECIFIED, true, false).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(SUCCESS, typeof(bool));
		t.AddField(REASON, typeof(string));
	});
	
	public static Message CreateTestReceiveCompleted(long id, bool success, string reason) {
		Message msg = new Message(testReceiveCompleted);
		msg.Set(UID, id);
		msg.Set(SUCCESS, success);
		msg.Set(REASON, reason);
		return msg;
	}
	
	public static readonly MessageType testSendCompleted = new MessageType("testSendCompleted", PRIORITY_UNSPECIFIED, true, false).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(SUCCESS, typeof(bool));
		t.AddField(REASON, typeof(string));
	});

	public static Message CreateTestSendCompleted(long id, bool success, string reason) {
		Message msg = new Message(testSendCompleted);
		msg.Set(UID, id);
		msg.Set(SUCCESS, success);
		msg.Set(REASON, reason);
		return msg;
	}

	// Node-To-Node Message (generic)
	public static readonly MessageType nodeToNodeMessage = new MessageType("nodeToNodeMessage", PRIORITY_LOW, false, false).With(t => {
		t.AddField(NODE_TO_NODE_MESSAGE_TYPE, typeof(int));
		t.AddField(NODE_TO_NODE_MESSAGE_DATA, typeof(ShortBuffer));
	});

	public static Message CreateNodeToNodeMessage(int type, byte[] data) {
		Message msg = new Message(nodeToNodeMessage);
		msg.Set(NODE_TO_NODE_MESSAGE_TYPE, type);
		msg.Set(NODE_TO_NODE_MESSAGE_DATA, new ShortBuffer(data));
		return msg;
	}

	// FNP messages
	public static readonly MessageType FNPCHKDataRequest = new MessageType("FNPCHKDataRequest", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
		t.AddField(NEAREST_LOCATION, typeof(double));
		t.AddField(FREENET_ROUTING_KEY, typeof(NodeCHK));
	});
	
	public static Message CreateFNPCHKDataRequest(long id, short htl, NodeCHK key) {
		Message msg = new Message(FNPCHKDataRequest);
		msg.Set(UID, id);
		msg.Set(HTL, htl);
		msg.Set(FREENET_ROUTING_KEY, key);
		msg.Set(NEAREST_LOCATION, 0.0);
		return msg;
	}
	
	public static readonly MessageType FNPSSKDataRequest = new MessageType("FNPSSKDataRequest", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
		t.AddField(NEAREST_LOCATION, typeof(double));
		t.AddField(FREENET_ROUTING_KEY, typeof(NodeSSK));
		t.AddField(NEED_PUB_KEY, typeof(bool));
	});
	
	public static Message CreateFNPSSKDataRequest(long id, short htl, NodeSSK key, bool needPubKey) {
		Message msg = new Message(FNPSSKDataRequest);
		msg.Set(UID, id);
		msg.Set(HTL, htl);
		msg.Set(FREENET_ROUTING_KEY, key);
		msg.Set(NEAREST_LOCATION, 0.0);
		msg.Set(NEED_PUB_KEY, needPubKey);
		return msg;
	}
	
	// Hit our tail, try a different node.
	public static readonly MessageType FNPRejectedLoop = new MessageType("FNPRejectLoop", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPRejectedLoop(long id) {
		Message msg = new Message(FNPRejectedLoop);
		msg.Set(UID, id);
		return msg;
	}
	
	// Too many requests for present capacity. Fail, propagate back
	// to source, and reduce send rate.
	public static readonly MessageType FNPRejectedOverload = new MessageType("FNPRejectOverload", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(IS_LOCAL, typeof(bool));
	});

	/**
	 * @deprecated last two NLM related arguments are ignored and can be omitted
	 */
	[Obsolete]
	public static Message CreateFNPRejectedOverload(long id, bool isLocal, bool needsLoad, bool realTimeFlag) {
		return CreateFNPRejectedOverload(id, isLocal);
	}

	public static Message CreateFNPRejectedOverload(long id, bool isLocal) {
		Message msg = new Message(FNPRejectedOverload);
		msg.Set(UID, id);
		msg.Set(IS_LOCAL, isLocal);
		return msg;
	}
	
	public static readonly MessageType FNPAccepted = new MessageType("FNPAccepted", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPAccepted(long id) {
		Message msg = new Message(FNPAccepted);
		msg.Set(UID, id);
		return msg;
	}
	
	public static readonly MessageType FNPDataNotFound = new MessageType("FNPDataNotFound", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPDataNotFound(long id) {
		Message msg = new Message(FNPDataNotFound);
		msg.Set(UID, id);
		return msg;
	}
	
	public static readonly MessageType FNPRecentlyFailed = new MessageType("FNPRecentlyFailed", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(TIME_LEFT, typeof(int));
	});
	
	public static Message CreateFNPRecentlyFailed(long id, int timeLeft) {
		Message msg = new Message(FNPRecentlyFailed);
		msg.Set(UID, id);
		msg.Set(TIME_LEFT, timeLeft);
		return msg;
	}
	
	public static readonly MessageType FNPCHKDataFound = new MessageType("FNPCHKDataFound", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(BLOCK_HEADERS, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPCHKDataFound(long id, byte[] buf) {
		Message msg = new Message(FNPCHKDataFound);
		msg.Set(UID, id);
		msg.Set(BLOCK_HEADERS, new ShortBuffer(buf));
		return msg;
	}
	
	public static readonly MessageType FNPRouteNotFound = new MessageType("FNPRouteNotFound", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
	});
	
	public static Message CreateFNPRouteNotFound(long id, short htl) {
		Message msg = new Message(FNPRouteNotFound);
		msg.Set(UID, id);
		msg.Set(HTL, htl);
		return msg;
	}
	
	public static readonly MessageType FNPInsertRequest = new MessageType("FNPInsertRequest", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
		t.AddField(NEAREST_LOCATION, typeof(double));
		t.AddField(FREENET_ROUTING_KEY, typeof(Key));
	});
	
	public static Message CreateFNPInsertRequest(long id, short htl, Key key) {
		Message msg = new Message(FNPInsertRequest);
		msg.Set(UID, id);
		msg.Set(HTL, htl);
		msg.Set(FREENET_ROUTING_KEY, key);
		msg.Set(NEAREST_LOCATION, 0.0);
		return msg;
	}
	
	public static readonly MessageType FNPInsertReply = new MessageType("FNPInsertReply", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPInsertReply(long id) {
		Message msg = new Message(FNPInsertReply);
		msg.Set(UID, id);
		return msg;
	}
	
	public static readonly MessageType FNPDataInsert = new MessageType("FNPDataInsert", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(BLOCK_HEADERS, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPDataInsert(long uid, byte[] headers) {
		Message msg = new Message(FNPDataInsert);
		msg.Set(UID, uid);
		msg.Set(BLOCK_HEADERS, new ShortBuffer(headers));
		return msg;
	}

	public static readonly MessageType FNPInsertTransfersCompleted = new MessageType("FNPInsertTransfersCompleted", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(ANY_TIMED_OUT, typeof(bool));
	});

	public static Message CreateFNPInsertTransfersCompleted(long uid, bool anyTimedOut) {
		Message msg = new Message(FNPInsertTransfersCompleted);
		msg.Set(UID, uid);
		msg.Set(ANY_TIMED_OUT, anyTimedOut);
		return msg;
	}
	
	// This is used by CHK inserts when the DataInsert isn't received.
	// SSK inserts just use DataInsertRejected with a timeout reason.
	// FIXME we probably should just use one message for both. One complication is that
	// CHKs have a single DataInsert (followed by a transfer), whereas SSKs have 2-3 messages,
	// any of which can timeout independantly. Arguably that's bad design and we should
	// just send one message now that we have new packet format, see the discussion on
	// FNPSSKInsertRequestNew vs the old version.
	public static readonly MessageType FNPRejectedTimeout = new MessageType("FNPTooSlow", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPRejectedTimeout(long uid) {
		Message msg = new Message(FNPRejectedTimeout);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType FNPDataInsertRejected = new MessageType("FNPDataInsertRejected", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(DATA_INSERT_REJECTED_REASON, typeof(short));
	});
	
	public static Message CreateFNPDataInsertRejected(long uid, short reason) {
		Message msg = new Message(FNPDataInsertRejected);
		msg.Set(UID, uid);
		msg.Set(DATA_INSERT_REJECTED_REASON, reason);
		return msg;
	}

	public const short DATA_INSERT_REJECTED_VERIFY_FAILED = 1;
	public const short DATA_INSERT_REJECTED_RECEIVE_FAILED = 2;
	public const short DATA_INSERT_REJECTED_SSK_ERROR = 3;
	public const short DATA_INSERT_REJECTED_TIMEOUT_WAITING_FOR_ACCEPTED = 4;
	
	public static string GetDataInsertRejectedReason(short reason) {
		if(reason == DATA_INSERT_REJECTED_VERIFY_FAILED)
			return "Verify failed";
		else if(reason == DATA_INSERT_REJECTED_RECEIVE_FAILED)
			return "Receive failed";
		else if(reason == DATA_INSERT_REJECTED_SSK_ERROR)
			return "SSK error";
		else if(reason == DATA_INSERT_REJECTED_TIMEOUT_WAITING_FOR_ACCEPTED)
			return "Timeout waiting for Accepted (moved on)";
		return "Unknown reason code: "+reason;
	}

	// FIXME consider using this again now we have new packet format which can handle big messages on any connection.
	// FIXME be careful if we do - make sure boost priority if realtime, and note timeout issues associated with sending a request at BULK.
	
	public static readonly MessageType FNPSSKInsertRequest = new MessageType("FNPSSKInsertRequest", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
		t.AddField(FREENET_ROUTING_KEY, typeof(NodeSSK));
		t.AddField(NEAREST_LOCATION, typeof(double));
		t.AddField(BLOCK_HEADERS, typeof(ShortBuffer));
		t.AddField(PUBKEY_HASH, typeof(ShortBuffer));
		t.AddField(DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSSKInsertRequest(long uid, short htl, NodeSSK myKey, byte[] headers, byte[] data, byte[] pubKeyHash, bool realTime) {
		Message msg = new Message(FNPSSKInsertRequest);
		msg.Set(UID, uid);
		msg.Set(HTL, htl);
		msg.Set(FREENET_ROUTING_KEY, myKey);
		msg.Set(NEAREST_LOCATION, 0.0);
		msg.Set(BLOCK_HEADERS, new ShortBuffer(headers));
		msg.Set(PUBKEY_HASH, new ShortBuffer(pubKeyHash));
		msg.Set(DATA, new ShortBuffer(data));
		if(realTime) msg.BoostPriority();
		return msg;
	}
	
	public static readonly MessageType FNPSSKInsertRequestNew = new MessageType("FNPSSKInsertRequestNew", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
		t.AddField(FREENET_ROUTING_KEY, typeof(NodeSSK));
	});
	
	public static Message CreateFNPSSKInsertRequestNew(long uid, short htl, NodeSSK myKey) {
		Message msg = new Message(FNPSSKInsertRequestNew);
		msg.Set(UID, uid);
		msg.Set(HTL, htl);
		msg.Set(FREENET_ROUTING_KEY, myKey);
		return msg;
	}
	
	// SSK inserts data and headers. These are BULK_DATA or REALTIME.

	public static readonly MessageType FNPSSKInsertRequestHeaders = new MessageType("FNPSSKInsertRequestHeaders", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(BLOCK_HEADERS, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSSKInsertRequestHeaders(long uid, byte[] headers, bool realTime) {
		Message msg = new Message(FNPSSKInsertRequestHeaders);
		msg.Set(UID, uid);
		msg.Set(BLOCK_HEADERS, new ShortBuffer(headers));
		if(realTime) msg.BoostPriority();
		return msg;
	}
	
	public static readonly MessageType FNPSSKInsertRequestData = new MessageType("FNPSSKInsertRequestData", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSSKInsertRequestData(long uid, byte[] data, bool realTime) {
		Message msg = new Message(FNPSSKInsertRequestData);
		msg.Set(UID, uid);
		msg.Set(DATA, new ShortBuffer(data));
		if(realTime) msg.BoostPriority();
		return msg;
	}
	
	// SSK pubkeys, data and headers are all BULK_DATA or REALTIME.
	// Requests wait for them all equally, so there is no reason for them to be different,
	// plus everything is throttled now.
	
	public static readonly MessageType FNPSSKDataFoundHeaders = new MessageType("FNPSSKDataFoundHeaders", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(BLOCK_HEADERS, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSSKDataFoundHeaders(long uid, byte[] headers, bool realTime) {
		Message msg = new Message(FNPSSKDataFoundHeaders);
		msg.Set(UID, uid);
		msg.Set(BLOCK_HEADERS, new ShortBuffer(headers));
		if(realTime) msg.BoostPriority();
		return msg;
	}
	
	public static readonly MessageType FNPSSKDataFoundData = new MessageType("FNPSSKDataFoundData", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSSKDataFoundData(long uid, byte[] data, bool realTime) {
		Message msg = new Message(FNPSSKDataFoundData);
		msg.Set(UID, uid);
		msg.Set(DATA, new ShortBuffer(data));
		if(realTime) msg.BoostPriority();
		return msg;
	}
	
	public static readonly MessageType FNPSSKAccepted = new MessageType("FNPSSKAccepted", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(NEED_PUB_KEY, typeof(bool));
	});
	
	public static Message CreateFNPSSKAccepted(long uid, bool needPubKey) {
		Message msg = new Message(FNPSSKAccepted);
		msg.Set(UID, uid);
		msg.Set(NEED_PUB_KEY, needPubKey);
		return msg;
	}
	
	public static readonly MessageType FNPSSKPubKey = new MessageType("FNPSSKPubKey", PRIORITY_BULK_DATA).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(PUBKEY_AS_BYTES, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSSKPubKey(long uid, DSAPublicKey pubkey, bool realTime) {
		Message msg = new Message(FNPSSKPubKey);
		msg.Set(UID, uid);
		msg.Set(PUBKEY_AS_BYTES, new ShortBuffer(pubkey.AsPaddedBytes()));
		if(realTime) msg.BoostPriority();
		return msg;
	}
	
	public static readonly MessageType FNPSSKPubKeyAccepted = new MessageType("FNPSSKPubKeyAccepted", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPSSKPubKeyAccepted(long uid) {
		Message msg = new Message(FNPSSKPubKeyAccepted);
		msg.Set(UID, uid);
		return msg;
	}
	
	// Opennet completions (not sent to darknet nodes)
	
	/** Sent when a request to an opennet node is completed, but the data source does not want to 
	 * path fold. Sent even on pure darknet. A better name might be FNPRequestCompletedAck. */
	public static readonly MessageType FNPOpennetCompletedAck = new MessageType("FNPOpennetCompletedAck", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPOpennetCompletedAck(long uid) {
		Message msg = new Message(FNPOpennetCompletedAck);
		msg.Set(UID, uid);
		return msg;
	}
	
	/** Sent when we wait for an FNP transfer or a completion from upstream and it never comes. */
	public static readonly MessageType FNPOpennetCompletedTimeout = new MessageType("FNPOpennetCompletedTimeout", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPOpennetCompletedTimeout(long uid) {
		Message msg = new Message(FNPOpennetCompletedTimeout);
		msg.Set(UID, uid);
		return msg;
	}
	
	/** Sent when a request completes and the data source wants to path fold. Starts a bulk data 
	 * transfer including the (padded) noderef. 
	 */
	public static readonly MessageType FNPOpennetConnectDestinationNew = new MessageType("FNPConnectDestinationNew",
	        PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long)); // UID of original message chain
		t.AddField(TRANSFER_UID, typeof(long)); // UID of data transfer
		t.AddField(NODEREF_LENGTH, typeof(int)); // Size of noderef
		t.AddField(PADDED_LENGTH, typeof(int)); // Size of actual transfer i.e. padded length
	});
	
	public static Message CreateFNPOpennetConnectDestinationNew(long uid, long transferUID, int noderefLength, int paddedLength) {
		Message msg = new Message(FNPOpennetConnectDestinationNew);
		msg.Set(UID, uid);
		msg.Set(TRANSFER_UID, transferUID);
		msg.Set(NODEREF_LENGTH, noderefLength);
		msg.Set(PADDED_LENGTH, paddedLength);
		return msg;
	}
	
	/** Path folding response. Sent when the requestor wants to path fold and has received a noderef 
	 * from the data source. Starts a bulk data transfer including the (padded) noderef. 
	 */
	public static readonly MessageType FNPOpennetConnectReplyNew = new MessageType("FNPConnectReplyNew",
	        PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long)); // UID of original message chain
		t.AddField(TRANSFER_UID, typeof(long)); // UID of data transfer
		t.AddField(NODEREF_LENGTH, typeof(int)); // Size of noderef
		t.AddField(PADDED_LENGTH, typeof(int)); // Size of actual transfer i.e. padded length
	});
	
	public static Message CreateFNPOpennetConnectReplyNew(long uid, long transferUID, int noderefLength, int paddedLength) {
		Message msg = new Message(FNPOpennetConnectReplyNew);
		msg.Set(UID, uid);
		msg.Set(TRANSFER_UID, transferUID);
		msg.Set(NODEREF_LENGTH, noderefLength);
		msg.Set(PADDED_LENGTH, paddedLength);
		return msg;
	}
	
	// Opennet announcement

	/**
	 * Announcement request. Noderef is attached, will be transferred before anything else is done.
	 */
	public static readonly MessageType FNPOpennetAnnounceRequest = new MessageType("FNPOpennetAnnounceRequest",
	        PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(TRANSFER_UID, typeof(long));
		t.AddField(NODEREF_LENGTH, typeof(int));
		t.AddField(PADDED_LENGTH, typeof(int));
		t.AddField(HTL, typeof(short));
		t.AddField(NEAREST_LOCATION, typeof(double));
		t.AddField(TARGET_LOCATION, typeof(double));
	});

	public static Message CreateFNPOpennetAnnounceRequest(long uid, long transferUID, int noderefLength, int paddedLength, double target, short htl) {
		Message msg = new Message(FNPOpennetAnnounceRequest);
		msg.Set(UID, uid);
		msg.Set(TRANSFER_UID, transferUID);
		msg.Set(NODEREF_LENGTH, noderefLength);
		msg.Set(PADDED_LENGTH, paddedLength);
		msg.Set(HTL, htl);
		msg.Set(NEAREST_LOCATION, 0.0);
		msg.Set(TARGET_LOCATION, target);
		return msg;
	}
	
	/**
	 * Announcement reply. Noderef is attached, will be transferred, both nodes add the other. A single
	 * request will result in many reply's. When the announcement is done, we return a DataNotFound; if
	 * we run into a dead-end, we return a RejectedLoop; if we can't accept it, RejectedOverload.
	 */
	public static readonly MessageType FNPOpennetAnnounceReply = new MessageType("FNPOpennetAnnounceReply", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(TRANSFER_UID, typeof(long));
		t.AddField(NODEREF_LENGTH, typeof(int));
		t.AddField(PADDED_LENGTH, typeof(int));
	});
	
	public static Message CreateFNPOpennetAnnounceReply(long uid, long transferUID, int noderefLength, int paddedLength) {
		Message msg = new Message(FNPOpennetAnnounceReply);
		msg.Set(UID, uid);
		msg.Set(TRANSFER_UID, transferUID);
		msg.Set(NODEREF_LENGTH, noderefLength);
		msg.Set(PADDED_LENGTH, paddedLength);
		return msg;
	}
	
	public static readonly MessageType FNPOpennetAnnounceCompleted = new MessageType("FNPOpennetAnnounceCompleted",
	        PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPOpennetAnnounceCompleted(long uid) {
		Message msg = new Message(FNPOpennetAnnounceCompleted);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType FNPOpennetDisabled = new MessageType("FNPOpennetDisabled", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPOpennetDisabled(long uid) {
		Message msg = new Message(FNPOpennetDisabled);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType FNPOpennetNoderefRejected = new MessageType("FNPOpennetNoderefRejected",
	        PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(REJECT_CODE, typeof(int));
	});
	
	public static Message CreateFNPOpennetNoderefRejected(long uid, int rejectCode) {
		Message msg = new Message(FNPOpennetNoderefRejected);
		msg.Set(UID, uid);
		msg.Set(REJECT_CODE, rejectCode);
		return msg;
	}
	
	public static string GetOpennetRejectedCode(int x) {
		switch(x) {
		case NODEREF_REJECTED_TOO_BIG:
			return "Too big";
		case NODEREF_REJECTED_REAL_BIGGER_THAN_PADDED:
			return "Real length bigger than padded length";
		case NODEREF_REJECTED_TRANSFER_FAILED:
			return "Transfer failed";
		case NODEREF_REJECTED_INVALID:
			return "Invalid noderef";
		default:
			return "Unknown rejection code "+x;
		}
	}
	
	public const int NODEREF_REJECTED_TOO_BIG = 1;
	public const int NODEREF_REJECTED_REAL_BIGGER_THAN_PADDED = 2;
	public const int NODEREF_REJECTED_TRANSFER_FAILED = 3;
	public const int NODEREF_REJECTED_INVALID = 4;
	
	// FIXME get rid???
	
	public static readonly MessageType FNPOpennetAnnounceNodeNotWanted = new MessageType(
	        "FNPOpennetAnnounceNodeNotWanted", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPOpennetAnnounceNodeNotWanted(long uid) {
		Message msg = new Message(FNPOpennetAnnounceNodeNotWanted);
		msg.Set(UID, uid);
		return msg;
	}
	
	// Key offers (ULPRs)
	
	public static readonly MessageType FNPOfferKey = new MessageType("FNPOfferKey", PRIORITY_LOW).With(t => {
		t.AddField(KEY, typeof(Key));
		t.AddField(OFFER_AUTHENTICATOR, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPOfferKey(Key key, byte[] authenticator) {
		Message msg = new Message(FNPOfferKey);
		msg.Set(KEY, key);
		msg.Set(OFFER_AUTHENTICATOR, new ShortBuffer(authenticator));
		return msg;
	}
	
	// Short timeout so PRIORITY_HIGH
	public static readonly MessageType FNPGetOfferedKey = new MessageType("FNPGetOfferedKey", PRIORITY_LOW).With(t => {
		t.AddField(KEY, typeof(Key));
		t.AddField(OFFER_AUTHENTICATOR, typeof(ShortBuffer));
		t.AddField(NEED_PUB_KEY, typeof(bool));
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPGetOfferedKey(Key key, byte[] authenticator, bool needPubkey, long uid) {
		Message msg = new Message(FNPGetOfferedKey);
		msg.Set(KEY, key);
		msg.Set(OFFER_AUTHENTICATOR, new ShortBuffer(authenticator));
		msg.Set(NEED_PUB_KEY, needPubkey);
		msg.Set(UID, uid);
		return msg;
	}
	
	// Permanently rejected. RejectedOverload means temporarily rejected.
	public static readonly MessageType FNPGetOfferedKeyInvalid = new MessageType("FNPGetOfferedKeyInvalid", PRIORITY_HIGH).With(t => { // short timeout
		t.AddField(UID, typeof(long));
		t.AddField(REASON, typeof(short));
	});
	
	public static Message CreateFNPGetOfferedKeyInvalid(long uid, short reason) {
		Message msg = new Message(FNPGetOfferedKeyInvalid);
		msg.Set(UID, uid);
		msg.Set(REASON, reason);
		return msg;
	}
	
	public const short GET_OFFERED_KEY_REJECTED_BAD_AUTHENTICATOR = 1;
	public const short GET_OFFERED_KEY_REJECTED_NO_KEY = 2;
	
	public static readonly MessageType FNPPing = new MessageType("FNPPing", PRIORITY_HIGH).With(t => {
		t.AddField(PING_SEQNO, typeof(int));
	});
	
	public static Message CreateFNPPing(int seqNo) {
		Message msg = new Message(FNPPing);
		msg.Set(PING_SEQNO, seqNo);
		return msg;
	}
	
	public static readonly MessageType FNPPong = new MessageType("FNPPong", PRIORITY_HIGH).With(t => {
		t.AddField(PING_SEQNO, typeof(int));
	});
	
	public static Message CreateFNPPong(int seqNo) {
		Message msg = new Message(FNPPong);
		msg.Set(PING_SEQNO, seqNo);
		return msg;
	}
	
	public static readonly MessageType FNPRHProbeReply = new MessageType("FNPRHProbeReply", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(NEAREST_LOCATION, typeof(double));
		t.AddField(BEST_LOCATION, typeof(double));
		t.AddField(COUNTER, typeof(short));
		t.AddField(UNIQUE_COUNTER, typeof(short));
		t.AddField(LINEAR_COUNTER, typeof(short));
	});
	
	public static Message CreateFNPRHProbeReply(long uid, double nearest, double best, short counter, short uniqueCounter, short linearCounter) {
		Message msg = new Message(FNPRHProbeReply);
		msg.Set(UID, uid);
		msg.Set(NEAREST_LOCATION, nearest);
		msg.Set(BEST_LOCATION, best);
		msg.Set(COUNTER, counter);
		msg.Set(UNIQUE_COUNTER, uniqueCounter);
		msg.Set(LINEAR_COUNTER, linearCounter);
		return msg;
	}

	public static readonly MessageType ProbeRequest = new MessageType("ProbeRequest", PRIORITY_HIGH).With(t => {
		t.AddField(HTL, typeof(byte));
		t.AddField(UID, typeof(long));
		t.AddField(TYPE, typeof(byte));
	});

	/**
	 * Constructs a a probe request.
	 * @param htl hopsToLive: hops until result is requested.
	 * @param uid Probe identifier: should be unique.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeRequest(byte htl, long uid, ProbeType type) {
		Message msg = new Message(ProbeRequest);
		msg.Set(HTL, htl);
		msg.Set(UID, uid);
		msg.Set(TYPE, type.code);
		return msg;
	}

	public static readonly MessageType ProbeError = new MessageType("ProbeError", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(TYPE, typeof(byte));
	});

	/**
	 * Creates a probe response which indicates there was an error.
	 * @param uid Probe identifier.
	 * @param error The type of error that occurred. Can be one of Probe.ProbeError.
	 * @return Message with the requested attributes.
	 */
	public static Message CreateProbeError(long uid, ProbeError error) {
		Message msg = new Message(ProbeError);
		msg.Set(UID, uid);
		msg.Set(TYPE, error.code);
		return msg;
	}

	public static readonly MessageType ProbeRefused = new MessageType("ProbeRefused", PRIORITY_HIGH).With(t => {
		t.AddField(DMT.UID, typeof(long));
	});

	/**
	 * Creates a probe response which indicates that the endpoint opted not to respond with the requested result.
	 * @param uid Probe identifier.
	 * @return Message with the requested attribute.
	 */
	public static Message CreateProbeRefused(long uid) {
		Message msg = new Message(ProbeRefused);
		msg.Set(UID, uid);
		return msg;
	}

	public static readonly MessageType ProbeBandwidth = new MessageType("ProbeBandwidth", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(OUTPUT_BANDWIDTH_UPPER_LIMIT, typeof(float));
	});

	/**
	 * Creates a probe response to a query for bandwidth limits.
	 * @param uid Probe identifier.
	 * @param limit Endpoint output bandwidth limit in KiB per second.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeBandwidth(long uid, float limit) {
		Message msg = new Message(ProbeBandwidth);
		msg.Set(UID, uid);
		msg.Set(OUTPUT_BANDWIDTH_UPPER_LIMIT, limit);
		return msg;
	}

	public static readonly MessageType ProbeBuild = new MessageType("ProbeBuild", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(BUILD, typeof(int));
	});

	/**
	 * Creates a probe response to a query for build.
	 * @param uid Probe identifier.
	 * @param build Endpoint build of Freenet.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeBuild(long uid, int build) {
		Message msg = new Message(ProbeBuild);
		msg.Set(UID, uid);
		msg.Set(BUILD, build);
		return msg;
	}

	public static readonly MessageType ProbeIdentifier = new MessageType("ProbeIdentifier", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(PROBE_IDENTIFIER, typeof(long));
		t.AddField(UPTIME_PERCENT, typeof(byte));
	});

	/**
	 * Creates a probe response to a query for identifier.
	 * @param uid Probe UID.
	 * @param probeIdentifier Endpoint identifier.
	 * @param uptimePercentage 7-day uptime percentage.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeIdentifier(long uid, long probeIdentifier, byte uptimePercentage) {
		Message msg = new Message(ProbeIdentifier);
		msg.Set(UID, uid);
		msg.Set(PROBE_IDENTIFIER, probeIdentifier);
		msg.Set(UPTIME_PERCENT, uptimePercentage);
		return msg;
	}

	public static readonly MessageType ProbeLinkLengths = new MessageType("ProbeLinkLengths", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(LINK_LENGTHS, typeof(float[]));
	});

	/**
	 * Creates a probe response to a query for link lengths.
	 * @param uid Probe identifier.
	 * @param linkLengths Endpoint link lengths.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeLinkLengths(long uid, float[] linkLengths) {
		Message msg = new Message(ProbeLinkLengths);
		msg.Set(UID, uid);
		msg.Set(LINK_LENGTHS, linkLengths);
		return msg;
	}

	public static readonly MessageType ProbeLocation = new MessageType("ProbeLocation", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(LOCATION, typeof(float));
	});

	/**
	 * Creates a probe response to a query for location.
	 * @param uid Probe identifier.
	 * @param location Endpoint location.
	 * @return Message with the requested attributes.
	 */
	public static Message CreateProbeLocation(long uid, float location) {
		Message msg = new Message(ProbeLocation);
		msg.Set(UID, uid);
		msg.Set(LOCATION, location);
		return msg;
	}

	public static readonly MessageType ProbeStoreSize = new MessageType("ProbeStoreSize", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(STORE_SIZE, typeof(float));
	});

	/**
	 * Creates a probe response to a query for store size.
	 * @param uid Probe identifier.
	 * @param storeSize Endpoint store size in GiB multiplied by Gaussian noise.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeStoreSize(long uid, float storeSize) {
		Message msg = new Message(ProbeStoreSize);
		msg.Set(UID, uid);
		msg.Set(STORE_SIZE, storeSize);
		return msg;
	}

	public static readonly MessageType ProbeUptime = new MessageType("ProbeUptime", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(UPTIME_PERCENT, typeof(float));
	});
	
	/**
	 * Creates a probe response to a query for uptime.
	 * @param uid Probe identifier.
	 * @param uptimePercent Percent of the requested period (48 hours or 7 days) which the endpoint was online.
	 * @return Message with requested attributes.
	 */
	public static Message CreateProbeUptime(long uid, float uptimePercent) {
		Message msg = new Message(ProbeUptime);
		msg.Set(UID, uid);
		msg.Set(UPTIME_PERCENT, uptimePercent);
		return msg;
	}

	public static readonly MessageType ProbeRejectStats = new MessageType("ProbeRejectStats", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(REJECT_STATS, typeof(ShortBuffer));
	});
	
	public static Message CreateProbeRejectStats(long uid, byte[] rejectStats) {
		Message msg = new Message(ProbeRejectStats);
		msg.Set(UID, uid);
		msg.Set(REJECT_STATS, new ShortBuffer(rejectStats));
		return msg;
	}
	
	/** Divide output bandwidth limit by this to get bandwidth class. */
	internal const int CAPACITY_USAGE_MULTIPLIER = 10*1024;
	/** Maximum value of bandwidth class */
	internal const byte CAPACITY_USAGE_MAX = 10;
	/** Minimum value of bandwidth class */
	internal const byte CAPACITY_USAGE_MIN = 1;
	
	public static readonly MessageType ProbeOverallBulkOutputCapacityUsage = new MessageType("ProbeOverallBulkOutputCapacityUsage", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long)); // UID for the probe
		t.AddField(OUTPUT_BANDWIDTH_CLASS, typeof(byte)); // Approximate bandwidth, severely truncated.
		t.AddField(CAPACITY_USAGE, typeof(float)); // Noisy capacity usage.
	});
	
	public static byte BandwidthClassForCapacityUsage(int bandwidthLimit) {
		bandwidthLimit /= CAPACITY_USAGE_MULTIPLIER;
		bandwidthLimit = Math.Min(bandwidthLimit, CAPACITY_USAGE_MAX);
		return (byte) Math.Max(bandwidthLimit, CAPACITY_USAGE_MIN);
	}
	
	public static Message CreateProbeOverallBulkOutputCapacityUsage(long uid, byte outputBandwidthClass, float capacityUsage) {
		Message msg = new Message(ProbeOverallBulkOutputCapacityUsage);
		msg.Set(UID, uid);
		msg.Set(OUTPUT_BANDWIDTH_CLASS, outputBandwidthClass);
		msg.Set(CAPACITY_USAGE, capacityUsage);
		return msg;
	}

	public static readonly MessageType FNPSwapRequest = new MessageType("FNPSwapRequest", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HASH, typeof(ShortBuffer));
		t.AddField(HTL, typeof(int));
	});
	
	public static Message CreateFNPSwapRequest(long uid, byte[] buf, int htl) {
		Message msg = new Message(FNPSwapRequest);
		msg.Set(UID, uid);
		msg.Set(HASH, new ShortBuffer(buf));
		msg.Set(HTL, htl);
		return msg;
	}
	
	public static readonly MessageType FNPSwapRejected = new MessageType("FNPSwapRejected", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateFNPSwapRejected(long uid) {
		Message msg = new Message(FNPSwapRejected);
		msg.Set(UID, uid);
		return msg;
	}
	
	public static readonly MessageType FNPSwapReply = new MessageType("FNPSwapReply", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HASH, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSwapReply(long uid, byte[] buf) {
		Message msg = new Message(FNPSwapReply);
		msg.Set(UID, uid);
		msg.Set(HASH, new ShortBuffer(buf));
		return msg;
	}

	public static readonly MessageType FNPSwapCommit = new MessageType("FNPSwapCommit", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSwapCommit(long uid, byte[] buf) {
		Message msg = new Message(FNPSwapCommit);
		msg.Set(UID, uid);
		msg.Set(DATA, new ShortBuffer(buf));
		return msg;
	}
	
	public static readonly MessageType FNPSwapComplete = new MessageType("FNPSwapComplete", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSwapComplete(long uid, byte[] buf) {
		Message msg = new Message(FNPSwapComplete);
		msg.Set(UID, uid);
		msg.Set(DATA, new ShortBuffer(buf));
		return msg;
	}
		
	public static readonly MessageType FNPLocChangeNotificationNew = new MessageType("FNPLocationChangeNotification2", PRIORITY_LOW).With(t => {
		t.AddField(LOCATION, typeof(double));
		t.AddField(PEER_LOCATIONS, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPLocChangeNotificationNew(double myLocation, double[] locations) {
		Message msg = new Message(FNPLocChangeNotificationNew);
		ShortBuffer dst = new ShortBuffer(Fields.DoublesToBytes(locations));
		msg.Set(LOCATION, myLocation);
		msg.Set(PEER_LOCATIONS, dst);
		
		return msg;
	}

	public static readonly MessageType FNPRoutedPing = new MessageType("FNPRoutedPing", PRIORITY_LOW).With(t => {
		t.AddRoutedToNodeMessageFields();
		t.AddField(COUNTER, typeof(int));
		
	});
	
	public static Message CreateFNPRoutedPing(long uid, double targetLocation, short htl, int counter, byte[] nodeIdentity) {
		Message msg = new Message(FNPRoutedPing);
		msg.SetRoutedToNodeFields(uid, targetLocation, htl, nodeIdentity);
		msg.Set(COUNTER, counter);
		return msg;
	}
	
	public static readonly MessageType FNPRoutedPong = new MessageType("FNPRoutedPong", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(COUNTER, typeof(int));
	});

	public static Message CreateFNPRoutedPong(long uid, int counter) {
		Message msg = new Message(FNPRoutedPong);
		msg.Set(UID, uid);
		msg.Set(COUNTER, counter);
		return msg;
	}
	
	public static readonly MessageType FNPRoutedRejected = new MessageType("FNPRoutedRejected", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(HTL, typeof(short));
	});

	public static Message CreateFNPRoutedRejected(long uid, short htl) {
		Message msg = new Message(FNPRoutedRejected);
		msg.Set(UID, uid);
		msg.Set(HTL, htl);
		return msg;
	}

	public static readonly MessageType FNPDetectedIPAddress = new MessageType("FNPDetectedIPAddress", PRIORITY_HIGH).With(t => {
		t.AddField(EXTERNAL_ADDRESS, typeof(Peer));
	});
	
	public static Message CreateFNPDetectedIPAddress(Peer peer) {
		Message msg = new Message(FNPDetectedIPAddress);
		msg.Set(EXTERNAL_ADDRESS, peer);
		return msg;
	}

	public static readonly MessageType FNPTime = new MessageType("FNPTime", PRIORITY_HIGH).With(t => {
		t.AddField(TIME, typeof(long));
	});
	
	public static Message CreateFNPTime(long time) {
		Message msg = new Message(FNPTime);
		msg.Set(TIME, time);
		return msg;
	}
	
	public static readonly MessageType FNPUptime = new MessageType("FNPUptime", PRIORITY_LOW).With(t => {
		t.AddField(UPTIME_PERCENT_48H, typeof(byte));
	});
	
	public static Message CreateFNPUptime(byte uptimePercent) {
		Message msg = new Message(FNPUptime);
		msg.Set(UPTIME_PERCENT_48H, uptimePercent);
		return msg;
	}
	
	public static readonly MessageType FNPVisibility = new MessageType("FNPVisibility", PRIORITY_HIGH).With(t => {
		t.AddField(FRIEND_VISIBILITY, typeof(short));
	});
	
	public static Message CreateFNPVisibility(short visibility) {
		Message msg = new Message(FNPVisibility);
		msg.Set(FRIEND_VISIBILITY, visibility);
		return msg;
	}
	
	// FIXME remove this message.
	public static readonly MessageType FNPSentPackets = new MessageType("FNPSentPackets", PRIORITY_HIGH).With(t => {
		t.AddField(TIME_DELTAS, typeof(ShortBuffer));
		t.AddField(HASHES, typeof(ShortBuffer));
		t.AddField(TIME, typeof(long));
	});
	
	public static readonly MessageType FNPVoid = new MessageType("FNPVoid", PRIORITY_LOW, false, true).With(t => {
	});
	
	public static Message CreateFNPVoid() {
		Message msg = new Message(FNPVoid);
		return msg;
	}
	
	public static readonly MessageType FNPDisconnect = new MessageType("FNPDisconnect", PRIORITY_HIGH).With(t => {
		// If true, remove from active routing table, likely to be down for a while.
		// Otherwise just dump all current connection state and keep trying to connect.
		t.AddField(REMOVE, typeof(bool));
		// If true, purge all references to this node. Otherwise, we can keep the node
		// around in secondary tables etc in order to more easily reconnect later. 
		// (Mostly used on opennet)
		t.AddField(PURGE, typeof(bool));
		// Parting message, may be empty. A SimpleFieldSet in exactly the same format 
		// as an N2NTM.
		t.AddField(NODE_TO_NODE_MESSAGE_TYPE, typeof(int));
		t.AddField(NODE_TO_NODE_MESSAGE_DATA, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPDisconnect(bool remove, bool purge, int messageType, ShortBuffer messageData) {
		Message msg = new Message(FNPDisconnect);
		msg.Set(REMOVE, remove);
		msg.Set(PURGE, purge);
		msg.Set(NODE_TO_NODE_MESSAGE_TYPE, messageType);
		msg.Set(NODE_TO_NODE_MESSAGE_DATA, messageData);
		return msg;
	}
	
	// Update over mandatory. Not strictly part of FNP. Only goes between nodes at the link
	// level, and will be sent, and parsed, even if the node is out of date. Should be stable 
	// long-term.
	
	public static readonly MessageType UOMAnnouncement = new MessageType("UOMAnnouncement", PRIORITY_LOW).With(t => {
		t.AddField(MAIN_JAR_KEY, typeof(string));
		t.AddField(REVOCATION_KEY, typeof(string));
		t.AddField(HAVE_REVOCATION_KEY, typeof(bool));
		t.AddField(MAIN_JAR_VERSION, typeof(long));
		// Last time (ms ago) we had 3 DNFs in a row on the revocation checker.
		t.AddField(REVOCATION_KEY_TIME_LAST_TRIED, typeof(long));
		// Number of DNFs so far this time.
		t.AddField(REVOCATION_KEY_DNF_COUNT, typeof(int));
		// For convenience, may change
		t.AddField(REVOCATION_KEY_FILE_LENGTH, typeof(long));
		t.AddField(MAIN_JAR_FILE_LENGTH, typeof(long));
		t.AddField(PING_TIME, typeof(int));
		t.AddField(BWLIMIT_DELAY_TIME, typeof(int));
	});
	
	public static Message CreateUOMAnnouncement(string mainKey, string revocationKey,
			bool haveRevocation, long mainJarVersion, long timeLastTriedRevocationFetch,
			int revocationDNFCount, long revocationKeyLength, long mainJarLength, int pingTime, int bwlimitDelayTime) {
		Message msg = new Message(UOMAnnouncement);
		
		msg.Set(MAIN_JAR_KEY, mainKey);
		msg.Set(REVOCATION_KEY, revocationKey);
		msg.Set(HAVE_REVOCATION_KEY, haveRevocation);
		msg.Set(MAIN_JAR_VERSION, mainJarVersion);
		msg.Set(REVOCATION_KEY_TIME_LAST_TRIED, timeLastTriedRevocationFetch);
		msg.Set(REVOCATION_KEY_DNF_COUNT, revocationDNFCount);
		msg.Set(REVOCATION_KEY_FILE_LENGTH, revocationKeyLength);
		msg.Set(MAIN_JAR_FILE_LENGTH, mainJarLength);
		msg.Set(PING_TIME, pingTime);
		msg.Set(BWLIMIT_DELAY_TIME, bwlimitDelayTime);
		
		return msg;
	}
	
	public static readonly MessageType UOMRequestRevocation = new MessageType("UOMRequestRevocation", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateUOMRequestRevocation(long uid) {
		Message msg = new Message(UOMRequestRevocation);
		msg.Set(UID, uid);
		return msg;
	}

	// Used by new UOM.
	public static readonly MessageType UOMRequestMainJar = new MessageType("UOMRequestMainJar", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
	});
	
	public static Message CreateUOMRequestMainJar(long uid) {
		Message msg = new Message(UOMRequestMainJar);
		msg.Set(UID, uid);
		return msg;
	}

	public static readonly MessageType UOMSendingRevocation = new MessageType("UOMSendingRevocation", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		// Probably excessive, but lengths are always long's, and wasting a few bytes here
		// doesn't matter in the least, as it's very rarely called.
		t.AddField(FILE_LENGTH, typeof(long));
		t.AddField(REVOCATION_KEY, typeof(string));
	});
	
	public static Message CreateUOMSendingRevocation(long uid, long length, string key) {
		Message msg = new Message(UOMSendingRevocation);
		msg.Set(UID, uid);
		msg.Set(FILE_LENGTH, length);
		msg.Set(REVOCATION_KEY, key);
		return msg;
	}

	// Used by new UOM. We need to distinguish them in NodeDispatcher.
	public static readonly MessageType UOMSendingMainJar = new MessageType("UOMSendingMainJar", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(FILE_LENGTH, typeof(long));
		t.AddField(MAIN_JAR_KEY, typeof(string));
		t.AddField(MAIN_JAR_VERSION, typeof(int));
	});
	
	public static Message CreateUOMSendingMainJar(long uid, long length, string key, int version) {
		Message msg = new Message(UOMSendingMainJar);
		msg.Set(UID, uid);
		msg.Set(FILE_LENGTH, length);
		msg.Set(MAIN_JAR_KEY, key);
		msg.Set(MAIN_JAR_VERSION, version);
		return msg;
	}
	
	/** Used to fetch a file required for deploying an update. The client
	 * knows both the size and hash of the file. If we don't want to send
	 * the data we should send an FNPBulkReceiveAborted, otherwise we just
	 * send the data as a BulkTransmitter transfer. */
	public static readonly MessageType UOMFetchDependency = new MessageType("UOMFetchDependency", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long)); // This will be used for the transfer.
		t.AddField(EXPECTED_HASH, typeof(ShortBuffer)); // Fetch by hash
		t.AddField(FILE_LENGTH, typeof(long)); // Length is known by both sides.
	});
	
	public static Message CreateUOMFetchDependency(long uid, byte[] hash, long length) {
		Message msg = new Message(UOMFetchDependency);
		msg.Set(UID, uid);
		msg.Set(EXPECTED_HASH, new ShortBuffer(hash));
		msg.Set(FILE_LENGTH, length);
		return msg;
	}
	
	// Secondary messages (debug messages attached to primary messages)
	
	public static readonly MessageType FNPSwapNodeUIDs = new MessageType("FNPSwapNodeUIDs", PRIORITY_UNSPECIFIED).With(t => {
		t.AddField(NODE_UIDS, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPSwapLocations(long[] uids) {
		Message msg = new Message(FNPSwapNodeUIDs);
		msg.Set(NODE_UIDS, new ShortBuffer(Fields.LongsToBytes(uids)));
		return msg;
	}
	
	// More permanent secondary messages (should perhaps be replaced by new main messages when stable)
	
	public static readonly MessageType FNPBestRoutesNotTaken = new MessageType("FNPBestRoutesNotTaken", PRIORITY_UNSPECIFIED).With(t => {
		// Maybe this should be some sort of typed array?
		// It's just a bunch of double's anyway.
		t.AddField(BEST_LOCATIONS_NOT_VISITED, typeof(ShortBuffer));
	});
	
	public static Message CreateFNPBestRoutesNotTaken(byte[] locs) {
		Message msg = new Message(FNPBestRoutesNotTaken);
		msg.Set(BEST_LOCATIONS_NOT_VISITED, new ShortBuffer(locs));
		return msg;
	}
	
	public static Message CreateFNPBestRoutesNotTaken(double[] locs) {
		return CreateFNPBestRoutesNotTaken(Fields.DoublesToBytes(locs));
	}
	
	public static readonly MessageType FNPRoutingStatus = new MessageType("FNPRoutingStatus", PRIORITY_HIGH).With(t => {
		t.AddField(ROUTING_ENABLED, typeof(bool));
	});
	
	public static Message CreateRoutingStatus(bool routeRequests) {
		Message msg = new Message(FNPRoutingStatus);
		msg.Set(ROUTING_ENABLED, routeRequests);
		
		return msg;
	}
	
	public static readonly MessageType FNPSubInsertForkControl = new MessageType("FNPSubInsertForkControl", PRIORITY_HIGH).With(t => {
		t.AddField(ENABLE_INSERT_FORK_WHEN_CACHEABLE, typeof(bool));
	});
	
	public static Message CreateFNPSubInsertForkControl(bool enableInsertForkWhenCacheable) {
		Message msg = new Message(FNPSubInsertForkControl);
		msg.Set(ENABLE_INSERT_FORK_WHEN_CACHEABLE, enableInsertForkWhenCacheable);
		return msg;
	}
	
	public static readonly MessageType FNPSubInsertPreferInsert = new MessageType("FNPSubInsertPreferInsert", PRIORITY_HIGH).With(t => {
		t.AddField(PREFER_INSERT, typeof(bool));
	});
	
	public static Message CreateFNPSubInsertPreferInsert(bool preferInsert) {
		Message msg = new Message(FNPSubInsertPreferInsert);
		msg.Set(PREFER_INSERT, preferInsert);
		return msg;
		
	}
	
	public static readonly MessageType FNPSubInsertIgnoreLowBackoff = new MessageType("FNPSubInsertIgnoreLowBackoff", PRIORITY_HIGH).With(t => {
		t.AddField(IGNORE_LOW_BACKOFF, typeof(bool));
	});
	
	public static Message CreateFNPSubInsertIgnoreLowBackoff(bool ignoreLowBackoff) {
		Message msg = new Message(FNPSubInsertIgnoreLowBackoff);
		msg.Set(IGNORE_LOW_BACKOFF, ignoreLowBackoff);
		return msg;
		
	}
	
	public static readonly MessageType FNPRejectIsSoft = new MessageType("FNPRejectIsSoft", PRIORITY_HIGH).With(t => {
		// No fields???
	});
	
	public static Message CreateFNPRejectIsSoft() {
		return new Message(FNPRejectIsSoft);
	}
	
	// New load management
	
	public static readonly MessageType FNPPeerLoadStatusByte = new MessageType("FNPPeerLoadStatusByte", PRIORITY_HIGH, false, true).With(t => {
		t.AddField(OTHER_TRANSFERS_OUT_CHK, typeof(byte));
		t.AddField(OTHER_TRANSFERS_IN_CHK, typeof(byte));
		t.AddField(OTHER_TRANSFERS_OUT_SSK, typeof(byte));
		t.AddField(OTHER_TRANSFERS_IN_SSK, typeof(byte));
		t.AddField(AVERAGE_TRANSFERS_OUT_PER_INSERT, typeof(byte));
		t.AddField(OUTPUT_BANDWIDTH_LOWER_LIMIT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_UPPER_LIMIT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_PEER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_LOWER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_UPPER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_PEER_LIMIT, typeof(int));
		t.AddField(MAX_TRANSFERS_OUT, typeof(byte));
		t.AddField(MAX_TRANSFERS_OUT_PEER_LIMIT, typeof(byte));
		t.AddField(MAX_TRANSFERS_OUT_LOWER_LIMIT, typeof(byte));
		t.AddField(MAX_TRANSFERS_OUT_UPPER_LIMIT, typeof(byte));
		t.AddField(REAL_TIME_FLAG, typeof(bool));
	});
	
	public static readonly MessageType FNPPeerLoadStatusShort = new MessageType("FNPPeerLoadStatusShort", PRIORITY_HIGH, false, true).With(t => {
		t.AddField(OTHER_TRANSFERS_OUT_CHK, typeof(short));
		t.AddField(OTHER_TRANSFERS_IN_CHK, typeof(short));
		t.AddField(OTHER_TRANSFERS_OUT_SSK, typeof(short));
		t.AddField(OTHER_TRANSFERS_IN_SSK, typeof(short));
		t.AddField(AVERAGE_TRANSFERS_OUT_PER_INSERT, typeof(short));
		t.AddField(OUTPUT_BANDWIDTH_LOWER_LIMIT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_UPPER_LIMIT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_PEER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_LOWER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_UPPER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_PEER_LIMIT, typeof(int));
		t.AddField(MAX_TRANSFERS_OUT, typeof(short));
		t.AddField(MAX_TRANSFERS_OUT_PEER_LIMIT, typeof(short));
		t.AddField(MAX_TRANSFERS_OUT_LOWER_LIMIT, typeof(short));
		t.AddField(MAX_TRANSFERS_OUT_UPPER_LIMIT, typeof(short));
		t.AddField(REAL_TIME_FLAG, typeof(bool));
	});
	
	public static readonly MessageType FNPPeerLoadStatusInt = new MessageType("FNPPeerLoadStatusInt", PRIORITY_HIGH, false, true).With(t => {
		t.AddField(OTHER_TRANSFERS_OUT_CHK, typeof(int));
		t.AddField(OTHER_TRANSFERS_IN_CHK, typeof(int));
		t.AddField(OTHER_TRANSFERS_OUT_SSK, typeof(int));
		t.AddField(OTHER_TRANSFERS_IN_SSK, typeof(int));
		t.AddField(AVERAGE_TRANSFERS_OUT_PER_INSERT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_LOWER_LIMIT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_UPPER_LIMIT, typeof(int));
		t.AddField(OUTPUT_BANDWIDTH_PEER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_LOWER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_UPPER_LIMIT, typeof(int));
		t.AddField(INPUT_BANDWIDTH_PEER_LIMIT, typeof(int));
		t.AddField(MAX_TRANSFERS_OUT, typeof(int));
		t.AddField(MAX_TRANSFERS_OUT_PEER_LIMIT, typeof(int));
		t.AddField(MAX_TRANSFERS_OUT_LOWER_LIMIT, typeof(int));
		t.AddField(MAX_TRANSFERS_OUT_UPPER_LIMIT, typeof(int));
		t.AddField(REAL_TIME_FLAG, typeof(bool));
	});
	
	public const string AVERAGE_TRANSFERS_OUT_PER_INSERT = "averageTransfersOutPerInsert";
	
	public const string OTHER_TRANSFERS_OUT_CHK = "otherTransfersOutCHK";
	public const string OTHER_TRANSFERS_IN_CHK = "otherTransfersInCHK";
	public const string OTHER_TRANSFERS_OUT_SSK = "otherTransfersOutSSK";
	public const string OTHER_TRANSFERS_IN_SSK = "otherTransfersInSSK";
	/** Maximum transfers out, hard limit based on congestion control; we will be rejected if our usage
	 * is over this. */
	public const string MAX_TRANSFERS_OUT = "maxTransfersOut";
	/** Maximum transfers out, peer limit. If total is over the lower limit and our usage is over the
	 * peer limit, we will be rejected. */
	public const string MAX_TRANSFERS_OUT_PEER_LIMIT = "maxTransfersOutPeerLimit";
	/** Maximum transfers out, lower limit. If total is over the lower limit and our usage is over the
	 * peer limit, we will be rejected. */
	public const string MAX_TRANSFERS_OUT_LOWER_LIMIT = "maxTransfersOutLowerLimit";
	/** Maximum transfers out, upper limit. If total is over the upper limit, everything is rejected. */
	public const string MAX_TRANSFERS_OUT_UPPER_LIMIT = "maxTransfersOutUpperLimit";
	
	public const string OUTPUT_BANDWIDTH_LOWER_LIMIT = "outputBandwidthLowerLimit";
	public const string OUTPUT_BANDWIDTH_UPPER_LIMIT = "outputBandwidthUpperLimit";
	public const string OUTPUT_BANDWIDTH_PEER_LIMIT = "outputBandwidthPeerLimit";
	public const string INPUT_BANDWIDTH_LOWER_LIMIT = "inputBandwidthLowerLimit";
	public const string INPUT_BANDWIDTH_UPPER_LIMIT = "inputBandwidthUpperLimit";
	public const string INPUT_BANDWIDTH_PEER_LIMIT = "inputBandwidthPeerLimit";
	
	public const string REAL_TIME_FLAG = "realTimeFlag";
	
	public static readonly MessageType FNPRealTimeFlag = new MessageType("FNPRealTimeFlag", PRIORITY_HIGH).With(t => {
		t.AddField(REAL_TIME_FLAG, typeof(bool));
	});
	
	public static Message CreateFNPRealTimeFlag(bool isBulk) {
		Message msg = new Message(FNPRealTimeFlag);
		msg.Set(REAL_TIME_FLAG, isBulk);
		return msg;
	}

	public static bool GetRealTimeFlag(Message m) {
		Message bulk = m.GetSubMessage(FNPRealTimeFlag);
		if(bulk == null) return false;
		return bulk.GetBoolean(REAL_TIME_FLAG);
	}

	public static bool IsPeerLoadStatusMessage(Message m) {
		MessageType spec = m.GetSpec();
		return (spec == FNPPeerLoadStatusByte || spec == FNPPeerLoadStatusShort ||
				spec == FNPPeerLoadStatusInt);
	}

	public static bool IsLoadLimitedRequest(Message m) {
		MessageType spec = m.GetSpec();
		return (spec == FNPCHKDataRequest || spec == FNPSSKDataRequest || spec == FNPSSKInsertRequest || spec == FNPInsertRequest || spec == FNPSSKInsertRequestNew || spec == FNPGetOfferedKey);
	}
	
	// Extended fatal timeout handling.
	
	public static readonly MessageType FNPCheckStillRunning = new MessageType("FNPCheckStillRunning", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long)); // UID for this message, used to identify reply
		t.AddField(LIST_OF_UIDS, typeof(ShortBuffer));
	});
	
	public static readonly MessageType FNPIsStillRunning = new MessageType("FNPIsStillRunning", PRIORITY_HIGH).With(t => {
		t.AddField(UID, typeof(long));
		t.AddField(UID_STILL_RUNNING_FLAGS, typeof(BitArray));
	});
	
	// Friend-of-a-friend (FOAF) related messages
	
	public static readonly MessageType FNPGetYourFullNoderef = new MessageType("FNPGetYourFullNoderef", PRIORITY_LOW).With(t => {
	});
	
	public static Message CreateFNPGetYourFullNoderef() {
		return new Message(FNPGetYourFullNoderef);
	}
	
	public static readonly MessageType FNPMyFullNoderef = new MessageType("FNPMyFullNoderef", PRIORITY_LOW).With(t => {
		t.AddField(UID, typeof(long));
		// Not necessary to pad it since it's not propagated across the network.
		// It might be relayed one hop, but there's enough padding elsewhere, don't worry about it.
		// As opposed to opennet refs, which are relayed long distances, down request paths which they might reveal, so do need to be padded.
		t.AddField(NODEREF_LENGTH, typeof(int));
	});
	
	public static Message CreateFNPMyFullNoderef(long uid, int length) {
		Message m = new Message(FNPMyFullNoderef);
		m.Set(UID, uid);
		m.Set(NODEREF_LENGTH, length);
		return m;
	}
}
