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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class LocalFileN2NMToadlet : LocalFileBrowserToadlet {

	public const string PATH = "/n2nm-browse/";
	public const string POST_TO = "/send_n2ntm/";

	public LocalFileN2NMToadlet (NodeClientCore core, IHighLevelSimpleClient highLevelSimpleClient) : base(core, highLevelSimpleClient) {
	}

	public override string Path() {
		return PATH;
	}

	protected internal override string PostTo() {
		return POST_TO;
	}

	protected internal override string StartingDir() {
		return DefaultUploadDir();
	}

	protected internal override bool AllowedDir(FileInfo path) {
		return core.AllowUploadFrom(path);
	}

	protected internal override void CreateSelectDirectoryButton(HTMLNode fileRow, string path, HTMLNode persistence) {
	}

    protected internal override Dictionary<string, string> PersistenceFields (Dictionary<string, string> set) {
		Dictionary<string, string> fieldPairs = new Dictionary<string, string>();
		string message = set.JGet("message");
		if (message != null) fieldPairs.JPut("message", message);
		ISet<string> keys = new HashSet<string>(set.Keys);
		foreach (string key in keys) {
			if (key.JStartsWith("node_")) {
				fieldPairs.JPut(key, "1");
			}
		}
		return fieldPairs;
	}
}
