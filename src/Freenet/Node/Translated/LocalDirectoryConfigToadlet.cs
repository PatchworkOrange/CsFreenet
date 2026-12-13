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

public partial class LocalDirectoryConfigToadlet : LocalDirectoryToadlet {

	public LocalDirectoryConfigToadlet (NodeClientCore core, IHighLevelSimpleClient highLevelSimpleClient,
	        string postTo) : base(core, highLevelSimpleClient, postTo) {
	}

	protected internal override string StartingDir() {
		//Start out in user home directory.
		return JavaSystem.GetProperty("user.home");
	}

	protected internal override bool AllowedDir(FileInfo path) {
		//When configuring, can select any directory.
		return true;
	}
	
	protected internal override void CreateSelectDirectoryButton (HTMLNode formNode, string path, HTMLNode persist) {
		formNode.AddChild("input", new string[] { "type", "name", "value" }, 
		        new string[] { "submit", selectDir,
		                NodeL10n.GetBase().GetString("ConfigToadlet.selectDirectory")});
		formNode.AddChild("input", new string[] { "type", "name", "value" }, 
		        new string[] { "hidden", FilenameField(), path});
		formNode.AddChild(persist);
	}

	protected internal override Dictionary<string, string> PersistenceFields (Dictionary<string, string> set) {
		set.JRemove("path");
		set.JRemove("formPassword");
		return set;
	}
}
