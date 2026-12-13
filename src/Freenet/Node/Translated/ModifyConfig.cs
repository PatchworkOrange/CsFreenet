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

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class ModifyConfig : FCPMessage {

	internal const string NAME = "ModifyConfig";
	
	internal SimpleFieldSet fs;
	internal string identifier;
	
	public ModifyConfig(SimpleFieldSet fs) {
		this.fs = fs;
		this.identifier = fs.JGet("Identifier");
		fs.RemoveValue("Identifier");
	}

	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		if(!handler.HasFullAccess()) {
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "ModifyConfig requires full access", identifier, false);
		}
		Freenet.Config.Config config = node.GetConfig();
		
		bool logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);
		
		foreach (SubConfig sc in config.GetConfigs()) {
			string prefix = sc.GetPrefix();
			foreach (Option o in sc.GetOptions()) {
				string configName=o.GetName();
				if(logMINOR) Logger.Minor(this, "Setting "+prefix+ '.' +configName);
				
				// we ignore unreconized parameters 
				string s = fs.JGet(prefix+ '.' +configName);
				if(s != null) {
					if(!(o.GetValueString().JEquals(s))){
						if(logMINOR) Logger.Minor(this, "Setting "+prefix+ '.' +configName+" to "+s);
						try{
							o.SetValue(s);
						}catch(Exception e){
							// Bad values silently fail from an FCP perspective, but the FCP client can tell if a change took by comparing ConfigData messages before and after
							Logger.Error(this, "Caught "+e, e);
						}
					}
				}
			}
		}
		node.GetClientCore().StoreConfig();
		handler.Send(new ConfigData(node, true, false, false, false, false, false, false, false, identifier));
	}

}
