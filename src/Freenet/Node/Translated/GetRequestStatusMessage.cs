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
public partial class GetRequestStatusMessage : FCPMessage {

	internal string identifier;
	internal bool global;
	internal bool onlyData;
	internal const string NAME = "GetRequestStatus";
	
	public GetRequestStatusMessage(SimpleFieldSet fs) {
		this.identifier = fs.JGet("Identifier");
		this.global = fs.GetBoolean("Global", false);
		this.onlyData = fs.GetBoolean("OnlyData", false);
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("Identifier", identifier);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		ClientRequest req = handler.GetRebootRequest(global, handler, identifier);
		if(req == null) {
			if(node.GetClientCore().KilledDatabase()) {
				// Ignore.
				return;
			}
			try {
                node.GetClientCore().GetClientContext().jobRunner.Queue(new PersistentJob(context => {
                        ClientRequest req = handler.GetForeverRequest(global, handler, identifier);
                        if(req == null) {
                            ProtocolErrorMessage msg = new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_IDENTIFIER, false, null, identifier, global);
                            handler.Send(msg);
                        } else {
                            req.SendPendingMessages(handler.GetOutputHandler(), identifier, true, onlyData);
                        }
                        return false;
                    }), NativeThread.NORM_PRIORITY);
            } catch (PersistenceDisabledException e) {
                ProtocolErrorMessage msg = new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_IDENTIFIER, false, null, identifier, global);
                handler.Send(msg);
            }
		} else {
			req.SendPendingMessages(handler.GetOutputHandler(), identifier, true, onlyData);
		}
	}

}
