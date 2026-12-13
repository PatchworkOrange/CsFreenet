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
using ReturnType = Freenet.Clients.Fcp.ClientGet.ReturnType;
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using SendDirection = Freenet.Clients.Fcp.IFCPPluginConnection.SendDirection;
using IClientSideFCPMessageHandler = Freenet.Pluginmanager.IFredPluginFCPMessageHandler.IClientSideFCPMessageHandler;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * FCP server process.
 */
public partial class FCPServer : IRunnable, IDownloadCache {

	private readonly PersistentRequestRoot persistentRoot;
	private static bool logMINOR;
	public const int DEFAULT_FCP_PORT = 9481;
	internal NetworkInterface networkInterface;

	/**
	 * @deprecated Use {@link #getCore()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly NodeClientCore core;

	/**
	 * @deprecated Use {@link #getNode()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal Freenet.Node.Node node;
	internal int port;
	private static bool ssl = false;

	/**
	 * @deprecated Use {@link #isEnabled()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly bool enabled;
	internal string bindTo;
	private string allowedHosts;
	internal AllowedHosts allowedHostsFullAccess;
    /** Stores {@link FCPPluginConnectionImpl} objects by ID and automatically garbage collects them
     *  so we don't have to bloat this class with that. */
	internal FCPPluginConnectionTracker pluginConnectionTracker;
	JavaWeakHashMap<string, PersistentRequestClient> rebootClientsByName;

	/**
	 * @deprecated Use {@link #getGlobalRebootClient()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal PersistentRequestClient globalRebootClient;

	/**
	 * @deprecated Use {@link #getGlobalForeverClient()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal PersistentRequestClient globalForeverClient;
	public const int QUEUE_MAX_RETRIES = -1;
	public static readonly long QUEUE_MAX_DATA_SIZE = long.MaxValue;
	private bool assumeDownloadDDAIsAllowed;
	private bool assumeUploadDDAIsAllowed;
	private bool neverDropAMessage;
	private int maxMessageQueueLength;

	public FCPServer(string ipToBindTo, string allowedHosts, string allowedHostsFullAccess, int port, Freenet.Node.Node node, NodeClientCore core, bool isEnabled, bool assumeDDADownloadAllowed, bool assumeDDAUploadAllowed, bool neverDropAMessage, int maxMessageQueueLength, PersistentRequestRoot persistentRoot) {
		this.bindTo = ipToBindTo;
		this.allowedHosts=allowedHosts;
		this.allowedHostsFullAccess = new AllowedHosts(allowedHostsFullAccess);
		this.port = port;
		this.enabled = isEnabled;
		this.node = node;
		this.core = core;
		this.assumeDownloadDDAIsAllowed = assumeDDADownloadAllowed;
		this.assumeUploadDDAIsAllowed = assumeDDAUploadAllowed;
		this.neverDropAMessage = neverDropAMessage;
		this.maxMessageQueueLength = maxMessageQueueLength;
		rebootClientsByName = new JavaWeakHashMap<string, PersistentRequestClient>();
		this.persistentRoot = persistentRoot;
        globalForeverClient = persistentRoot.globalForeverClient;

        pluginConnectionTracker = new FCPPluginConnectionTracker();
        // pluginConnectionTracker.start() is called in maybeStart()


		globalRebootClient = new PersistentRequestClient("Global Queue", null, true, null, Persistence.REBOOT, null);


	}

	public virtual void Load() {
	    globalForeverClient.UpdateRequestStatusCache();
	}

	private void MaybeGetNetworkInterface() {
		if (this.networkInterface!=null) return;

		NetworkInterface tempNetworkInterface = null;
		try {
			if(ssl) {
				tempNetworkInterface = SSLNetworkInterface.Create(port, bindTo, allowedHosts, node.GetExecutor(), true);
			} else {
				tempNetworkInterface = NetworkInterface.Create(port, bindTo, allowedHosts, node.GetExecutor(), true);
			}
		} catch (IOException be) {
			Logger.Error(this, "Couldn't bind to FCP Port "+bindTo+ ':' +port+". FCP Server not started.", be);
			Console.WriteLine("Couldn't bind to FCP Port "+bindTo+ ':' +port+". FCP Server not started.");
		}

		this.networkInterface = tempNetworkInterface;

	}

	public virtual void MaybeStart() {
		if (this.enabled) {
			MaybeGetNetworkInterface();

			Logger.Normal(this, "Starting FCP server on "+bindTo+ ':' +port+ '.');
			Console.WriteLine("Starting FCP server on "+bindTo+ ':' +port+ '.');

			if (this.networkInterface != null) {
				JavaThread t = new JavaThread(this, "FCP server");
				t.SetDaemon(true);
				t.Start();
			}
		} else {
			Logger.Normal(this, "Not starting FCP server as it's disabled");
			Console.WriteLine("Not starting FCP server as it's disabled");
			this.networkInterface = null;
		}
		
		if(node.GetPluginManager().IsEnabled()) {
		    // We need to start the FCPPluginConnectionTracker no matter whether this.enabled == true:
		    // If networked FCP is disabled, plugins might still communicate via non-networked
		    // intra-node FCP.
		    pluginConnectionTracker.Start();
		}
	}

	public virtual void Run() {
		while(true) {
			try {
				networkInterface.WaitBound();
				RealRun();
			} catch (IOException e) {
				if(logMINOR) Logger.Minor(this, "Caught "+e, e);
			} catch (Exception t) {
				Logger.Error(this, "Caught "+t, t);
			}
			if (WrapperManager.HasShutdownHookBeenTriggered())
				return;
			try{
				JavaThread.Sleep(2000);
			}catch (ThreadInterruptedException e) {}
		}
	}

	private void RealRun() {
		if(!node.IsHasStarted()) return;
		// Accept a connection
		System.Net.Sockets.Socket s = networkInterface.Accept();
		FCPConnectionHandler ch = new FCPConnectionHandler(s, this);
		ch.Start();
	}

	public partial class FCPPortNumberCallback : IntCallback  {

		internal readonly NodeClientCore node;

		internal FCPPortNumberCallback(NodeClientCore node) {
			this.node = node;
		}

		public override int Get() {
			return node.GetFCPServer().port;
		}

		public override void Set(int val) {
			if (!Get().JEquals(val)) {
				throw new InvalidConfigValueException("Cannot change FCP port number on the fly");
			}
		}

		public override bool IsReadOnly() {
			return true;
		}
		public int JGet() => Get();
}

	public partial class FCPEnabledCallback : BooleanCallback {

		internal NodeClientCore node;

		internal FCPEnabledCallback(NodeClientCore node) {
			this.node = node;
		}

		public override bool Get() {
			return node.GetFCPServer().enabled;
		}
//TODO: Allow it
		public override void Set(bool val) {
			if (!Get().JEquals(val)) {
				throw new InvalidConfigValueException(L10n("cannotStartOrStopOnTheFly"));
			}
		}

		public override bool IsReadOnly() {
			return true;
		}
		public bool JGet() => Get();
}

	public partial class FCPSSLCallback : BooleanCallback {

		public override bool Get() {
			return ssl;
		}

		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
			if(!SSL.Available()) {
				throw new InvalidConfigValueException("Enable SSL support before use ssl with FCP");
			}
			ssl = val;
			throw new InvalidConfigValueException("Cannot change SSL on the fly, please restart freenet");
		}

		public override bool IsReadOnly() {
			return true;
		}
		public bool JGet() => Get();
}

	// FIXME: Consider moving everything except enabled into constructor
	// Actually we could move enabled in too with an exception???

	public partial class FCPBindtoCallback : StringCallback {

		internal NodeClientCore node;

		internal FCPBindtoCallback(NodeClientCore node) {
			this.node = node;
		}

		public override string Get() {
			return node.GetFCPServer().bindTo;
		}

		public override void Set(string val) {
			string oldValue = Get();
			if(!val.JEquals(oldValue)) {
				FCPServer server = node.GetFCPServer();
				
				string[] failedAddresses = server.networkInterface.SetBindTo(val, true);
				if(failedAddresses != null) {
					// This is an advanced option for reasons of reducing clutter,
					// but it is expected to be used by regular users, not devs.
					// So we translate the error messages.
					server.networkInterface.SetBindTo(oldValue, true);
					throw new InvalidConfigValueException(L10n("couldNotChangeBindTo", "failedInterfaces", JavaArrays.ToString(failedAddresses)));
				}
				
				server.networkInterface.SetBindTo(val, true);
				server.bindTo = val;
				
				lock (server.networkInterface) {
					Monitor.PulseAll(server.networkInterface);
				}
			}
		}
		public string JGet() => Get();
}

	public partial class FCPAllowedHostsCallback : StringCallback  {

		internal readonly NodeClientCore node;

		public FCPAllowedHostsCallback(NodeClientCore node) {
			this.node = node;
		}

		public override string Get() {
			FCPServer server = node.GetFCPServer();
			if(server == null) return NetworkInterface.DEFAULT_BIND_TO;
			NetworkInterface netIface = server.networkInterface;
			return (netIface == null ? NetworkInterface.DEFAULT_BIND_TO : netIface.GetAllowedHosts());
		}

		public override void Set(string val) {
			if (!val.JEquals(Get())) {
				try {
				node.GetFCPServer().networkInterface.SetAllowedHosts(val);
				} catch(ArgumentException e) {
					throw new InvalidConfigValueException(e);
				}
			}
		}
		public string JGet() => Get();
}

	public partial class FCPAllowedHostsFullAccessCallback : StringCallback  {
		internal readonly NodeClientCore node;

		public FCPAllowedHostsFullAccessCallback(NodeClientCore node) {
			this.node = node;
		}

		public override string Get() {
			return node.GetFCPServer().allowedHostsFullAccess.GetAllowedHosts();
		}

		public override void Set(string val) {
			if (!val.JEquals(Get())) {
				try {
				node.GetFCPServer().allowedHostsFullAccess.SetAllowedHosts(val);
				} catch(ArgumentException e) {
					throw new InvalidConfigValueException(e);
				}
			}
		}

		public string JGet() => Get();
}
	public partial class AssumeDDADownloadIsAllowedCallback : BooleanCallback {
		internal FCPServer server;

		public override bool Get() {
			return server.assumeDownloadDDAIsAllowed;
		}

		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
			server.assumeDownloadDDAIsAllowed = val;
		}
		public bool JGet() => Get();
}

	public partial class AssumeDDAUploadIsAllowedCallback : BooleanCallback {
		internal FCPServer server;

		public override bool Get() {
			return server.assumeUploadDDAIsAllowed;
		}

		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
			server.assumeUploadDDAIsAllowed = val;
		}
		public bool JGet() => Get();
}

	public partial class NeverDropAMessageCallback : BooleanCallback {
		internal FCPServer server;

		public override bool Get() {
			return server.neverDropAMessage;
		}

		public override void Set(bool val) {
			if (Get().JEquals(val))
				return;
			server.neverDropAMessage = val;
		}
		public bool JGet() => Get();
}

	public partial class MaxMessageQueueLengthCallback : IntCallback {
		internal FCPServer server;

		public override int Get() {
			return server.maxMessageQueueLength;
		}

		public override void Set(int val) {
			if(Get().JEquals(val))
				return;
			server.maxMessageQueueLength = val;
		}
		public int JGet() => Get();
}


	public static FCPServer MaybeCreate(Freenet.Node.Node node, NodeClientCore core, Freenet.Config.Config config, PersistentRequestRoot root) {
		SubConfig fcpConfig = config.CreateSubConfig("fcp");
		short sortOrder = 0;
		fcpConfig.Register("enabled", true, sortOrder++, true, false, "FcpServer.isEnabled", "FcpServer.isEnabledLong", new FCPEnabledCallback(core));
		fcpConfig.Register("ssl", false, sortOrder++, true, true, "FcpServer.ssl", "FcpServer.sslLong", new FCPSSLCallback());
		fcpConfig.Register("port", FCPServer.DEFAULT_FCP_PORT /* anagram of 1984, and 1000 up from old number */, 2, true, true, "FcpServer.portNumber", "FcpServer.portNumberLong", new FCPPortNumberCallback(core), false);
		fcpConfig.Register("bindTo", NetworkInterface.DEFAULT_BIND_TO, sortOrder++, true, true, "FcpServer.bindTo", "FcpServer.bindToLong", new FCPBindtoCallback(core));
		fcpConfig.Register("allowedHosts", NetworkInterface.DEFAULT_BIND_TO, sortOrder++, true, true, "FcpServer.allowedHosts", "FcpServer.allowedHostsLong", new FCPAllowedHostsCallback(core));
		fcpConfig.Register("allowedHostsFullAccess", NetworkInterface.DEFAULT_BIND_TO, sortOrder++, true, true, "FcpServer.allowedHostsFullAccess", "FcpServer.allowedHostsFullAccessLong", new FCPAllowedHostsFullAccessCallback(core));

		AssumeDDADownloadIsAllowedCallback cb4;
		AssumeDDAUploadIsAllowedCallback cb5;
		NeverDropAMessageCallback cb6;
		MaxMessageQueueLengthCallback cb7;
		fcpConfig.Register("assumeDownloadDDAIsAllowed", false, sortOrder++, true, false, "FcpServer.assumeDownloadDDAIsAllowed", "FcpServer.assumeDownloadDDAIsAllowedLong", cb4 = new AssumeDDADownloadIsAllowedCallback());
		fcpConfig.Register("assumeUploadDDAIsAllowed", false, sortOrder++, true, false, "FcpServer.assumeUploadDDAIsAllowed", "FcpServer.assumeUploadDDAIsAllowedLong", cb5 = new AssumeDDAUploadIsAllowedCallback());
		fcpConfig.Register("maxMessageQueueLength", 1024, sortOrder++, true, false, "FcpServer.maxMessageQueueLength", "FcpServer.maxMessageQueueLengthLong", cb7 = new MaxMessageQueueLengthCallback(), false);
		fcpConfig.Register("neverDropAMessage", false, sortOrder++, true, false, "FcpServer.neverDropAMessage", "FcpServer.neverDropAMessageLong", cb6 = new NeverDropAMessageCallback());

		if(SSL.Available()) {
			ssl = fcpConfig.GetBoolean("ssl");
		}

		FCPServer fcp = new FCPServer(fcpConfig.GetString("bindTo"), fcpConfig.GetString("allowedHosts"), fcpConfig.GetString("allowedHostsFullAccess"), fcpConfig.GetInt("port"), node, core, fcpConfig.GetBoolean("enabled"), fcpConfig.GetBoolean("assumeDownloadDDAIsAllowed"), fcpConfig.GetBoolean("assumeUploadDDAIsAllowed"), fcpConfig.GetBoolean("neverDropAMessage"), fcpConfig.GetInt("maxMessageQueueLength"), root);

		if(fcp != null) {
			cb4.server = fcp;
			cb5.server = fcp;
			cb6.server = fcp;
			cb7.server = fcp;
		}

		fcpConfig.FinishedInitialization();
		return fcp;
	}

	public virtual bool NeverDropAMessage() {
		return neverDropAMessage;
	}

	public virtual int MaxMessageQueueLength() {
		return maxMessageQueueLength;
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("FcpServer."+key);
	}

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("FcpServer."+key, pattern, value);
	}

    /**
     * <p>Creates and registers a {@link FCPPluginConnectionImpl} object for a FCP connection which
     * is attached by network.<br/>
     * In other words, the actual client application is NOT a plugin running within the node, it
     * only connected to the node via network.</p>
     * 
     * <p>The object is registered at the backend {@link FCPPluginConnectionTracker} and thus can be
     * queried from this server by ID via the frontend {@link #getPluginConnectionByID(UUID)} as
     * long as something else keeps a strong reference to it.<br/>
     * Once it becomes weakly reachable, it will be garbage-collected from the backend
     * {@link FCPPluginConnectionTracker} and {@link #getPluginConnectionByID(UUID)} will not
     * return it anymore.
     * <br>In other words, you don't have to take care of registering or unregistering connections.
     * You only have to take care of keeping a strong reference to them while they are in use.</p>
     * 
     * <p>ATTENTION: Only for internal use by the frontend function
     * {@link FCPConnectionHandler#getFCPPluginConnection(String)}.</p>
     * 
     * @see FCPPluginConnectionImpl
     *     The class JavaDoc of FCPPluginConnectionImpl explains the code path for both
     *     networked and non-networked FCP.
     */
    internal virtual FCPPluginConnectionImpl CreateFCPPluginConnectionForNetworkedFCP(string serverPluginName,
        FCPConnectionHandler messageHandler)
            {
        
        FCPPluginConnectionImpl connection = FCPPluginConnectionImpl.ConstructForNetworkedFCP(
            pluginConnectionTracker, node.GetExecutor(), node.GetPluginManager(),
            serverPluginName, messageHandler);
        // The constructor function already did this for us
        /* pluginConnectionTracker.registerConnection(connection); */
        return connection;
    }

    /**
     * <p>Creates and registers a {@link FCPPluginConnection} object for FCP connections between
     * plugins running within the same node.<br/>
     * In other words, the actual client application is NOT connected to the node by network, it is
     * a plugin running within the node just like the server.</p>
     * 
     * <p>The object is registered at the backend {@link FCPPluginConnectionTracker} and thus can be
     * queried from this server by ID via the frontend {@link #getPluginConnectionByID(UUID)} as
     * long as something else keeps a strong reference to it.<br>
     * Once it becomes weakly reachable, it will be garbage-collected from the backend
     * {@link FCPPluginConnectionTracker} and {@link #getPluginConnectionByID(UUID)} will not
     * return it anymore.
     * <br>In other words, you don't have to take care of registering or unregistering connections.
     * You only have to take care of keeping a strong reference to them while they are in use.</p>
     * 
     * <p>ATTENTION: Only for internal use by the frontend function
     * {@link PluginRespirator#connectToOtherPlugin(String,
     * FredPluginFCPMessageHandler.ClientSideFCPMessageHandler)}. Plugins must use that instead.</p>
     * 
     * ATTENTION: Since this function is only to be used by the aforementioned connectToPlugin()
     * which in turn is only to be used by clients, the returned connection will have a default send
     * direction of {@link SendDirection#ToServer}.
     * 
     * @see FCPPluginConnectionImpl
     *     The class JavaDoc of FCPPluginConnectionImpl explains the code path for both networked
     *     and non-networked FCP.
     */
    public virtual IFCPPluginConnection CreateFCPPluginConnectionForIntraNodeFCP(
            string serverPluginName, IClientSideFCPMessageHandler messageHandler)
                {
        
        FCPPluginConnectionImpl connection = FCPPluginConnectionImpl.ConstructForIntraNodeFCP(
            pluginConnectionTracker, node.GetExecutor(), node.GetPluginManager(),
            serverPluginName, messageHandler);
        // The constructor function already did this for us
        /* pluginConnectionTracker.registerConnection(connection); */
        return connection.GetDefaultSendDirectionAdapter(SendDirection.ToServer);
    }

    /**
     * <p><b>The documentation of {@link FCPPluginConnectionTracker#getConnection(UUID)} applies to
     * this function.</b></p>
     * 
     * ATTENTION: Only for internal use by the frontend function
     * {@link PluginRespirator#getPluginConnectionByID(UUID)}. Plugins must use that instead.<br>
     * <br>
     * 
     * ATTENTION: Since this function is only to be used by the aforementioned
     * getPluginConnectionByID() which in turn is only to be used by servers, the returned
     * connection will have a default send direction of {@link SendDirection#ToClient}.
     * 
     * @see FCPPluginConnectionTracker
     *     The JavaDoc of FCPPluginConnectionTracker explains the general purpose of this mechanism.
     */
    public virtual IFCPPluginConnection GetPluginConnectionByID(UUID connectionID) {
        return pluginConnectionTracker.GetConnection(connectionID)
                                      .GetDefaultSendDirectionAdapter(SendDirection.ToClient);
    }

	public virtual PersistentRequestClient RegisterRebootClient(string name, NodeClientCore core, FCPConnectionHandler handler) {
		PersistentRequestClient oldClient;
		lock (this) {
			oldClient = rebootClientsByName.JGet(name);
			if(oldClient == null) {
				// Create new client
				PersistentRequestClient client = new PersistentRequestClient(name, handler, false, null, Persistence.REBOOT, null);
				rebootClientsByName.JPut(name, client);
				return client;
			} else {
				FCPConnectionHandler oldConn = oldClient.GetConnection();
				// Have existing client
				if(oldConn == null) {
					// Easy
					oldClient.SetConnection(handler);
					return oldClient;
				} else {
					// Kill old connection
					oldConn.SetKilledDupe();
					oldConn.Send(new CloseConnectionDuplicateClientNameMessage());
					oldConn.Close();
					oldClient.SetConnection(handler);
					return oldClient;
				}
			}
		}
	}

	public virtual PersistentRequestClient RegisterForeverClient(string name, NodeClientCore core, FCPConnectionHandler handler) {
		return persistentRoot.RegisterForeverClient(name, handler);
	}

    public virtual PersistentRequestClient GetForeverClient(string name, NodeClientCore core, FCPConnectionHandler handler) {
        return persistentRoot.GetForeverClient(name, handler);
    }

	public virtual void UnregisterClient(PersistentRequestClient client) {
		if(client.persistence == Persistence.REBOOT) {
		lock (this) {
			string name = client.name;
			rebootClientsByName.JRemove(name);
		}
		} else {
			persistentRoot.MaybeUnregisterClient(client);
		}
	}

	public virtual RequestStatus[] GetGlobalRequests() {
		if(core.KilledDatabase()) throw new PersistenceDisabledException();
		IList<RequestStatus> v = new List<RequestStatus>();
		globalRebootClient.AddPersistentRequestStatus(v);
		if(globalForeverClient != null)
			globalForeverClient.AddPersistentRequestStatus(v);
		return v.JToArray<RequestStatus>();
	}

	public virtual bool RemoveGlobalRequestBlocking(string identifier) {
		if(!globalRebootClient.RemoveByIdentifier(identifier, true, this, core.GetClientContext())) {
			CountDownLatch done = new CountDownLatch(1);
			AtomicBoolean success = new AtomicBoolean();
			core.GetClientContext().jobRunner.Queue(new PersistentJob_Anon1(this, done, identifier, success), NativeThread.HIGH_PRIORITY);
			while (done.GetCount() > 0) {
				try {
					done.Await();
				} catch (ThreadInterruptedException e) {
					// Ignore
				}
			}
			return success.Get();
		} else return true;
	}

	public virtual bool RemoveAllGlobalRequestsBlocking() {
		globalRebootClient.RemoveAll(core.GetClientContext());
		CountDownLatch done = new CountDownLatch(1);
		AtomicBoolean success = new AtomicBoolean();
		core.GetClientContext().jobRunner.Queue(new PersistentJob_Anon2(this, done, success), NativeThread.HIGH_PRIORITY);
		while (done.GetCount() > 0) {
			try {
				done.Await();
			} catch (ThreadInterruptedException e) {
				// Ignore
			}
		}
		return success.Get();
	}

	public virtual void MakePersistentGlobalRequestBlocking(FreenetURI fetchURI, bool filterData,
	        string expectedMimeType, string persistenceTypeString, string returnTypeString,
	        bool realTimeFlag, FileInfo downloadsDir) {
		

		OutputWrapper ow = new OutputWrapper(this);
		core.GetClientContext().jobRunner.Queue(new PersistentJob_Anon3(this, downloadsDir, expectedMimeType, fetchURI, filterData, ow, persistenceTypeString, realTimeFlag, returnTypeString), NativeThread.HIGH_PRIORITY);

		lock (ow) {
			while(true) {
				if(!ow.done) {
					try {
						Monitor.Wait(ow);
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
					continue;
				}
				if(ow.ioe != null) throw ow.ioe;
				if(ow.ne != null) throw ow.ne;
				return;
			}
		}
	}

	public virtual bool ModifyGlobalRequestBlocking(string identifier, string newToken, short newPriority) {
		ClientRequest req = this.globalRebootClient.GetRequest(identifier);
		if(req != null) {
			req.ModifyRequest(newToken, newPriority, this);
			return true;
		} else {
			
			OutputWrapper_5 ow = new OutputWrapper_5(this);
			core.GetClientContext().jobRunner.Queue(new PersistentJob(context => {
					bool success = false;
					try {
						ClientRequest req = globalForeverClient.GetRequest(identifier);
						if(req != null)
							req.ModifyRequest(newToken, newPriority, this);
						success = true;
					} finally {
						lock (ow) {
							ow.success = success;
							ow.done = true;
							Monitor.PulseAll(ow);
						}
					}
					return true;
				}, "FCP modifyGlobalRequestBlocking"), NativeThread.HIGH_PRIORITY);

			lock (ow) {
				while(true) {
					if(!ow.done) {
						try {
							Monitor.Wait(ow);
						} catch (ThreadInterruptedException e) {
							// Ignore
						}
						continue;
					}
					return ow.success;
				}
			}
		}
	}

	public virtual void MakePersistentGlobalRequest(FreenetURI fetchURI, bool filterData, string expectedMimeType, string persistenceTypeString, string returnTypeString, bool realTimeFlag) {
		MakePersistentGlobalRequest(fetchURI, filterData, expectedMimeType, persistenceTypeString, returnTypeString, realTimeFlag, core.GetDownloadsDir());
	}
	
	/**
	 * Create a persistent globally-queued request for a file.
	 * @param fetchURI The file to fetch.
	 * @param persistenceTypeString The persistence type.
	 * @param returnTypeString The return type.
	 * @param downloadsDir Target directory if downloading to disk. Must be valid!
	 * @throws NotAllowedException
	 * @throws IOException
	 */
	public virtual void MakePersistentGlobalRequest(FreenetURI fetchURI, bool filterData, string expectedMimeType, string persistenceTypeString, string returnTypeString, bool realTimeFlag, FileInfo downloadsDir) {
		bool persistence = persistenceTypeString.JEqualsIgnoreCase("reboot");
		ReturnType returnType = ReturnType.ValueOf(returnTypeString.JToUpperCase());
		FileInfo returnFilename = null;
		if(returnType == ReturnType.DISK) {
			returnFilename = MakeReturnFilename(fetchURI, expectedMimeType, downloadsDir);
		}
//		public ClientGet(PersistentRequestClient globalClient, FreenetURI uri, boolean dsOnly, boolean ignoreDS,
//				int maxSplitfileRetries, int maxNonSplitfileRetries, long maxOutputLength,
//				short returnType, boolean persistRebootOnly, String identifier, int verbosity, short prioClass,
//				File returnFilename, File returnTempFilename) throws IdentifierCollisionException {

		try {
			InnerMakePersistentGlobalRequest(fetchURI, filterData, persistence, returnType, "FProxy:"+fetchURI.GetPreferredFilename(), returnFilename, realTimeFlag);
			return;
		} catch (IdentifierCollisionException ee) {
			try {
				InnerMakePersistentGlobalRequest(fetchURI, filterData, persistence, returnType, "FProxy:"+fetchURI.GetDocName(), returnFilename, realTimeFlag);
				return;
			} catch (IdentifierCollisionException e) {
				try {
					InnerMakePersistentGlobalRequest(fetchURI, filterData, persistence, returnType, "FProxy:"+fetchURI.ToString(false, false), returnFilename, realTimeFlag);
					return;
				} catch (IdentifierCollisionException e1) {
					// FIXME maybe use DateFormat
					try {
						InnerMakePersistentGlobalRequest(fetchURI, filterData, persistence, returnType, "FProxy ("+Java.CurrentTimeMillis()+ ')', returnFilename, realTimeFlag);
						return;
					} catch (IdentifierCollisionException e2) {
						while(true) {
							byte[] buf = new byte[8];
							try {
								core.GetRandom().NextBytes(buf);
								string id = "FProxy:"+Base64.Encode(buf);
								InnerMakePersistentGlobalRequest(fetchURI, filterData, persistence, returnType, id, returnFilename, realTimeFlag);
								return;
							} catch (IdentifierCollisionException e3) {}
						}
					}
				}
			}
		}
	}

	private FileInfo MakeReturnFilename(FreenetURI uri, string expectedMimeType, FileInfo downloadsDir) {
		string ext;
		if((expectedMimeType != null) && !expectedMimeType.JIsEmpty() &&
				!expectedMimeType.JEquals(DefaultMIMETypes.DEFAULT_MIME_TYPE)) {
			ext = DefaultMIMETypes.GetExtension(expectedMimeType);
		} else ext = null;
		string extAdd = (ext == null ? "" : '.' + ext);
		string preferred = uri.GetPreferredFilename();
		string preferredWithExt = preferred;
		if(!(ext != null && preferredWithExt.JEndsWith(ext)))
			preferredWithExt += extAdd;
		FileInfo f = JavaIO.NewFile(downloadsDir, preferredWithExt);
		int x = 0;
		StringBuilder sb = new StringBuilder();
		for(;f.JExists();sb.JSetLength(0)) {
			sb.Append(preferred);
			sb.Append('-');
			sb.Append(x);
			sb.Append(extAdd);
			f = JavaIO.NewFile(downloadsDir, sb.ToString());
			x++;
		}
		return f;
	}

	private void InnerMakePersistentGlobalRequest(FreenetURI fetchURI, bool filterData, bool persistRebootOnly, ReturnType returnType, string id, FileInfo returnFilename,
			bool realTimeFlag) {
	    FetchContext defaultFetchContext = core.GetClientContext().GetDefaultPersistentFetchContext();
		ClientGet cg =
			new ClientGet(persistRebootOnly ? globalRebootClient : globalForeverClient, fetchURI, defaultFetchContext.localRequestOnly,
					defaultFetchContext.ignoreStore, filterData, QUEUE_MAX_RETRIES,
					QUEUE_MAX_RETRIES, QUEUE_MAX_DATA_SIZE, returnType, persistRebootOnly, id,
					int.MaxValue, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, returnFilename, null, false, realTimeFlag, false, core);
		cg.Register(false);
		cg.Start(core.GetClientContext());
	}

	/**
	 * Returns the global FCP client.
	 *
	 * @return The global FCP client
	 */
	public virtual PersistentRequestClient GetGlobalForeverClient() {
		return globalForeverClient;
	}

	public virtual ClientRequest GetGlobalRequest(string identifier) {
		ClientRequest req = globalRebootClient.GetRequest(identifier);
		if(req == null)
			req = globalForeverClient.GetRequest(identifier);
		return req;
	}

	protected internal virtual bool IsDownloadDDAAlwaysAllowed() {
		return assumeDownloadDDAIsAllowed;
	}

	protected internal virtual bool IsUploadDDAAlwaysAllowed() {
		return assumeUploadDDAIsAllowed;
	}

	public virtual void SetCompletionCallback(IRequestCompletionCallback cb) {
		if(globalForeverClient != null)
			globalForeverClient.AddRequestCompletionCallback(cb);
		globalRebootClient.AddRequestCompletionCallback(cb);
	}

	/** Start a request on the global queue. Return after it has started, 
	 * e.g. it will show up on the queue page, it will persist after 
	 * restart etc. Actually it won't persist until the next commit, but 
	 * it's close...
	 * @param req The request (insert etc) to start.
	 * @param container The database handle. This method must be called on a DBJob.
	 * @param context The client layer context object.
	 * @throws IdentifierCollisionException If there is already a request with that identifier.
	 * @throws DatabaseDisabledException If the database is disabled/broken/turned off, 
	 * if we are shutting down, if we are waiting for the user to give us the decryption 
	 * password etc.
	 */
	public virtual void StartBlocking(ClientRequest req, ClientContext context) {
		if(req.persistence == Persistence.REBOOT) {
			req.Start(core.GetClientContext());
		} else {
			
			OutputWrapper_4 ow = new OutputWrapper_4(this);
			core.GetClientContext().jobRunner.Queue(new PersistentJob(context => {
					// Don't activate, it may not be stored yet.
					try {
						req.Register(false);
						req.Start(context);
					} catch (IdentifierCollisionException e) {
						ow.collided = e;
					} finally {
						lock (ow) {
							ow.done = true;
							Monitor.PulseAll(ow);
						}
					}
					return true;
				}, "FCP startBlocking"), NativeThread.HIGH_PRIORITY);

			lock (ow) {
				while(true) {
					if(!ow.done) {
						try {
							Monitor.Wait(ow);
						} catch (ThreadInterruptedException e) {
							// Ignore
						}
					} else {
						if(ow.collided != null)
							throw ow.collided;
						return;
					}
				}
			}
		}
	}

	public virtual bool RestartBlocking(string identifier, bool disableFilterData) {
		ClientRequest req = globalRebootClient.GetRequest(identifier);
		if(req != null) {
			req.Restart(core.GetClientContext(), disableFilterData);
			return true;
		} else {
			
			OutputWrapper_3 ow = new OutputWrapper_3(this);
            if(logMINOR) Logger.Minor(this, "Queueing restart of "+identifier);
			core.GetClientContext().jobRunner.Queue(new PersistentJob_Anon4(this, disableFilterData, identifier, ow), NativeThread.HIGH_PRIORITY);

			lock (ow) {
				while(true) {
					if(ow.done) return ow.success;
					try {
						Monitor.Wait(ow);
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
			}
		}
	}



	public virtual FetchResult GetCompletedRequestBlocking(FreenetURI key) {
		ClientGet get = globalRebootClient.GetCompletedRequest(key);
		if(get != null) {
			// FIXME race condition with free() - arrange refcounting for the data to prevent this
			return new FetchResult(new ClientMetadata(get.GetMIMEType()), new NoFreeBucket(get.GetBucket()));
		}

		FetchResult result = globalForeverClient.GetRequestStatusCache().GetShadowBucket(key, false);
		if(result != null) {
			return result;
		}

		

		OutputWrapper_2 ow = new OutputWrapper_2(this);

		core.GetClientContext().jobRunner.Queue(new PersistentJob(context => {
				FetchResult result = null;
				try {
					result = Lookup(key, false, context, false, null);
				} finally {
					lock (ow) {
						ow.result = result;
						ow.done = true;
						Monitor.PulseAll(ow);
					}
				}
				return false;
			}, "FCP getCompletedRequestBlocking"), NativeThread.HIGH_PRIORITY);

		lock (ow) {
			while(true) {
				if(ow.done) {
					return ow.result;
				} else {
					try {
						Monitor.Wait(ow);
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
			}
		}
	}

	public virtual CacheFetchResult LookupInstant(FreenetURI key, bool noFilter, bool mustCopy, IBucket preferred) {
		ClientGet get = globalRebootClient.GetCompletedRequest(key);

		IBucket origData = null;
		string mime = null;
		bool filtered = false;

		if(get != null && ((!noFilter) || (!(filtered = get.FilterData())))) {
			origData = new NoFreeBucket(get.GetBucket());
			mime = get.GetMIMEType();
		}

		if(origData == null && globalForeverClient != null) {
			CacheFetchResult result = globalForeverClient.GetRequestStatusCache().GetShadowBucket(key, noFilter);
			if(result != null) {
				mime = result.GetMimeType();
				origData = result.AsBucket();
				filtered = result.alreadyFiltered;
			}
		}

		if(origData == null) return null;

		if(!mustCopy)
			return new CacheFetchResult(new ClientMetadata(mime), origData, filtered);

		IBucket newData = null;
		try {
			if(preferred != null) newData = preferred;
			else newData = core.GetTempBucketFactory().MakeBucket(origData.Size());
			BucketTools.Copy(origData, newData);
			if(origData.Size() != newData.Size()) {
				Logger.Normal(this, "Maybe it disappeared under us?");
				newData.Free();
				newData = null;
				return null;
			}
			return new CacheFetchResult(new ClientMetadata(mime), newData, filtered);
		} catch (IOException e) {
			// Maybe it was freed?
			Logger.Normal(this, "Unable to copy data: "+e, e);
			return null;
		}

	}

	public virtual CacheFetchResult Lookup(FreenetURI key, bool noFilter, ClientContext context,
			bool mustCopy, IBucket preferred) {
		if(globalForeverClient == null) return null;
		ClientGet get = globalForeverClient.GetCompletedRequest(key);
		if(get != null) {
			bool filtered = get.FilterData();
			IBucket origData = get.GetBucket();
			IBucket newData = null;
			if(!mustCopy)
				newData = origData.CreateShadow();
			if(newData == null) {
				try {
					if(preferred != null)
						newData = preferred;
					else
						newData = core.GetTempBucketFactory().MakeBucket(origData.Size());
					BucketTools.Copy(origData, newData);
				} catch (IOException e) {
					Logger.Error(this, "Unable to copy data: "+e, e);
					return null;
				}
			}
			return new CacheFetchResult(new ClientMetadata(get.GetMIMEType()), newData, filtered);
		}
		return null;
	}

	public virtual NodeClientCore GetCore() {
		return core;
	}

	public virtual Freenet.Node.Node GetNode() {
		return node;
	}

	public virtual bool IsEnabled() {
		return enabled;
	}

	public virtual PersistentRequestClient GetGlobalRebootClient() {
		return globalRebootClient;
	}


	public partial class OutputWrapper_2 {
	internal FCPServer outer;
	internal OutputWrapper_2(FCPServer outer) { this.outer = outer; }

			internal FetchResult result;
			internal bool done;
		}

	public partial class OutputWrapper_3 {
	internal FCPServer outer;
	internal OutputWrapper_3(FCPServer outer) { this.outer = outer; }

				internal bool done;
				internal bool success;
			}

	public partial class OutputWrapper_4 {
	internal FCPServer outer;
	internal OutputWrapper_4(FCPServer outer) { this.outer = outer; }

				internal bool done;
				internal IdentifierCollisionException collided;
			}

	public partial class OutputWrapper_5 {
	internal FCPServer outer;
	internal OutputWrapper_5(FCPServer outer) { this.outer = outer; }

				internal bool success;
				internal bool done;
			}

	public partial class OutputWrapper {
	internal FCPServer outer;
	internal OutputWrapper(FCPServer outer) { this.outer = outer; }

			internal NotAllowedException ne;
			internal IOException ioe;
			internal bool done;
		}

	public partial class PersistentJob_Anon1 : IPersistentJob {
	internal FCPServer outer;

		internal CountDownLatch done;
		internal string identifier;
		internal AtomicBoolean success;
		internal PersistentJob_Anon1(FCPServer outer, CountDownLatch done, string identifier, AtomicBoolean success) { this.outer = outer; this.done = done; this.identifier = identifier; this.success = success; }


				public override string ToString() {
					return "FCP removeGlobalRequestBlocking";
				}

				public virtual bool Run(ClientContext context) {
					bool succeeded = false;
					try {
						succeeded = outer.globalForeverClient.RemoveByIdentifier(identifier, true, outer, outer.core.GetClientContext());
					} catch (Exception t) {
						Logger.Error(this, "Caught removing identifier "+identifier+": "+t, t);
					} finally {
						success.JSet(succeeded);
						done.CountDown();
					}
					return true;
				}

			
	}

	public partial class PersistentJob_Anon2 : IPersistentJob {
	internal FCPServer outer;

		internal CountDownLatch done;
		internal AtomicBoolean success;
		internal PersistentJob_Anon2(FCPServer outer, CountDownLatch done, AtomicBoolean success) { this.outer = outer; this.done = done; this.success = success; }


			public override string ToString() {
				return "FCP removeAllGlobalRequestsBlocking";
			}

			public virtual bool Run(ClientContext context) {
				bool succeeded = false;
				try {
					outer.globalForeverClient.RemoveAll(outer.core.GetClientContext());
					succeeded = true;
				} catch (Exception t) {
					Logger.Error(this, "Caught while processing panic: "+t, t);
					Console.Error.WriteLine("PANIC INCOMPLETE: CAUGHT "+t);
					t.PrintStackTrace();
					Console.Error.WriteLine("Your requests have not been deleted!");
				} finally {
					success.JSet(succeeded);
					done.CountDown();
				}
				return true;
			}

		
	}

	public partial class PersistentJob_Anon3 : IPersistentJob {
	internal FCPServer outer;

		internal FileInfo downloadsDir;
		internal string expectedMimeType;
		internal FreenetURI fetchURI;
		internal bool filterData;
		internal OutputWrapper ow;
		internal string persistenceTypeString;
		internal bool realTimeFlag;
		internal string returnTypeString;
		internal PersistentJob_Anon3(FCPServer outer, FileInfo downloadsDir, string expectedMimeType, FreenetURI fetchURI, bool filterData, OutputWrapper ow, string persistenceTypeString, bool realTimeFlag, string returnTypeString) { this.outer = outer; this.downloadsDir = downloadsDir; this.expectedMimeType = expectedMimeType; this.fetchURI = fetchURI; this.filterData = filterData; this.ow = ow; this.persistenceTypeString = persistenceTypeString; this.realTimeFlag = realTimeFlag; this.returnTypeString = returnTypeString; }


			public override string ToString() {
				return "FCP makePersistentGlobalRequestBlocking";
			}

			public virtual bool Run(ClientContext context) {
				NotAllowedException ne = null;
				IOException ioe = null;
				try {
					outer.MakePersistentGlobalRequest(fetchURI, filterData, expectedMimeType,
					        persistenceTypeString, returnTypeString, realTimeFlag, 
					        downloadsDir);
					return true;
				} catch (NotAllowedException e) {
					ne = e;
					return false;
				} catch (IOException e) {
					ioe = e;
					return false;
				} catch (Exception t) {
					// Unexpected and severe, might even be OOM, just log it.
					Logger.Error(this, "Failed to make persistent request: "+t, t);
					return false;
				} finally {
					lock (ow) {
						ow.ne = ne;
						ow.ioe = ioe;
						ow.done = true;
						Monitor.PulseAll(ow);
					}
				}
			}

		
	}

	public partial class PersistentJob_Anon4 : IPersistentJob {
	internal FCPServer outer;

		internal bool disableFilterData;
		internal string identifier;
		internal OutputWrapper_3 ow;
		internal PersistentJob_Anon4(FCPServer outer, bool disableFilterData, string identifier, OutputWrapper_3 ow) { this.outer = outer; this.disableFilterData = disableFilterData; this.identifier = identifier; this.ow = ow; }


				public override string ToString() {
					return "FCP restartBlocking";
				}

				public virtual bool Run(ClientContext context) {
					bool success = false;
					try {
						ClientRequest req = outer.globalForeverClient.GetRequest(identifier);
	                    if(logMINOR) Logger.Minor(this, "Restarting "+req+" for "+identifier);
						if(req != null) {
							req.Restart(context, disableFilterData);
							success = true;
						}
					} catch (PersistenceDisabledException e) {
						success = false;
					} finally {
						lock (ow) {
							ow.success = success;
							ow.done = true;
							Monitor.PulseAll(ow);
						}
					}
					return true;
				}

			
	}
}
