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
public partial class ModifyPeer : FCPMessage {

	internal const string NAME = "ModifyPeer";
	
	internal SimpleFieldSet fs;
	internal string identifier;
	
	public ModifyPeer(SimpleFieldSet fs) {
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
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "ModifyPeer requires full access", identifier, false);
		}
		string nodeIdentifier = fs.JGet("NodeIdentifier");
		if( nodeIdentifier == null ) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Error: NodeIdentifier field missing", identifier, false);
		}
		PeerNode pn = node.GetPeerNode(nodeIdentifier);
		if(pn == null) {
			FCPMessage msg = new UnknownNodeIdentifierMessage(nodeIdentifier, identifier);
			handler.Send(msg);
			return;
		}
		if(!(pn is DarknetPeerNode)) {
			throw new MessageInvalidException(ProtocolErrorMessage.DARKNET_ONLY, "ModifyPeer only available for darknet peers", identifier, false);
		}
		DarknetPeerNode dpn = (DarknetPeerNode) pn;
		string isDisabledString = fs.JGet("IsDisabled");
		if(isDisabledString != null) {
			if(!isDisabledString.JIsEmpty()) {
				if(Fields.StringToBool(isDisabledString, false)) {
					dpn.DisablePeer();
				} else {
					dpn.EnablePeer();
				}
			}
		}
		string isListenOnlyString = fs.JGet("IsListenOnly");
		if(isListenOnlyString != null) {
			if(!isListenOnlyString.JIsEmpty()) {
				dpn.SetListenOnly(Fields.StringToBool(isListenOnlyString, false));
			}
		}
		string isBurstOnlyString = fs.JGet("IsBurstOnly");
		if(isBurstOnlyString != null) {
			if(!isBurstOnlyString.JIsEmpty()) {
				dpn.SetBurstOnly(Fields.StringToBool(isBurstOnlyString, false));
			}
		}
		string ignoreSourcePortString = fs.JGet("IgnoreSourcePort");
		if(ignoreSourcePortString != null) {
			if(!ignoreSourcePortString.JIsEmpty()) {
				dpn.SetIgnoreSourcePort(Fields.StringToBool(ignoreSourcePortString, false));
			}
		}
		string allowLocalAddressesString = fs.JGet("AllowLocalAddresses");
		if(allowLocalAddressesString != null) {
			if(!allowLocalAddressesString.JIsEmpty()) {
				dpn.SetAllowLocalAddresses(Fields.StringToBool(allowLocalAddressesString, false));
			}
		}
		handler.Send(new PeerMessage(pn, true, true, identifier));
	}

}
