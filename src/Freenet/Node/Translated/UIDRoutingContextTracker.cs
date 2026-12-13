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
 * For any single UID, we should only route to the same node once, even if
 * the request comes back to us in a loop. Loop detection with rejection is
 * dangerous, and we can't easily disentangle the various failure modes, so
 * we allow a request to loop back to us and then relay it forward, RNFing
 * if appropriate. So we keep a UIDRoutingContext for each UID that has live
 * UIDTag's.
 * 
 * @author toad
 */
public partial class UIDRoutingContextTracker {
	
	private readonly IDictionary<long,UIDRoutingContext> routingContexts =
		new JavaHashMap<long,UIDRoutingContext>();
	
	public partial class UIDRoutingContext {
	internal UIDRoutingContextTracker outer;

		
		/** The UID of all the tags */
		public readonly long uid;
		/** If true, tags will be for inserts, and no offer tags. */
		public readonly bool insert;
		/** Request or insert tags */
		internal readonly List<UIDTag> tags;
		/** The set of nodes this UID has been routed to. This will always
		 * be very small. */
		internal readonly ISet<WeakReference<PeerNode>> routedTo;
		internal bool finished;

		internal UIDRoutingContext(UIDRoutingContextTracker outer, long uid, bool insert) { this.outer = outer;
			this.uid = uid;
			this.insert = insert;
			tags = new List<UIDTag>();
			routedTo = new HashSet<WeakReference<PeerNode>>();
			finished = false;
		}
		
		public virtual void Add(UIDTag tag) {
			lock (outer) {
				if(finished) throw new InvalidOperationException();
				if(!tags.JContains(tag))
					tags.JAdd(tag);
			}
		}

		public virtual void Remove(UIDTag tag) {
			lock (outer) {
				tags.JRemove(tag);
				if(tags.JIsEmpty())
					RemoveMe();
			}
		}

		internal virtual void RemoveMe() {
			finished = true;
			outer.routingContexts.JRemove(uid);
		}

		public void JRemove(UIDTag tag) => Remove(tag);
	public void JAdd(UIDTag tag) => Add(tag);
}

}
