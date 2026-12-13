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

namespace Freenet.Node.UserAlerts;

public partial interface IUserEvent : IUserAlert {
	public partial class Type : JavaEnum<Type> {
	public static readonly Type Announcer = new Type(0, "Announcer", true);
	public static readonly Type GetCompleted = new Type(1, "GetCompleted");
	public static readonly Type PutCompleted = new Type(2, "PutCompleted");
	public static readonly Type PutDirCompleted = new Type(3, "PutDirCompleted");


		internal bool unregisterIndefinitely;

		internal Type(int __ordinal, string __name, bool unregisterIndefinetely) : base(__ordinal, __name) {
			this.unregisterIndefinitely = unregisterIndefinetely;
		}

		internal Type(int __ordinal, string __name) : base(__ordinal, __name) {
			unregisterIndefinitely = false;
		}

		/**
		 *
		 * @return true if the unregistration of one event of this type
		 *         should prevent future events of the same type from being displayed
		 */
		public virtual bool UnregisterIndefinitely() {
			return unregisterIndefinitely;
		}
	}

	/**
	 *
	 * @return The type of the event
	 */
	public Type GetEventType();
}
