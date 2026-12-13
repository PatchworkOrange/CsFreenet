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

public partial class DarknetPeerNode : PeerNode {

	/** Name of this node */
	internal string myName;

	/** True if this peer is not to be connected with */
	private bool isDisabled;

	/** True if we don't send handshake requests to this peer, but will connect if we receive one */
	private bool isListenOnly;

	/** True if we send handshake requests to this peer in infrequent bursts */
	private bool isBurstOnly;

	/** True if we want to ignore the source port of the node's sent packets.
	 * This is normally set when dealing with an Evil Corporate Firewall which rewrites the port on outgoing
	 * packets but does not redirect incoming packets destined to the rewritten port.
	 * What it does is this: If we have an address with the same IP but a different port, to the detectedPeer,
	 * we use that instead. */
	private bool ignoreSourcePort;

	/** True if we want to allow LAN/localhost addresses. */
	private bool allowLocalAddresses;

	/** Extra peer data file numbers */
	private JavaLinkedHashSet<int> extraPeerDataFileNumbers;

	/** Private comment on the peer for /friends/ page */
	private string privateDarknetComment;

	/** Private comment on the peer for /friends/ page's extra peer data file number */
	private int privateDarknetCommentFileNumber;

	/** Queued-to-send N2NM extra peer data file numbers */
	private JavaLinkedHashSet<int> queuedToSendN2NMExtraPeerDataFileNumbers;

	private FRIEND_TRUST trustLevel;

	private FRIEND_VISIBILITY ourVisibility;
	private FRIEND_VISIBILITY theirVisibility;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(DarknetPeerNode));


	public partial class FRIEND_TRUST : JavaEnum<FRIEND_TRUST> {
	public static readonly FRIEND_TRUST LOW = new FRIEND_TRUST(0, "LOW");
	public static readonly FRIEND_TRUST NORMAL = new FRIEND_TRUST(1, "NORMAL");
	public static readonly FRIEND_TRUST HIGH = new FRIEND_TRUST(2, "HIGH");

	internal FRIEND_TRUST(int __ordinal, string __name) : base(__ordinal, __name) { }


		internal static FRIEND_TRUST[] valuesBackwards;
		internal static readonly bool __staticInit2 = StaticInit2();
		internal static bool StaticInit2() {
			FRIEND_TRUST[] values = Values();
			valuesBackwards = new FRIEND_TRUST[values.Length];
			for(int i=0;i<values.Length;i++)
				valuesBackwards[i] = values[values.Length-i-1];
			return true;
		}

		public static FRIEND_TRUST[] ValuesBackwards() {
			return JavaArrays.Clone(valuesBackwards);
		}

		public virtual bool IsDefaultValue() {
			return Equals(FRIEND_TRUST.NORMAL);
		}

	}

	public partial class FRIEND_VISIBILITY : JavaEnum<FRIEND_VISIBILITY> {
	public static readonly FRIEND_VISIBILITY YES = new FRIEND_VISIBILITY(0, "YES", (short)0);
	public static readonly FRIEND_VISIBILITY NAME_ONLY = new FRIEND_VISIBILITY(1, "NAME_ONLY", (short)1);
	public static readonly FRIEND_VISIBILITY NO = new FRIEND_VISIBILITY(2, "NO", (short)2);
 // Not visible to our other friends at all

		/** The codes are persistent and used to communicate between nodes, so they must not change.
		 * Which is why we are not using ordinal(). */
		internal short code;

		internal FRIEND_VISIBILITY(int __ordinal, string __name, short code) : base(__ordinal, __name) {
			this.code = code;
		}

		public virtual bool IsStricterThan(FRIEND_VISIBILITY theirVisibility) {
			if(theirVisibility == null) return true;
			// Higher number = more strict.
			return theirVisibility.code < code;
		}

		public static FRIEND_VISIBILITY GetByCode(short code) {
			foreach (FRIEND_VISIBILITY f in Values()) {
				if(f.code == code) return f;
			}
			return null;
		}

		public virtual bool IsDefaultValue() {
			return Equals(FRIEND_VISIBILITY.YES);
		}
	}

	/**
	 * Create a darknet PeerNode from a SimpleFieldSet
	 * @param fs The SimpleFieldSet to parse
	 * @param node2 The running Node we are part of.
	 * @param trust If this is a new node, we will use this parameter to set the initial trust level.
	 * @throws PeerTooOldException
	 */
	public DarknetPeerNode(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto, bool fromLocal, FRIEND_TRUST trust, FRIEND_VISIBILITY visibility2) : base(fs, node2, crypto, fromLocal) {

		string name = fs.JGet("myName");
		if(name == null) throw new FSParseException("No name");
		myName = name;

		if(fromLocal) {
			SimpleFieldSet metadata = fs.Subset("metadata");

			isDisabled = metadata.GetBoolean("isDisabled", false);
			isListenOnly = metadata.GetBoolean("isListenOnly", false);
			isBurstOnly = metadata.GetBoolean("isBurstOnly", false);
			disableRouting = disableRoutingHasBeenSetLocally = metadata.GetBoolean("disableRoutingHasBeenSetLocally", false);
			ignoreSourcePort = metadata.GetBoolean("ignoreSourcePort", false);
			allowLocalAddresses = metadata.GetBoolean("allowLocalAddresses", false);
			string s = metadata.JGet("trustLevel");
			if(s != null) {
				trustLevel = FRIEND_TRUST.ValueOf(s);
			} else {
				trustLevel = node.GetSecurityLevels().GetDefaultFriendTrust();
				Console.Error.WriteLine("Assuming friend ("+name+") trust is opposite of friend seclevel: "+trustLevel);
			}
			s = metadata.JGet("ourVisibility");
			if(s != null) {
				ourVisibility = FRIEND_VISIBILITY.ValueOf(s);
			} else {
				Console.Error.WriteLine("Assuming friend ("+name+") wants to be invisible");
				node.CreateVisibilityAlert();
				ourVisibility = FRIEND_VISIBILITY.NO;
			}
			s = metadata.JGet("theirVisibility");
			if(s != null) {
				theirVisibility = FRIEND_VISIBILITY.ValueOf(s);
			} else {
				theirVisibility = FRIEND_VISIBILITY.NO;
			}
		} else {
			if(trust == null) throw new ArgumentException();
			trustLevel = trust;
			ourVisibility = visibility2;
		}

		// Setup the private darknet comment note
		privateDarknetComment = "";
		privateDarknetCommentFileNumber = -1;

		// Setup the extraPeerDataFileNumbers
		extraPeerDataFileNumbers = new JavaLinkedHashSet<int>();

		// Setup the queuedToSendN2NMExtraPeerDataFileNumbers
		queuedToSendN2NMExtraPeerDataFileNumbers = new JavaLinkedHashSet<int>();
	}

	/**
	 *
	 * Normally this is the address that packets have been received from from this node.
	 * However, if ignoreSourcePort is set, we will search for a similar address with a different port
	 * number in the node reference.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override Peer GetPeer(){
		Peer detectedPeer = base.GetPeer();
		if(ignoreSourcePort) {
			FreenetInetAddress addr = detectedPeer == null ? null : detectedPeer.GetFreenetAddress();
			int port = detectedPeer == null ? -1 : detectedPeer.GetPort();
			if(nominalPeer == null) return detectedPeer;
			foreach (Peer p in nominalPeer) {
				if(p.GetPort() != port && p.GetFreenetAddress().JEquals(addr)) {
					return p;
				}
			}
		}
		return detectedPeer;
	}

	/**
	 * @return True, if we are disconnected and it has been a
	 * sufficient time period since we last sent a handshake
	 * attempt.
	 */
	public override bool ShouldSendHandshake() {
		lock (this) {
			if(isDisabled) return false;
			if(isListenOnly) return false;
			if(!base.ShouldSendHandshake()) return false;
		}
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal override bool InnerProcessNewNoderef(SimpleFieldSet fs, bool forARK, bool forDiffNodeRef, bool forFullNodeRef) {
		bool changedAnything = base.InnerProcessNewNoderef(fs, forARK, forDiffNodeRef, forFullNodeRef);
		string name = fs.JGet("myName");
		if(name == null && forFullNodeRef) throw new FSParseException("No name in full noderef");
		if(name != null && !name.JEquals(myName)) {
			changedAnything = true;
			myName = name;
		}
		return changedAnything;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override SimpleFieldSet ExportFieldSet() {
		SimpleFieldSet fs = base.ExportFieldSet();
		fs.PutSingle("myName", GetName());
		return fs;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override SimpleFieldSet ExportMetadataFieldSet(long now) {
		SimpleFieldSet fs = base.ExportMetadataFieldSet(now);
		if(isDisabled)
			fs.PutSingle("isDisabled", "true");
		if(isListenOnly)
			fs.PutSingle("isListenOnly", "true");
		if(isBurstOnly)
			fs.PutSingle("isBurstOnly", "true");
		if(ignoreSourcePort)
			fs.PutSingle("ignoreSourcePort", "true");
		if(allowLocalAddresses)
			fs.PutSingle("allowLocalAddresses", "true");
		if(disableRoutingHasBeenSetLocally)
			fs.PutSingle("disableRoutingHasBeenSetLocally", "true");
		fs.PutSingle("trustLevel", trustLevel.Name());
		fs.PutSingle("ourVisibility", ourVisibility.Name());
		if(theirVisibility != null)
			fs.PutSingle("theirVisibility", theirVisibility.Name());

		return fs;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetName() {
		return myName;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal override int GetPeerNodeStatus(long now, long backedOffUntilRT, long backedOffUntilBulk, bool overPingThreshold, bool noLoadStats) {
		if(isDisabled) {
			return PeerManager.PEER_NODE_STATUS_DISABLED;
		}
		int status = base.GetPeerNodeStatus(now, backedOffUntilRT, backedOffUntilBulk, overPingThreshold, noLoadStats);
		if(status == PeerManager.PEER_NODE_STATUS_CONNECTED ||
				status == PeerManager.PEER_NODE_STATUS_CLOCK_PROBLEM ||
				status == PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF ||
				status == PeerManager.PEER_NODE_STATUS_CONN_ERROR ||
				status == PeerManager.PEER_NODE_STATUS_TOO_NEW ||
				status == PeerManager.PEER_NODE_STATUS_TOO_OLD ||
				status == PeerManager.PEER_NODE_STATUS_ROUTING_DISABLED ||
				status == PeerManager.PEER_NODE_STATUS_DISCONNECTING ||
				status == PeerManager.PEER_NODE_STATUS_NO_LOAD_STATS)
			return status;
		if(isListenOnly)
			return PeerManager.PEER_NODE_STATUS_LISTEN_ONLY;
		if(isBurstOnly)
			return PeerManager.PEER_NODE_STATUS_LISTENING;
		return status;
	}

	public virtual void EnablePeer() {
		lock (this) {
			isDisabled = false;
		}
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		node.GetPeers().WritePeersDarknetUrgent();
	}

	public virtual void DisablePeer() {
		lock (this) {
			isDisabled = true;
		}
		if(IsConnected()) {
			ForceDisconnect();
		}
		StopARKFetcher();
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		node.GetPeers().WritePeersDarknetUrgent();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsDisabled() {
		return isDisabled;
	}

	public virtual void SetListenOnly(bool setting) {
		lock (this) {
			isListenOnly = setting;
		}
		if(setting && IsBurstOnly()) {
			SetBurstOnly(false);
		}
		if(setting) {
			StopARKFetcher();
		}
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		node.GetPeers().WritePeersDarknetUrgent();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsListenOnly() {
		return isListenOnly;
	}

	public virtual void SetBurstOnly(bool setting) {
		lock (this) {
			isBurstOnly = setting;
		}
		if(setting && IsListenOnly()) {
			SetListenOnly(false);
		}
		long now = Java.CurrentTimeMillis();
		if(!setting) {
			lock (this) {
				sendHandshakeTime = now;  // don't keep any long handshake delays we might have had under BurstOnly
			}
		}
		SetPeerNodeStatus(now);
		node.GetPeers().WritePeersDarknetUrgent();
	}

	public virtual void SetIgnoreSourcePort(bool setting) {
		lock (this) {
			ignoreSourcePort = setting;
		}
	}

	/**
	 * Change the routing status of a peer
	 *
	 * @param shouldRoute
	 * @param localRequest (true everywhere but in NodeDispatcher)
	 */
	public virtual void SetRoutingStatus(bool shouldRoute, bool localRequest) {
		lock (this) {
			if(localRequest)
				disableRoutingHasBeenSetLocally = !shouldRoute;
			else
				disableRoutingHasBeenSetRemotely = !shouldRoute;

			disableRouting = disableRoutingHasBeenSetLocally || disableRoutingHasBeenSetRemotely;
		}

		if(localRequest) {
			Message msg = DMT.CreateRoutingStatus(shouldRoute);
			try {
				SendAsync(msg, null, node.GetNodeStats().setRoutingStatusCtr);
			} catch(NotConnectedException e) {
			// ok
			}
		}
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		node.GetPeers().WritePeersDarknetUrgent();

	}

	public override bool IsIgnoreSource() {
		return ignoreSourcePort;
	}

	public override bool IsBurstOnly() {
		lock (this) {
			if(isBurstOnly) return true;
		}
		return base.IsBurstOnly();
	}

	public override bool AllowLocalAddresses() {
		lock (this) {
			if(allowLocalAddresses) return true;
		}
		return base.AllowLocalAddresses();
	}

	public virtual void SetAllowLocalAddresses(bool setting) {
		lock (this) {
			allowLocalAddresses = setting;
		}
		node.GetPeers().WritePeersDarknetUrgent();
	}

	public virtual bool ReadExtraPeerData() {
		string extraPeerDataDirPath = node.GetExtraPeerDataDir();
		FileInfo extraPeerDataPeerDir = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString());
		if(!extraPeerDataPeerDir.JExists()) {
			return false;
		}
		if(!extraPeerDataPeerDir.IsDirectory()) {
			Logger.Error(this, "Extra peer data directory for peer not a directory: "+extraPeerDataPeerDir.GetPath());
			return false;
		}
		FileInfo[] extraPeerDataFiles = extraPeerDataPeerDir.ListFiles();
		if(extraPeerDataFiles == null) {
			return false;
		}
		bool gotError = false;
		bool readResult = false;
		foreach (FileInfo extraPeerDataFile in extraPeerDataFiles) {
			int fileNumber;
			try {
				fileNumber = JavaNum.ParseInt(extraPeerDataFile.GetName());
			} catch (FormatException e) {
				gotError = true;
				continue;
			}
			lock (extraPeerDataFileNumbers) {
				extraPeerDataFileNumbers.JAdd(fileNumber);
			}
			readResult = ReadExtraPeerDataFile(extraPeerDataFile, fileNumber);
			if(!readResult) {
				gotError = true;
			}
		}
		return !gotError;
	}

	public virtual bool RereadExtraPeerDataFile(int fileNumber) {
		if(logMINOR)
			Logger.Minor(this, "Rereading peer data file "+fileNumber+" for "+ShortToString());
		string extraPeerDataDirPath = node.GetExtraPeerDataDir();
		FileInfo extraPeerDataPeerDir = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString());
		if(!extraPeerDataPeerDir.JExists()) {
			Logger.Error(this, "Extra peer data directory for peer does not exist: "+extraPeerDataPeerDir.GetPath());
			return false;
		}
		if(!extraPeerDataPeerDir.IsDirectory()) {
			Logger.Error(this, "Extra peer data directory for peer not a directory: "+extraPeerDataPeerDir.GetPath());
			return false;
		}
		FileInfo extraPeerDataFile = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString()+JavaFile.separator+fileNumber);
		if(!extraPeerDataFile.JExists()) {
			Logger.Error(this, "Extra peer data file for peer does not exist: "+extraPeerDataFile.GetPath());
			return false;
		}
		return ReadExtraPeerDataFile(extraPeerDataFile, fileNumber);
	}

	public virtual bool ReadExtraPeerDataFile(FileInfo extraPeerDataFile, int fileNumber) {
		if(logMINOR) Logger.Minor(this, "Reading "+extraPeerDataFile+" : "+fileNumber+" for "+ShortToString());
		bool gotError = false;
		if(!extraPeerDataFile.JExists()) {
			if(logMINOR)
				Logger.Minor(this, "Does not exist");
			return false;
		}
		Logger.Normal(this, "extraPeerDataFile: "+extraPeerDataFile.GetPath());
		Stream fis;
		try {
			fis = JavaIO.OpenRead(extraPeerDataFile);
		} catch (FileNotFoundException e1) {
			Logger.Normal(this, "Extra peer data file not found: "+extraPeerDataFile.GetPath());
			return false;
		}
		TextReader isr = JavaCharsets.NewReader(fis, Encoding.UTF8);
		TextReader br = isr;
		SimpleFieldSet fs = null;
		try {
			// Read in the single SimpleFieldSet
			fs = new SimpleFieldSet(br, false, true);
		} catch (EOFException e3) {
			// End of file, fine
		} catch (IOException e4) {
			Logger.Error(this, "Could not read extra peer data file: "+e4, e4);
		} finally {
			try {
				br.Close();
			} catch (IOException e5) {
				Logger.Error(this, "Ignoring "+e5+" caught reading "+extraPeerDataFile.GetPath(), e5);
			}
		}
		if(fs == null) {
			Logger.Normal(this, "Deleting corrupt (too short?) file: "+extraPeerDataFile);
			DeleteExtraPeerDataFile(fileNumber);
			return true;
		}
		bool parseResult = false;
		try {
			parseResult = ParseExtraPeerData(fs, extraPeerDataFile, fileNumber);
			if(!parseResult) {
				gotError = true;
			}
		} catch (FSParseException e2) {
			Logger.Error(this, "Could not parse extra peer data: "+e2+ '\n' +fs.ToString(),e2);
			gotError = true;
		}
		return !gotError;
	}

	private bool ParseExtraPeerData(SimpleFieldSet fs, FileInfo extraPeerDataFile, int fileNumber) {
		string extraPeerDataTypeString = fs.JGet("extraPeerDataType");
		int extraPeerDataType = -1;
		try {
			extraPeerDataType = JavaNum.ParseInt(extraPeerDataTypeString);
		} catch (FormatException e) {
			Logger.Error(this, "NumberFormatException parsing extraPeerDataType ("+extraPeerDataTypeString+") in file "+extraPeerDataFile.GetPath());
			return false;
		}
		if(extraPeerDataType == Node.EXTRA_PEER_DATA_TYPE_N2NTM) {
			node.HandleNodeToNodeTextMessageSimpleFieldSet(fs, this, fileNumber);
			return true;
		} else if(extraPeerDataType == Node.EXTRA_PEER_DATA_TYPE_PEER_NOTE) {
			string peerNoteTypeString = fs.JGet("peerNoteType");
			int peerNoteType = -1;
			try {
				peerNoteType = JavaNum.ParseInt(peerNoteTypeString);
			} catch (FormatException e) {
				Logger.Error(this, "NumberFormatException parsing peerNoteType ("+peerNoteTypeString+") in file "+extraPeerDataFile.GetPath());
				return false;
			}
			if(peerNoteType == Node.PEER_NOTE_TYPE_PRIVATE_DARKNET_COMMENT) {
				lock (this) {
					try {
						privateDarknetComment = Base64.DecodeUTF8(fs.JGet("privateDarknetComment"));
					} catch (IllegalBase64Exception e) {
						Logger.Error(this, "Bad Base64 encoding when decoding a private darknet comment SimpleFieldSet", e);
						return false;
					}
					privateDarknetCommentFileNumber = fileNumber;
				}
				return true;
			}
			Logger.Error(this, "Read unknown peer note type '"+peerNoteType+"' from file "+extraPeerDataFile.GetPath());
			return false;
		} else if(extraPeerDataType == Node.EXTRA_PEER_DATA_TYPE_QUEUED_TO_SEND_N2NM) {
			int type = fs.GetInt("n2nType");
			if(IsConnected()) {

				if(fs.JGet("extraPeerDataType") != null) {
					fs.RemoveValue("extraPeerDataType");
				}
				if(fs.JGet("senderFileNumber") != null) {
					fs.RemoveValue("senderFileNumber");
				}
				fs.PutOverwrite("senderFileNumber", JavaString.ValueOf(fileNumber));
				if(fs.JGet("sentTime") != null) {
					fs.RemoveValue("sentTime");
				}
				fs.PutOverwrite("sentTime", JavaString.ValueOf(Java.CurrentTimeMillis()));

				Message n2nm = DMT.CreateNodeToNodeMessage(type, fs.ToString().JGetBytesUtf8());
				// the callback ensures that n2ns are only unqueued after being acknowledged
				UnqueueMessageOnAckCallback cb = new UnqueueMessageOnAckCallback(this, fileNumber);
				try {
				  SendAsync(n2nm, cb, null);
				  Logger.Normal(this, "Sending queued ("+fileNumber+") N2NM to '"+GetName()+"': "+n2nm);
				} catch (NotConnectedException e) {
				  fs.RemoveValue("sentTime");
				}
			}
			return true;
		}
		else if(extraPeerDataType == Node.EXTRA_PEER_DATA_TYPE_BOOKMARK) {
			Logger.Normal(this, "Read friend bookmark" + fs.ToString());
			HandleFproxyBookmarkFeed(fs, fileNumber);
			return true;
		}
		else if(extraPeerDataType == Node.EXTRA_PEER_DATA_TYPE_DOWNLOAD) {
			Logger.Normal(this, "Read friend download" + fs.ToString());
			HandleFproxyDownloadFeed(fs, fileNumber);
			return true;
		}
		Logger.Error(this, "Read unknown extra peer data type '"+extraPeerDataType+"' from file "+extraPeerDataFile.GetPath());
		return false;
	}

	public virtual int WriteNewExtraPeerDataFile(SimpleFieldSet fs, int extraPeerDataType) {
		string extraPeerDataDirPath = node.GetExtraPeerDataDir();
		if(extraPeerDataType > 0)
			fs.PutOverwrite("extraPeerDataType", JavaString.ValueOf(extraPeerDataType));
		FileInfo extraPeerDataPeerDir = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString());
		if(!extraPeerDataPeerDir.JExists()) {
			if(!extraPeerDataPeerDir.Mkdir()) {
				Logger.Error(this, "Extra peer data directory for peer could not be created: "+extraPeerDataPeerDir.GetPath());
				return -1;
			}
		}
		if(!extraPeerDataPeerDir.IsDirectory()) {
			Logger.Error(this, "Extra peer data directory for peer not a directory: "+extraPeerDataPeerDir.GetPath());
			return -1;
		}
		int[] localFileNumbers;
		int nextFileNumber = 0;
		lock (extraPeerDataFileNumbers) {
			// Find the first free slot
			localFileNumbers = extraPeerDataFileNumbers.JToArray<int>();
			JavaArrays.Sort(localFileNumbers);
			foreach (int localFileNumber in localFileNumbers) {
				if(localFileNumber > nextFileNumber) {
					break;
				}
				nextFileNumber = localFileNumber + 1;
			}
			extraPeerDataFileNumbers.JAdd(nextFileNumber);
		}
		Stream fos;
		FileInfo extraPeerDataFile = new FileInfo(extraPeerDataPeerDir.GetPath()+JavaFile.separator+nextFileNumber);
		if(extraPeerDataFile.JExists()) {
			Logger.Error(this, "Extra peer data file already exists: "+extraPeerDataFile.GetPath());
			return -1;
		}
		string f = extraPeerDataFile.GetPath();
		try {
			fos = JavaIO.OpenWrite(f);
		} catch (FileNotFoundException e2) {
			Logger.Error(this, "Cannot write extra peer data file to disk: Cannot create "
					+ f + " - " + e2, e2);
			return -1;
		}
		TextWriter w = JavaCharsets.NewWriter(fos, Encoding.UTF8);
		TextWriter bw = JavaIO.Buffered(w);
		try {
			fs.WriteTo(bw);
			bw.Close();
		} catch (IOException e) {
			try {
				fos.Close();
			} catch (IOException e1) {
				Logger.Error(this, "Cannot close extra peer data file: "+e, e);
			}
			Logger.Error(this, "Cannot write file: " + e, e);
			return -1;
		}
		return nextFileNumber;
	}

	public virtual void DeleteExtraPeerDataFile(int fileNumber) {
		string extraPeerDataDirPath = node.GetExtraPeerDataDir();
		FileInfo extraPeerDataPeerDir = JavaIO.NewFile(extraPeerDataDirPath, GetIdentityString());
		if(!extraPeerDataPeerDir.JExists()) {
			Logger.Error(this, "Extra peer data directory for peer does not exist: "+extraPeerDataPeerDir.GetPath());
			return;
		}
		if(!extraPeerDataPeerDir.IsDirectory()) {
			Logger.Error(this, "Extra peer data directory for peer not a directory: "+extraPeerDataPeerDir.GetPath());
			return;
		}
		FileInfo extraPeerDataFile = JavaIO.NewFile(extraPeerDataPeerDir, JavaString.ValueOf(fileNumber));
		if(!extraPeerDataFile.JExists()) {
			Logger.Error(this, "Extra peer data file for peer does not exist: "+extraPeerDataFile.GetPath());
			return;
		}
		lock (extraPeerDataFileNumbers) {
			extraPeerDataFileNumbers.JRemove(fileNumber);
		}
		if(!extraPeerDataFile.JDelete()) {
			if(extraPeerDataFile.JExists()) {
				Logger.Error(this, "Cannot delete file "+extraPeerDataFile+" after sending message to "+GetPeer()+" - it may be resent on resting the node");
			} else {
				Logger.Normal(this, "File does not exist when deleting: "+extraPeerDataFile+" after sending message to "+GetPeer());
			}
		}
	}

	public virtual void RemoveExtraPeerDataDir() {
		string extraPeerDataDirPath = node.GetExtraPeerDataDir();
		FileInfo extraPeerDataPeerDir = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString());
		if(!extraPeerDataPeerDir.JExists()) {
			Logger.Error(this, "Extra peer data directory for peer does not exist: "+extraPeerDataPeerDir.GetPath());
			return;
		}
		if(!extraPeerDataPeerDir.IsDirectory()) {
			Logger.Error(this, "Extra peer data directory for peer not a directory: "+extraPeerDataPeerDir.GetPath());
			return;
		}
		int[] localFileNumbers;
		lock (extraPeerDataFileNumbers) {
			localFileNumbers = extraPeerDataFileNumbers.JToArray<int>();
		}
		foreach (int localFileNumber in localFileNumbers) {
			DeleteExtraPeerDataFile(localFileNumber);
		}
		extraPeerDataPeerDir.JDelete();
	}

	public virtual bool RewriteExtraPeerDataFile(SimpleFieldSet fs, int extraPeerDataType, int fileNumber) {
		string extraPeerDataDirPath = node.GetExtraPeerDataDir();
		if(extraPeerDataType > 0)
			fs.PutOverwrite("extraPeerDataType", JavaString.ValueOf(extraPeerDataType));
		FileInfo extraPeerDataPeerDir = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString());
		if(!extraPeerDataPeerDir.JExists()) {
			Logger.Error(this, "Extra peer data directory for peer does not exist: "+extraPeerDataPeerDir.GetPath());
			return false;
		}
		if(!extraPeerDataPeerDir.IsDirectory()) {
			Logger.Error(this, "Extra peer data directory for peer not a directory: "+extraPeerDataPeerDir.GetPath());
			return false;
		}
		FileInfo extraPeerDataFile = new FileInfo(extraPeerDataDirPath+JavaFile.separator+GetIdentityString()+JavaFile.separator+fileNumber);
		if(!extraPeerDataFile.JExists()) {
			Logger.Error(this, "Extra peer data file for peer does not exist: "+extraPeerDataFile.GetPath());
			return false;
		}
		string f = extraPeerDataFile.GetPath();
		Stream fos;
		try {
			fos = JavaIO.OpenWrite(f);
		} catch (FileNotFoundException e2) {
			Logger.Error(this, "Cannot write extra peer data file to disk: Cannot open "
					+ f + " - " + e2, e2);
			return false;
		}
		TextWriter w = JavaCharsets.NewWriter(fos, Encoding.UTF8);
		TextWriter bw = JavaIO.Buffered(w);
		try {
			fs.WriteTo(bw);
			bw.Close();
		} catch (IOException e) {
			try {
				fos.Close();
			} catch (IOException e1) {
				Logger.Error(this, "Cannot close extra peer data file: "+e, e);
			}
			Logger.Error(this, "Cannot write file: " + e, e);
			return false;
		}
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetPrivateDarknetCommentNote() {
		return privateDarknetComment;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetPrivateDarknetCommentNote(string comment) {
		int localFileNumber;
		privateDarknetComment = comment;
		localFileNumber = privateDarknetCommentFileNumber;
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("peerNoteType", Node.PEER_NOTE_TYPE_PRIVATE_DARKNET_COMMENT);
		fs.PutSingle("privateDarknetComment", Base64.EncodeUTF8(comment));
		if(localFileNumber == -1) {
			localFileNumber = WriteNewExtraPeerDataFile(fs, Node.EXTRA_PEER_DATA_TYPE_PEER_NOTE);
			privateDarknetCommentFileNumber = localFileNumber;
		} else {
			RewriteExtraPeerDataFile(fs, Node.EXTRA_PEER_DATA_TYPE_PEER_NOTE, localFileNumber);
		}
	}

	public override int QueueN2NM(SimpleFieldSet fs) {
		int fileNumber = WriteNewExtraPeerDataFile( fs, Node.EXTRA_PEER_DATA_TYPE_QUEUED_TO_SEND_N2NM);
		lock (queuedToSendN2NMExtraPeerDataFileNumbers) {
			queuedToSendN2NMExtraPeerDataFileNumbers.JAdd(fileNumber);
		}
		return fileNumber;
	}

	public virtual void UnqueueN2NM(int fileNumber) {
		lock (queuedToSendN2NMExtraPeerDataFileNumbers) {
			queuedToSendN2NMExtraPeerDataFileNumbers.JAdd(fileNumber);
		}
		DeleteExtraPeerDataFile(fileNumber);
	}

	public virtual void SendQueuedN2NMs() {
		if(logMINOR)
			Logger.Minor(this, "Sending queued N2NMs for "+ShortToString());
		int[] localFileNumbers;
		lock (queuedToSendN2NMExtraPeerDataFileNumbers) {
			localFileNumbers = queuedToSendN2NMExtraPeerDataFileNumbers.JToArray<int>();
		}
		JavaArrays.Sort(localFileNumbers);
		foreach (int localFileNumber in localFileNumbers) {
			RereadExtraPeerDataFile(localFileNumber);
		}
	}

	internal override void StartARKFetcher() {
		lock (this) {
			if(isListenOnly) {
				Logger.Minor(this, "Not starting ark fetcher for "+this+" as it's in listen-only mode.");
				return;
			}
		}
		base.StartARKFetcher();
	}

	public override string GetTMCIPeerInfo() {
		return GetName()+'\t'+base.GetTMCIPeerInfo();
	}

	/**
	 * A method to be called once at the beginning of every time isConnected() is true
	 */
	protected internal override void OnConnect() {
		base.OnConnect();
		SendQueuedN2NMs();
	}

	// File transfer offers
	// FIXME this should probably be somewhere else, along with the N2NM stuff... but where?
	// FIXME this should be persistent across node restarts

	/** Files I have offered to this peer */
	private readonly IDictionary<long, FileOffer> myFileOffersByUID = new JavaHashMap<long, FileOffer>();
	/** Files this peer has offered to me */
	private readonly IDictionary<long, FileOffer> hisFileOffersByUID = new JavaHashMap<long, FileOffer>();

	private void StoreOffers() {
		// FIXME do something
	}

	// FIXME refactor this. We want to be able to send file transfers from code that isn't related to fproxy.
	// FIXME and it should be able to talk to plugins on other nodes etc etc.
	// FIXME there are already type fields etc, so this shouldn't be too difficult? But it's not really supported at the moment.
	// FIXME See also e.g. fcp/SendTextMessage.
	public partial class FileOffer {
	internal DarknetPeerNode outer;

		internal long uid;
		internal string filename;
		internal string mimeType;
		internal string comment;
		/** Only valid if amIOffering == false. Set when start receiving. */
		internal FileInfo destination;
		internal IRandomAccessBuffer data;
		internal long size;
		/** Who is offering it? True = I am offering it, False = I am being offered it */
		internal bool amIOffering;
		internal PartiallyReceivedBulk prb;
		internal BulkTransmitter transmitter;
		internal BulkReceiver receiver;
		/** True if the offer has either been accepted or rejected */
		internal bool acceptedOrRejected;

		internal FileOffer(DarknetPeerNode outer, long uid, IRandomAccessBuffer data, string filename, string mimeType, string comment) { this.outer = outer;
			this.uid = uid;
			this.data = data;
			this.filename = filename;
			this.mimeType = mimeType;
			this.comment = comment;
			size = data.Size();
			amIOffering = true;
		}

		public FileOffer(DarknetPeerNode outer, SimpleFieldSet fs, bool amIOffering) { this.outer = outer;
			uid = fs.GetLong("uid");
			size = fs.GetLong("size");
			mimeType = fs.JGet("metadata.contentType");
			filename = FileUtil.Sanitize(fs.JGet("filename"), mimeType);
			destination = null;
			string s = fs.JGet("comment");
			if(s != null) {
				try {
					s = Base64.DecodeUTF8(s);
				} catch (IllegalBase64Exception e) {
					// Maybe it wasn't encoded? FIXME remove
					Logger.Error(this, "Bad Base64 encoding when decoding a private darknet comment SimpleFieldSet", e);
				}
			}
			comment = s;
			this.amIOffering = amIOffering;
		}

		public virtual void ToFieldSet(SimpleFieldSet fs) {
			fs.JPut("uid", uid);
			fs.PutSingle("filename", filename);
			fs.PutSingle("metadata.contentType", mimeType);
			fs.PutSingle("comment", Base64.EncodeUTF8(comment));
			fs.JPut("size", size);
		}

		public virtual void Accept() {
			acceptedOrRejected = true;
			string baseFilename = "direct-"+FileUtil.Sanitize(outer.GetName())+"-"+filename;
			FileInfo dest = outer.node.GetClientCore().DownloadsDir().File(baseFilename+".part");
			destination = outer.node.GetClientCore().DownloadsDir().File(baseFilename);
			try {
				data = new FileRandomAccessBuffer(dest, size, false);
			} catch (IOException e) {
				// Impossible
				throw new Exception("Impossible: FileNotFoundException opening with RAF with rw! "+e, e);
			}
			prb = new PartiallyReceivedBulk(outer.node.GetUSM(), size, Node.PACKET_SIZE, data, false);
			receiver = new BulkReceiver(prb, outer, uid, null);
			// FIXME make this persistent
			outer.node.GetExecutor().Execute(new Runnable_Anon1(this, baseFilename, dest), "Receiver for bulk transfer "+uid+":"+filename);
			outer.SendFileOfferAccepted(uid);
		}

		protected internal virtual void Remove() {
			long l = uid;
			lock (outer) {
				outer.myFileOffersByUID.JRemove(l);
				outer.hisFileOffersByUID.JRemove(l);
			}
			data.Close();
		}

		public virtual void Send() {
			prb = new PartiallyReceivedBulk(outer.node.GetUSM(), size, Node.PACKET_SIZE, data, true);
			transmitter = new BulkTransmitter(prb, outer, uid, false, outer.node.GetNodeStats().nodeToNodeCounter, false);
			if(logMINOR)
				Logger.Minor(this, "Sending "+uid);
			outer.node.GetExecutor().Execute(new Runnable_Anon2(this), "Sender for bulk transfer "+uid+":"+filename);
		}

		public virtual void Reject() {
			acceptedOrRejected = true;
			outer.SendFileOfferRejected(uid);
		}

		public virtual void OnRejected() {
			transmitter.Cancel("FileOffer: Offer rejected");
			// FIXME prb's can't be shared, right? Well they aren't here...
			prb.Abort(RetrievalException.CANCELLED_BY_RECEIVER, "Cancelled by receiver");
		}

		protected internal virtual void OnReceiveFailure() {
			IUserAlert alert = new AbstractNodeToNodeFileOfferUserAlert_Anon1(this);
			outer.node.GetClientCore().GetAlerts().Register(alert);
		}

		internal virtual void OnReceiveSuccess() {
			IUserAlert alert = new AbstractNodeToNodeFileOfferUserAlert_Anon2(this);
			outer.node.GetClientCore().GetAlerts().Register(alert);
		}

		/** Ask the user whether (s)he wants to download a file from a direct peer */
		public virtual IUserAlert AskUserUserAlert() {
			return new AbstractNodeToNodeFileOfferUserAlert_Anon3(this);

		}
		protected internal virtual void AddComment(HTMLNode node) {
			string[] lines = comment.JSplit("\n");
			for (int i = 0, c = lines.Length; i < c; i++) {
				node.AddChild("#", lines[i]);
				if(i != lines.Length - 1)
					node.AddChild("br");
			}
		}

		internal virtual string L10n(string key) {
			return NodeL10n.GetBase().GetString("FileOffer."+key);
		}
		internal virtual string L10n(string key, string pattern, string value) {
			return NodeL10n.GetBase().GetString("FileOffer."+key, pattern, value);
		}
		internal virtual string L10n(string key, string[] pattern, string[] value) {
			return NodeL10n.GetBase().GetString("FileOffer."+key, pattern, value);
		}

		internal virtual string DescribeFileText(string header) {
			StringBuilder sb = new StringBuilder();
			sb.Append(header);
			sb.Append('\n');
			sb.Append(L10n("fileLabel"));
			sb.Append(' ');
			sb.Append(filename);
			sb.Append('\n');
			sb.Append(L10n("sizeLabel"));
			sb.Append(' ');
			sb.Append(SizeUtil.FormatSize(size));
			sb.Append('\n');
			sb.Append(L10n("mimeLabel"));
			sb.Append(' ');
			sb.Append(mimeType);
			sb.Append('\n');
			sb.Append(L10n("senderLabel"));
			sb.Append(' ');
			sb.Append(outer.UserToString());
			sb.Append('\n');
			if(comment != null && !comment.JIsEmpty()) {
				sb.Append(L10n("commentLabel"));
				sb.Append(' ');
				sb.Append(comment);
			}
			return sb.ToString();
		}

		internal virtual void DescribeFile(HTMLNode div) {
			HTMLNode table = div.AddChild("table", "border", "0");
			HTMLNode row = table.AddChild("tr");
			row.AddChild("td").AddChild("#", L10n("fileLabel"));
			row.AddChild("td").AddChild("#", filename);
			if(destination != null) {
				row = table.AddChild("tr");
				row.AddChild("td").AddChild("#", L10n("fileSavedToLabel"));
				row.AddChild("td").AddChild("#", destination.GetPath());
			}
			row = table.AddChild("tr");
			row.AddChild("td").AddChild("#", L10n("sizeLabel"));
			row.AddChild("td").AddChild("#", SizeUtil.FormatSize(size));
			row = table.AddChild("tr");
			row.AddChild("td").AddChild("#", L10n("mimeLabel"));
			row.AddChild("td").AddChild("#", mimeType);
			row = table.AddChild("tr");
			row.AddChild("td").AddChild("#", L10n("senderLabel"));
			row.AddChild("td").AddChild("#", outer.GetName());
			row = table.AddChild("tr");
			if(comment != null && !comment.JIsEmpty()) {
				row.AddChild("td").AddChild("#", L10n("commentLabel"));
				AddComment(row.AddChild("td"));
			}
		}
	
	public partial class Runnable_Anon1 : IRunnable {
	internal FileOffer outer;

		internal string baseFilename;
		internal FileInfo dest;
		internal Runnable_Anon1(FileOffer outer, string baseFilename, FileInfo dest) : base() { this.outer = outer; this.baseFilename = baseFilename; this.dest = dest; }

				public virtual void Run() {
					if(logMINOR)
						Logger.Minor(this, "Received file");
					try {
						if(!outer.receiver.Receive()) {
							string err = "Failed to receive "+this;
							Logger.Error(this, err);
							Console.Error.WriteLine(err);
							outer.OnReceiveFailure();
						} else {
							outer.data.Close();
							if(!dest.RenameTo(outer.outer.node.GetClientCore().DownloadsDir().File(baseFilename))){
								Logger.Error(this, "Failed to rename "+dest.GetName()+" to remove .part suffix.");
							}
							outer.OnReceiveSuccess();
						}
					} catch (Exception t) {
						Logger.Error(this, "Caught "+t+" receiving file", t);
						outer.OnReceiveFailure();
					} finally {
						outer.Remove();
					}
					if(logMINOR)
						Logger.Minor(this, "Received file");
				}
			
	}

	public partial class Runnable_Anon2 : IRunnable {
	internal FileOffer outer;

		internal Runnable_Anon2(FileOffer outer) : base() { this.outer = outer; }

				public virtual void Run() {
					if(logMINOR)
						Logger.Minor(this, "Sending file");
					try {
						if(!outer.transmitter.Send()) {
							string err = "Failed to send "+outer.uid+" for "+outer;
							Logger.Error(this, err);
							Console.Error.WriteLine(err);
						}
					} catch (Exception t) {
						Logger.Error(this, "Caught "+t+" sending file", t);
						outer.Remove();
					}
					if(logMINOR)
						Logger.Minor(this, "Sent file");
				}

			
	}

	public partial class AbstractNodeToNodeFileOfferUserAlert_Anon1 : AbstractNodeToNodeFileOfferUserAlert {
	internal FileOffer outer;

		internal AbstractNodeToNodeFileOfferUserAlert_Anon1(FileOffer outer) : base() { this.outer = outer; }

				public override string DismissButtonText() {
					return NodeL10n.GetBase().GetString("UserAlert.hide");
				}
				public override HTMLNode GetHTMLText() {
					HTMLNode div = new HTMLNode("div");

					div.AddChild("p", outer.L10n("failedReceiveHeader", new string[] { "filename", "node" },
							new string[] { outer.filename, outer.outer.GetName() }));

					// Descriptive table
					outer.DescribeFile(div);

					return div;
				}

				public override short GetPriorityClass() {
					return IUserAlert.MINOR;
				}

				public override string GetText() {
					StringBuilder sb = new StringBuilder();
					sb.Append(outer.L10n("failedReceiveHeader", new string[] { "filename", "node" },
							new string[] { outer.filename, outer.outer.GetName() }));
					sb.Append('\n');
					sb.Append(outer.L10n("fileLabel"));
					sb.Append(' ');
					sb.Append(outer.filename);
					sb.Append('\n');
					sb.Append(outer.L10n("sizeLabel"));
					sb.Append(' ');
					sb.Append(SizeUtil.FormatSize(outer.size));
					sb.Append('\n');
					sb.Append(outer.L10n("mimeLabel"));
					sb.Append(' ');
					sb.Append(outer.mimeType);
					sb.Append('\n');
					sb.Append(outer.L10n("senderLabel"));
					sb.Append(' ');
					sb.Append(outer.outer.GetName());
					sb.Append('\n');
					if(outer.comment != null && !outer.comment.JIsEmpty()) {
						sb.Append(outer.L10n("commentLabel"));
						sb.Append(' ');
						sb.Append(outer.comment);
					}
					return sb.ToString();
				}

				public override string GetTitle() {
					return outer.L10n("failedReceiveTitle");
				}

				public override bool IsValid() {
					return true;
				}

				public override void IsValid(bool validity) {
					// Ignore
				}

				public override void OnDismiss() {
					// Ignore
				}

				public override bool ShouldUnregisterOnDismiss() {
					return true;
				}

				public override bool UserCanDismiss() {
					return true;
				}

				public override string GetShortText() {
					return outer.L10n("failedReceiveShort", new string[] { "filename", "node" }, new string[] { outer.filename, outer.outer.GetName() });
				}

			
	}

	public partial class AbstractNodeToNodeFileOfferUserAlert_Anon2 : AbstractNodeToNodeFileOfferUserAlert {
	internal FileOffer outer;

		internal AbstractNodeToNodeFileOfferUserAlert_Anon2(FileOffer outer) : base() { this.outer = outer; }

				public override string DismissButtonText() {
					return NodeL10n.GetBase().GetString("UserAlert.hide");
				}
				public override HTMLNode GetHTMLText() {
					HTMLNode div = new HTMLNode("div");

					// FIXME localise!!!

					div.AddChild("p", outer.L10n("succeededReceiveHeader", new string[] { "filename", "node" },
							new string[] { outer.filename, outer.outer.GetName() }));

					// Descriptive table
					outer.DescribeFile(div);

					return div;
				}

				public override short GetPriorityClass() {
					return IUserAlert.MINOR;
				}

				public override string GetText() {
					string header = outer.L10n("succeededReceiveHeader", new string[] { "filename", "node" },
							new string[] { outer.filename, outer.outer.GetName() });

					return outer.DescribeFileText(header);
				}

				public override string GetTitle() {
					return outer.L10n("succeededReceiveTitle");
				}

				public override bool IsValid() {
					return true;
				}

				public override void IsValid(bool validity) {
					// Ignore
				}

				public override void OnDismiss() {
					// Ignore
				}

				public override bool ShouldUnregisterOnDismiss() {
					return true;
				}

				public override bool UserCanDismiss() {
					return true;
				}
				public override string GetShortText() {
					return outer.L10n("succeededReceiveShort", new string[] { "filename", "node" }, new string[] { outer.filename, outer.outer.GetName() });
				}

			
	}

	public partial class AbstractNodeToNodeFileOfferUserAlert_Anon3 : AbstractNodeToNodeFileOfferUserAlert {
	internal FileOffer outer;

		internal AbstractNodeToNodeFileOfferUserAlert_Anon3(FileOffer outer) : base() { this.outer = outer; }


				public override string DismissButtonText() {
					return null; // Cannot hide, but can reject
				}
				public override HTMLNode GetHTMLText() {
					HTMLNode div = new HTMLNode("div");

					div.AddChild("p", outer.L10n("offeredFileHeader", "name", outer.outer.GetName()));

					// Descriptive table
					outer.DescribeFile(div);

					// Accept/reject form

					// Hopefully we will have a container when this function is called!
					HTMLNode form = outer.outer.node.GetClientCore().GetToadletContainer().AddFormChild(div, "/friends/", "f2fFileOfferAcceptForm");

					// FIXME node_ is inefficient
					form.AddChild("input", new string[] { "type", "name" },
							new string[] { "hidden", "node_"+outer.outer.GetHashCode() });

					form.AddChild("input", new string[] { "type", "name", "value" },
							new string[] { "hidden", "id", JavaString.ValueOf(outer.uid) });

					form.AddChild("input", new string[] { "type", "name", "value" },
							new string[] { "submit", "acceptTransfer", outer.L10n("acceptTransferButton") });

					form.AddChild("input", new string[] { "type", "name", "value" },
							new string[] { "submit", "rejectTransfer", outer.L10n("rejectTransferButton") });

					return div;
				}
				public override short GetPriorityClass() {
					return IUserAlert.MINOR;
				}
				public override string GetText() {
					string header = outer.L10n("offeredFileHeader", "name", outer.outer.GetName());
					return outer.DescribeFileText(header);
				}

				public override string GetTitle() {
					return outer.L10n("askUserTitle");
				}

				public override bool IsValid() {
					if(outer.acceptedOrRejected) {
						outer.outer.node.GetClientCore().GetAlerts().Unregister(this);
						return false;
					}
					return true;
				}
				public override void IsValid(bool validity) {
					// Ignore
				}
				public override void OnDismiss() {
					// Ignore
				}
				public override bool ShouldUnregisterOnDismiss() {
					return false;
				}

				public override bool UserCanDismiss() {
					return false; // should accept or reject
				}
				public override string GetShortText() {
					return outer.L10n("offeredFileShort", new string[] { "filename", "node" }, new string[] { outer.filename, outer.outer.GetName() });
				}
			
	}
}

	public virtual int SendBookmarkFeed(FreenetURI uri, string name, string description, bool hasAnActiveLink) {
		long now = Java.CurrentTimeMillis();
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("URI", uri.ToString());
		fs.PutSingle("Name", name);
		fs.JPut("composedTime", now);
		fs.JPut("hasAnActivelink", hasAnActiveLink);
		if(description != null)
			fs.PutSingle("Description", Base64.EncodeUTF8(description));
		fs.JPut("type", Node.N2N_TEXT_MESSAGE_TYPE_BOOKMARK);
		SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_FPROXY, true, now, true);
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		return GetPeerNodeStatus();
	}

	public virtual int SendDownloadFeed(FreenetURI URI, string description) {
		long now = Java.CurrentTimeMillis();
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("URI", URI.ToString());
		fs.JPut("composedTime", now);
		if(description != null) {
			fs.PutSingle("Description", Base64.EncodeUTF8(description));
		}
		fs.JPut("type", Node.N2N_TEXT_MESSAGE_TYPE_DOWNLOAD);
		SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_FPROXY, true, now, true);
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		return GetPeerNodeStatus();
	}

	public virtual int SendTextFeed(string message) {
		long now = Java.CurrentTimeMillis();
		long msgid = Math.Abs(random.NextLong());
		// split large messages
		int requiredN2nCount = 1 + ((message.Length - 1) / 1024);
		string messagePart;
		for (int i = 0; i < requiredN2nCount; i++) {
			messagePart = message.JSubstring(i * 1024,
							Math.Min((i+1) * 1024,
								 message.Length));
			SimpleFieldSet fs = new SimpleFieldSet(true);
			fs.JPut("type", Node.N2N_TEXT_MESSAGE_TYPE_USERALERT);
			fs.PutSingle("text", Base64.EncodeUTF8(messagePart));
			fs.JPut("msgid", msgid);
			fs.JPut("requiredParts", requiredN2nCount);
			fs.JPut("partIndex", i);
			// increment compose time to allow sorting messages
			fs.JPut("composedTime", now + i);
			SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_FPROXY, true, now, true);
			this.SetPeerNodeStatus(Java.CurrentTimeMillis());
		}
		return GetPeerNodeStatus();
	}

	public virtual int SendFileOfferAccepted(long uid) {
		long now = Java.CurrentTimeMillis();
		StoreOffers();

		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("type", Node.N2N_TEXT_MESSAGE_TYPE_FILE_OFFER_ACCEPTED);
		fs.JPut("uid", uid);
		if(logMINOR) {
			Logger.Minor(this, "Sending node to node message (file offer accepted):\n"+fs);
		}

		SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_FPROXY, true, now, true);
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		return GetPeerNodeStatus();
	}

	public virtual int SendFileOfferRejected(long uid) {
		long now = Java.CurrentTimeMillis();
		StoreOffers();

		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("type", Node.N2N_TEXT_MESSAGE_TYPE_FILE_OFFER_REJECTED);
		fs.JPut("uid", uid);
		if(logMINOR)
			Logger.Minor(this, "Sending node to node message (file offer rejected):\n"+fs);

		SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_FPROXY, true, now, true);
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		return GetPeerNodeStatus();
	}

	private int SendFileOffer(string fnam, string mime, string message, IRandomAccessBuffer data) {
		long uid = random.NextLong();
		long now = Java.CurrentTimeMillis();
		FileOffer fo = new FileOffer(this, uid, data, fnam, mime, message);
		lock (this) {
			myFileOffersByUID.JPut(uid, fo);
		}
		StoreOffers();
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fo.ToFieldSet(fs);
		if(logMINOR) {
			Logger.Minor(this, "Sending node to node message (file offer):\n"+fs);
		}
		fs.JPut("type", Node.N2N_TEXT_MESSAGE_TYPE_FILE_OFFER);
		SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_FPROXY, true, now, true);
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		return GetPeerNodeStatus();
	}

	public virtual int SendFileOffer(FileInfo file, string message) {
		string fnam = file.GetName();
		string mime = DefaultMIMETypes.GuessMIMEType(fnam, false);
		IRandomAccessBuffer data = new FileRandomAccessBuffer(file, true);
		return SendFileOffer(fnam, mime, message, data);
	}

	public virtual int SendFileOffer(IHTTPUploadedFile file, string message) {
		string fnam = file.GetFilename();
		string mime = file.GetContentType();
		IRandomAccessBuffer data = new ByteArrayRandomAccessBuffer(BucketTools.ToByteArray(file.GetData()));
		return SendFileOffer(fnam, mime, message, data);
	}

	// handler for sendTextFeed
	public virtual void HandleFproxyN2NTM(SimpleFieldSet fs, int fileNumber) {
		string text = null;
		long composedTime = fs.GetLong("composedTime", -1);
		long sentTime = fs.GetLong("sentTime", -1);
		long receivedTime = fs.GetLong("receivedTime", -1);
		try {
			text = Base64.DecodeUTF8(fs.JGet("text"));
		} catch (IllegalBase64Exception e) {
			Logger.Error(this, "Bad Base64 encoding when decoding a N2NTM SimpleFieldSet", e);
			return;
		}
		long msgid = fs.GetLong("msgid", -1);
		string newText = text;
		IList<IUserAlert> merged = new List<IUserAlert>();
		// TODO: extract merging logic into private method
		if (msgid != -1) {
			// merge existing user alerts

			// TODO: This costs time linear to the number
			// of known alerts, so receiving a large text
			// message is quadratic in its size! Worst
			// case cost for transfer of a single huge
			// n2ntm (when receiving every second message)
			// is about 0.5 N*N, with N at most
			// 128. However even sending a 64kiB file
			// (DarknetPeerNode.java) does not cause
			// noticeable load on the receiving system.
			lock (node.GetClientCore().GetAlerts()) {
				foreach (IUserAlert userAlert in node.GetClientCore().GetAlerts().GetAlerts()) {
					if (!(userAlert is N2NTMUserAlert)) {
						continue;
					}
					N2NTMUserAlert alert = (N2NTMUserAlert) userAlert;
					if (msgid == alert.GetMsgid()) {
						// merge with a duplicate
						if (composedTime == alert.GetComposedTime()) {
							string alertText = alert.GetMessageText();
							// all known, throw away the existing message
							if (newText.JContains(alertText)) {
								merged.JAdd(userAlert);
							// strict subset
							} else if (alertText.JContains(newText)) {
								newText = alertText;
								merged.JAdd(userAlert);
							} else if (logMINOR) {
								Logger.Minor(this, "failed to merge N2NTMs; there will be at least one duplicate and text might be garbled:\n"+newText+"\n"+alertText);
							}
						}
						// merge a preceding n2ntm
						if (composedTime == alert.GetComposedTime() + 1) {
							newText = alert.GetMessageText() + newText;
							merged.JAdd(userAlert);
						// merge a succeeding n2ntm
						} else if (composedTime == alert.GetComposedTime() - 1) {
							newText = newText + alert.GetMessageText();
							merged.JAdd(userAlert);
						}
					}
				}
			}
		}
		int newFileNumber = fileNumber;
		if (!merged.JIsEmpty()) {
			// update the text
			fs.PutOverwrite("text", Base64.EncodeUTF8(newText));
			// persist the alert
			if (fs.GetInt("n2nType", -1) == -1) { // required to be shown at next startup
				fs.JPut("n2nType", Node.N2N_MESSAGE_TYPE_FPROXY);
			}
			lock (this) {
				newFileNumber = WriteNewExtraPeerDataFile( fs, Node.EXTRA_PEER_DATA_TYPE_N2NTM);
				if( newFileNumber == -1 ) {
					Logger.Error( this, "Failed to write new N2NTM to extra peer data file for N2NTM sfs"+fs);
					// roll back to avoid losing data
					newFileNumber = fileNumber;
					newText = text;
					merged.Clear();
				} else {
					// remove the old persisted alert
					DeleteExtraPeerDataFile(fileNumber);
				}
			}
		}
		// show the alert
		N2NTMUserAlert userAlert_1 = new N2NTMUserAlert(this, newText, newFileNumber, composedTime, sentTime, receivedTime, msgid);
		node.GetClientCore().GetAlerts().Register(userAlert_1);
		// remove the merged alerts
		foreach (IUserAlert alert in merged) {
			node.GetClientCore().GetAlerts().DismissAlert(alert.GetHashCode());
		}
	}

	public virtual void HandleFproxyFileOffer(SimpleFieldSet fs, int fileNumber) {
		FileOffer offer;
		try {
			offer = new FileOffer(this, fs, false);
		} catch (FSParseException e) {
			Logger.Error(this, "Could not parse offer: "+e+" on "+this+" :\n"+fs, e);
			return;
		}
		long u = offer.uid;
		lock (this) {
			if (hisFileOffersByUID.ContainsKey(u))
				return; // Ignore re-advertisement
			hisFileOffersByUID.JPut(u, offer);
		}

		// Don't persist for now - FIXME
		this.DeleteExtraPeerDataFile(fileNumber);

		IUserAlert alert = offer.AskUserUserAlert();

		node.GetClientCore().GetAlerts().Register(alert);
	}

	public virtual void AcceptTransfer(long id) {
		if(logMINOR)
			Logger.Minor(this, "Accepting transfer "+id+" on "+this);
		FileOffer fo;
		lock (this) {
			fo = hisFileOffersByUID.JGet(id);
		}
		if(fo == null) {
			Logger.Error(this, "Cannot accept transfer "+id+" - does not exist");
			return;
		}
		fo.Accept();
	}

	public virtual void RejectTransfer(long id) {
		FileOffer fo;
		lock (this) {
			fo = hisFileOffersByUID.JRemove(id);
		}
		if(fo == null) {
			Logger.Error(this, "Cannot accept transfer "+id+" - does not exist");
			return;
		}
		fo.Reject();
	}

	public virtual void HandleFproxyFileOfferAccepted(SimpleFieldSet fs, int fileNumber) {
		// Don't persist for now - FIXME
		this.DeleteExtraPeerDataFile(fileNumber);

		long uid;
		try {
			uid = fs.GetLong("uid");
		} catch (FSParseException e) {
			Logger.Error(this, "Could not parse offer accepted: "+e+" on "+this+" :\n"+fs, e);
			return;
		}
		if(logMINOR)
			Logger.Minor(this, "Offer accepted for "+uid);
		FileOffer fo;
		lock (this) {
			fo = (myFileOffersByUID.JGet(uid));
		}
		if(fo == null) {
			Logger.Error(this, "No such offer: "+uid);
			try {
				SendAsync(DMT.CreateFNPBulkSendAborted(uid), null, node.GetNodeStats().nodeToNodeCounter);
			} catch (NotConnectedException e) {
				// Fine by me!
			}
			return;
		}
		try {
			fo.Send();
		} catch (DisconnectedException e) {
			Logger.Error(this, "Cannot send because node disconnected: "+e+" for "+uid+":"+fo.filename, e);
		}
	}

	public virtual void HandleFproxyFileOfferRejected(SimpleFieldSet fs, int fileNumber) {
		// Don't persist for now - FIXME
		this.DeleteExtraPeerDataFile(fileNumber);

		long uid;
		try {
			uid = fs.GetLong("uid");
		} catch (FSParseException e) {
			Logger.Error(this, "Could not parse offer rejected: "+e+" on "+this+" :\n"+fs, e);
			return;
		}

		FileOffer fo;
		lock (this) {
			fo = myFileOffersByUID.JRemove(uid);
		}
		fo.OnRejected();
	}

	public virtual void HandleFproxyBookmarkFeed(SimpleFieldSet fs, int fileNumber) {
		string name = fs.JGet("Name");
		string description = null;
		FreenetURI uri = null;
		bool hasAnActiveLink = fs.GetBoolean("hasAnActivelink", false);
		long composedTime = fs.GetLong("composedTime", -1);
		long sentTime = fs.GetLong("sentTime", -1);
		long receivedTime = fs.GetLong("receivedTime", -1);
		try {
			string s = fs.JGet("Description");
			if(s != null)
				description = Base64.DecodeUTF8(s);
			uri = new FreenetURI(fs.JGet("URI"));
		} catch (MalformedURLException e) {
			Logger.Error(this, "Malformed URI in N2NTM Bookmark Feed message");
			return;
		} catch (IllegalBase64Exception e) {
			Logger.Error(this, "Bad Base64 encoding when decoding a N2NTM SimpleFieldSet", e);
			return;
		}
		BookmarkFeedUserAlert userAlert = new BookmarkFeedUserAlert(this, name, description, hasAnActiveLink, fileNumber, uri, composedTime, sentTime, receivedTime);
		node.GetClientCore().GetAlerts().Register(userAlert);
	}

	public virtual void HandleFproxyDownloadFeed(SimpleFieldSet fs, int fileNumber) {
		FreenetURI uri = null;
		string description = null;
		long composedTime = fs.GetLong("composedTime", -1);
		long sentTime = fs.GetLong("sentTime", -1);
		long receivedTime = fs.GetLong("receivedTime", -1);
		try {
			string s = fs.JGet("Description");
			if(s != null)
				description = Base64.DecodeUTF8(s);
			uri = new FreenetURI(fs.JGet("URI"));
		} catch (MalformedURLException e) {
			Logger.Error(this, "Malformed URI in N2NTM File Feed message");
			return;
		} catch (IllegalBase64Exception e) {
			Logger.Error(this, "Bad Base64 encoding when decoding a N2NTM SimpleFieldSet", e);
			return;
		}
		DownloadFeedUserAlert userAlert = new DownloadFeedUserAlert(this, description, fileNumber, uri, composedTime, sentTime, receivedTime);
		node.GetClientCore().GetAlerts().Register(userAlert);
	}

	public override string UserToString() {
		return ""+GetPeer()+" : "+GetName();
	}

	public override PeerNodeStatus GetStatus(bool noHeavy) {
		return new DarknetPeerNodeStatus(this, noHeavy);
	}

	public override bool IsDarknet() {
		return true;
	}

	public override bool IsOpennet() {
		return false;
	}

	public override bool IsSeed() {
		return false;
	}

	public override void OnSuccess(bool insert, bool ssk) {
		// Ignore it
	}

	public override void OnRemove() {
		// Do nothing
		// FIXME is there anything we should do?
	}

	public override bool IsRealConnection() {
		return true;
	}

	public override bool RecordStatus() {
		return true;
	}

	public bool Equals(object o) {
		if(o == this) return true;
		// Only equal to seednode of its own type.
		if(o is DarknetPeerNode) {
			return base.Equals(o);
		} else return false;
	}

	public override bool ShouldDisconnectAndRemoveNow() {
		return false;
	}

	/** Darknet peers clear peerAddedTime on connecting. */
	protected internal override void MaybeClearPeerAddedTimeOnConnect() {
		peerAddedTime = 0;  // don't store anymore
	}

	/** Darknet nodes *do* export the peer added time. However it gets
	 * cleared on connecting: It is only kept for never-connected peers
	 * so we can see that we haven't had a connection in a long time and
	 * offer to get rid of them. */
	protected internal override bool ShouldExportPeerAddedTime() {
		return true;
	}

	protected internal override void MaybeClearPeerAddedTimeOnRestart(long now) {
		if((now - peerAddedTime) > ((long)(30) * 86400000))
			peerAddedTime = 0;
		if(!neverConnected)
			peerAddedTime = 0;
	}

	// FIXME find a better solution???
	public override void FatalTimeout() {
		if(node.IsStopping()) return;
		Logger.Error(this, "Disconnecting from darknet node "+this+" because of fatal timeout", new Exception("error"));
		Console.Error.WriteLine("Your friend node \""+GetName()+"\" ("+GetPeer()+" version "+GetVersion()+") is having severe problems. We have disconnected to try to limit the effect on us. It will reconnect soon.");
		// FIXME post a useralert
		// Disconnect.
		ForceDisconnect();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FRIEND_TRUST GetTrustLevel() {
		return trustLevel;
	}

	public override bool ShallWeRouteAccordingToOurPeersLocation(int htl) {
		if(!node.ShallWeRouteAccordingToOurPeersLocation(htl)) return false; // Globally disabled
		if(trustLevel == FRIEND_TRUST.LOW) return false;
		return true;
	}

	public virtual void SetTrustLevel(FRIEND_TRUST trust) {
		lock (this) {
			trustLevel = trust;
		}
		node.GetPeers().WritePeersDarknetUrgent();
	}

	/** FIXME This should be the worse of our visibility for the peer and that which the peer has told us.
	 * I.e. visibility is reciprocal. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FRIEND_VISIBILITY GetVisibility() {
		// ourVisibility can't be null.
		if(ourVisibility.IsStricterThan(theirVisibility)) return ourVisibility;
		return theirVisibility;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FRIEND_VISIBILITY GetOurVisibility() {
		return ourVisibility;
	}

	public virtual void SetVisibility(FRIEND_VISIBILITY visibility) {
		lock (this) {
			if(ourVisibility == visibility) return;
			ourVisibility = visibility;
		}
		node.GetPeers().WritePeersDarknetUrgent();
		try {
			SendVisibility();
		} catch (NotConnectedException e) {
			Logger.Normal(this, "Disconnected while sending visibility update");
		}
	}

	private void SendVisibility() {
		SendAsync(DMT.CreateFNPVisibility(GetOurVisibility().code), null, node.GetNodeStats().initialMessagesCtr);
	}

	public virtual void HandleVisibility(Message m) {
		FRIEND_VISIBILITY v = FRIEND_VISIBILITY.GetByCode(m.GetShort(DMT.FRIEND_VISIBILITY));
		if(v == null) {
			Logger.Error(this, "Bogus visibility setting from peer "+this+" : code "+m.GetShort(DMT.FRIEND_VISIBILITY));
			v = FRIEND_VISIBILITY.NO;
		}
		lock (this) {
			if(theirVisibility == v) return;
			theirVisibility = v;
		}
		node.GetPeers().WritePeersDarknet();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FRIEND_VISIBILITY GetTheirVisibility() {
		if(theirVisibility == null) return FRIEND_VISIBILITY.NO;
		return theirVisibility;
	}

	internal override bool DontKeepFullFieldSet() {
		return false;
	}

	private bool sendingFullNoderef;

	public virtual void SendFullNoderef() {
		lock (this) {
			if(sendingFullNoderef) return; // DoS????
			sendingFullNoderef = true;
		}
		try {
			SimpleFieldSet myFullNoderef = node.ExportDarknetPublicFieldSet();
			ByteArrayOutputStream baos = new ByteArrayOutputStream();
			DeflaterOutputStream dos = new DeflaterOutputStream(baos);
			try {
				myFullNoderef.WriteTo(dos);
				dos.Close();
			} catch (IOException e) {
				Logger.Error(this, "Impossible: Caught error while writing compressed noderef: "+e, e);
				lock (this) {
					sendingFullNoderef = false;
				}
				return;
			}
			byte[] data = baos.ToByteArray();
			long uid = random.NextLong();
			IRandomAccessBuffer raf = new ByteArrayRandomAccessBuffer(data);
			PartiallyReceivedBulk prb = new PartiallyReceivedBulk(node.GetUSM(), data.Length, Node.PACKET_SIZE, raf, true);
			try {
				SendAsync(DMT.CreateFNPMyFullNoderef(uid, data.Length), null, node.GetNodeStats().foafCounter);
			} catch (NotConnectedException e1) {
				// Ignore
				lock (this) {
					sendingFullNoderef = false;
				}
				return;
			}
			BulkTransmitter bt;
			try {
				bt = new BulkTransmitter(prb, this, uid, false, node.GetNodeStats().foafCounter, false);
			} catch (DisconnectedException e) {
				lock (this) {
					sendingFullNoderef = false;
				}
				return;
			}
			node.GetExecutor().Execute(new Runnable(() => {
					try {
						bt.Send();
					} catch (DisconnectedException e) {
						// :|
					} finally {
						lock (this) {
							sendingFullNoderef = false;
						}
					}
				}));
		} catch (Exception e) {
			lock (this) {
				sendingFullNoderef = false;
			}
			throw e;
		}
	}

	private bool receivingFullNoderef;

	public virtual void HandleFullNoderef(Message m) {
		if(this.DontKeepFullFieldSet()) return;
		long uid = m.GetLong(DMT.UID);
		int length = m.GetInt(DMT.NODEREF_LENGTH);
		if(length > 8 * 1024) {
			// Way too long!
			return;
		}
		lock (this) {
			if(receivingFullNoderef) return; // DoS????
			receivingFullNoderef = true;
		}
		try {
			byte[] data = new byte[length];
			IRandomAccessBuffer raf = new ByteArrayRandomAccessBuffer(data);
			PartiallyReceivedBulk prb = new PartiallyReceivedBulk(node.GetUSM(), length, Node.PACKET_SIZE, raf, false);
			BulkReceiver br = new BulkReceiver(prb, this, uid, node.GetNodeStats().foafCounter);
			node.GetExecutor().Execute(new Runnable_Anon3(this, br, data));
		} catch (Exception e) {
			lock (this) {
				receivingFullNoderef = false;
			}
			throw e;
		}
	}

	protected internal override void SendInitialMessages() {
		base.SendInitialMessages();
		try {
			SendVisibility();
		} catch(NotConnectedException e) {
			Logger.Error(this, "Completed handshake with " + GetPeer() + " but disconnected: "+e, e);
		}
		if(!DontKeepFullFieldSet()) {
			try {
				SendAsync(DMT.CreateFNPGetYourFullNoderef(), null, node.GetNodeStats().foafCounter);
			} catch (NotConnectedException e) {
				// Ignore
			}
		}
	}

    public override bool IsOpennetForNoderef() {
	return false;
    }

    public override bool CanAcceptAnnouncements() {
	return node.PassOpennetRefsThroughDarknet();
    }

    protected internal override void WritePeers() {
	node.GetPeers().WritePeers(false);
    }

	public partial class Runnable_Anon3 : IRunnable {
	internal DarknetPeerNode outer;

		internal BulkReceiver br;
		internal byte[] data;
		internal Runnable_Anon3(DarknetPeerNode outer, BulkReceiver br, byte[] data) : base() { this.outer = outer; this.br = br; this.data = data; }


				public virtual void Run() {
					try {
						if(br.Receive()) {
							MemoryStream bais = new MemoryStream(data);
							InflaterInputStream dis = new InflaterInputStream(bais);
							SimpleFieldSet fs;
							try {
								fs = new SimpleFieldSet(JavaCharsets.NewReader(dis, Encoding.UTF8), false, false);
							} catch (IOException e) {
								lock (outer) {
									outer.receivingFullNoderef = false;
								}
								Logger.Error(this, "Impossible: "+e, e);
								return;
							}
							try {
								outer.ProcessNewNoderef(fs, false, false, true);
							} catch (FSParseException e) {
								Logger.Error(this, "Peer "+outer+" sent bogus full noderef: "+e, e);
								lock (outer) {
									outer.receivingFullNoderef = false;
								}
								return;
							}
							lock (outer) {
								outer.fullFieldSet = fs;
							}
							outer.node.GetPeers().WritePeersDarknet();
						} else {
							Logger.Error(this, "Failed to receive noderef from "+outer);
						}
					} finally {
						lock (outer) {
							outer.receivingFullNoderef = false;
						}
					}
				}
			
	}
}
