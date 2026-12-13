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

public partial class ConfigurablePersister : Persister {

	public ConfigurablePersister(IPersistable t, SubConfig nodeConfig, string optionName, 
			string defaultFilename, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, ITicker ps, FileInfo baseDir) : base(t, ps) {
		nodeConfig.Register(optionName, JavaIO.NewFile(baseDir, defaultFilename).ToString(), sortOrder, expert, forceWrite, shortDesc, longDesc, new StringCallback_Anon1(this));
		
		string throttleFile = nodeConfig.GetString(optionName);
		try {
			SetThrottles(throttleFile);
		} catch (InvalidConfigValueException e2) {
			throw new NodeInitException(NodeInitException.EXIT_THROTTLE_FILE_ERROR, e2.Message);
		}
	}

	private void SetThrottles(string val) {
		FileInfo f = new FileInfo(val);
		FileInfo tmp = new FileInfo(f.ToString()+".tmp");
		while(true) {
			if(f.JExists()) {
				if(!(f.CanRead() && f.CanWrite()))
					throw new InvalidConfigValueException(L10n("existsCannotReadWrite")+" : "+tmp);
				break;
			} else {
				try {
					if(!f.CreateNewFile()) {
						if(f.JExists()) continue;
						throw new InvalidConfigValueException(L10n("doesNotExistCannotCreate")+" : "+tmp);
					}
				} catch (IOException e) {
					throw new InvalidConfigValueException(L10n("doesNotExistCannotCreate")+" : "+tmp);
				}
			}
		}
		while(true) {
			if(tmp.JExists()) {
				if(!(tmp.CanRead() && tmp.CanWrite()))
					throw new InvalidConfigValueException(L10n("existsCannotReadWrite")+" : "+tmp);
				break;
			} else {
				try {
					tmp.CreateNewFile();
				} catch (IOException e) {
					throw new InvalidConfigValueException(L10n("doesNotExistCannotCreate")+" : "+tmp);
				}
			}
		}
		
		lock (this) {
			persistTarget = f;
			persistTemp = tmp;
		}
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("ConfigurablePersister."+key);
	}


	public partial class StringCallback_Anon1 : StringCallback {
	internal ConfigurablePersister outer;

		internal StringCallback_Anon1(ConfigurablePersister outer) : base() { this.outer = outer; }


			public override string Get() {
				return outer.persistTarget.ToString();
			}

			public override void Set(string val) {
				outer.SetThrottles(val);
			}
		
		public string JGet() => Get();
}
}
