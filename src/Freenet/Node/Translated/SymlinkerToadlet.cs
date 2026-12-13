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

namespace Freenet.Clients.Http;

/**
 * Symlinker Toadlet
 * 
 * Provide alias to other toadlet URLs by throwing {@link RedirectException}.
 */
public partial class SymlinkerToadlet : Toadlet {	
	private readonly IDictionary<string, string> linkMap = new JavaHashMap<string, string>();
	private readonly Freenet.Node.Node node;
	internal SubConfig tslconfig;
	
	public SymlinkerToadlet(IHighLevelSimpleClient client,Freenet.Node.Node node) : base(client) {
		this.node = node;
		tslconfig = node.GetConfig().CreateSubConfig("toadletsymlinker");
		tslconfig.Register("symlinks", null, 9, true, false, "SymlinkerToadlet.symlinks", "SymlinkerToadlet.symlinksLong", 
        		new StringArrCallback_Anon1(this));
		
		string[] fns= tslconfig.GetStringArr("symlinks");
		if (fns != null) {
			foreach (string fn in fns) {
				string[] tuple= fn.JSplit("#");
				if (tuple.Length == 2)
					AddLink(tuple[0], tuple[1], false);
			}
		}
		
		tslconfig.FinishedInitialization();
		
		AddLink("/sl/search/", "/plugins/plugins.Librarian/", false);
		AddLink("/sl/gallery/", "/plugins/plugins.TestGallery/", false);
	}
	
	public virtual bool AddLink(string alias, string target, bool store) {
		bool ret;
		lock (linkMap) {
			if (alias.JEquals(linkMap.JPut(alias, target))) {
				ret = true;
			} else  {
				ret = false;
			}
			Logger.Normal(this, "Adding link: " + alias + " => " + target);
		}
		if(store) node.GetClientCore().StoreConfig();
		return ret;
	}
	
	public virtual bool RemoveLink(string alias, bool store) {
		bool ret;
		lock (linkMap) {
			object o;
			if ((o = linkMap.JRemove(alias))!= null)
				ret = true;
			else 
				ret = false;
			
			Logger.Normal(this, "Removing link: " + alias + " => " + o);
		}
		if(store) node.GetClientCore().StoreConfig();
		return ret;
	}
	
	private string[] GetConfigLoadString() {
		string[] retarr= new string[linkMap.Size()];
		lock (linkMap) {
			int i = 0;
			foreach (KeyValuePair<string,string> entry in linkMap) {
				retarr[i++] = entry.GetKey() + '#' + entry.GetValue();
			}
		}
		return retarr;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	{
		string path = uri.GetPath();
		string foundkey = null;
		string foundtarget = null;
		lock (linkMap) {
			foreach (KeyValuePair<string,string> entry in linkMap) {
				string key = entry.GetKey();
				if (path.JStartsWith(key)) {
					foundkey = key;
					foundtarget = entry.GetValue();
				}
			}
		}
		
		// TODO redirect to errorpage
		if ((foundtarget == null) || (foundkey == null)) {
			WriteTextReply(ctx, 404, "Not found", 
					NodeL10n.GetBase().GetString("StaticToadlet.pathNotFound"));
			return;
		}
		
		path = foundtarget + path.JSubstring(foundkey.Length);
		JavaURI outuri = null;
		try {
			outuri = new JavaURI(null, null,
			         path, uri.GetQuery(), uri.GetFragment());
		} catch (URISyntaxException e) {
			// TODO Handle error somehow
			WriteHTMLReply(ctx, 200, "OK", e.Message);
			return;
		}
		
		uri.GetRawQuery();
	    
		throw new RedirectException(outuri);
	}

	public override string Path() {
		return "/sl/";
	}
	

	public partial class StringArrCallback_Anon1 : StringArrCallback {
	internal SymlinkerToadlet outer;

		internal StringArrCallback_Anon1(SymlinkerToadlet outer) : base() { this.outer = outer; }

			public override string[] Get() {
				return outer.GetConfigLoadString();
			}
			public override void Set(string[] val) {
				//if(storeDir.equals(new File(val))) return;
				// FIXME
				throw new InvalidConfigValueException("Cannot set the plugins that's loaded.");
			}

			        public override bool IsReadOnly() {
				        return true;
			        }
		
		public string[] JGet() => Get();
}
}
