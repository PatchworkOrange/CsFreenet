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
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

public partial class FCPConnectionHandler : ICloseable {
	public partial class DirectoryAccess {
		internal bool canWrite;
		internal bool canRead;
		
		public DirectoryAccess(bool canRead, bool canWrite) {
			this.canRead = canRead;
			this.canWrite = canWrite;
		}
	}
	
	public partial class DDACheckJob {
		internal FileInfo directory, readFilename, writeFilename;
		internal string readContent, writeContent;
		
		/**
		 * null if not requested.
		 */
		internal DDACheckJob(JavaRandom r, FileInfo directory, FileInfo readFilename, FileInfo writeFilename) {
			this.directory = directory;
			this.readFilename = readFilename;
			this.writeFilename = writeFilename;
			
			byte[] random = new byte[128];
			
			r.NextBytes(random);
			this.readContent = HexUtil.BytesToHex(random);

			r.NextBytes(random);
			this.writeContent = HexUtil.BytesToHex(random);
		}
	}

	/**
	 * @deprecated Use {@link #getServer()} instead of accessing this directly.
	 */
	/* it’s not actually the field that is deprecated but accessing it directly is. */
	internal FCPServer server;

	/**
	 * @deprecated Use {@link #getSocket()} instead of accessing this directly.
	 */
	/* it’s not actually the field that is deprecated but accessing it directly is. */
	internal System.Net.Sockets.Socket sock;
	internal FCPConnectionInputHandler inputHandler;
	IDictionary<string, SubscribeUSK> uskSubscriptions;

	/**
	 * @deprecated Use {@link #getOutputHandler()} instead of accessing this directly.
	 */
	/* it’s not actually the field that is deprecated but accessing it directly is. */
	public readonly FCPConnectionOutputHandler outputHandler;
	private bool isClosed;
	private bool inputClosed;
	private bool outputClosed;
	private string clientName;
	private PersistentRequestClient rebootClient;
	private PersistentRequestClient foreverClient;
	internal IBucketFactory bf;
	IDictionary<string, ClientRequest> requestsByIdentifier;

    /**
     * {@link FCPPluginConnectionImpl} indexed by the server plugin name (see
     * {@link PluginManager#getPluginFCPServer(String)}.<br><br>
     * 
     * This also serves the same purpose as the client which is connected to this would normally
     * be responsible for if it was running as a plugin in the node (as specified by
     * {@link PluginRespirator#connectToOtherPlugin(String, ClientSideFCPMessageHandler)}):<br>
     * It keeps strong references to the {@link FCPPluginConnectionImpl} objects, and thereby marks
     * them as alive.<br>
     * This in turn causes the {@link FCPPluginConnectionImpl} objects to stay available in the
     * {@link FCPPluginConnectionTracker}, which allows server plugins to query them by their ID.
     */
    private readonly JavaTreeMap<string, FCPPluginConnectionImpl> pluginConnectionsByServerName
        = new JavaTreeMap<string, FCPPluginConnectionImpl>();

    /**
     * Lock for {@link #pluginConnectionsByServerName}.
     * 
     * A {@link ReadWriteLock} because the usage pattern is mostly reads, very few writes -
     * {@link ReadWriteLock} can do that faster than a regular Lock.
     * (A {@link ReentrantReadWriteLock} because thats the only implementation of
     * {@link ReadWriteLock}.)
     */
    private readonly IReadWriteLock pluginConnectionsByServerName_Lock
        = new ReentrantReadWriteLock();

    /**
     * 16 random bytes hex-encoded as String. Unique for each instance of this class.
     * 
     * @deprecated Use {@link #connectionIdentifierUUID} instead.
     */
    public readonly string connectionIdentifier;
	
	/** Random UUID unique for each instance of this class */
	protected internal readonly UUID connectionIdentifierUUID;
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FCPConnectionHandler));
	private bool killedDupe;

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}
	// We are confident that the given client can access those
	private readonly IDictionary<string, DirectoryAccess> checkedDirectories = new JavaHashMap<string, DirectoryAccess>();
	// DDACheckJobs in flight
	private readonly IDictionary<FileInfo, DDACheckJob> inTestDirectories = new JavaHashMap<FileInfo, DDACheckJob>();
	public readonly IRequestClient connectionRequestClientBulk = new RequestClientBuilder().Build();
	public readonly IRequestClient connectionRequestClientRT = new RequestClientBuilder().RealTime().Build();

	public FCPConnectionHandler(System.Net.Sockets.Socket s, FCPServer server) {
		this.sock = s;
		this.server = server;
		isClosed = false;
		this.bf = server.GetCore().GetTempBucketFactory();
		requestsByIdentifier = new JavaHashMap<string, ClientRequest>();
		uskSubscriptions = new JavaHashMap<string, SubscribeUSK>();
		this.inputHandler = new FCPConnectionInputHandler(this);
		this.outputHandler = new FCPConnectionOutputHandler(this);
		
		byte[] identifier = new byte[16];
		server.GetNode().GetRandom().NextBytes(identifier);
		this.connectionIdentifier = HexUtil.BytesToHex(identifier);
		
        // The random 16-byte identifier was used before we added the UUID. Luckily, UUIDs are also
        // 16 byetes, so we can re-use the bytes.
        // TODO: When getting rid of the non-UUID connectionIdentifier, use UUID.randomUUID();
        this.connectionIdentifierUUID = UUID.NameUUIDFromBytes(identifier);
	}

    /**
     * Queues the message for sending at the {@link FCPConnectionOutputHandler}.<br>
     * <br>
     * 
     * ATTENTION: The function will return immediately before even trying to send the message, the
     * message will be sent asynchronously.<br>
     * As a consequence, this function not throwing does not give any guarantee whatsoever that the
     * message will ever be sent.
     */
    public virtual void Send(FCPMessage message) {
        outputHandler.Queue(message);
    }

	internal virtual void Start() {
		inputHandler.Start();
		outputHandler.Start();
	}

	public virtual void Close() {
		ClientRequest[] requests;
		if(rebootClient != null)
			rebootClient.OnLostConnection(this);
		if(foreverClient != null)
			foreverClient.OnLostConnection(this);
		bool dupe;
		SubscribeUSK[] uskSubscriptions2;
		lock (this) {
			if(isClosed) {
				// This is normal, both input and output handlers will call close().
				return;
			}
			isClosed = true;
			requests = new ClientRequest[requestsByIdentifier.Size()];
			requests = requestsByIdentifier.Values.ToArray();
			requestsByIdentifier.Clear();
			uskSubscriptions2 = uskSubscriptions.Values.JToArray<SubscribeUSK>();
			dupe = killedDupe;
		}
		foreach (ClientRequest req in requests)
			req.OnLostConnection(server.GetCore().GetClientContext());
		foreach (SubscribeUSK sub in uskSubscriptions2)
			sub.Unsubscribe();
		if(!dupe) {
		    try {
		        server.GetCore().GetClientContext().jobRunner.Queue(new PersistentJob(context => {
		                if((rebootClient != null) && !rebootClient.HasPersistentRequests())
		                    server.UnregisterClient(rebootClient);
		                if(foreverClient != null) {
		                    if(!foreverClient.HasPersistentRequests())
		                        server.UnregisterClient(foreverClient);
		                }
		                return false;
		            }), NativeThread.NORM_PRIORITY);
		    } catch (PersistenceDisabledException e) {
		        // Ignore
		    }
		}
		
		outputHandler.OnClosed();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetKilledDupe() {
		killedDupe = true;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsClosed() {
		return isClosed;
	}
	
	public virtual void ClosedInput() {
		try {
			sock.ShutdownInput();
		} catch (IOException e) {
			// Ignore
		}
		lock (this) {
			inputClosed = true;
			if(!outputClosed) return;
		}
		try {
			sock.Close();
		} catch (IOException e) {
			// Ignore
		}
	}
	
	public virtual void ClosedOutput() {
		try {
			sock.ShutdownOutput();
		} catch (IOException e) {
			// Ignore
		}
		lock (this) {
			outputClosed = true;
			if(!inputClosed) return;
		}
		try {
			sock.Close();
		} catch (IOException e) {
			// Ignore
		}
	}

	public virtual void SetClientName(string name) {
		this.clientName = name;
		rebootClient = server.RegisterRebootClient(name, server.GetCore(), this);
		rebootClient.QueuePendingMessagesOnConnectionRestartAsync(outputHandler, server.GetCore().GetClientContext());
		// Create foreverClient lazily. Everything that needs it (especially creating ClientGet's etc) runs on a database job.
		if(logMINOR)
			Logger.Minor(this, "Set client name: "+name);
		PersistentRequestClient client = server.GetForeverClient(name, server.GetCore(), this);
		if(client != null) {
		    lock (this) {
		        foreverClient = client;
		    }
            foreverClient.QueuePendingMessagesOnConnectionRestartAsync(outputHandler, server.GetCore().GetClientContext());
		}
	}
	
	protected internal virtual PersistentRequestClient CreateForeverClient(string name) {
		lock (this) {
			if(foreverClient != null) return foreverClient;
		}
		PersistentRequestClient client = server.RegisterForeverClient(name, server.GetCore(), this);
		lock (this) {
			foreverClient = client;
			Monitor.PulseAll(this);
		}
		client.QueuePendingMessagesOnConnectionRestartAsync(outputHandler, server.GetCore().GetClientContext());
		return foreverClient;
	}

	public virtual string GetClientName() {
		return clientName;
	}

	// FIXME next 3 methods are in need of refactoring!
	
	/**
	 * Start a ClientGet. If there is an identifier collision, queue an IdentifierCollisionMessage.
	 * Hence, we can run stuff on other threads if we need to, as long as we send the right messages.
	 */
	public virtual void StartClientGet(ClientGetMessage message) {
		string id = message.identifier;
		bool global = message.global;
		ClientGet cg = null;
		bool success;
		bool persistent = message.persistence != Persistence.CONNECTION;
		lock (this) {
			if(isClosed) return;
			// We need to track non-persistent requests anyway, so we may as well check
			if(persistent)
				success = true;
			else
				success = !requestsByIdentifier.ContainsKey(id);
			if(success) {
				try {
					
					if(!persistent) {
						cg = new ClientGet(this, message, server.GetCore());
						requestsByIdentifier.JPut(id, cg);
					} else if(message.persistence == Persistence.FOREVER) {
					    try {
					        server.GetCore().GetClientContext().jobRunner.Queue(new PersistentJob_Anon1(this, global, id, message), NativeThread.HIGH_PRIORITY-1);
					    } catch (PersistenceDisabledException e) {
					        outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.PERSISTENCE_DISABLED, false, "Persistence is disabled", id, global));
					        return;
					    }
						return; // Don't run the start() below
					} else {
						cg = new ClientGet(this, message, server.GetCore());
					}
				} catch (IdentifierCollisionException e) {
					success = false;
				} catch (MessageInvalidException e) {
					outputHandler.Queue(new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global));
					return;
				}
			}
		}
		if(message.persistence == Persistence.REBOOT)
			try {
				cg.Register(false);
			} catch (IdentifierCollisionException e) {
				success = false;
			}
		if(!success) {
			Logger.Normal(this, "Identifier collision on "+this);
			FCPMessage msg = new IdentifierCollisionMessage(id, message.global);
			outputHandler.Queue(msg);
			return;
		} else {
			cg.Start(server.GetCore().GetClientContext());
		}
	}

	public virtual void StartClientPut(ClientPutMessage message) {
		if(logMINOR)
			Logger.Minor(this, "Starting insert ID=\""+message.identifier+ '"');
		string id = message.identifier;
		bool global = message.global;
		ClientPut cp = null;
		bool persistent = message.persistence != Persistence.CONNECTION;
		FCPMessage failedMessage = null;
		lock (this) {
			bool success;
			if(isClosed) {
				if(logMINOR) Logger.Minor(this, "Connection is closed");
				return;
			}
			// We need to track non-persistent requests anyway, so we may as well check
			if(persistent)
				success = true;
			else
				success = !requestsByIdentifier.ContainsKey(id);
			if(success) {
				if(!persistent) {
					try {
						cp = new ClientPut(this, message, server);
						requestsByIdentifier.JPut(id, cp);
					} catch (IdentifierCollisionException e) {
						success = false;
					} catch (MessageInvalidException e) {
						outputHandler.Queue(new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global));
						return;
					} catch (MalformedURLException e) {
						failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, true, e.Message, id, message.global);
					} catch (IOException e) {
					    failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.IO_ERROR, true, e.Message, id, message.global);
                    }
				} else if(message.persistence == Persistence.FOREVER) {
				    try {
				        server.GetCore().GetClientContext().jobRunner.Queue(new PersistentJob_Anon2(this, global, id, message), NativeThread.HIGH_PRIORITY-1);
				    } catch (PersistenceDisabledException e) {
				        outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.PERSISTENCE_DISABLED, false, "Persistence is disabled", id, global));
				    }
					return; // Don't run the start() below
				} else {
					try {
						cp = new ClientPut(this, message, server);
					} catch (IdentifierCollisionException e) {
						success = false;
					} catch (MessageInvalidException e) {
						outputHandler.Queue(new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global));
						return;
					} catch (MalformedURLException e) {
						failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, true, null, id, message.global);
					} catch (IOException e) {
                        failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.IO_ERROR, true, null, id, message.global);
                    }
				}
			}
			if(!success) {
				Logger.Normal(this, "Identifier collision on "+this);
				failedMessage = new IdentifierCollisionMessage(id, message.global);
			}
		}
		if(message.persistence == Persistence.REBOOT && cp != null)
			try {
				cp.Register(false);
			} catch (IdentifierCollisionException e) {
				failedMessage = new IdentifierCollisionMessage(id, message.global);
			}
		if(failedMessage != null) {
			if(logMINOR) Logger.Minor(this, "Failed: "+failedMessage);
			outputHandler.Queue(failedMessage);
			if(cp != null)
			    cp.FreeData();
			else
			    message.FreeData();
			return;
		} else {
			Logger.Minor(this, "Starting "+cp);
			cp.Start(server.GetCore().GetClientContext());
		}
	}

	public virtual void StartClientPutDir(ClientPutDirMessage message, IDictionary<string, object> buckets, bool wasDiskPut) {
		if(logMINOR)
			Logger.Minor(this, "Start ClientPutDir");
		string id = message.identifier;
		bool global = message.global;
		ClientPutDir cp = null;
		FCPMessage failedMessage = null;
		bool persistent = message.persistence != Persistence.CONNECTION;
		// We need to track non-persistent requests anyway, so we may as well check
		bool success;
		lock (this) {
			if(isClosed) return;
			if(!persistent)
				success = true;
			else
				success = !requestsByIdentifier.ContainsKey(id);
		}
		if(success) {
			if(!persistent) {
				try {
					cp = new ClientPutDir(this, message, buckets, wasDiskPut, server);
					lock (this) {
						requestsByIdentifier.JPut(id, cp);
					}
				} catch (IdentifierCollisionException e) {
					success = false;
				} catch (MalformedURLException e) {
					failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, true, null, id, message.global);
				} catch (TooManyFilesInsertException e) {
					failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.TOO_MANY_FILES_IN_INSERT, true, null, id, message.global);
				}
				// FIXME register non-persistent requests in the constructors also, we already register persistent ones...
			} else if(message.persistence == Persistence.FOREVER) {
			    try {
			        server.GetCore().GetClientContext().jobRunner.Queue(new PersistentJob_Anon3(this, buckets, global, id, message, wasDiskPut), NativeThread.HIGH_PRIORITY-1);
			    } catch (PersistenceDisabledException e) {
			        outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.PERSISTENCE_DISABLED, false, "Persistence is disabled", id, global));
			    }
				return; // Don't run the start() below
				
			} else {
				try {
					cp = new ClientPutDir(this, message, buckets, wasDiskPut, server);
				} catch (IdentifierCollisionException e) {
					success = false;
				} catch (MalformedURLException e) {
					failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, true, null, id, message.global);
				} catch (TooManyFilesInsertException e) {
					failedMessage = new ProtocolErrorMessage(ProtocolErrorMessage.TOO_MANY_FILES_IN_INSERT, true, null, id, message.global);
				}
			}
			if(!success) {
				Logger.Normal(this, "Identifier collision on "+this);
				failedMessage = new IdentifierCollisionMessage(id, message.global);
			}
		}
		
		if(message.persistence == Persistence.REBOOT)
			try {
				cp.Register(false);
			} catch (IdentifierCollisionException e) {
				failedMessage = new IdentifierCollisionMessage(id, message.global);
			}
		if(failedMessage != null) {
			// FIXME do we need to freeData???
			outputHandler.Queue(failedMessage);
			if(cp != null)
				cp.Cancel(server.GetCore().GetClientContext());
			return;
		} else {
			if(logMINOR)
				Logger.Minor(this, "Starting "+cp);
			cp.Start(server.GetCore().GetClientContext());
		}
	}
	
	public virtual PersistentRequestClient GetRebootClient() {
		return rebootClient;
	}

    /**
     * @return
     *     The {@link FCPPluginConnection} for the given serverPluginName (see
     *     {@link PluginManager#getPluginFCPServer(String)}). Atomically creates and stores it if
     *     there does not exist one yet. This ensures that for each FCPConnectionHandler, there can
     *     be only one {@link FCPPluginConnection} for a given serverPluginName.
     * @throws PluginNotFoundException
     *     If the specified plugin is not loaded or does not provide an FCP server.
     */
    internal virtual IFCPPluginConnection GetFCPPluginConnection(string serverPluginName)
            {

        // The suspected typical usage pattern of this function is that the great majority of calls
        // will return an existing FCPPluginConnection. Creating a fresh one will typically only
        // happen at the start of a connection and then it will be re-used a lot.
        // Therefore, it would cost a lot of performance to use synchronized() and we instead use a
        // ReadWriteLock which is optimal for such patterns.
        //
        // The double-checked locking pattern which this induces is necessary due to the fact that a
        // read-lock cannot be upgraded to a write lock.
        // The JavaDoc of ReentrantReadWriteLock specifically recommends this pattern, so it ought
        // to be a safe version of double-checked locking.
        
        pluginConnectionsByServerName_Lock.ReadLock().Lock();
        try {
            // We use the actual *Impl instead of the interface because the implementation provides
            // isServerDead(), which the interface does not.
            FCPPluginConnectionImpl peekOldConnection
                = pluginConnectionsByServerName.JGet(serverPluginName);
            
            if(peekOldConnection != null && !peekOldConnection.IsServerDead()) {
                return peekOldConnection;
            }
        } finally {
            // A read-lock cannot be upgraded to a write-lock so we must always unlock
            pluginConnectionsByServerName_Lock.ReadLock().Unlock();
        }

        pluginConnectionsByServerName_Lock.WriteLock().Lock();
        try {
            // Re-check whether there is an existing connection since we had to re-acquire the lock
            // meanwhile.
            FCPPluginConnectionImpl oldConnection
                = pluginConnectionsByServerName.JGet(serverPluginName);
            
            if(oldConnection != null) {
                if(!oldConnection.IsServerDead()) {
                    return oldConnection;
                } else {
                    // oldConnection.isDead() returned true because the WeakReference to the server
                    // has been nulled because the plugin was unloaded or reloaded.
                    // The connection should be discarded then. We have no ReferenceQueue to discard
                    // affected connections from the pluginConnectionsByServerName table, so we
                    // opportunistically clean nulled connections from it here.
                    // The reason why this is sufficient memory management is explained at
                    // FCPPluginConnectionImpl.server
                    // NOTICE: Even if there was automatic disposal of nulled references, we still
                    // would have to manually remove dead ones here: I have observed that it can
                    // take minutes until the JVM flushes a ReferenceQueue. So if we relied upon
                    // that only, during those minutes a client would be unable to send messages to
                    // a re-loaded server plugin because the continued existence of the dead old
                    // connection would prevent a new one from being created.
                    pluginConnectionsByServerName.JRemove(serverPluginName);
                }
            }

            FCPPluginConnectionImpl newConnection
                = server.CreateFCPPluginConnectionForNetworkedFCP(serverPluginName, this);
            
            pluginConnectionsByServerName.JPut(serverPluginName, newConnection);
            
            return newConnection;
        } finally {
            pluginConnectionsByServerName_Lock.WriteLock().Unlock();
        }
	}

	public virtual PersistentRequestClient GetForeverClient() {
		lock (this) {
			if(foreverClient == null) {
				foreverClient = CreateForeverClient(clientName);
			}
			return foreverClient;
		}
	}

	public virtual void FinishedClientRequest(ClientRequest get) {
		lock (this) {
			requestsByIdentifier.JRemove(get.GetIdentifier());
		}
	}

	public virtual bool IsGlobalSubscribed() {
		return rebootClient.watchGlobal;
	}

	public virtual bool HasFullAccess() {
		return server.allowedHostsFullAccess.Allowed(sock.GetInetAddress());
	}

	/**
	 * That method ought to be called before any DirectDiskAccess operation is performed by the node
	 * @param filename
	 * @param writeRequest : Are willing to write or to read ?
	 * @return boolean : allowed or not
	 */
	protected internal virtual bool AllowDDAFrom(FileInfo filename, bool writeRequest) {
		string parentDirectory = (string)FileUtil.GetCanonicalFile(filename).GetParent();
		DirectoryAccess da = null;
		
		lock (checkedDirectories) {
				da = checkedDirectories.JGet(parentDirectory);
		}
		
		if(logMINOR)
			Logger.Minor(this, "Checking DDA: "+da+" for "+parentDirectory);
		
		if(writeRequest)
			return (da == null ? server.IsDownloadDDAAlwaysAllowed() : da.canWrite);
		else
			return (da == null ? server.IsUploadDDAAlwaysAllowed() : da.canRead);
	}
	
	/**
	 * SHOULD BE CALLED ONLY FROM TestDDAComplete!
	 * @param path
	 * @param read
	 * @param write
	 */
	protected internal virtual void RegisterTestDDAResult(string path, bool read, bool write) {
		DirectoryAccess da = new DirectoryAccess(read, write);
		
		lock (checkedDirectories) {
				checkedDirectories.JPut(path, da);
		}
		
		if(logMINOR)
			Logger.Minor(this, "DDA: read="+read+" write="+write+" for "+path);
	}
	
	/**
	 * Return a DDACheckJob : the one we created and have enqueued
	 * @param path
	 * @param read : is Read access requested ?
	 * @param write : is Write access requested ?
	 * @return
	 * @throws IllegalArgumentException
	 * 
	 * FIXME: Maybe we need to enqueue a PS job to delete the created file after something like ... 5 mins ?
	 */
	protected internal virtual DDACheckJob EnqueueDDACheck(string path, bool read, bool write) {
		FileInfo directory = FileUtil.GetCanonicalFile(new FileInfo(path));
		if(!directory.JExists() || !directory.IsDirectory())
			throw new ArgumentException("The specified path isn't a directory! or doesn't exist or the node doesn't have access to it!");
		
		// See #1856
		DDACheckJob job = null;
		lock (inTestDirectories) {
			job = inTestDirectories.JGet(directory);
		}
		if(job != null)
			throw new ArgumentException("There is already a TestDDA going on for that directory!");
		
		FileInfo writeFile = (write ? JavaIO.NewFile(path, "DDACheck-" + server.GetNode().GetFastWeakRandom().NextInt() + ".tmp") : null);
		FileInfo readFile = null;
		if(read) {
			try {
				readFile = JavaFile.CreateTempFile("DDACheck-", ".tmp", directory);
				readFile.DeleteOnExit();
			} catch (IOException e) {
				// Now we know it: we can't write there ;)
				readFile = null;
			}
		}

		DDACheckJob result = new DDACheckJob(server.GetNode().GetFastWeakRandom(), directory, readFile, writeFile);
		lock (inTestDirectories) {
			inTestDirectories.JPut(directory, result);
		}
		
		if(read && (readFile != null) && readFile.CanWrite()){
			// We don't want to attempt to write before: in case an IOException is raised, we want to inform the
			// client somehow that the node can't write there... And setting readFile to null means we won't inform
			// it on the status (as if it hadn't requested us to do the test).
			Stream fos = null;
			Stream bos = null;
			try {
				fos = JavaIO.OpenWrite(result.readFilename);
				bos = new BufferedStream(fos);
				bos.Write(result.readContent.JGetBytesUtf8());
				bos.Flush();
			} catch (IOException e) {
				Logger.Error(this, "Got a IOE while creating the file (" + readFile.ToString() + " ! " + e.Message);
			} finally {
				Closer.Close(bos);
				Closer.Close(fos);
			}
		}
		
		return result;
	}
	
	/**
	 * Return a DDACheckJob or null if not found
	 * @param path
	 * @return the DDACheckJob
	 * @throws IllegalArgumentException
	 */
	protected internal virtual DDACheckJob PopDDACheck(string path) {
		FileInfo directory = FileUtil.GetCanonicalFile(new FileInfo(path));
		if(!directory.JExists() || !directory.IsDirectory())
			throw new ArgumentException("The specified path isn't a directory! or doesn't exist or the node doesn't have access to it!");
		
		lock (inTestDirectories) {
			return inTestDirectories.JRemove(directory);
		}
	}
	
	/**
	 * Delete the files we have created using DDATest
	 * called by PersistentRequestClient.onDisconnect(handler)
	 */
	protected internal virtual void FreeDDAJobs(){
		lock (inTestDirectories) {
			foreach (DDACheckJob job in inTestDirectories.Values) {
				if (job.readFilename != null)
					job.readFilename.JDelete();
			}
		}
	}

	public virtual ClientRequest RemoveRequestByIdentifier(string identifier, bool kill) {
		ClientRequest req;
		lock (this) {
			req = requestsByIdentifier.JRemove(identifier);
		}
		if(req != null) {
			if(kill)
				req.Cancel(server.GetCore().GetClientContext());
			req.RequestWasRemoved(server.GetCore().GetClientContext());
		}
		return req;
	}
	
	internal virtual ClientRequest GetRebootRequest(bool global, FCPConnectionHandler handler, string identifier) {
		if(global)
			return handler.server.GetGlobalRebootClient().GetRequest(identifier);
		else
			return handler.GetRebootClient().GetRequest(identifier);
	}
	
	internal virtual ClientRequest GetForeverRequest(bool global, FCPConnectionHandler handler, string identifier) {
		if(global)
			return handler.server.GetGlobalForeverClient().GetRequest(identifier);
		else
			return handler.GetForeverClient().GetRequest(identifier);
	}
	
	internal virtual ClientRequest RemovePersistentRebootRequest(bool global, string identifier) {
		PersistentRequestClient client =
			global ? server.GetGlobalRebootClient() :
			GetRebootClient();
		ClientRequest req = client.GetRequest(identifier);
		if(req != null) {
			client.RemoveByIdentifier(identifier, true, server, server.GetCore().GetClientContext());
		}
		return req;
	}
	
	internal virtual ClientRequest RemovePersistentForeverRequest(bool global, string identifier) {
		PersistentRequestClient client =
			global ? server.GetGlobalForeverClient() :
			GetForeverClient();
		ClientRequest req = client.GetRequest(identifier);
		if(req != null) {
			client.RemoveByIdentifier(identifier, true, server, server.GetCore().GetClientContext());
		}
		return req;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddUSKSubscription(string identifier, SubscribeUSK subscribeUSK) {
		if(uskSubscriptions.ContainsKey(identifier)) throw new IdentifierCollisionException();
		uskSubscriptions.JPut(identifier, subscribeUSK);
	}

	public virtual void UnsubscribeUSK(string identifier) {
		SubscribeUSK sub;
		lock (this) {
			sub = uskSubscriptions.JRemove(identifier);
			if(sub == null) throw new MessageInvalidException(ProtocolErrorMessage.NO_SUCH_IDENTIFIER, "No such identifier unsubscribing", identifier, false);
		}
		sub.Unsubscribe();
	}

	public virtual IRequestClient ConnectionRequestClient(bool realTime) {
		if(realTime)
			return connectionRequestClientRT;
		else
			return connectionRequestClientBulk;
	}

	public virtual FCPServer GetServer() {
		return server;
	}

	public virtual System.Net.Sockets.Socket GetSocket() {
		return sock;
	}

	public virtual FCPConnectionOutputHandler GetOutputHandler() {
		return outputHandler;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class PersistentJob_Anon1 : IPersistentJob {
	internal FCPConnectionHandler outer;

		internal bool global;
		internal string id;
		internal ClientGetMessage message;
		internal PersistentJob_Anon1(FCPConnectionHandler outer, bool global, string id, ClientGetMessage message) { this.outer = outer; this.global = global; this.id = id; this.message = message; }

					            
					            public virtual bool Run(ClientContext context) {
					                ClientGet getter;
					                try {
					                    getter = new ClientGet(outer, message, outer.server.GetCore());
					                } catch (IdentifierCollisionException e1) {
					                    Logger.Normal(this, "Identifier collision on "+this);
					                    FCPMessage msg = new IdentifierCollisionMessage(id, message.global);
					                    outer.outputHandler.Queue(msg);
					                    return false;
					                } catch (MessageInvalidException e1) {
					                    outer.outputHandler.Queue(new ProtocolErrorMessage(e1.protocolCode, false, e1.Message, e1.ident, e1.global));
					                    return false;
					                }
					                try {
					                    getter.Register(false);
					                } catch (IdentifierCollisionException e) {
					                    Logger.Normal(this, "Identifier collision on "+this);
					                    FCPMessage msg = new IdentifierCollisionMessage(id, global);
					                    outer.outputHandler.Queue(msg);
					                    return false;
					                }
					                getter.Start(context);
					                return true;
					            }
					            
					        
	}

	public partial class PersistentJob_Anon2 : IPersistentJob {
	internal FCPConnectionHandler outer;

		internal bool global;
		internal string id;
		internal ClientPutMessage message;
		internal PersistentJob_Anon2(FCPConnectionHandler outer, bool global, string id, ClientPutMessage message) { this.outer = outer; this.global = global; this.id = id; this.message = message; }

				            
				            public virtual bool Run(ClientContext context) {
				                ClientPut putter;
				                try {
				                    putter = new ClientPut(outer, message, outer.server);
				                } catch (IdentifierCollisionException e) {
				                    Logger.Normal(this, "Identifier collision on "+this);
				                    FCPMessage msg = new IdentifierCollisionMessage(id, message.global);
				                    outer.outputHandler.Queue(msg);
				                    return false;
				                } catch (MessageInvalidException e) {
				                    outer.outputHandler.Queue(new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global));
				                    return false;
				                } catch (MalformedURLException e) {
				                    outer.outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, true, null, id, message.global));
				                    return false;
				                } catch (IOException e) {
                                    outer.outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.IO_ERROR, true, null, id, message.global));
                                    return false;
                                }
				                try {
				                    putter.Register(false);
				                } catch (IdentifierCollisionException e) {
				                    Logger.Normal(this, "Identifier collision on "+this);
				                    FCPMessage msg = new IdentifierCollisionMessage(id, global);
				                    outer.outputHandler.Queue(msg);
				                    return false;
				                }
				                putter.Start(context);
				                return true;
				            }
				        
				        
	}

	public partial class PersistentJob_Anon3 : IPersistentJob {
	internal FCPConnectionHandler outer;

		IDictionary<string, object> buckets;
		internal bool global;
		internal string id;
		internal ClientPutDirMessage message;
		internal bool wasDiskPut;
		internal PersistentJob_Anon3(FCPConnectionHandler outer, IDictionary<string, object> buckets, bool global, string id, ClientPutDirMessage message, bool wasDiskPut) { this.outer = outer; this.buckets = buckets; this.global = global; this.id = id; this.message = message; this.wasDiskPut = wasDiskPut; }

			            
			            public virtual bool Run(ClientContext context) {
			                ClientPutDir putter;
			                try {
			                    putter = new ClientPutDir(outer, message, buckets, wasDiskPut, outer.server);
			                } catch (IdentifierCollisionException e) {
			                    Logger.Normal(this, "Identifier collision on "+this);
			                    FCPMessage msg = new IdentifierCollisionMessage(id, message.global);
			                    outer.outputHandler.Queue(msg);
			                    return false;
			                } catch (MalformedURLException e) {
			                    outer.outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, true, null, id, message.global));
			                    return false;
			                } catch (TooManyFilesInsertException e) {
			                    outer.outputHandler.Queue(new ProtocolErrorMessage(ProtocolErrorMessage.TOO_MANY_FILES_IN_INSERT, true, null, id, message.global));
			                    return false;
			                }
			                try {
			                    putter.Register(false);
			                } catch (IdentifierCollisionException e) {
			                    Logger.Normal(this, "Identifier collision on "+this);
			                    FCPMessage msg = new IdentifierCollisionMessage(id, global);
			                    outer.outputHandler.Queue(msg);
			                    return false;
			                }
			                putter.Start(context);
			                return true;
			            }
			            
			        
	}
}
