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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Tracks persistent requests by PersistentRequestClient. Not persistent itself. Populated on startup.
 * @author toad
 */
public partial class PersistentRequestRoot {
    internal PersistentRequestClient globalForeverClient;
	private readonly IDictionary<string, PersistentRequestClient> clients;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PersistentRequestRoot));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	public PersistentRequestRoot() {
		globalForeverClient = new PersistentRequestClient("Global Queue", null, true, null, Persistence.FOREVER, this);
		clients = new JavaTreeMap<string, PersistentRequestClient>();
	}
	
	public virtual PersistentRequestClient RegisterForeverClient(string name, FCPConnectionHandler handler) {
		if(logMINOR) Logger.Minor(this, "Registering forever-client for "+name);
		PersistentRequestClient client;
		lock (this) {
		    client = clients.JGet(name);
		    if(client == null)
		        client = new PersistentRequestClient(name, handler, false, null, Persistence.FOREVER, this);
		    clients.JPut(name, client);
		}
		if(handler != null)
		    client.SetConnection(handler);
		return client;
	}

	/** Get the PersistentRequestClient if it exists. 
	 * @param handler */
	public virtual PersistentRequestClient GetForeverClient(string name, FCPConnectionHandler handler) {
	    PersistentRequestClient client;
	    lock (this) {
	        client = clients.JGet(name);
	        if(client == null) return null;
	    }
	    if(handler != null)
	        client.SetConnection(handler);
        return client;
	}

	public virtual void MaybeUnregisterClient(PersistentRequestClient client) {
		if((!client.isGlobalQueue) && !client.HasPersistentRequests()) {
		    lock (this) {
		        clients.JRemove(client.name);
		    }
		}
	}

    public virtual ClientRequest[] GetPersistentRequests() {
        IList<ClientRequest> requests = new List<ClientRequest>();
        globalForeverClient.AddPersistentRequests(requests, true);
        foreach (PersistentRequestClient client in clients.Values)
            client.AddPersistentRequests(requests, true);
        return requests.JToArray<ClientRequest>();
    }

    internal virtual PersistentRequestClient Resume(ClientRequest clientRequest, bool global, string clientName) {
        PersistentRequestClient client = MakeClient(global, clientName);
        client.Resume(clientRequest);
        return client;
    }
    
    internal virtual PersistentRequestClient MakeClient(bool global, string clientName) {
        if(global) {
            return globalForeverClient;
        } else {
            return RegisterForeverClient(clientName, null);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasRequest(RequestIdentifier req) {
        PersistentRequestClient client;
        if(req.globalQueue)
            client = globalForeverClient;
        else
            client = GetForeverClient(req.clientName, null);
        if(client == null) return false;
        return client.GetRequest(req.identifier) != null;
    }

    public virtual PersistentRequestClient GetGlobalForeverClient() {
        return globalForeverClient;
    }
	

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
