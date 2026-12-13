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
using Curves = Freenet.Crypt.ECDSA.Curves;
using Status = Freenet.IO.AddressTracker.Status;
using Version = Freenet.Node.Version;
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
 * Cryptographic and transport level node identity.
 * @author toad
 */
public partial class NodeCrypto {

    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeCrypto));

	/** Length of a node identity */
	public const int IDENTITY_LENGTH = 32;
	internal Freenet.Node.Node node;

	/**
	 * @deprecated Use {@link #isOpennet()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool isOpennet;
	internal RandomSource random;

	/**
	 * The object which handles our specific UDP port, pulls messages from it, feeds them to the packet mangler for decryption etc
	 * @deprecated Use {@link #getSocket()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal UdpSocketHandler socket;

	/**
	 * @deprecated Use {@link #getPacketMangler()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public FNPPacketMangler packetMangler;

	/**
	 * @deprecated Use {@link #getPortNumber()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	// FIXME: abstract out address stuff? Possibly to something like NodeReference?
	internal int portNumber;

	/**
	 * @see PeerNode#identity
	 * @deprecated Use {@link #getMyIdentity()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal byte[] myIdentity;

	/**
	 * Hash of identity. Used as setup key.
	 * @deprecated Use {@link #getIdentityHash()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal byte[] identityHash;

	/**
	 * Hash of hash of identity i.e. hash of setup key.
	 * @deprecated Use {@link #getIdentityHashHash()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal byte[] identityHashHash;
	/** Nonce used to generate ?secureid= for fproxy etc */
	internal byte[] clientNonce;
	/** My ECDSA/P256 keypair and context */
	private ECDSA ecdsaP256;

	/**
	 * @deprecated Use {@link #getEcdsaPubKeyHash()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal byte[] ecdsaPubKeyHash;

	/**
	 * My ARK SSK private key
	 * @deprecated Use {@link #getMyARK()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal InsertableClientSSK myARK;
	/**
	 * My ARK sequence number
	 * @deprecated Use {@link #getMyARKNumber()} and {@link #setMyARKNumber(long)} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal long myARKNumber;

	/**
	 * @deprecated Use {@link #getConfig()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal NodeCryptoConfig config;

	/**
	 * @deprecated Use {@link #getDetector()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal NodeIPPortDetector detector;

	/**
	 * @deprecated Use {@link #getAnonSetupCipher()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal IBlockCipher anonSetupCipher;

	// Noderef related
	/** An ordered version of the noderef FieldSet, without the signature */
	private string mySignedReference = null;
	/** The ECDSA/P256 signature of the above fieldset */
	private string myReferenceECDSASignature = null;
	/** A synchronization object used while signing the reference fieldset */
	private volatile object referenceSync = new object();

	/**
	 * Get port number from a config, create socket and packet mangler
	 * @throws NodeInitException
	 */
	public NodeCrypto(Freenet.Node.Node node, bool isOpennet, NodeCryptoConfig config, long startupTime, bool enableARKs) {

		this.node = node;
		this.config = config;
		random = node.GetRandom();
		this.isOpennet = isOpennet;

		config.Starting(this);

		try {

		int port = config.GetPort();

		FreenetInetAddress bindto = config.GetBindTo();

		UdpSocketHandler u = null;

		if(port > 65535) {
			throw new NodeInitException(NodeInitException.EXIT_IMPOSSIBLE_USM_PORT, "Impossible port number: "+port);
		} else if(port == -1) {
			// Pick a random port
			for(int i=0;i<200000;i++) {
				int portNo = 1024 + random.NextInt(65535-1024);
				try {
					u = new UdpSocketHandler(portNo, bindto.GetAddress(), node, startupTime, GetTitle(portNo), node.GetCollector());
					port = u.GetPortNumber();
					break;
				} catch (Exception e) {
					Logger.Normal(this, "Could not use port: "+bindto+ ':' +portNo+": "+e, e);
					Console.Error.WriteLine("Could not use port: "+bindto+ ':' +portNo+": "+e);
					e.PrintStackTrace();
					continue;
				}
			}
			if(u == null)
				throw new NodeInitException(NodeInitException.EXIT_NO_AVAILABLE_UDP_PORTS, "Could not find an available UDP port number for FNP (none specified)");
		} else {
			try {
				u = new UdpSocketHandler(port, bindto.GetAddress(), node, startupTime, GetTitle(port), node.GetCollector());
			} catch (Exception e) {
				Logger.Error(this, "Caught "+e, e);
				Console.Error.WriteLine(e);
				e.PrintStackTrace();
				throw new NodeInitException(NodeInitException.EXIT_IMPOSSIBLE_USM_PORT, "Could not bind to port: "+port+" (node already running?)");
			}
		}
		socket = u;

		Logger.Normal(this, "FNP port created on "+bindto+ ':' +port);
		Console.WriteLine("FNP port created on "+bindto+ ':' +port);
		portNumber = port;
		config.SetPort(port);

		socket.SetDropProbability(config.GetDropProbability());

		packetMangler = new FNPPacketMangler(node, this, socket);

		detector = new NodeIPPortDetector(node, node.GetIpDetector(), this, enableARKs);

		anonSetupCipher = new Rijndael(256,256);

		} catch (NodeInitException e) {
			config.Stopping(this);
			throw e;
		} catch (UnsupportedCipherException e) {
			config.Stopping(this);
			throw new Exception(e.Message, e);
		} catch (Exception e) {
			config.Stopping(this);
			throw e;
		} finally {
			config.MaybeStarted(this);
		}
	}

	private string GetTitle(int port) {
		// FIXME l10n
		return "UDP " + (isOpennet ? "Opennet " : "Darknet ") + "port " + port;
	}

	/**
	 * Read the cryptographic keys etc from a SimpleFieldSet
	 * @param fs
	 * @throws IOException
	 */
	public virtual void ReadCrypto(SimpleFieldSet fs) {
		string identity = fs.JGet("identity");
		if(identity == null)
			throw new IOException();
		try {
			myIdentity = Base64.Decode(identity);
		} catch (IllegalBase64Exception e2) {
			throw new IOException();
		}
		identityHash = SHA256.Digest(myIdentity);
		anonSetupCipher.Initialize(identityHash);
		identityHashHash = SHA256.Digest(identityHash);

		try {
			SimpleFieldSet ecdsaSFS = fs.Subset("ecdsa");
			if(ecdsaSFS != null)
				ecdsaP256 = new ECDSA(ecdsaSFS.Subset(ECDSA.Curves.P256.Name()), Curves.P256);
		} catch (FSParseException e) {
			Logger.Error(this, "Caught "+e, e);
			throw new IOException(e.ToString());
		}
		
		if(ecdsaP256 == null) {
		    // We don't have a keypair, generate one.
		    Logger.Normal(this, "No ecdsa.P256 field found in noderef: let's generate a new key");
		    ecdsaP256 = new ECDSA(Curves.P256);
		}
        	ecdsaPubKeyHash = SHA256.Digest(ecdsaP256.GetPublicKey().GetEncoded());
		
		InsertableClientSSK ark = null;

		// ARK

		string s = fs.JGet("ark.number");

		string privARK = fs.JGet("ark.privURI");
		try {
			if(privARK != null) {
				FreenetURI uri = new FreenetURI(privARK);
				ark = InsertableClientSSK.Create(uri);
				if(s == null) {
					ark = null;
					myARKNumber = 0;
				} else {
					try {
						myARKNumber = JavaNum.ParseLong(s);
					} catch (FormatException e) {
						myARKNumber = 0;
						ark = null;
					}
				}
			}
		} catch (MalformedURLException e) {
			Logger.Minor(this, "Caught "+e, e);
			ark = null;
		}
		if(ark == null) {
			ark = InsertableClientSSK.CreateRandom(random, "ark");
			myARKNumber = 0;
		}
		myARK = ark;

		string cn = fs.JGet("clientNonce");
		if(cn != null) {
			try {
				clientNonce = Base64.Decode(cn);
			} catch (IllegalBase64Exception e) {
				throw new IOException("Invalid clientNonce field: "+e);
			}
		} else {
			clientNonce = new byte[32];
			node.GetRandom().NextBytes(clientNonce);
		}

	}

	/**
	 * Create the cryptographic keys etc from scratch
	 */
	public virtual void InitCrypto() {
		ecdsaP256 = new ECDSA(ECDSA.Curves.P256);
		ecdsaPubKeyHash = SHA256.Digest(ecdsaP256.GetPublicKey().GetEncoded());
		myARK = InsertableClientSSK.CreateRandom(random, "ark");
		myARKNumber = 0;
		clientNonce = new byte[32];
		node.GetRandom().NextBytes(clientNonce);
		myIdentity = new byte[IDENTITY_LENGTH];
		node.GetRandom().NextBytes(myIdentity);
		identityHash = SHA256.Digest(myIdentity);
		identityHashHash = SHA256.Digest(identityHash);
		anonSetupCipher.Initialize(identityHash);
	}

	public virtual void Start() {
		socket.CalculateMaxPacketSize();
		socket.SetLowLevelFilter(new IncomingPacketFilterImpl(packetMangler, node, this));
		packetMangler.Start();
		socket.Start();
	}

	public virtual SimpleFieldSet ExportPrivateFieldSet() {
		SimpleFieldSet fs = ExportPublicFieldSet(false, false, false);
		AddPrivateFields(fs);
		return fs;
	}

	/**
	 * Export my node reference so that another node can connect to me.
	 * Public version, includes everything apart from private keys.
	 * @see exportPublicFieldSet(boolean forSetup).
	 */
	public virtual SimpleFieldSet ExportPublicFieldSet() {
		return ExportPublicFieldSet(false, false, false);
	}

	/**
	 * Export my reference so that another node can connect to me.
	 * @param forSetup If true, strip out everything that isn't needed for the references
	 * exchanged immediately after connection setup. I.e. strip out everything that is invariant,
	 * or that can safely be exchanged later.
	 * @param forAnonInitiator If true, we are adding a node from an anonymous initiator noderef
	 * exchange. Minimal noderef which we can construct a PeerNode from. Short lived so no ARK etc.
	 * Already signed so dump the signature.
	 */
	internal virtual SimpleFieldSet ExportPublicFieldSet(bool forSetup, bool forAnonInitiator, bool forARK) {
		SimpleFieldSet fs = ExportPublicCryptoFieldSet(forSetup || forARK, forAnonInitiator);
		if((!forAnonInitiator) && (!forSetup)) {
			// IP addresses
			Peer[] ips = detector.DetectPrimaryPeers();
			if(ips != null) {
				foreach (Peer ip in ips)
					fs.PutAppend("physical.udp", ip.ToString()); // Keep; important that node know all our IPs
			}
		} // Don't include IPs for anonymous initiator.
		// Negotiation types
		if(!(forARK || forSetup || forAnonInitiator)) {
		    // We *do* need the location on noderefs exchanged via path folding and announcement.
		    // This is necessary so we can take the location into account in OpennetManager.wantPeer().
		    fs.JPut("location", node.GetLocationManager().GetLocation());
		}
		fs.PutSingle("version", Version.GetVersionString()); // Keep, vital that peer know our version. For example, some types may be sent in different formats to different node versions (e.g. Peer).
		if(!forAnonInitiator)
			fs.PutSingle("lastGoodVersion", Version.GetLastGoodVersionString()); // Also vital
		if(Node.IsTestnetEnabled()) {
			fs.JPut("testnet", true);
			//fs.put("testnetPort", node.testnetHandler.getPort()); // Useful, saves a lot of complexity
		}
		if((!isOpennet) && (!forSetup) && (!forARK))
			fs.PutSingle("myName", node.GetMyName());

		if(!forAnonInitiator) {
			// Anonymous initiator setup type specifies whether the node is opennet or not.
			fs.JPut("opennet", isOpennet);
			lock (referenceSync) {
				if(myReferenceECDSASignature == null || mySignedReference == null || !mySignedReference.JEquals(fs.ToOrderedString())){
					mySignedReference = fs.ToOrderedString();
					try {
					    myReferenceECDSASignature = EcdsaSignRef(mySignedReference);

					    // Old nodes will verify the signature including sigP256
					    fs.PutSingle("sigP256", myReferenceECDSASignature);
					    mySignedReference = fs.ToOrderedString();
					} catch (NodeInitException e) {
						node.Exit(e.exitCode);
					}
				}
			}
		}

		if(logMINOR) Logger.Minor(this, "My reference: "+fs.ToOrderedString());
		return fs;
	}

	internal virtual SimpleFieldSet ExportPublicCryptoFieldSet(bool forSetup, bool forAnonInitiator) {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		int[] negTypes = packetMangler.SupportedNegTypes(true);
		if(!forSetup) {
			// These are invariant. They cannot change on connection setup. They can safely be excluded.
			fs.JPut("ecdsa", ecdsaP256.AsFieldSet(false));
			fs.PutSingle("identity", Base64.Encode(myIdentity));
		}
		if(!forAnonInitiator) {
			// Short-lived connections don't need ARK and don't need negTypes either.
			fs.JPut("auth.negTypes", negTypes);
			if(!forSetup) {
				fs.JPut("ark.number", myARKNumber); // Can be changed on setup
				fs.PutSingle("ark.pubURI", myARK.GetURI().ToString(false, false)); // Can be changed on setup
			}
		}
		return fs;
	}
	
	private string EcdsaSignRef(string mySignedReference) {
	    if(logMINOR) Logger.Minor(this, "Signing reference:\n"+mySignedReference);

		byte[] @ref = mySignedReference.JGetBytesUtf8();

		// We don't need a padded signature here
		byte[] sig = ecdsaP256.Sign(@ref);
		if(logMINOR && !ECDSA.Verify(Curves.P256, GetECDSAP256Pubkey(), sig, @ref))
			throw new NodeInitException(NodeInitException.EXIT_EXCEPTION_TO_DEBUG, mySignedReference);
		return Base64.Encode(sig);
	}

	private byte[] MyCompressedRef(bool setup, bool heavySetup, bool forARK) {
		SimpleFieldSet fs = ExportPublicFieldSet(setup, heavySetup, forARK);

		ByteArrayOutputStream baos = new ByteArrayOutputStream();
		DeflaterOutputStream gis;
		gis = new DeflaterOutputStream(baos);
		try {
			fs.WriteTo(gis);
                } catch (IOException e) {
                    Logger.Error(this, "IOE :"+e.Message, e);
		} finally {
			Closer.Close(gis);
                        Closer.Close(baos);
		}

		byte[] buf = baos.ToByteArray();
		if(buf.Length >= 4096)
			throw new InvalidOperationException("We are attempting to send a "+buf.Length+" bytes big reference!");
		byte[] obuf = new byte[buf.Length + 1];
		int offset = 0;
		obuf[offset++] = 0x01; // compressed noderef
		Array.Copy(buf, 0, obuf, offset, buf.Length);
		if(logMINOR)
			Logger.Minor(this, "myCompressedRef("+setup+","+heavySetup+") returning "+obuf.Length+" bytes");
		return obuf;
	}

	/**
	 * The part of our node reference which is exchanged in the connection setup, compressed.
	 * @see exportSetupFieldSet()
	 */
	public virtual byte[] MyCompressedSetupRef() {
		return MyCompressedRef(true, false, false);
	}

	/**
	 * The part of our node reference which is exchanged in the connection setup, if we don't
	 * already have the node, compressed.
	 * @see exportSetupFieldSet()
	 */
	public virtual byte[] MyCompressedHeavySetupRef() {
		return MyCompressedRef(false, true, false);
	}

	/**
	 * Our full node reference, compressed.
	 * @see exportSetupFieldSet()
	 */
	public virtual byte[] MyCompressedFullRef() {
		return MyCompressedRef(false, false, false);
	}

	internal virtual void AddPrivateFields(SimpleFieldSet fs) {
	    // Let's not add it twice
		fs.RemoveSubset("ecdsa");
		fs.JPut("ecdsa", ecdsaP256.AsFieldSet(true));

		fs.PutSingle("ark.privURI", myARK.GetInsertURI().ToString(false, false));
		fs.PutSingle("clientNonce", Base64.Encode(clientNonce));
	}

	/** Sign data with the node's ECDSA key. The data does not need to be hashed, the signing code
	 * will handle that for us, using an algorithm appropriate for the keysize. */
	internal virtual byte[] EcdsaSign(params byte[][] data) {
	    return ecdsaP256.SignToNetworkFormat(data);
	}

	public virtual ECPublicKey GetECDSAP256Pubkey() {
	    return ecdsaP256.GetPublicKey();
	}

	public virtual void OnSetDropProbability(int val) {
		lock (this) {
			if(socket == null) return;
		}
		socket.SetDropProbability(val);
	}

	public virtual void Stop() {
		config.Stopping(this);
		socket.Close();
	}

	public virtual PeerNode[] GetPeerNodes() {
		if(node.GetPeers() == null) return null;
		if(isOpennet)
			return node.GetPeers().GetOpennetAndSeedServerPeers();
		else
			return node.GetPeers().GetDarknetPeers();
	}

	public virtual bool AllowConnection(PeerNode pn, FreenetInetAddress addr) {
    	if(config.OneConnectionPerAddress()) {
    		// Disallow multiple connections to the same address
			// TODO: this is inadequate for IPv6, should be replaced by
			// check for "same /64 subnet" [configurable] instead of exact match
    		if(node.GetPeers().AnyConnectedPeerHasAddress(addr, pn) && !detector.Includes(addr)
    				&& addr.IsRealInternetAddress(false, false, false)) {
    			Logger.Normal(this, "Not sending handshake packets to "+addr+" for "+pn+" : Same IP address as another node");
    			return false;
    		}
		}
    	return true;
	}

	/** If oneConnectionPerAddress is not set, but there are peers with the same
	 * IP for which it is set, disconnect them.
	 * @param peerNode
	 * @param address
	 */
	public virtual void MaybeBootConnection(PeerNode peerNode,
			FreenetInetAddress address) {
		if(detector.Includes(address)) return;
		if(!address.IsRealInternetAddress(false, false, false)) return;
		List<PeerNode> possibleMatches = node.GetPeers().GetAllConnectedByAddress(address, true);
		if(possibleMatches == null) return;
		foreach (PeerNode pn in possibleMatches) {
			if(pn == peerNode) continue;
			if(pn.JEquals(peerNode)) continue;
			if(pn.crypto.config.OneConnectionPerAddress()) {
				if(pn is DarknetPeerNode) {
					if(!(peerNode is DarknetPeerNode)) {
						// Darknet is only affected by other darknet peers.
						// Opennet peers with the same IP will NOT cause darknet peers to be dropped, even if one connection per IP is set for darknet, and even if it isn't set for opennet.
						// (Which would be a perverse configuration anyway!)
						// FIXME likewise, FOAFs should not boot darknet connections.
						continue;
					}
					Logger.Error(this, "Dropping peer "+pn+" because don't want connection due to others on the same IP address!");
					Console.WriteLine("Disconnecting permanently from your friend \""+((DarknetPeerNode)pn).GetName()+"\" because your friend \""+((DarknetPeerNode)peerNode).GetName()+"\" is using the same IP address "+address+"!");
				}
				node.GetPeers().DisconnectAndRemove(pn, true, true, pn.IsOpennet());
			}
		}
	}

	/**
	 * Get the cipher for connection attempts for e.g. seednode connections from nodes we don't know.
	 */
	public virtual IBlockCipher GetAnonSetupCipher() {
		return anonSetupCipher;
	}

	public virtual PeerNode[] GetAnonSetupPeerNodes() {
		List<PeerNode> v = new List<PeerNode>();
		foreach (PeerNode pn in node.GetPeers().MyPeers()) {
			if(pn.HandshakeUnknownInitiator() && pn.GetOutgoingMangler() == packetMangler)
				v.JAdd(pn);
		}
		return v.JToArray<PeerNode>();
	}

	internal virtual void SetPortForwardingBroken() {
		this.socket.GetAddressTracker().SetBroken();
	}

	/**
	 * Get my identity.
	 */
	public virtual byte[] GetIdentity(int negType) {
	    return ecdsaPubKeyHash;
	}

	public virtual bool DefinitelyPortForwarded() {
		return socket.GetDetectedConnectivityStatus() == Status.DEFINITELY_PORT_FORWARDED;
	}

	public virtual Status GetDetectedConnectivityStatus() {
		return socket.GetDetectedConnectivityStatus();
	}

	public virtual FreenetInetAddress GetBindTo() {
		return config.GetBindTo();
	}

	public virtual bool WantAnonAuth() {
		return node.WantAnonAuth(isOpennet);
	}
	
	public virtual bool WantAnonAuthChangeIP() {
		return node.WantAnonAuthChangeIP(isOpennet);
	}

	public virtual FNPPacketMangler GetPacketMangler() {
		return packetMangler;
	}

	public virtual bool IsOpennet() {
		return isOpennet;
	}

	public virtual UdpSocketHandler GetSocket() {
		return socket;
	}

	public virtual int GetPortNumber() {
		return portNumber;
	}

	public virtual byte[] GetMyIdentity() {
		return myIdentity;
	}

	public virtual byte[] GetIdentityHash() {
		return identityHash;
	}

	public virtual byte[] GetIdentityHashHash() {
		return identityHashHash;
	}

	public virtual byte[] GetEcdsaPubKeyHash() {
		return ecdsaPubKeyHash;
	}

	public virtual InsertableClientSSK GetMyARK() {
		return myARK;
	}

	public virtual long GetMyARKNumber() {
		return myARKNumber;
	}

	public virtual void SetMyARKNumber(long myARKNumber) {
		this.myARKNumber = myARKNumber;
	}

	public virtual NodeCryptoConfig GetConfig() {
		return config;
	}

	public virtual NodeIPPortDetector GetDetector() {
		return detector;
	}

}

