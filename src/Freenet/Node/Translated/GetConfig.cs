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
public partial class GetConfig : FCPMessage {

	internal bool withCurrent;
	internal bool withDefaults;
	internal bool withSortOrder;
	internal bool withExpertFlag;
	internal bool withForceWriteFlag;
	internal bool withShortDescription;
	internal bool withLongDescription;
	internal bool withDataTypes;
	internal const string NAME = "GetConfig";
	internal string identifier;
	
	public GetConfig(SimpleFieldSet fs) {
		withCurrent = fs.GetBoolean("WithCurrent", false);
		withDefaults = fs.GetBoolean("WithDefaults", false);
		withSortOrder = fs.GetBoolean("WithSortOrder", false);
		withExpertFlag = fs.GetBoolean("WithExpertFlag", false);
		withForceWriteFlag = fs.GetBoolean("WithForceWriteFlag", false);
		withShortDescription = fs.GetBoolean("WithShortDescription", false);
		withLongDescription = fs.GetBoolean("WithLongDescription", false);
		withDataTypes = fs.GetBoolean("WithDataTypes", false);
		this.identifier = fs.JGet("Identifier");
		fs.RemoveValue("Identifier");
	}
	
	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}
	
	public override string GetName() {
		return NAME;
	}
	
	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		if(!handler.HasFullAccess()) {
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "GetConfig requires full access", identifier, false);
		}
		handler.Send(new ConfigData(node, withCurrent, withDefaults, withSortOrder, withExpertFlag, withForceWriteFlag, withShortDescription, withLongDescription, withDataTypes, identifier));
	}

}
