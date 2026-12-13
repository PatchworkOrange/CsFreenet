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
public partial class ConfigData : FCPMessage {
	internal const string name = "ConfigData";
	
	internal Freenet.Node.Node node;
	internal bool withCurrent;
	internal bool withDefaults;
	internal bool withSortOrder;
	internal bool withExpertFlag;
	internal bool withForceWriteFlag;
	internal bool withShortDescription;
	internal bool withLongDescription;
	internal bool withDataTypes;
	internal string identifier;
	
	public ConfigData(Freenet.Node.Node node, bool withCurrent, bool withDefaults, bool withSortOrder, bool withExpertFlag, bool withForceWriteFlag, bool withShortDescription, bool withLongDescription, bool withDataTypes, string identifier) {
		this.node = node;
		this.withCurrent = withCurrent;
		this.withDefaults = withDefaults;
		this.withSortOrder = withSortOrder;
		this.withExpertFlag = withExpertFlag;
		this.withForceWriteFlag = withForceWriteFlag;
		this.withShortDescription = withShortDescription;
		this.withLongDescription = withLongDescription;
		this.withDataTypes = withDataTypes;
		this.identifier = identifier;
	}

	
	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		if(withCurrent) {
			SimpleFieldSet current = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.CURRENT_SETTINGS, true);
			if(!current.JIsEmpty()) {
				fs.JPut("current", current);
			}
		}
		if(withDefaults) {
			SimpleFieldSet defaultSettings = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.DEFAULT_SETTINGS, false);
			if(!defaultSettings.JIsEmpty()) {
				fs.JPut("default", defaultSettings);
			}
		}
		if(withSortOrder) {
			SimpleFieldSet sortOrder = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.SORT_ORDER, false);
			if(!sortOrder.JIsEmpty()) {
				fs.JPut("sortOrder", sortOrder);
			}
		}
		if(withExpertFlag) {
			SimpleFieldSet expertFlag = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.EXPERT_FLAG, false);
			if(!expertFlag.JIsEmpty()) {
				fs.JPut("expertFlag", expertFlag);
			}
		}
		if(withForceWriteFlag) {
			SimpleFieldSet forceWriteFlag = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.FORCE_WRITE_FLAG, false);
			if(!forceWriteFlag.JIsEmpty()) {
				fs.JPut("forceWriteFlag", forceWriteFlag);
			}
		}
		if(withShortDescription) {
			SimpleFieldSet shortDescription = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.SHORT_DESCRIPTION, false);
			if(!shortDescription.JIsEmpty()) {
				fs.JPut("shortDescription", shortDescription);
			}
		}
		if(withLongDescription) {
			SimpleFieldSet longDescription = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.LONG_DESCRIPTION, false);
			if(!longDescription.JIsEmpty()) {
				fs.JPut("longDescription", longDescription);
			}
		}
		if(withDataTypes) {
			SimpleFieldSet type = node.GetConfig().ExportFieldSet(Freenet.Config.Config.RequestType.DATA_TYPE, false);
			if(!type.JIsEmpty()) {
				fs.JPut("dataType", type);
			}
		}
		if(identifier != null)
			fs.PutSingle("Identifier", identifier);
		return fs;
	}

	public override string GetName() {
		return name;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "ConfigData goes from server to client not the other way around", null, false);
	}

}
