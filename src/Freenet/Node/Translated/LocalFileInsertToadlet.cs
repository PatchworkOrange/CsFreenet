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
public partial class LocalFileInsertToadlet : LocalFileBrowserToadlet {

	public const string PATH = "/insert-browse/";
	public const string POST_TO = "/uploads/";

	public LocalFileInsertToadlet (NodeClientCore core, IHighLevelSimpleClient highLevelSimpleClient) : base(core, highLevelSimpleClient) {
	}

	public override string Path() {
		return PATH;
	}

	protected internal override string PostTo() {
		return POST_TO;
	}

	protected internal override bool AllowedDir(FileInfo path) {
		return core.AllowUploadFrom(path);
	}

	protected internal override string StartingDir() {
		return DefaultUploadDir();
	}

    protected internal override Dictionary<string, string> PersistenceFields (Dictionary<string, string> set) {
		Dictionary<string, string> fieldPairs = new Dictionary<string, string>();
		FreenetURI furi = null;
		string key = set.JGet("key");
		if (key != null) {
			try {
				furi = new FreenetURI(key);
			} catch (MalformedURLException e) {
				furi = null;
			}
		}

		string element = set.JGet("compress");
		if (element != null && JavaNum.ParseBoolean(element)) {
			fieldPairs.JPut("compress", element);
		}

		element = set.JGet("compatibilityMode"); 
		if (element != null) {
			fieldPairs.JPut("compatibilityMode", element);
		}

		if (furi != null) {
			fieldPairs.JPut("key", furi.ToASCIIString());
		}

		element = set.JGet("overrideSplitfileKey");
		if (element != null) fieldPairs.JPut("overrideSplitfileKey", element);
		return fieldPairs;
	}
}
