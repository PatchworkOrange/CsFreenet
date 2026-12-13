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

namespace Freenet.Clients.Fcp;

/**
 * A request process carried out by the node for an FCP client.
 * Examples: ClientGet, ClientPut, MultiGet.
 */
public abstract partial class ClientRequest {

    /**
     * ATTENTION: When incrementing this, please skip version 2. Version 2 had already temporarily
     * been used by a development branch. */
    /** URI to fetch, or target URI to insert to */
	protected internal FreenetURI uri;
	/** Unique request identifier */
	protected internal readonly string identifier;
	/** Verbosity level. Relevant to all ClientRequests, although they interpret it
	 * differently. */
	protected internal readonly int verbosity;
	/** Original FCPConnectionHandler. Null if persistence != connection */
	protected internal readonly FCPConnectionHandler origHandler;
	/** Is the request on the global queue? */
    protected internal readonly bool global;
    /** If the request isn't on the global queue, what is the client's name? */
    protected internal readonly string clientName;
	/** Client */
	protected internal PersistentRequestClient client;
	/** Priority class */
	protected internal short priorityClass;
	/** Is the request scheduled as "real-time" (as opposed to bulk)? */
	protected internal readonly bool realTime;
	/** Persistence type */
	protected internal readonly Persistence persistence;
	/** Has the request finished? */
	protected internal bool finished;
	/** Client token (string to feed back to the client on a Persistent* when he does a
	 * ListPersistentRequests). */
	protected internal string clientToken;
	/** Timestamp : startup time */
	protected internal readonly long startupTime;
	/** Timestamp : completion time */
	protected internal long completionTime;

	protected internal IRequestClient lowLevelClient;
	private readonly int hashCode; // for debugging it is good to have a persistent id
	
	public int GetHashCode() {
		return hashCode;
	}

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientRequest));
	
	private static readonly bool __staticInit1 = StaticInit1();
	
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	
	}

	public ClientRequest(FreenetURI uri2, string identifier2, int verbosity2, string charset, 
			FCPConnectionHandler handler, PersistentRequestClient client, short priorityClass2, Persistence persistenceType2, bool realTime, string clientToken2, bool global) {
		int hash = base.GetHashCode();
		if(hash == 0) hash = 1;
		hashCode = hash;
		this.uri = uri2;
		this.identifier = identifier2;
		if(global) {
			this.verbosity = int.MaxValue;
			this.clientName = null;
		} else {
			this.verbosity = verbosity2;
			this.clientName = client.name;
	    }
		this.finished = false;
		this.priorityClass = priorityClass2;
		this.persistence = persistenceType2;
		this.clientToken = clientToken2;
		this.global = global;
		if(persistence == Persistence.CONNECTION) {
			this.origHandler = handler;
			lowLevelClient = origHandler.ConnectionRequestClient(realTime);
			this.client = null;
		} else {
			origHandler = null;
			this.client = client;
			; // assert client != null
			; // Assert(client.persistence == persistence)
			lowLevelClient = client.LowLevelClient(realTime);
		}
		; // assert lowLevelClient != null
		this.startupTime = Java.CurrentTimeMillis();
		this.realTime = realTime;
	}

	public ClientRequest(FreenetURI uri2, string identifier2, int verbosity2, string charset, 
			FCPConnectionHandler handler, short priorityClass2, Persistence persistenceType2, bool realTime, string clientToken2, bool global) {
		int hash = base.GetHashCode();
		if(hash == 0) hash = 1;
		hashCode = hash;
		this.uri = uri2;
		
		this.identifier = identifier2;
		this.finished = false;
		this.priorityClass = priorityClass2;
		this.persistence = persistenceType2;
		this.clientToken = clientToken2;
		this.global = global;
		if(persistence == Persistence.CONNECTION) {
			this.origHandler = handler;
			client = null;
			lowLevelClient = new RequestClientBuilder().RealTime(realTime).Build();
			this.clientName = null;
            this.verbosity = verbosity2;
		} else {
			origHandler = null;
			if(global) {
				client = persistence == Persistence.FOREVER ? handler.GetServer().GetGlobalForeverClient() : handler.GetServer().GetGlobalRebootClient();
	            this.verbosity = int.MaxValue;
	            clientName = null;
			} else {
				client = persistence == Persistence.FOREVER ? handler.GetForeverClient() : handler.GetRebootClient();
	            this.verbosity = verbosity2;
	            this.clientName = client.name;
			}
			lowLevelClient = client.LowLevelClient(realTime);
			if(lowLevelClient == null)
				throw new NullReferenceException("No lowLevelClient from client: "+client+" global = "+global+" persistence = "+persistence);
		}
		if(lowLevelClient.Persistent() != (persistence == Persistence.FOREVER))
			throw new InvalidOperationException("Low level client.persistent="+lowLevelClient.Persistent()+" but persistence type = "+persistence);
		if(client != null)
			; // Assert(client.persistence == persistence)
		this.startupTime = Java.CurrentTimeMillis();
		this.realTime = realTime;
	}
	
	protected internal ClientRequest() {
	    // For serialization.
	    identifier = null;
	    verbosity = 0;
	    origHandler = null;
	    global = false;
	    clientName = null;
	    realTime = false;
	    persistence = null;
	    startupTime = 0;
	    hashCode = 0;
	}

    /** Lost connection */
	public abstract void OnLostConnection(ClientContext context);

	/** Send any pending messages for a persistent request e.g. after reconnecting */
	public abstract void SendPendingMessages(FCPConnectionOutputHandler handler, string listRequestIdentifier, bool includeData, bool onlyData);

	// Persistence

	public partial class Persistence : JavaEnum<Persistence> {
	public static readonly Persistence CONNECTION = new Persistence(0, "CONNECTION");
	public static readonly Persistence REBOOT = new Persistence(1, "REBOOT");
	public static readonly Persistence FOREVER = new Persistence(2, "FOREVER");

	internal Persistence(int __ordinal, string __name) : base(__ordinal, __name) { }


        public static Persistence ParseOrThrow(string persistenceString, string identifier, bool global) {
            try {
                if(persistenceString == null) return Persistence.CONNECTION;
                else return Persistence.ValueOf(persistenceString.JToUpperCase());
            } catch (ArgumentException e) {
                throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing Persistence field: "+persistenceString, identifier, global);
            }
        }

        // Only for migration
        public static Persistence GetByCode(short persistenceType) {
            if(persistenceType < 0 || persistenceType > Values().Length) throw new ArgumentException();
            return Values()[persistenceType];
        }
	}

	internal abstract void Register(bool noTags) ;

	public virtual void Cancel(ClientContext context) {
		ClientRequester cr = GetClientRequest();
		// It might have been finished on startup.
		if(logMINOR) Logger.Minor(this, "Cancelling "+cr+" for "+this+" persistence = "+persistence);
		if(cr != null) cr.Cancel(context);
		FreeData();
	}

	public virtual bool IsPersistentForever() {
		return persistence == Persistence.FOREVER;
	}

	/** Is the request persistent? False = we can drop the request if we lose the connection */
	public virtual bool IsPersistent() {
		return persistence != Persistence.CONNECTION;
	}

	public virtual bool HasFinished() {
		return finished;
	}

	/** Get identifier string for request */
	public virtual string GetIdentifier() {
		return identifier;
	}

	protected internal abstract ClientRequester GetClientRequest();

	/** Completed request dropped off the end without being acknowledged */
	public virtual void Dropped(ClientContext context) {
		Cancel(context);
		FreeData();
	}

	/** Return the priority class */
	public virtual short GetPriority(){
		return priorityClass;
	}

	/** Free cached data bucket(s) */
	protected internal abstract void FreeData(); 

	/** Request completed. But we may have to stick around until we are acked. */
	protected internal virtual void Finish() {
		if(persistence == Persistence.CONNECTION)
			origHandler.FinishedClientRequest(this);
		else
			client.FinishedClientRequest(this);
	}

	public abstract double GetSuccessFraction();

	public abstract double GetTotalBlocks();
	public abstract double GetMinBlocks();
	public abstract double GetFetchedBlocks();
	public abstract double GetFailedBlocks();
	public abstract double GetFatalyFailedBlocks();

	public abstract string GetFailureReason(bool longDescription);

	/**
	 * Has the total number of blocks to insert been determined yet?
	 */
	public abstract bool IsTotalFinalized();

	/** Start the request, if it has not already been started. */
	public abstract void Start(ClientContext context);

	protected internal bool started;

	public virtual bool IsStarted() {
		return started;
	}

	public abstract bool HasSucceeded();

	/**
	 * Returns the time of the request’s last activity, or {@code 0} if there is
	 * no known last activity.
	 *
	 * @return The time of the request’s last activity, or {@code 0}
	 * @deprecated
	 *     Use {@link ClientRequester#getLatestSuccess()} instead. You can use 
	 *     {@link #getClientRequest()} to obtain the ClientRequester.
	 */
	public virtual long GetLastActivity() {
	    ClientRequester cr = GetClientRequest();
	    // I have not actually read the code to find out whether this if() is needed.
	    // But this function is deprecated at the time of its writing and thus will be removed soon,
	    // so there is no reason to invest the time to read the code to see whether it will happen.
	    if (cr == null) {
	        return 0;
	    }
	    
	    return cr.GetLatestSuccess().GetTime();
	}

	public abstract bool CanRestart();

	public abstract bool Restart(ClientContext context, bool disableFilterData) ;

	/**
	 * Called after a ModifyPersistentRequest.
	 * Sends a PersistentRequestModified message to clients if any value changed. 
	 */
	public virtual void ModifyRequest(string newClientToken, short newPriorityClass, FCPServer server) {

		bool clientTokenChanged = false;
		bool priorityClassChanged = false;

		if(newClientToken != null) {
			if( clientToken != null ) {
				if( !newClientToken.JEquals(clientToken) ) {
					this.clientToken = newClientToken; // token changed
					clientTokenChanged = true;
				}
			} else {
				this.clientToken = newClientToken; // first time the token is set
				clientTokenChanged = true;
			}
		}
		
		if(newPriorityClass >= 0 && newPriorityClass != priorityClass) {
			this.priorityClass = newPriorityClass;
			ClientRequester r = GetClientRequest();
			r.SetPriorityClass(priorityClass, server.GetCore().GetClientContext());
			priorityClassChanged = true;
			if(client != null) {
				RequestStatusCache cache = client.GetRequestStatusCache();
				if(cache != null) {
					cache.SetPriority(identifier, newPriorityClass);
				}
			}
		}

		if(! ( clientTokenChanged || priorityClassChanged ) ) {
			return; // quick return, nothing was changed
		}
		
		server.GetCore().GetClientContext().jobRunner.SetCheckpointASAP();
		
		// this could become too complex with more parameters, but for now its ok
		PersistentRequestModifiedMessage modifiedMsg;
		if( clientTokenChanged && priorityClassChanged ) {
			modifiedMsg = new PersistentRequestModifiedMessage(identifier, global, priorityClass, clientToken);
		} else if( priorityClassChanged ) {
			modifiedMsg = new PersistentRequestModifiedMessage(identifier, global, priorityClass);
		} else if( clientTokenChanged ) {
			modifiedMsg = new PersistentRequestModifiedMessage(identifier, global, clientToken);
		} else {
			return; // paranoia, we should not be here if nothing was changed!
		}
		client.QueueClientRequestMessage(modifiedMsg, 0);
	}

	public virtual void RestartAsync(FCPServer server, bool disableFilterData) {
		lock (this) {
			this.started = false;
		}
		if(client != null) {
			RequestStatusCache cache = client.GetRequestStatusCache();
			if(cache != null) {
				cache.UpdateStarted(identifier, false);
			}
		}
		if(persistence == Persistence.FOREVER) {
		server.GetCore().GetClientContext().jobRunner.Queue(new PersistentJob(context => {
			    try {
			        Restart(context, disableFilterData);
			    } catch (PersistenceDisabledException e) {
			        // Impossible
			    }
				return true;
			}), NativeThread.HIGH_PRIORITY);
		} else {
			server.GetCore().GetExecutor().Execute(new PrioRunnable(() => {
				    try {
                        Restart(server.GetCore().GetClientContext(), disableFilterData);
                    } catch (PersistenceDisabledException e) {
                        // Impossible
                    }
				}, NativeThread.NORM_PRIORITY), "Restart request");
		}
	}

	/**
	 * Called after a RemovePersistentRequest. Send a PersistentRequestRemoved to the clients.
	 * If the request is in the database, delete it.
	 */
	public virtual void RequestWasRemoved(ClientContext context) {
		if(persistence != Persistence.FOREVER) return;
	}

	protected internal virtual bool IsGlobalQueue() {
		if(client == null) return false;
		return client.isGlobalQueue;
	}

	public virtual PersistentRequestClient GetClient(){
		return client;
	}

	internal abstract RequestStatus GetStatus();
	
	private static readonly long CLIENT_DETAIL_MAGIC = unchecked((long)0xebf0b4f4fa9f6721UL);
	private const int CLIENT_DETAIL_VERSION = 1;

    public virtual void GetClientDetail(DataOutputStream dos, ChecksumChecker checker) {
        if(persistence != Persistence.FOREVER) return;
        dos.WriteLong(CLIENT_DETAIL_MAGIC);
        dos.WriteInt(CLIENT_DETAIL_VERSION);
        // Identify the request first.
        RequestIdentifier req = GetRequestIdentifier();
        req.WriteTo(dos);
        // Basic details needed for scheduling, reporting and completion.
        dos.WriteBoolean(realTime);
        dos.WriteInt(verbosity);
        dos.WriteLong(startupTime);
        // persistence is assumed to be PERSIST_FOREVER.
        // uri will be handled by subclasses.
        // This can change.
        dos.WriteShort(priorityClass);
        // This can change and is variable size.
        if(clientToken == null)
            dos.WriteBoolean(false);
        else {
            dos.WriteBoolean(true);
            dos.WriteUTF(clientToken);
        }
        // Stuff that changes on completion
        dos.WriteBoolean(finished);
    }
    
    protected internal ClientRequest(DataInputStream dis, RequestIdentifier reqID, 
            ClientContext context) {
        long magic = dis.ReadLong();
        if(magic != CLIENT_DETAIL_MAGIC)
            throw new StorageFormatException("Bad magic");
        int version = dis.ReadInt();
        if(version != CLIENT_DETAIL_VERSION)
            throw new StorageFormatException("Bad version");
        RequestIdentifier copyReq = new RequestIdentifier(dis);
        if(!copyReq.JEquals(reqID))
            throw new StorageFormatException("Request identifier has changed");
        realTime = dis.ReadBoolean();
        verbosity = dis.ReadInt();
        startupTime = dis.ReadLong();
        priorityClass = dis.ReadShort();
        if(priorityClass < RequestStarter.MAXIMUM_PRIORITY_CLASS || 
                priorityClass > RequestStarter.PAUSED_PRIORITY_CLASS)
            throw new StorageFormatException("Bogus priority");
        if(dis.ReadBoolean())
            clientToken = dis.ReadUTF();
        else
            clientToken = null;
        finished = dis.ReadBoolean();
        persistence = Persistence.FOREVER;
        origHandler = null;
        identifier = reqID.identifier;
        global = reqID.globalQueue;
        clientName = reqID.clientName;
        hashCode = base.GetHashCode();
        // We can't wait until onResume() to get the client, because it may be used in the 
        // constructors.
        this.client = context.persistentRoot.MakeClient(global, clientName);
        this.lowLevelClient = client.LowLevelClient(realTime);
    }

    /** Called just after serializing in the request. Called by the ClientRequester, i.e. the tree 
     * starts there, and we MUST NOT call back to it or we get an infinite recursion. The main 
     * purpose of this method is to give us an opportunity to connect to the various (transient) 
     * system utilities we get from ClientContext, e.g. bucket factories, the FCP persistent root 
     * etc. The base class implementation in ClientRequest will register the request with an 
     * PersistentRequestClient via the new PersistentRequestRoot.
     * @param context Contains all the important system utilities.
     * @throws ResumeFailedException 
     */
    public virtual void OnResume(ClientContext context) {
        client = context.persistentRoot.MakeClient(global, clientName);
        lowLevelClient = client.LowLevelClient(realTime);
        InnerResume(context);
        ClientRequester req = GetClientRequest();
        if(req != null) req.OnResume(context); // Can legally be null.
        context.persistentRoot.Resume(this, global, clientName);
    }
    
    protected internal abstract void InnerResume(ClientContext context) ;

    public virtual IRequestClient GetRequestClient() {
        return lowLevelClient;
    }

    /** Get the RequestIdentifier. This just includes the queue and the identifier. */
    public virtual RequestIdentifier GetRequestIdentifier() {
        if(persistence == Persistence.CONNECTION) throw new InvalidOperationException(); // Not associated with any client.
        return new RequestIdentifier(global, clientName, identifier, GetType());
    }
    
    internal abstract RequestIdentifier.RequestType GetType();

    public static ClientRequest RestartFrom(DataInputStream dis, RequestIdentifier reqID,
            ClientContext context, ChecksumChecker checker) {
        switch(reqID.type) {
        case var _ when reqID.type == Freenet.Clients.Fcp.RequestIdentifier.RequestType.GET:
            return ClientGet.RestartFrom(dis, reqID, context, checker);
        default:
            return null;
        }
    }

    /** Return true if we resumed the original fetch from stored data (usually a file for a 
     * splitfile download), rather than having to restart it (which happens in most other cases
     * when we resume). */
    public abstract bool FullyResumed();

    /** Called just before the final write when the node is shutting down. Should write any dirty
     * data to disk etc. */
    public virtual void OnShutdown(ClientContext context) {
        ClientRequester request = GetClientRequest();
        if(request != null)
            request.OnShutdown(context);
    }

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			
			public override void ShouldUpdate() {
			}
		
	}
}
