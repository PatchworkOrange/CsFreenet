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

namespace Freenet.Clients.Http.Bookmark;

public abstract partial class Bookmark {

	protected internal string name;

	public virtual string GetName() {
		return name;
	}

	public virtual string GetVisibleName() {
		if(name.JToLowerCase().JStartsWith("l10n:"))
			return NodeL10n.GetBase().GetString("Bookmarks.Defaults.Name."+name.JSubstring("l10n:".Length));
		return name;
	}

	protected internal virtual void SetName(string s) {
		name = (s.Length > 0 ? s : NodeL10n.GetBase().GetString("Bookmark.noName"));
	}

	public bool Equals(object o) {
		if(o == this)
			return true;
		if(o is Bookmark) {
			Bookmark b = (Bookmark) o;
			if(!b.name.JEquals(name))
				return false;
			return true;
		} else
			return false;
	}

	public int GetHashCode() {
		return name.GetHashCode();
	}

	public abstract SimpleFieldSet GetSimpleFieldSet();
}
