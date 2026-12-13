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

namespace Freenet.Node.Stats;

/**
 * This class represents one instance of data store.
 * Instance is described by two properties: key type and store type.
 * <p/>
 * User: nikotyan
 * Date: Apr 16, 2010
 */
public partial class DataStoreInstanceType {
	public readonly DataStoreType store;
	public readonly DataStoreKeyType key;

	public DataStoreInstanceType(DataStoreKeyType key, DataStoreType store) {
		this.store = store;
		this.key = key;
	}

	public bool Equals(object o) {
		if (this == o) return true;
		if (o == null || GetType() != o.GetType()) return false;

		DataStoreInstanceType that = (DataStoreInstanceType) o;

		if (key != that.key) return false;
		if (store != that.store) return false;

		return true;
	}

	public int GetHashCode() {
		int result = store.GetHashCode();
		result = 31 * result + key.GetHashCode();
		return result;
	}

	public override string ToString() {
		return "DataStoreInstanceType{" +
				"store=" + store +
				", key=" + key +
				'}';
	}
}
