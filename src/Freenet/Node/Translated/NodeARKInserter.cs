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

namespace Freenet.Node;

/**
 * 
 */
public partial class NodeARKInserter : IClientPutCallback, IRequestClient {

	/**
	 * 
	 */
	private readonly Freenet.Node.Node node;
	private readonly NodeCrypto crypto;
	private readonly string darknetOpennetString;
	private readonly NodeIPPortDetector detector;
	private static bool logMINOR;
	private readonly bool enabled;

	/**
	 * @param node
	 * @param old If true, use the old ARK rather than the new ARK
	 */
	internal NodeARKInserter(Freenet.Node.Node node, NodeCrypto crypto, NodeIPPortDetector detector, bool enableARKs) {
		this.node = node;
		this.crypto = crypto;
		this.detector = detector;
		if(crypto.IsOpennet()) darknetOpennetString = "Opennet";
		else darknetOpennetString = "Darknet";
		this.enabled = enableARKs;
	}

	private ClientPutter inserter;
	private bool shouldInsert;
	private Peer[] lastInsertedPeers;
	private bool canStart;
	internal virtual void Start() {
		if(!enabled) return;
		canStart = true;
		InnerUpdate();
	}
	
	public virtual void Update() {
		// Called by detector code, which is critical and convoluted.
		// Run off-thread, break locks, avoid stalling caller.
		node.GetExecutor().Execute(new Runnable(() => {
				InnerUpdate();
			}));
	}
	
	private void InnerUpdate() {
		if(logMINOR) Logger.Minor(this, "update()");
		if(!CheckIPUpdated()) return;
		// We'll broadcast the new physical.udp entry to our connected peers via a differential node reference
		// We'll err on the side of caution and not update our peer to an empty physical.udp entry using a differential node reference
		SimpleFieldSet nfs = crypto.ExportPublicFieldSet(false, false, true);
		string[] entries = nfs.GetAll("physical.udp");
		if(entries != null) {
			SimpleFieldSet fs = new SimpleFieldSet(true);
			fs.PutOverwrite("physical.udp", entries);
			if(logMINOR) Logger.Minor(this, darknetOpennetString + " ref's physical.udp is '" + fs.ToString() + "'");
			node.GetPeers().LocallyBroadcastDiffNodeRef(fs, !crypto.IsOpennet(), crypto.IsOpennet());
		} else {
			if(logMINOR) Logger.Minor(this, darknetOpennetString + " ref's physical.udp is null");
		}
		// Proceed with inserting the ARK
		if(logMINOR) Logger.Minor(this, "Inserting " + darknetOpennetString + " ARK because peers list changed");
		
		if(inserter != null) {
			// Already inserting.
			// Re-insert after finished.
			lock (this) {
				shouldInsert = true;
			}

			return;
		}
		// Otherwise need to start an insert
		if(node.NoConnectedPeers()) {
			// Can't start an insert yet
			lock (this) {
				shouldInsert = true;
			}
			return;
		}	

		StartInserter();
	}

	private bool CheckIPUpdated() {
		Peer[] p = detector.DetectPrimaryPeers();
		if(p == null) {
			if(logMINOR) Logger.Minor(this, "Not inserting " + darknetOpennetString + " ARK because no IP address");
			return false; // no point inserting
		}
		lock (this) {
			if(lastInsertedPeers != null) {
				if(p.Length != lastInsertedPeers.Length) return true;
				for(int i=0;i<p.Length;i++)
					if(!p[i].StrictEquals(lastInsertedPeers[i]))
						return true;
			} else {
				// we've not inserted an ARK that we know about (ie since startup)
				return true;
			}
		}
		return false;
	}

	private void StartInserter() {
		if(!canStart) {
			if(logMINOR) Logger.Minor(this, darknetOpennetString + " ARK inserter can't start yet");
			return;
		}
		
		if(logMINOR) Logger.Minor(this, "starting " + darknetOpennetString + " ARK inserter");
		
		SimpleFieldSet fs = crypto.ExportPublicFieldSet(false, false, true);
		
		// Remove some unnecessary fields that only cause collisions.
		
		// Delete entire ark.* field for now. Changing this and automatically moving to the new may be supported in future.
		fs.RemoveSubset("ark");
		fs.RemoveValue("location");
		fs.RemoveValue("sig");
		//fs.remove("version"); - keep version because of its significance in reconnection
		
		string s = fs.ToString();

		byte[] buf = s.JGetBytesUtf8();

		IRandomAccessBucket b = new SimpleReadOnlyArrayBucket(buf);
		
		long number = crypto.GetMyARKNumber();
		InsertableClientSSK ark = crypto.GetMyARK();
		FreenetURI uri = ark.GetInsertURI().SetKeyType("USK").SetSuggestedEdition(number);
		
		if(logMINOR) Logger.Minor(this, "Inserting " + darknetOpennetString + " ARK: " + uri + "  contents:\n" + s);
		
		InsertContext ctx = node.GetClientCore().MakeClient((short)0, true, false).GetInsertContext(true);
		inserter = new ClientPutter(this, b, uri,
					null, // Modern ARKs easily fit inside 1KB so should be pure SSKs => no MIME type; this improves fetchability considerably
					ctx,
					RequestStarter.INTERACTIVE_PRIORITY_CLASS, false, null, false, node.GetClientCore().GetClientContext(), null, -1);
		
		try {
			
			node.GetClientCore().GetClientContext().Start(inserter);
			
			lock (this) {
				if(fs.JGet("physical.udp") == null)
					lastInsertedPeers = null;
				else {
					try {
						string[] all = fs.GetAll("physical.udp");
						Peer[] peers = new Peer[all.Length];
						for(int i=0;i<all.Length;i++)
							peers[i] = new Peer(all[i], false);
						lastInsertedPeers = peers;
					} catch (PeerParseException e1) {
						Logger.Error(this, "Error parsing own " + darknetOpennetString + " ref: "+e1+" : "+fs.JGet("physical.udp"), e1);
					} catch (UnknownHostException e1) {
						Logger.Error(this, "Error parsing own " + darknetOpennetString + " ref: "+e1+" : "+fs.JGet("physical.udp"), e1);
					}
				}
			}
		} catch (InsertException e) {
			OnFailure(e, inserter);	
		} catch (PersistenceDisabledException e) {
			// Impossible
		}
	}
	
	public virtual void OnSuccess(BaseClientPutter state) {
		FreenetURI uri = state.GetURI();
		if(logMINOR) Logger.Minor(this, darknetOpennetString + " ARK insert succeeded: " + uri);
		lock (this) {
			inserter = null;
			if(!shouldInsert) return;
			shouldInsert = false;
		}
		StartInserter();
	}

	public virtual void OnFailure(InsertException e, BaseClientPutter state) {
		if(logMINOR) Logger.Minor(this, darknetOpennetString + " ARK insert failed: "+e);
		lock (this) {
			lastInsertedPeers = null;
		}
		// :(
		// Better try again
		try {
			JavaThread.Sleep(5000);
		} catch (ThreadInterruptedException e1) {
			// Ignore
		}
		
		StartInserter();
	}

	public virtual void OnGeneratedURI(FreenetURI uri, BaseClientPutter state) {
		if(logMINOR) Logger.Minor(this, "Generated URI for " + darknetOpennetString + " ARK: "+uri);
		long l = uri.GetSuggestedEdition();
		if(l < crypto.GetMyARKNumber()) {
			Logger.Error(this, "Inserted " + darknetOpennetString + " ARK edition # lower than attempted: "+l+" expected "+crypto.GetMyARKNumber());
		} else if(l > crypto.GetMyARKNumber()) {
			if(logMINOR) Logger.Minor(this, darknetOpennetString + " ARK number moving from "+crypto.GetMyARKNumber()+" to "+l);
			crypto.SetMyARKNumber(l);
			if(crypto.IsOpennet())
				node.WriteOpennetFile();
			else
				node.WriteNodeFile();
			// We'll broadcast the new ARK edition to our connected peers via a differential node reference
			SimpleFieldSet fs = new SimpleFieldSet(true);
			fs.JPut("ark.number", crypto.GetMyARKNumber());
			node.GetPeers().LocallyBroadcastDiffNodeRef(fs, !crypto.IsOpennet(), crypto.IsOpennet());
		}
	}

	public virtual void OnConnectedPeer() {
		if(!CheckIPUpdated()) return;
		lock (this) {
			if(!shouldInsert) return;
		}
		// Already inserting.
		if(inserter != null) return; 	

		lock (this) {
			shouldInsert = false;	
		}

		StartInserter();
	}

	public virtual void OnFetchable(BaseClientPutter state) {
		// Ignore, we don't care
	}

	public virtual bool Persistent() {
		return false;
	}

	public virtual bool RealTimeFlag() {
		return false;
	}

	public virtual void OnGeneratedMetadata(IBucket metadata, BaseClientPutter state) {
		Logger.Error(this, "Bogus onGeneratedMetadata() on "+this+" from "+state, new Exception("error"));
		metadata.Free();
	}

    public virtual void OnResume(ClientContext context) {
        // Not persistent.
    }

    public virtual IRequestClient GetRequestClient() {
        return this;
    }

}