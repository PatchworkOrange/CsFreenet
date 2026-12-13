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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using PersistentListJob = Freenet.Clients.Fcp.ListPersistentRequestsMessage.PersistentListJob;
using TransientListJob = Freenet.Clients.Fcp.ListPersistentRequestsMessage.TransientListJob;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/**
 * An FCP client.
 * Identified by its Name which is sent on connection. 
 * Tracks persistent requests for either PERSISTENCE_REBOOT or PERSISTENCE_FOREVER.
 */
public partial class PersistentRequestClient {
	
	public PersistentRequestClient(string name2, FCPConnectionHandler handler, bool isGlobalQueue, IRequestCompletionCallback cb, Persistence persistence, PersistentRequestRoot root) {
		this.name = name2;
		if(name == null) throw new NullReferenceException();
		this.currentConnection = handler;
		bool forever = (persistence == Persistence.FOREVER);
		runningPersistentRequests = new List<ClientRequest>();
		completedUnackedRequests = new List<ClientRequest>();
		clientRequestsByIdentifier = new JavaHashMap<string, ClientRequest>();
		this.isGlobalQueue = isGlobalQueue;
		this.persistence = persistence;
		; // Assert(persistence == Persistence.FOREVER || persistence == Persistence.REBOOT)
		watchGlobalVerbosityMask = int.MaxValue;
		lowLevelClient = new FCPClientRequestClient(this, forever, false);
		lowLevelClientRT = new FCPClientRequestClient(this, forever, true);
		completionCallbacks = new List<IRequestCompletionCallback>();
		if(cb != null) completionCallbacks.JAdd(cb);
		if(persistence == Persistence.FOREVER) {
			; // Assert(root != null)
			this.root = root;
		} else
			this.root = null;
		if(isGlobalQueue)
		    statusCache = new RequestStatusCache();
		else
		    statusCache = null;
	}
	
	/** The persistent root object, null if persistence is PERSIST_REBOOT */
	internal PersistentRequestRoot root;
	/** The client's Name sent in the ClientHello message */
	internal string name;
	/** The current connection handler, if any. */
	private FCPConnectionHandler currentConnection;
	/** Currently running persistent requests */
	private readonly IList<ClientRequest> runningPersistentRequests;
	/** Completed unacknowledged persistent requests */
	private readonly IList<ClientRequest> completedUnackedRequests;
	/** ClientRequest's by identifier */
	private readonly IDictionary<string, ClientRequest> clientRequestsByIdentifier;
	/** Are we the global queue? */
	public readonly bool isGlobalQueue;
	/** Are we watching the global queue? */
	internal bool watchGlobal;
	internal int watchGlobalVerbosityMask;
	/** FCPClients watching us. Lazy init, sync on clientsWatchingLock */
	private JavaLinkedList<PersistentRequestClient> clientsWatching;
	private readonly object clientsWatchingLock = new object();
	private IRequestClient lowLevelClient;
	private IRequestClient lowLevelClientRT;
	private IList<IRequestCompletionCallback> completionCallbacks;
	/** The cache where ClientRequests report their progress */
	private readonly RequestStatusCache statusCache;
	/** Connection mode */
	internal Persistence persistence;
	        
        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PersistentRequestClient));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FCPConnectionHandler GetConnection() {
		return currentConnection;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetConnection(FCPConnectionHandler handler) {
		this.currentConnection = handler;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnLostConnection(FCPConnectionHandler handler) {
		handler.FreeDDAJobs();
		if(currentConnection == handler)
			currentConnection = null;
	}

	/**
	 * Called when a client request has finished, but is persistent. It has not been
	 * acked yet, so it should be moved to the unacked-completed-requests set.
	 */
	public virtual void FinishedClientRequest(ClientRequest get) {
		if(logMINOR)
			Logger.Minor(this, "Finished client request", new Exception("debug"));
		; // Assert(get.persistence == persistence)
		lock (this) {
			if(runningPersistentRequests.JRemove(get)) {
				completedUnackedRequests.JAdd(get);
			}	
		}
		if(statusCache != null) {
			if(get is ClientGet) {
				ClientGet download = (ClientGet)get;
				GetFailedMessage msg = download.GetFailureMessage();
				FetchExceptionMode failureCode = null;
				string shortFailMessage = null;
				string longFailMessage = null;
				if(msg != null) {
					failureCode = msg.code;
					shortFailMessage = msg.GetShortFailedMessage();
					longFailMessage = msg.GetLongFailedMessage();
				}
				IBucket shadow = ((ClientGet) get).GetBucket();
				if(shadow != null) shadow = shadow.CreateShadow();
				statusCache.FinishedDownload(get.identifier, get.HasSucceeded(), ((ClientGet) get).GetDataSize(), ((ClientGet) get).GetMIMEType(), failureCode, longFailMessage, shortFailMessage, shadow, download.FilterData());
			} else if(get is ClientPutBase) {
				ClientPutBase upload = (ClientPutBase)get;
				PutFailedMessage msg = upload.GetFailureMessage();
				InsertExceptionMode failureCode = null;
				string shortFailMessage = null;
				string longFailMessage = null;
				if(msg != null) {
					failureCode = msg.code;
					shortFailMessage = msg.GetShortFailedMessage();
					longFailMessage = msg.GetLongFailedMessage();
				}
				statusCache.FinishedUpload(upload.GetIdentifier(), upload.HasSucceeded(), upload.GetGeneratedURI(), failureCode, shortFailMessage, longFailMessage);
			} else { } // assert
		}
	}

	public virtual void QueuePendingMessagesOnConnectionRestartAsync(FCPConnectionOutputHandler outputHandler, ClientContext context) {
		if(persistence == Persistence.FOREVER) {
			PersistentListJob job = new PersistentListJob_Anon1(this, context, outputHandler);
			job.Run(context);
		} else {
			TransientListJob job = new TransientListJob_Anon1(this, context, outputHandler);
			job.Run(context);

		}
	}
	
	
	
	/**
	 * Queue any and all pending messages from already completed, unacknowledged, persistent
	 * requests, to be immediately sent. This happens automatically on startup and hopefully
	 * will encourage clients to acknowledge persistent requests!
	 */
	public virtual int QueuePendingMessagesOnConnectionRestart(FCPConnectionOutputHandler outputHandler, string listRequestIdentifier, int offset, int max) {
		object[] reqs;
		lock (this) {
			reqs = completedUnackedRequests.ToArray();
		}
		int i = 0;
		for(i=offset;i<Math.Min(reqs.Length,offset+max);i++) {
			ClientRequest req = (ClientRequest) reqs[i];
			req.SendPendingMessages(outputHandler, listRequestIdentifier, false, false);
		}
		return i;
	}
	
	/**
	 * Queue any and all pending messages from running requests. Happens on demand.
	 */
	public virtual int QueuePendingMessagesFromRunningRequests(FCPConnectionOutputHandler outputHandler, string listRequestIdentifier, int offset, int max) {
		object[] reqs;
		lock (this) {
			reqs = runningPersistentRequests.ToArray();
		}
		int i = 0;
		for(i=offset;i<Math.Min(reqs.Length,offset+max);i++) {
			ClientRequest req = (ClientRequest) reqs[i];
			req.SendPendingMessages(outputHandler, listRequestIdentifier, false, false);
		}
		return i;
	}
	
	public virtual void Register(ClientRequest cg) {
		; // Assert(cg.persistence == persistence)
		if(logMINOR)
			Logger.Minor(this, "Registering "+cg.GetIdentifier());
		lock (this) {
			string ident = cg.GetIdentifier();
			ClientRequest old = clientRequestsByIdentifier.JGet(ident);
			if((old != null) && (old != cg))
				throw new IdentifierCollisionException();
			if(cg.HasFinished()) {
				completedUnackedRequests.JAdd(cg);
			} else {
				runningPersistentRequests.JAdd(cg);
			}
			clientRequestsByIdentifier.JPut(ident, cg);
		}
		if(statusCache != null) {
			if(cg is ClientGet) {
				statusCache.AddDownload((DownloadRequestStatus)(cg.GetStatus()));
			} else if(cg is ClientPutBase) {
				statusCache.AddUpload((UploadRequestStatus)(cg.GetStatus()));
			}
		}
	}

	public virtual bool RemoveByIdentifier(string identifier, bool kill, FCPServer server, ClientContext context) {
		ClientRequest req;
		if(logMINOR) Logger.Minor(this, "removeByIdentifier("+identifier+ ',' +kill+ ')');
		if(statusCache != null)
			statusCache.RemoveByIdentifier(identifier);
		lock (this) {
			req = clientRequestsByIdentifier.JGet(identifier);
//			if(container != null && req != null)
//				container.activate(req, 1);
			if(req == null) {
				foreach (ClientRequest r in completedUnackedRequests) {
					if(r.GetIdentifier().JEquals(identifier)) {
						req = r;
						completedUnackedRequests.JRemove(r);
						Logger.Error(this, "Found completed unacked request "+r+" for identifier "+r.GetIdentifier()+" but not in clientRequestsByIdentifier!!");
						break;
					}
				}
				if(req == null) {
					foreach (ClientRequest r in runningPersistentRequests) {
						if(r.GetIdentifier().JEquals(identifier)) {
							req = r;
							runningPersistentRequests.JRemove(r);
							Logger.Error(this, "Found running request "+r+" for identifier "+r.GetIdentifier()+" but not in clientRequestsByIdentifier!!");
							break;
						}
					}
				}
				if(req == null) return false;
			} else if(!((runningPersistentRequests.JRemove(req)) || completedUnackedRequests.JRemove(req))) {
				Logger.Error(this, "Removing "+identifier+": in clientRequestsByIdentifier but not in running/completed maps!");
				
				return false;
			}
			clientRequestsByIdentifier.JRemove(identifier);
		}
		if(kill) {
			if(logMINOR) Logger.Minor(this, "Killing request "+req);
			req.Cancel(context);
		}
        req.RequestWasRemoved(context);
        IRequestCompletionCallback[] callbacks = null;
        lock (this) {
        	if(completionCallbacks != null)
        		callbacks = completionCallbacks.JToArray<IRequestCompletionCallback>();
        }
		if(callbacks != null) {
			foreach (IRequestCompletionCallback cb in callbacks)
				cb.OnRemove(req);
		}
		return true;
	}

	public virtual bool HasPersistentRequests() {
		return !(runningPersistentRequests.JIsEmpty() && completedUnackedRequests.JIsEmpty());
	}

	public virtual void AddPersistentRequests(IList<ClientRequest> v, bool onlyForever) {
		lock (this) {
			foreach (ClientRequest req in runningPersistentRequests) {
				if(req == null) {
					Logger.Error(this, "Request is null on runningPersistentRequests for "+this+" - database corruption??");
					continue;
				}
				if((req.IsPersistentForever()) || !onlyForever)
					v.JAdd(req);
			}
			v.JAddAll(completedUnackedRequests);
		}
	}
	
	/** From database */
	private void AddPersistentRequestStatus(IList<RequestStatus> status, bool onlyForever) {
		// FIXME OPT merge with addPersistentRequests? Locking looks tricky.
		IList<ClientRequest> reqs = new List<ClientRequest>();
		AddPersistentRequests(reqs, onlyForever);
		foreach (ClientRequest req in reqs) {
			try {
				status.JAdd(req.GetStatus());
			} catch (Exception t) {
				// Try to load the rest. :<
				Logger.Error(this, "BROKEN REQUEST LOADING PERSISTENT REQUEST STATUS: "+t, t);
				// FIXME tell the user in wrapper.log or even in a useralert.
			}
			// FIXME deactivate? Unconditional deactivate depends on callers. Keep-as-is would need merge with addPersistentRequests.
		}
	}
	
	/** From cache */
	public virtual void AddPersistentRequestStatus(IList<RequestStatus> status) {
		statusCache.AddTo(status);
	}

	/**
	 * Enable or disable watch-the-global-queue.
	 * @param enabled Whether we want watch-global-queue to be enabled.
	 * @param verbosityMask If so, what verbosity mask to use (to filter messages
	 * generated by the global queue).
	 */
	public virtual bool SetWatchGlobal(bool enabled, int verbosityMask, FCPServer server) {
		if(isGlobalQueue) {
			Logger.Error(this, "Set watch global on global queue!: "+this, new Exception("debug"));
			return false;
		}
		if(server.GetGlobalForeverClient() == null) return false;
		if(watchGlobal && !enabled) {
			server.GetGlobalRebootClient().Unwatch(this);
			server.GetGlobalForeverClient().Unwatch(this);
			watchGlobal = false;
		} else if(enabled && !watchGlobal) {
			server.GetGlobalRebootClient().Watch(this);
			server.GetGlobalForeverClient().Watch(this);
			FCPConnectionHandler connHandler = GetConnection();
			if(connHandler != null) {
				if(persistence == Persistence.REBOOT)
					server.GetGlobalRebootClient().QueuePendingMessagesOnConnectionRestartAsync(connHandler.GetOutputHandler(), server.GetCore().GetClientContext());
				else
					server.GetGlobalForeverClient().QueuePendingMessagesOnConnectionRestartAsync(connHandler.GetOutputHandler(), server.GetCore().GetClientContext());
			}
			watchGlobal = true;
		}
		// Otherwise the status is unchanged.
		this.watchGlobalVerbosityMask = verbosityMask;
		return true;
	}

	public virtual void QueueClientRequestMessage(FCPMessage msg, int verbosityLevel) {
		QueueClientRequestMessage(msg, verbosityLevel, false);
	}
	
	public virtual void QueueClientRequestMessage(FCPMessage msg, int verbosityLevel, bool useGlobalMask) {
		if(useGlobalMask && (verbosityLevel & watchGlobalVerbosityMask) != verbosityLevel)
			return;
		FCPConnectionHandler conn = GetConnection();
		if(conn != null) {
			conn.Send(msg);
		}
		PersistentRequestClient[] clients;
		if(isGlobalQueue) {
			lock (clientsWatchingLock) {
				if(clientsWatching != null)
				clients = clientsWatching.JToArray<PersistentRequestClient>();
				else
					clients = null;
			}
			if(clients != null)
			foreach (PersistentRequestClient client in clients) {
				if(client.persistence != persistence) continue;
				client.QueueClientRequestMessage(msg, verbosityLevel, true);
			}
		}
	}
	
	private void Unwatch(PersistentRequestClient client) {
		if(!isGlobalQueue) return;
		lock (clientsWatchingLock) {
			if(clientsWatching != null)
			clientsWatching.JRemove(client);
		}
	}

	private void Watch(PersistentRequestClient client) {
		if(!isGlobalQueue) return;
		lock (clientsWatchingLock) {
			if(clientsWatching == null)
				clientsWatching = new JavaLinkedList<PersistentRequestClient>();
			clientsWatching.JAdd(client);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual ClientRequest GetRequest(string identifier) {
		ClientRequest req = clientRequestsByIdentifier.JGet(identifier);
		return req;
	}

	public override string ToString() {
		return base.ToString()+ ':' +name;
	}

	/**
	 * Callback called when a request succeeds.
	 */
	public virtual void NotifySuccess(ClientRequest req) {
		; // Assert(req.persistence == persistence)
        IRequestCompletionCallback[] callbacks = null;
        lock (this) {
        	if(completionCallbacks != null)
        		callbacks = completionCallbacks.JToArray<IRequestCompletionCallback>();
        }
		if(callbacks != null) {
			foreach (IRequestCompletionCallback cb in callbacks)
				cb.NotifySuccess(req);
		}
	}

	/**
	 * Callback called when a request fails
	 * @param get
	 */
	public virtual void NotifyFailure(ClientRequest req) {
		; // Assert(req.persistence == persistence)
        IRequestCompletionCallback[] callbacks = null;
        lock (this) {
        	if(completionCallbacks != null)
        		callbacks = completionCallbacks.JToArray<IRequestCompletionCallback>();
        }
		if(callbacks != null) {
			foreach (IRequestCompletionCallback cb in callbacks)
				cb.NotifyFailure(req);
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddRequestCompletionCallback(IRequestCompletionCallback cb) {
		if(completionCallbacks == null) completionCallbacks = new List<IRequestCompletionCallback>(); // it is transient so it might be null
		completionCallbacks.JAdd(cb);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoveRequestCompletionCallback(IRequestCompletionCallback cb){
		if(completionCallbacks!=null) completionCallbacks.JRemove(cb);
	}

	public virtual void RemoveAll(ClientContext context) {
		HashSet<ClientRequest> toKill = new HashSet<ClientRequest>();
		if(statusCache != null)
			statusCache.Clear();
		lock (this) {
			foreach (ClientRequest req in runningPersistentRequests) {
				toKill.JAdd(req);
			}
			runningPersistentRequests.Clear();
			foreach (ClientRequest req in completedUnackedRequests) {
				toKill.JAdd(req);
			}
			completedUnackedRequests.Clear();
			foreach (ClientRequest req in clientRequestsByIdentifier.Values) {
				toKill.JAdd(req);
			}
			clientRequestsByIdentifier.Clear();
		}
	}

	public virtual ClientGet GetCompletedRequest(FreenetURI key) {
		// FIXME speed this up with another hashmap or something.
		// FIXME keep a transient hashmap in RAM, use it for fproxy.
		// FIXME consider supporting inserts too.
		for(int i=0;i<completedUnackedRequests.Size();i++) {
			ClientRequest req = completedUnackedRequests.JGet(i);
			if(!(req is ClientGet)) continue;
			ClientGet getter = (ClientGet) req;
			if(getter.GetURI().JEquals(key)) {
				return getter;
			}
		}
		return null;
	}

	public virtual RequestStatusCache GetRequestStatusCache() {
		return statusCache;
	}
	
	public virtual void UpdateRequestStatusCache() {
	    UpdateRequestStatusCache(statusCache);
	}
	
	private void UpdateRequestStatusCache(RequestStatusCache cache) {
		if(persistence == Persistence.FOREVER) {
			Console.WriteLine("Loading cache of request statuses...");
			List<RequestStatus> statuses = new List<RequestStatus>();
			AddPersistentRequestStatus(statuses, true);
			foreach (RequestStatus status in statuses) {
				if(status is DownloadRequestStatus)
					cache.AddDownload((DownloadRequestStatus)status);
				else
					cache.AddUpload((UploadRequestStatus)status);
			}
		}
	}

	public virtual IRequestClient LowLevelClient(bool realTime) {
		if(realTime)
			return lowLevelClientRT;
		else
			return lowLevelClient;
	}
	
    public virtual void AddPersistentRequesters(IList<ClientRequester> requesters) {
        foreach (ClientRequest req in runningPersistentRequests)
            requesters.JAdd(req.GetClientRequest());
        foreach (ClientRequest req in completedUnackedRequests)
            requesters.JAdd(req.GetClientRequest());
    }

    public virtual void Resume(ClientRequest clientRequest) {
        if(clientRequest.HasFinished())
            completedUnackedRequests.JAdd(clientRequest);
        else
            runningPersistentRequests.JAdd(clientRequest);
        string identifier = clientRequest.identifier;
        if(clientRequestsByIdentifier.JGet(identifier) != null) {
            if(clientRequest != clientRequestsByIdentifier.JGet(identifier))
                throw new ArgumentException("Adding new client request "+clientRequest+
                        " with same name \""+identifier+"\" as "+
                        clientRequestsByIdentifier.JGet(identifier));
            else {
                Logger.Error(this, "Adding the same identifier twice: "+identifier);
                return;
            }
        } else {
            clientRequestsByIdentifier.JPut(identifier, clientRequest);
        }
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class PersistentListJob_Anon1 : PersistentListJob {
	internal PersistentRequestClient outer;

		internal ClientContext context;
		internal FCPConnectionOutputHandler outputHandler;
		internal PersistentListJob_Anon1(PersistentRequestClient outer, ClientContext context, FCPConnectionOutputHandler outputHandler) : base(outer, outputHandler, context, null) { this.outer = outer; this.context = context; this.outputHandler = outputHandler; }


				internal override void Complete(ClientContext context) {
					// Do nothing.
				}
				
			
	}

	public partial class TransientListJob_Anon1 : TransientListJob {
	internal PersistentRequestClient outer;

		internal ClientContext context;
		internal FCPConnectionOutputHandler outputHandler;
		internal TransientListJob_Anon1(PersistentRequestClient outer, ClientContext context, FCPConnectionOutputHandler outputHandler) : base(outer, outputHandler, context, null) { this.outer = outer; this.context = context; this.outputHandler = outputHandler; }


				internal override void Complete(ClientContext context) {
					// Do nothing.
				}
				
			
	}
}
